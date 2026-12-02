"""
Mechanical Transmission Designer — STEP-first gear geometry (CadQuery / OpenCascade).

A real parametric involute spur gear, built from the SAME tooth mathematics the
page uses (`involuteToothPts()` / `gearOutline()`): module, tooth count, pressure
angle and backlash give the same tooth; this module only represents it as a
B-rep instead of a triangle mesh.

  * each tooth flank is ONE B-spline edge fitted through the involute of the base
    circle, so the STEP carries a smooth, editable flank (no faceting);
  * tip and root arcs are true circular edges;
  * the body is an extrusion, so every flank surface is a swept spline that can be
    re-edited in SolidWorks / Fusion / FreeCAD / Inventor;
  * optional bore, keyway and hub.

Usage:
    python mtd_gear.py out.step --m 2 --z 20 --pa 20 --face 8
                      [--back 0] [--bore 6] [--hub-d 16 --hub-l 6]
                      [--keyway 2] [--flank-pts 9]
"""
from __future__ import annotations

import argparse
import math

import cadquery as cq

DEG = math.pi / 180.0
TAU = 2.0 * math.pi
ORIGIN = cq.Vector(0, 0, 0)
ZAXIS = cq.Vector(0, 0, 1)


# --------------------------------------------------------------------- tooth maths
def involute_flanks(m: float, z: int, pa_deg: float = 20.0, back: float = 0.0,
                    count: int = 9, ra: float | None = None, rf: float | None = None):
    """One tooth's two flanks, in the tooth's own frame (tooth centred on +X).

    Returns (right, left, rp, rb, ra, rf); each flank runs base circle -> tip.
    Identical numbers to the page's `involuteToothPts()`.
    """
    pa = pa_deg * DEG
    rp = m * z / 2.0
    rb = rp * math.cos(pa)
    ra = rp + m if ra is None else ra
    rf = max(0.05, rp - 1.25 * m) if rf is None else rf
    half = math.pi / (2.0 * z) - back / (2.0 * rp * 2.0)
    rot = half + (math.tan(pa) - pa)
    t_max = math.sqrt(max(0.0, (ra / rb) ** 2 - 1.0))
    t_min = math.sqrt((rf / rb) ** 2 - 1.0) if rf > rb else 0.0

    right, left = [], []
    for i in range(count + 1):
        t = t_min + (t_max - t_min) * i / count
        x = rb * (math.cos(t) + t * math.sin(t))
        y = rb * (math.sin(t) - t * math.cos(t))
        xr = x * math.cos(rot) + y * math.sin(rot)
        right.append((xr, -x * math.sin(rot) + y * math.cos(rot)))
        left.append((xr, x * math.sin(rot) - y * math.cos(rot)))
    return right, left, rp, rb, ra, rf


def flank_points(z: int) -> int:
    """The page's own sampling density for a given tooth count."""
    return 3 if z > 120 else 5 if z > 60 else 7 if z > 30 else 9


def _rot(p, a):
    c, s = math.cos(a), math.sin(a)
    return (p[0] * c - p[1] * s, p[0] * s + p[1] * c)


def _on(r, p):
    a = math.atan2(p[1], p[0])
    return (r * math.cos(a), r * math.sin(a))


def _angle(p):
    return math.atan2(p[1], p[0])


def _arc(r: float, a0: float, a1: float) -> cq.Edge:
    """Counter-clockwise circular edge from a0 to a1."""
    d = (a1 - a0) % TAU or TAU
    return cq.Edge.makeCircle(r, ORIGIN, ZAXIS, math.degrees(a0), math.degrees(a0 + d))


# ------------------------------------------------------------------- profile build
def gear_wire(m: float, z: int, pa: float = 20.0, back: float = 0.0,
              flank_pts: int | None = None, ra: float | None = None,
              rf: float | None = None) -> cq.Wire:
    """The closed gear outline as a wire: spline flanks, circular tip and root arcs.

    `ra` / `rf` override the tip and root radii (an internal gear's tooth SPACE is
    built as an external outline with the internal gear's root as its tip)."""
    z = max(3, int(round(z)))
    cnt = flank_pts or flank_points(z)
    right, left, rp, rb, ra, rf = involute_flanks(m, z, pa, back, max(cnt, 9), ra, rf)
    edges: list[cq.Edge] = []
    for k in range(z):
        a = TAU * k / z
        ru = [_rot(p, a) for p in right]
        lu = [_rot(p, a) for p in reversed(left)]
        base_a = _on(rf, ru[0])
        base_b = _on(rf, lu[-1])
        # radial wall from the root circle up to the base circle (zero-length when
        # the root circle is already the base circle: skipped)
        if math.dist(base_a, ru[0]) > 1e-9:
            edges.append(cq.Edge.makeLine(cq.Vector(*base_a, 0), cq.Vector(*ru[0], 0)))
        edges.append(cq.Edge.makeSpline([cq.Vector(p[0], p[1], 0) for p in ru]))
        edges.append(_arc(ra, _angle(ru[-1]), _angle(lu[0])))
        edges.append(cq.Edge.makeSpline([cq.Vector(p[0], p[1], 0) for p in lu]))
        if math.dist(lu[-1], base_b) > 1e-9:
            edges.append(cq.Edge.makeLine(cq.Vector(*lu[-1], 0), cq.Vector(*base_b, 0)))
        nxt = _on(rf, _rot(right[0], TAU * (k + 1) / z))
        edges.append(_arc(rf, _angle(base_b), _angle(nxt)))
    return cq.Wire.assembleEdges(edges)


