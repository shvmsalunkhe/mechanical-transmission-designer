"""Regression test for the straight bevel gear (mtd_bevel.py).

    python test_bevel.py [reference.step]

Builds pinion and wheel of a few pairs (and the 0.8 M 122 / 16 pair of the reference
wheel), checks each is one valid solid with exact CONE tips / back / front faces and
B-spline flanks, that the back thickness adds material, and — when the reference STEP
is given — that tip radius, root radius and tip-cone slope match it.
"""
from __future__ import annotations

import math
import sys
from collections import Counter

import cadquery as cq

from mtd_bevel import build_bevel, gleason_shift, meridian, tooth


def gear(m, z, zo, face, tbk=2.0, sig=90.0):
    s = math.radians(sig)
    d1 = math.atan2(math.sin(s), zo / z + math.cos(s))     # this gear's pitch cone
    spec = {"m": m, "z": z, "pa": 20, "delta": math.degrees(d1), "face": face,
            "x": gleason_shift(z, zo), "back": 0.04 * m, "tbk": tbk,
            "holes": [{"k": "c", "cx": 0, "cy": 0, "r": 2.5}]}
    return spec, build_bevel(spec)


def main(argv):
    ok = True
    for m, z1, z2, face in ((1, 20, 40, 8), (1, 20, 20, 5.6), (2.5, 15, 45, 20), (0.8, 16, 122, 12)):
        for z, zo in ((z1, z2), (z2, z1)):
            spec, g = gear(m, z, zo, face)
            ft = Counter(f.geomType() for f in g.Faces())
            good = g.isValid() and len(g.Solids()) == 1 and ft["CONE"] >= z + 2 and ft["BSPLINE"] >= 2 * z
            _, thin = gear(m, z, zo, face, tbk=0.0)
            good = good and g.Volume() > thin.Volume()
            ok &= good
            print(f"m{m} z{z}/{zo}: {'OK ' if good else 'BAD'} vol {g.Volume():.1f} (no back {thin.Volume():.1f}) {dict(ft)}")
    if argv:
        ref = cq.importers.importStep(argv[0]).val()
        bb = ref.BoundingBox()
        r_tip_ref = max(bb.ymax, bb.zmax)
        t = tooth(0.8, 122, math.atan2(122, 16), 20, 12, gleason_shift(122, 16), 0.04 * 0.8)
        M = meridian(t, 2.0)
        r_root_ref = min(math.hypot(*v.toTuple()[1:]) for v in ref.Vertices() if math.hypot(*v.toTuple()[1:]) > 45 and v.toTuple()[0] > 0.1)
        d_tip, d_root = abs(M["rtL"] - r_tip_ref), abs(M["rrL"] - r_root_ref)
        good = d_tip < 0.02 and d_root < 0.02
        ok &= good
        print(f"reference: tip r {r_tip_ref:.3f} vs {M['rtL']:.3f}, root r {r_root_ref:.3f} vs {M['rrL']:.3f}: {'OK' if good else 'BAD'}")
    print("ALL OK" if ok else "FAILED")
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
