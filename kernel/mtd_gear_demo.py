"""
Two-gear mesh demo: builds both gears of a spur pair as real STEP solids and places
them at the correct centre distance, with tooth 1 of the wheel sitting in a gap of
the pinion (the page's own mesh phasing).

    python mtd_gear_demo.py pair.step --m 2 --z1 20 --z2 40 --face 10

Everything is a B-rep solid (extrusion of spline flanks + circular tip/root arcs),
so the pair imports as two bodies an engineer can measure and mate in CAD.
"""
from __future__ import annotations

import argparse
import math

import cadquery as cq

from mtd_gear import build_gear, TAU


def place_pair(m: float = 2.0, z1: int = 20, z2: int = 40, pa: float = 20.0,
               face: float = 10.0, back: float = 0.1, bore: float = 0.0,
               keyway: float = 0.0) -> cq.Assembly:
    g1 = build_gear(m=m, z=z1, pa=pa, face=face, back=back, bore=bore, keyway=keyway)
    g2 = build_gear(m=m, z=z2, pa=pa, face=face, back=back, bore=bore, keyway=keyway)

    # Centre distance from the (backlash-adjusted) pitch radii; half a tooth pitch of
    # rotation on the wheel so its tooth sits in the pinion's tooth space.
    rp1 = m * z1 / 2.0
    rp2 = m * z2 / 2.0
    cd = rp1 + rp2
    g2 = g2.rotate(cq.Vector(0, 0, 0), cq.Vector(0, 0, 1), math.degrees(math.pi / z2))
    g2 = g2.translate(cq.Vector(cd, 0, 0))

    asm = cq.Assembly()
    asm.add(g1, name="pinion", color=cq.Color(0.72, 0.75, 0.80))
    asm.add(g2, name="wheel", color=cq.Color(0.85, 0.62, 0.30))
    return asm, cd


def main() -> None:
    ap = argparse.ArgumentParser(description="Two-gear spur mesh -> STEP assembly")
    ap.add_argument("out")
    ap.add_argument("--m", type=float, default=2.0)
    ap.add_argument("--z1", type=int, default=20)
    ap.add_argument("--z2", type=int, default=40)
    ap.add_argument("--pa", type=float, default=20.0)
    ap.add_argument("--face", type=float, default=10.0)
    ap.add_argument("--back", type=float, default=0.1)
    ap.add_argument("--bore", type=float, default=0.0)
    ap.add_argument("--keyway", type=float, default=0.0)
    a = ap.parse_args()

    asm, cd = place_pair(m=a.m, z1=a.z1, z2=a.z2, pa=a.pa, face=a.face,
                         back=a.back, bore=a.bore, keyway=a.keyway)
    asm.save(a.out, "STEP")
    vols = []
    for _name, shp in asm.traverse():
        solid = shp.obj if hasattr(shp, "obj") else shp
        if solid is not None and hasattr(solid, "Volume"):
            vols.append(solid.Volume())
    print(f"{a.out}: centre distance {cd:.4f} mm, ratio {a.z2 / a.z1:.4f}, "
          f"volumes {', '.join(f'{v:.1f}' for v in vols)} mm^3")


if __name__ == "__main__":
    main()
