"""
Mechanical Transmission Designer — straight bevel gear (CadQuery / OpenCascade).

A real straight bevel gear, the same tooth form the page draws (B.bevel → bevelMesh):

  * Tredgold's approximation: the tooth at the large end is the involute tooth of the
    virtual spur gear zv = z / cos δ, laid on the BACK CONE (the cone perpendicular to
    the pitch cone at the outer cone distance R);
  * every tooth surface is a cone through the common apex: the small-end tooth is the
    large-end tooth scaled about the apex by (R - b) / R, so flanks and roots are
    straight lines that all meet at the apex;
  * the blank is a solid of revolution: back cone, tip cone, front cone (all exact
    CONE faces), a cylinder under the root circle and a flat back face (the page's
    "Bevel back thickness", measured behind the root at the large end), a flat front
    face at the small end root, and the shaft bore straight through.  A solid wheel,
    not a ring: the material reaches from the teeth down to the bore.
  * long and short addendum for the pair (Gleason): x = 0.46 (1 - (z1 / z2)^2) on the
    pinion, -x on the wheel (addendum m (1 + x), dedendum m (1.188 - x)), tooth
    thickness pi m / 2 + x m tan(pa) less half the backlash, a root fillet of 0.2 m: the
    proportions of the reference 0.8 M 122 / 16 wheel the page was checked against
    (same tip and root cones, same face; its tooth is 0.07 mm thicker per side).

The tooth spaces are cut from the blank with one cutter each: the space profile is
projected from the apex onto a plane square to the pitch-cone line through the
middle of the space, and the cutter is the ruled loft of that planar profile and its
copy scaled about the apex — so its sides are exactly the cones through the apex.

spec (from the page, cadkernel.js): {kind: "bevel", m, z, pa, delta (deg), face,
x, back (backlash, mm), tbk (back thickness, mm), holes: [loop, ...]}; the gear sits
in the page's frame: axis Z, large-end pitch circle in the plane z = 0, apex at
z = A = R cos δ, a tooth centred on +X.
"""
from __future__ import annotations

import math

import cadquery as cq

TAU = 2.0 * math.pi
ORIGIN = cq.Vector(0, 0, 0)
ZAXIS = cq.Vector(0, 0, 1)


def gleason_shift(z_self: int, z_other: int) -> float:
    """Addendum modification coefficient of one gear of a straight bevel pair."""
    if z_self == z_other:
        return 0.0
    zs, zl = min(z_self, z_other), max(z_self, z_other)
    x = 0.46 * (1.0 - (zs / zl) ** 2)
    return x if z_self < z_other else -x


def tooth(m: float, z: int, delta: float, pa_deg: float = 20.0, face: float | None = None,
          x: float = 0.0, back: float = 0.0) -> dict:
    """All the numbers of one bevel gear (δ in radians). Same maths as the page's bevelTooth()."""
    pa = math.radians(pa_deg)
    rp = m * z / 2.0
    sd, cd = math.sin(delta), math.cos(delta)
    R = rp / sd                          # outer cone distance
    A = R * cd                           # apex above the large-end pitch plane
    f = min(face if face else R / 3.0, 0.4 * R)
    k = 1.0 - f / R
    zv = z / cd
    rv = rp / cd                         # virtual (back-cone) pitch radius
    rbv = rv * math.cos(pa)
    ha, hf = m * (1.0 + x), m * (1.188 - x)     # Gleason: working depth 2 m, whole depth 2.188 m
    rav, rfv = rv + ha, rv - hf
    inv = lambda a: math.tan(a) - a
    # thickness: half the profile-shift change (the pinion's tip stays a land, the wheel
    # keeps most of its thickness), less half the backlash; the pair's sum is π m - backlash
    s = math.pi * m / 2.0 + x * m * math.tan(pa) - back / 2.0
    half0 = s / (2.0 * rv) + inv(pa)

    def psi(rho: float) -> float:        # half tooth angle (virtual gear) at radius rho
        if rho <= rbv:
            return half0
        return half0 - inv(math.acos(rbv / rho))

    # a tip that would come to a point is lowered until its land is 0.25 m wide
    if 2.0 * psi(rav) * rav < 0.25 * m:
        lo, hi = max(rbv, rv), rav
        for _ in range(60):
            mid = 0.5 * (lo + hi)
            if 2.0 * psi(mid) * mid < 0.25 * m:
                hi = mid
            else:
                lo = mid
        rav = lo
        ha = rav - rv
    return dict(m=m, z=z, delta=delta, pa=pa, rp=rp, R=R, A=A, f=f, k=k, zv=zv, rv=rv,
                rbv=rbv, rav=rav, rfv=rfv, ha=ha, hf=hf, psi=psi, sd=sd, cd=cd, x=x)