def gear_face(m: float, z: int, pa: float = 20.0, back: float = 0.0,
              flank_pts: int | None = None) -> cq.Face:
    """The closed gear outline as a face: spline flanks, circular tip and root arcs."""
    return cq.Face.makeFromWires(gear_wire(m, z, pa, back, flank_pts))


def internal_space_wire(m: float, z: int, pa: float = 20.0, back: float = 0.0) -> cq.Wire:
    """The tooth-space outline of an INTERNAL (ring) gear, to be cut from a ring.

    An internal gear's tooth space has the shape of an external involute tooth:
    the space reaches out to the internal root circle (rp + 1.25 m) and its
    "root" is the internal tip circle (rp - m). Backlash widens the space."""
    rp = m * z / 2.0
    return gear_wire(m, z, pa, -back, None, ra=rp + 1.25 * m, rf=rp - m)


def _keyway_profile(bore_d: float, width: float) -> cq.Workplane:
    """Keyway slot of `width` across flats, cut from bore radius outward."""
    depth = width * 0.6
    r = bore_d / 2.0
    return (
        cq.Workplane("XY")
        .moveTo(r - 0.2, -width / 2.0)
        .lineTo(r + depth, -width / 2.0)
        .lineTo(r + depth, width / 2.0)
        .lineTo(r - 0.2, width / 2.0)
        .close()
    )


def build_gear(m: float = 2.0, z: int = 20, pa: float = 20.0, face: float = 8.0,
               back: float = 0.0, bore: float = 0.0, hub_d: float = 0.0,
               hub_l: float = 0.0, keyway: float = 0.0,
               flank_pts: int | None = None) -> cq.Solid:
    """Extrude the gear outline, then cut the bore / keyway and add a hub."""
    solid = cq.Solid.extrudeLinear(gear_face(m, z, pa, back, flank_pts),
                                   cq.Vector(0, 0, face))

    if hub_d and hub_d > 0 and hub_l and hub_l > 0:
        solid = solid.fuse(cq.Solid.makeCylinder(hub_d / 2.0, hub_l + face,
                                                cq.Vector(0, 0, -hub_l)))

    if bore and bore > 0:
        height = face + 4 * max(hub_l, 0) + 4
        cutter = cq.Workplane("XY").circle(bore / 2.0).extrude(height).translate(
            (0, 0, -height / 2.0))
        if keyway and keyway > 0:
            cutter = cutter.union(
                _keyway_profile(bore, keyway).extrude(height).translate(
                    (0, 0, -height / 2.0)))
        solid = solid.cut(cutter.val())

    return solid


def export_gear(path: str, **kw) -> cq.Solid:
    solid = build_gear(**kw)
    cq.exporters.export(cq.Workplane("XY").newObject([solid]), path,
                        exportType="STEP")
    return solid


# ---------------------------------------------------------------------------- CLI
def main() -> None:
    ap = argparse.ArgumentParser(description="Parametric involute gear -> STEP")
    ap.add_argument("out")
    ap.add_argument("--m", type=float, default=2.0)
    ap.add_argument("--z", type=int, default=20)
    ap.add_argument("--pa", type=float, default=20.0)
    ap.add_argument("--face", type=float, default=8.0)
    ap.add_argument("--back", type=float, default=0.0)
    ap.add_argument("--bore", type=float, default=0.0)
    ap.add_argument("--hub-d", type=float, default=0.0)
    ap.add_argument("--hub-l", type=float, default=0.0)
    ap.add_argument("--keyway", type=float, default=0.0)
    ap.add_argument("--flank-pts", type=int, default=0)
    a = ap.parse_args()

    s = export_gear(
        a.out, m=a.m, z=a.z, pa=a.pa, face=a.face, back=a.back, bore=a.bore,
        hub_d=a.hub_d, hub_l=a.hub_l, keyway=a.keyway,
        flank_pts=a.flank_pts or None,
    )
    bb = s.BoundingBox()
    print(f"{a.out}: valid={s.isValid()} volume={s.Volume():.1f} mm^3 "
          f"bbox={bb.xlen:.2f} x {bb.ylen:.2f} x {bb.zlen:.2f} mm "
          f"faces={len(s.Faces())}")


if __name__ == "__main__":
    main()