def wrap(t: dict, rho: float, ps: float) -> tuple[float, float, float]:
    """Virtual-gear polar point (rho, psi) → the back cone, page frame."""
    r = rho * t["cd"]
    th = ps / t["cd"]
    return (r * math.cos(th), r * math.sin(th), (rho - t["rv"]) * t["sd"])


def meridian(t: dict, tbk: float) -> dict:
    """The blank's corner points in (r, z): large/small tip and root, back face."""
    sd, cd, rp, A, k = t["sd"], t["cd"], t["rp"], t["A"], t["k"]
    rtL, ztL = rp + t["ha"] * cd, t["ha"] * sd
    rrL, zrL = rp - t["hf"] * cd, -t["hf"] * sd
    sm = lambda r, zz: (k * r, A - k * (A - zz))
    rtS, ztS = sm(rtL, ztL)
    rrS, zrS = sm(rrL, zrL)
    return dict(rtL=rtL, ztL=ztL, rrL=rrL, zrL=zrL, rtS=rtS, ztS=ztS, rrS=rrS, zrS=zrS,
                zb=zrL - max(0.0, tbk))


def _blank(t: dict, M: dict) -> cq.Solid:
    """Solid of revolution: back face, cylinder, back cone, tip cone, front cone, front face."""
    sd, cd, m = t["sd"], t["cd"], t["m"]
    e = 0.05 * m
    # back cone continued a little below the root circle, front cone likewise: the tooth
    # space cutters then end inside those faces instead of on their edges
    rcL, zcL = M["rrL"] - e * cd, M["zrL"] - e * sd
    rcS, zcS = M["rrS"] - e * cd, M["zrS"] - e * sd
    zb = min(M["zb"], zcL)
    pts = [(0.0, zb), (rcL, zb), (rcL, zcL), (M["rtL"], M["ztL"]), (M["rtS"], M["ztS"]),
           (rcS, zcS), (0.0, zcS)]
    clean = []
    for p in pts:
        if not clean or math.dist(p, clean[-1]) > 1e-6:
            clean.append(p)
    wp = cq.Workplane("XZ").polyline(clean).close()
    s = wp.revolve(360.0, (0, 0, 0), (0, 1, 0)).val()
    return s


def gap_path(t: dict) -> list:
    """The tooth space between tooth 0 and tooth 1 in the virtual gear, as segments
    [(kind, [(rho, psi), ...])], kind "s" (smooth curve) or "l" (straight line), from the
    tip of tooth 0 down its flank, round the root fillet, along the root and up the
    flank of tooth 1 to its tip. Same points as the page's bevelGap()."""
    m, zv, rbv, rav, rfv, psi = t["m"], t["zv"], t["rbv"], t["rav"], t["rfv"], t["psi"]
    pitch = TAU / zv
    r0 = max(rbv, rfv)
    N = 10
    inv = [r0 + (rav - r0) * (1 - math.cos(math.pi * i / N)) / 2 for i in range(N, -1, -1)]  # tip → base
    xy = lambda rho, ps: (rho * math.cos(ps), rho * math.sin(ps))
    po = lambda p: (math.hypot(p[0], p[1]), math.atan2(p[1], p[0]))
    # flank of tooth 0 as a polyline, tip → corner on the root circle, kind per point
    F = [(xy(r, psi(r)), "s") for r in inv]
    if rfv < r0 - 1e-9:
        F.append((xy(rfv, psi(r0)), "l"))
    corner = F[-1][0]
    half_root = (pitch / 2 - psi(r0)) * rfv                 # half the root land (arc length)
    flen = sum(math.dist(F[i][0], F[i + 1][0]) for i in range(len(F) - 1))
    c = max(0.0, min(0.2 * m, 0.45 * half_root, 0.4 * flen))
    # walk back from the corner by c along the flank
    pts = [p for p, _ in F]
    kinds = [k for _, k in F]
    acc, j = 0.0, len(pts) - 1
    P0, cut = corner, len(pts) - 1
    while j > 0 and c > 0:
        d = math.dist(pts[j - 1], pts[j])
        if acc + d >= c:
            u = (c - acc) / d
            P0 = (pts[j] [0] + (pts[j - 1][0] - pts[j][0]) * u, pts[j][1] + (pts[j - 1][1] - pts[j][1]) * u)
            cut = j
            break
        acc += d
        j -= 1
    segs = []
    if c > 0:
        flank_pts = pts[:cut] + [P0]
        flank_kinds = kinds[:cut] + [kinds[cut]]
    else:
        flank_pts, flank_kinds = pts, kinds
    # split the flank polyline into its involute (s) and radial (l) runs
    run = [flank_pts[0]]
    for i in range(1, len(flank_pts)):
        if flank_kinds[i] == "l" and flank_kinds[i - 1] == "s" and len(run) > 1:
            segs.append(("s", [po(p) for p in run]))
            run = [run[-1]]
        run.append(flank_pts[i])
    segs.append((flank_kinds[-1] if len(run) == 2 and flank_kinds[-1] == "l" else "s", [po(p) for p in run]))
    a0 = po(corner)[1]
    if c > 0:
        P2 = xy(rfv, a0 + c / rfv)
        fil = [((1 - u) ** 2 * P0[0] + 2 * u * (1 - u) * corner[0] + u * u * P2[0],
                (1 - u) ** 2 * P0[1] + 2 * u * (1 - u) * corner[1] + u * u * P2[1]) for u in [i / 6 for i in range(7)]]
        segs.append(("s", [po(p) for p in fil]))
        a0 = a0 + c / rfv
    a1 = pitch - a0
    root = [("s", [(rfv, a0 + (a1 - a0) * i / 6) for i in range(7)])] if a1 > a0 + 1e-9 else []
    # tooth 1's flank: mirror image about the middle of the space, reversed
    mirror = [(k, [(r, pitch - ps) for r, ps in reversed(pp)]) for k, pp in reversed(segs)]
    return segs + root + mirror


def _space_cutter(t: dict, M: dict) -> cq.Solid:
    """Cutter of the tooth space centred at θ = π / z (between tooth 0 and tooth 1)."""
    m, zv, rav, psi = t["m"], t["zv"], t["rav"], t["psi"]
    A, R, f, sd, cd = t["A"], t["R"], t["f"], t["sd"], t["cd"]
    pitch = TAU / zv
    top = rav + 0.6 * m
    # projection from the apex onto the plane square to the pitch line of the space
    thg = math.pi / t["z"]
    u = (sd * math.cos(thg), sd * math.sin(thg), -cd)
    R1 = R + 0.5 * m + 0.5
    R2 = max(0.05 * R, (R - f) - 0.5 * m - 0.5 - rav * cd * sd * (1 - math.cos(2 * pitch)))

    def P(rho, ps):
        x, y, zz = wrap(t, rho, ps)
        d = (x, y, zz - A)
        s = R1 / (d[0] * u[0] + d[1] * u[1] + d[2] * u[2])
        return cq.Vector(d[0] * s, d[1] * s, A + d[2] * s)

    edges = []
    gp = gap_path(t)
    a_tip, b_tip = gp[0][1][0][1], gp[-1][1][-1][1]
    edges.append(cq.Edge.makeLine(P(top, a_tip), P(rav, a_tip)))
    for kind, pp in gp:
        V = [P(r, ps) for r, ps in pp]
        if kind == "l" or len(V) == 2:
            edges.append(cq.Edge.makeLine(V[0], V[-1]))
        else:
            edges.append(cq.Edge.makeSpline(V))
    edges.append(cq.Edge.makeLine(P(rav, b_tip), P(top, b_tip)))
    edges.append(cq.Edge.makeSpline([P(top, b_tip + (a_tip - b_tip) * i / 8) for i in range(9)]))
    w1 = cq.Wire.assembleEdges(edges)
    from OCP.gp import gp_Trsf, gp_Pnt
    from OCP.BRepBuilderAPI import BRepBuilderAPI_Transform
    tr = gp_Trsf()
    tr.SetScale(gp_Pnt(0, 0, A), R2 / R1)
    w2 = cq.Wire(BRepBuilderAPI_Transform(w1.wrapped, tr, True).Shape())
    s = cq.Solid.makeLoft([w1, w2], True)
    if isinstance(s, cq.Compound) and len(s.Solids()) == 1:
        s = s.Solids()[0]
    return s


def _cut(body, tool):
    """One boolean cut of all tools at once (parallel, oriented boxes): ~3x faster."""
    from OCP.BRepAlgoAPI import BRepAlgoAPI_Cut
    from OCP.TopTools import TopTools_ListOfShape
    a, b = TopTools_ListOfShape(), TopTools_ListOfShape()
    a.Append(body.wrapped)
    b.Append(tool.wrapped)
    op = BRepAlgoAPI_Cut()
    op.SetArguments(a)
    op.SetTools(b)
    op.SetRunParallel(True)
    op.SetUseOBB(True)
    op.Build()
    if not op.IsDone():
        return body.cut(*(tool.Solids() if isinstance(tool, cq.Compound) else [tool]))
    return cq.Shape.cast(op.Shape())


def build_bevel(spec: dict) -> cq.Solid:
    """The bevel gear of a page part spec (see the module notes)."""
    from mtd_part import _wire, _face_from_wire
    m = float(spec["m"])
    z = int(round(float(spec["z"])))
    delta = math.radians(float(spec["delta"]))
    t = tooth(m, z, delta, float(spec.get("pa", 20.0) or 20.0), float(spec.get("face", 0) or 0),
              float(spec.get("x", 0.0) or 0.0), float(spec.get("back", 0.0) or 0.0))
    M = meridian(t, float(spec.get("tbk", 0.0) or 0.0))
    body = _blank(t, M)
    c0 = _space_cutter(t, M)
    cutters = [c0.rotate(ORIGIN, ZAXIS, 360.0 * j / z) for j in range(z)]
    body = _cut(body, cq.Compound.makeCompound(cutters))
    # the shaft bore, straight through the whole wheel
    holes = spec.get("holes") or []
    if holes:
        bb = body.BoundingBox()
        za, zb = bb.zmin - 1.0, bb.zmax + 1.0
        tools = []
        for h in holes:
            w = _wire(h)
            if w is None:
                continue
            tools.append(cq.Solid.extrudeLinear(_face_from_wire(w), cq.Vector(0, 0, zb - za))
                         .translate(cq.Vector(0, 0, za)))
        if tools:
            body = _cut(body, tools[0] if len(tools) == 1 else cq.Compound.makeCompound(tools))
    if isinstance(body, cq.Compound) and len(body.Solids()) == 1:
        body = body.Solids()[0]
    return body


if __name__ == "__main__":       # quick look: python mtd_bevel.py out.step m z z_mate face
    import sys
    import time
    out = sys.argv[1]
    m, z, zo, face = float(sys.argv[2]), int(sys.argv[3]), int(sys.argv[4]), float(sys.argv[5])
    dl = math.atan2(z, zo)       # Σ = 90°
    t0 = time.time()
    g = build_bevel({"m": m, "z": z, "pa": 20, "delta": math.degrees(dl), "face": face,
                     "x": gleason_shift(z, zo), "tbk": max(2.0, 1.5 * m),
                     "holes": [{"k": "c", "cx": 0, "cy": 0, "r": 4}]})
    from collections import Counter
    print("built in", round(time.time() - t0, 1), "s; valid", g.isValid(), "volume", round(g.Volume(), 1),
          dict(Counter(f.geomType() for f in g.Faces())))
    cq.exporters.export(g, out)
