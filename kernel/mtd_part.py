"""
Mechanical Transmission Designer — the general part builder for the CAD kernel.

The gear pair has its own tooth mathematics (`mtd_gear.py`). Everything else in the
assembly — shafts, spacers, bearing blocks, covers, plates, carriers, flanges — is
the page's own 2D profile extruded along the part axis, which is exactly how the
page builds it (G3.prism / G3.layered / G3.stepped / G3.radial).

The page sends the profile it already has:

    {"kind": "disc"|"block"|"hub"|"shaft", "layers": [
        {"z0": -4, "z1": 4, "outer": loop, "holes": [loop, ...]},
        ...],
     "z0": <min>, "z1": <max>}

where a loop is {"k": "c", "cx": 0, "cy": 0, "r": 12}            circle
             or {"k": "p", "pts": [[x, y], ...]}                 closed polygon
             or {"k": "b", "w": 30, "h": 20, "r": 3, "cx": 0, "cy": 0}  rounded rect
             or {"k": "o", "loop": <any loop>, "dx": 1.5, "dy": 0}       offset copy

A hole may also carry "bolt": true and "d" (diameter), which is only a label for
the report — the geometry is the loop.

Every layer is extruded between its own z0 and z1, fused with the layers below it,
and its holes are cut through the whole stack in one operation at the end, so a
bore stays one cylindrical face instead of a stack of discs.
"""
from __future__ import annotations

import math

import cadquery as cq
from OCP.gp import gp_Trsf

ORIGIN = cq.Vector(0, 0, 0)
ZAXIS = cq.Vector(0, 0, 1)

MAX_PTS = 4000          # a profile loop never needs more than this


# --------------------------------------------------------------------- 2D loops
def _pts(loop: dict) -> list[tuple[float, float]]:
    """A loop description → a closed list of (x, y) points."""
    k = str(loop.get("k", "p"))
    if k == "c":
        cx, cy = float(loop.get("cx", 0.0)), float(loop.get("cy", 0.0))
        r = float(loop.get("r", 0.0))
        n = int(loop.get("n", 0) or 0)
        if n <= 0:
            n = max(32, min(720, int(abs(r) * 4) or 32))
        return [(cx + r * math.cos(2 * math.pi * i / n),
                 cy + r * math.sin(2 * math.pi * i / n)) for i in range(n)]
    if k == "b":
        w, h = float(loop.get("w", 0.0)), float(loop.get("h", 0.0))
        r = max(0.0, float(loop.get("r", 0.0)))
        cx, cy = float(loop.get("cx", 0.0)), float(loop.get("cy", 0.0))
        r = min(r, w / 2.0 - 1e-9, h / 2.0 - 1e-9)
        if r <= 1e-9:
            return [(cx - w / 2, cy - h / 2), (cx + w / 2, cy - h / 2),
                    (cx + w / 2, cy + h / 2), (cx - w / 2, cy + h / 2)]
        out: list[tuple[float, float]] = []
        for (ox, oy, a0) in ((w / 2 - r, h / 2 - r, 0.0), (-w / 2 + r, h / 2 - r, 90.0),
                             (-w / 2 + r, -h / 2 + r, 180.0), (w / 2 - r, -h / 2 + r, 270.0)):
            for i in range(9):
                a = math.radians(a0 + i * 90.0 / 8.0)
                out.append((cx + ox + r * math.cos(a), cy + oy + r * math.sin(a)))
        return out
    if k == "o":
        base = _pts(loop.get("loop") or {})
        dx, dy = float(loop.get("dx", 0.0)), float(loop.get("dy", 0.0))
        return [(x + dx, y + dy) for (x, y) in base]
    raw = loop.get("pts") or []
    return [(float(p[0]), float(p[1])) for p in raw[:MAX_PTS]]


def _clean(pts: list[tuple[float, float]]) -> list[tuple[float, float]]:
    """Drop repeated points and a duplicated closing point."""
    out: list[tuple[float, float]] = []
    for p in pts:
        if not out or abs(p[0] - out[-1][0]) > 1e-9 or abs(p[1] - out[-1][1]) > 1e-9:
            out.append(p)
    while len(out) > 3 and abs(out[0][0] - out[-1][0]) <= 1e-9 and abs(out[0][1] - out[-1][1]) <= 1e-9:
        out.pop()
    return out


def _gear_wire(loop: dict):
    """A loop the page tagged as an involute gear: built by mtd_gear, not from chords."""
    from mtd_gear import gear_wire, internal_space_wire
    m = float(loop.get("m", 0) or 0)
    z = int(round(float(loop.get("z", 0) or 0)))
    pa = float(loop.get("pa", 20.0) or 20.0)
    back = float(loop.get("back", 0.0) or 0.0)
    if m <= 0 or z < 3:
        return None
    if loop.get("k") == "gi":
        w = internal_space_wire(m, z, pa, back)
    else:
        rp = m * z / 2.0
        w = gear_wire(m, z, pa, back, None, rf=max(0.3 * rp, rp - 1.25 * m))
    ang = float(loop.get("rot", 0.0) or 0.0)
    if ang:
        w = w.rotate(ORIGIN, ZAXIS, math.degrees(ang))
    cx, cy = float(loop.get("cx", 0.0) or 0.0), float(loop.get("cy", 0.0) or 0.0)
    if cx or cy:
        w = w.translate(cq.Vector(cx, cy, 0))
    return w


def _wire(loop: dict) -> cq.Wire | None:
    if str(loop.get("k", "")) in ("g", "gi"):
        try:
            w = _gear_wire(loop)
            if w is not None:
                return w
        except Exception:
            pass          # fall back to the page's own points below
    pts = _clean(_pts(loop))
    if len(pts) < 3:
        return None
    # Collinear points would give a zero-length edge; drop them.
    keep: list[tuple[float, float]] = []
    n = len(pts)
    for i in range(n):
        ax, ay = pts[i - 1]
        bx, by = pts[i]
        cx, cy = pts[(i + 1) % n]
        area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax)
        if abs(area) > 1e-10:
            keep.append((bx, by))
    if len(keep) < 3:
        return None
    # A run of points that all sit on one circle is a real circle, not a polygon:
    # build it as an arc so the part has cylindrical faces (a bore, a hub, a rim)
    # instead of a few hundred flat facets that no CAD program can feature-recognise.
    circ = _circle_of(keep)
    if circ is not None:
        cx, cy, r = circ
        try:
            w = cq.Wire.makeCircle(r, cq.Vector(cx, cy, 0), cq.Vector(0, 0, 1))
            return w
        except Exception:
            pass
    smooth = _smooth_wire(keep)
    if smooth is not None:
        return smooth
    return cq.Workplane("XY").polyline(keep).close().wire().val()


# ------------------------------------------------------------ smooth outlines
SPLIT_TURN = math.radians(22.0)   # a vertex turning more than this is a real corner
SPLIT_RATIO = 2.6                 # neighbouring segments this unequal: a line meets a curve


def _smooth_wire(pts):
    """A dense polyline -> lines, arcs and B-splines.

    The page samples every curved outline (lobes, cycloids, bevel teeth, rounded
    corners) as a polygon; extruded as-is each chord becomes a flat face. Here the
    loop is split at its real corners and wherever a straight run meets a curved
    one; each curved run becomes one arc (when its points lie on a circle) or one
    B-spline through the page's own points. A result that strays from the polygon
    is refused and the polygon is used instead.
    """
    n = len(pts)
    if n < 8:
        return None
    seg = [math.dist(pts[i], pts[(i + 1) % n]) for i in range(n)]

    def turn(i):
        ax, ay = pts[i - 1]
        bx, by = pts[i]
        cx, cy = pts[(i + 1) % n]
        a1 = math.atan2(by - ay, bx - ax)
        a2 = math.atan2(cy - by, cx - bx)
        d = (a2 - a1 + math.pi) % (2 * math.pi) - math.pi
        return abs(d)

    brk = []
    for i in range(n):
        l0, l1 = seg[i - 1], seg[i]
        r = max(l0, l1) / max(1e-12, min(l0, l1))
        if turn(i) > SPLIT_TURN or r > SPLIT_RATIO:
            brk.append(i)
    if not brk:
        brk = [0]
    if len(brk) > n * 0.6:
        return None            # mostly corners: a real polygon, keep it
    edges = []
    nb = len(brk)
    for j in range(nb):
        a, b = brk[j], brk[(j + 1) % nb]
        run = [pts[a]]
        i = a
        while True:
            i = (i + 1) % n
            run.append(pts[i])
            if i == b:
                break
        if nb == 1:
            run = run[:-1] + [run[0]]
        V = [cq.Vector(x, y, 0) for x, y in run]
        try:
            if len(run) == 2:
                edges.append(cq.Edge.makeLine(V[0], V[1]))
                continue
            circ = _circle_of(run, tol=max(2e-3, 2e-4 * _span(run))) if len(run) >= 4 else None
            if circ is not None and nb > 1:
                edges.append(cq.Edge.makeThreePointArc(V[0], V[len(V) // 2], V[-1]))
                continue
            if len(run) == 3 and abs((run[1][0] - run[0][0]) * (run[2][1] - run[0][1]) -
                                     (run[1][1] - run[0][1]) * (run[2][0] - run[0][0])) < 1e-9:
                edges.append(cq.Edge.makeLine(V[0], V[-1]))
                continue
            if nb == 1:
                edges.append(cq.Edge.makeSpline(V[:-1], periodic=True))
            else:
                edges.append(cq.Edge.makeSpline(V))
        except Exception:
            return None
    try:
        w = cq.Wire.assembleEdges(edges)
        f = cq.Face.makeFromWires(w)
        if not f.isValid():
            return None
        a_poly = abs(_area(pts))
        if a_poly <= 0 or abs(abs(f.Area()) - a_poly) > 0.02 * a_poly + 1e-6:
            return None
        return w
    except Exception:
        return None


def _span(pts):
    xs = [p[0] for p in pts]
    ys = [p[1] for p in pts]
    return max(max(xs) - min(xs), max(ys) - min(ys))


def _circle_of(pts, tol=2e-3):
    """(cx, cy, r) when every point lies on one circle, else None."""
    n = len(pts)
    if n < 8:
        return None
    (x1, y1), (x2, y2), (x3, y3) = pts[0], pts[n // 3], pts[2 * n // 3]
    d = 2.0 * (x1 * (y2 - y3) + x2 * (y3 - y1) + x3 * (y1 - y2))
    if abs(d) < 1e-12:
        return None
    s1, s2, s3 = x1 * x1 + y1 * y1, x2 * x2 + y2 * y2, x3 * x3 + y3 * y3
    cx = (s1 * (y2 - y3) + s2 * (y3 - y1) + s3 * (y1 - y2)) / d
    cy = (s1 * (x3 - x2) + s2 * (x1 - x3) + s3 * (x2 - x1)) / d
    r = ((x1 - cx) ** 2 + (y1 - cy) ** 2) ** 0.5
    if r <= 1e-9:
        return None
    for x, y in pts:
        if abs(((x - cx) ** 2 + (y - cy) ** 2) ** 0.5 - r) > tol:
            return None
    return (cx, cy, r)


def _area(pts: list[tuple[float, float]]) -> float:
    a = 0.0
    n = len(pts)
    for i in range(n):
        x1, y1 = pts[i]
        x2, y2 = pts[(i + 1) % n]
        a += x1 * y2 - x2 * y1
    return a / 2.0


def _face_from_wire(w) -> cq.Face:
    """A planar face from a closed wire, built on a plane fitted to its own points.

    `Face.makeFromWires` only works for wires that already lie in the XY plane; a
    tooth outline is planar but not axis-aligned, so it is fitted and mapped first.
    """
    from OCP.BRepBuilderAPI import BRepBuilderAPI_MakeFace
    from OCP.BRepAdaptor import BRepAdaptor_Curve
    from OCP.gp import gp_Pln, gp_Pnt
    from OCP.TopExp import TopExp_Explorer
    from OCP.TopAbs import TopAbs_EDGE
    from OCP.TopoDS import TopoDS

    pts = []
    ex = TopExp_Explorer(w.wrapped, TopAbs_EDGE)
    while ex.More():
        c = BRepAdaptor_Curve(TopoDS.Edge_s(ex.Current()))
        for u in (c.FirstParameter(), c.LastParameter()):
            p = c.Value(u)
            pts.append(p)
        ex.Next()
    if len(pts) < 3:
        return cq.Face.makeFromWires(w)
    try:
        # the plane through the first three points that are not collinear
        a = pts[0]
        for i in range(1, len(pts)):
            for j in range(i + 1, len(pts)):
                b, c = pts[i], pts[j]
                v1 = gp_Pnt(b.X() - a.X(), b.Y() - a.Y(), b.Z() - a.Z())
                v2 = gp_Pnt(c.X() - a.X(), c.Y() - a.Y(), c.Z() - a.Z())
                nx = v1.Y() * v2.Z() - v1.Z() * v2.Y()
                ny = v1.Z() * v2.X() - v1.X() * v2.Z()
                nz = v1.X() * v2.Y() - v1.Y() * v2.X()
                if abs(nx) + abs(ny) + abs(nz) > 1e-9:
                    raise StopIteration
    except StopIteration:
        pass
    try:
        from OCP.gp import gp_Dir
        pln = gp_Pln(a, gp_Dir(nx, ny, nz))
        mk = BRepBuilderAPI_MakeFace(pln, w.wrapped, True)
        if mk.IsDone():
            return cq.Face.cast(mk.Face())
    except Exception:
        pass
    return cq.Face.makeFromWires(w)


def _face(outer: dict, holes: list[dict]) -> cq.Face | None:
    w = _wire(outer)
    if w is None:
        return None
    f = _face_from_wire(w)
    cutters = []
    for h in holes or []:
        hw = _wire(h)
        if hw is None:
            continue
        try:
            cutters.append(_face_from_wire(hw))
        except Exception:
            continue
    if cutters:
        try:
            f = f.cut(*cutters)
        except Exception:
            # a hole that misses the outer loop is simply not there
            pass
    return f


# --------------------------------------------------------------------- 3D build
def build_layers(layers: list[dict], z0: float, z1: float) -> cq.Solid:
    """Extrude each layer and fuse them; then cut every hole through the stack."""
    body = None
    holes: list[dict] = []
    for L in layers or []:
        a = float(L.get("z0", z0))
        b = float(L.get("z1", z1))
        if b <= a + 1e-9:
            continue
        outer = L.get("outer") or {}
        twist = float(L.get("twist", 0.0) or 0.0)          # radians, top turned CCW
        stop = float(L.get("scaleTop", 1.0) or 1.0)        # top scaled about the axis
        if abs(twist) > 1e-9 or abs(stop - 1.0) > 1e-9:
            solid = _swept_layer(outer, a, b, twist, stop)
            if solid is None:
                continue
        else:
            f = _face(outer, [])          # holes are cut once, after the fuse
            if f is None:
                continue
            solid = cq.Solid.extrudeLinear(f, cq.Vector(0, 0, b - a))
            solid = solid.translate(cq.Vector(0, 0, a))
        body = solid if body is None else body.fuse(solid)
        tw = float(L.get("twist", 0.0) or 0.0)
        sc = float(L.get("scaleTop", 1.0) or 1.0)
        for h in L.get("holes") or []:
            # a hole through a twisted gear is cut STRAIGHT, in its mid-face position, so
            # a straight shaft with a D-flat fits it; through a taper, at its top size
            h2 = h if L.get("holesFinal") else (
                _xf_loop(h, tw / 2.0, sc) if (tw or abs(sc - 1.0) > 1e-12) else h)
            hz0 = float(h.get("z0", a)) if isinstance(h, dict) and "z0" in h else a
            hz1 = float(h.get("z1", b)) if isinstance(h, dict) and "z1" in h else b
            # the same hole in touching layers is ONE cut (one cylindrical bore face);
            # a hole only in some layers stays a blind pocket in those layers
            for e in holes:
                if e[0] == h2 and hz0 <= e[2] + 1e-6 and hz1 >= e[1] - 1e-6:
                    e[1], e[2] = min(e[1], hz0), max(e[2], hz1)
                    break
            else:
                holes.append([h2, hz0, hz1])

    if body is None:
        raise ValueError("the part has no profile to extrude")

    # A body that is one solid but arrives as a compound is still one part.
    if isinstance(body, cq.Compound) and len(body.Solids()) == 1:
        body = body.Solids()[0]

    if holes:
        bb = body.BoundingBox()
        lo_all, hi_all = min(z0, bb.zmin), max(z1, bb.zmax)
        cutters = []
        for h, ha, hb in holes:
            hw = _wire(h)
            if hw is None:
                continue
            # a cut that reaches an end of the part runs out past it (no skin left)
            ca = ha - 2.0 if ha <= lo_all + 1e-6 else ha
            cb = hb + 2.0 if hb >= hi_all - 1e-6 else hb
            try:
                cutters.append(cq.Solid.extrudeLinear(
                    _face_from_wire(hw), cq.Vector(0, 0, cb - ca))
                    .translate(cq.Vector(0, 0, ca)))
            except Exception:
                continue
        for c in cutters:
            try:
                body = body.cut(c)
            except Exception:
                continue

    if isinstance(body, cq.Compound) and len(body.Solids()) == 1:
        body = body.Solids()[0]
    return body


def _swept_layer(outer: dict, a: float, b: float, twist: float, stop: float):
    """A helical (twisted) or tapered (bevel) extrusion of one outline.

    Twist: the outline turns about the axis as it rises (helical gear, worm wheel):
    OpenCascade sweeps it along the axis with a helical auxiliary spine, so every
    flank is one smooth helicoidal surface. Taper: the outline shrinks toward the
    cone apex (straight bevel): a ruled loft between the two end outlines."""
    w = _wire(outer)
    if w is None:
        return None
    h = b - a
    w0 = w.translate(cq.Vector(0, 0, a))
    if abs(stop - 1.0) > 1e-9:
        w1 = w.scale(stop).translate(cq.Vector(0, 0, b))
        if abs(twist) > 1e-9:
            w1 = w1.rotate(ORIGIN, ZAXIS, math.degrees(twist))
        s = cq.Solid.makeLoft([w0, w1], True)
    else:
        s = cq.Solid.extrudeLinearWithRotation(w0, [], cq.Vector(0, 0, a),
                                               cq.Vector(0, 0, h), math.degrees(twist))
    if isinstance(s, cq.Compound) and len(s.Solids()) == 1:
        s = s.Solids()[0]
    return s


def _xf_loop(loop: dict, rot: float = 0.0, scale: float = 1.0) -> dict:
    """A hole loop turned / scaled about the axis (straight holes in twisted parts)."""
    if not rot and abs(scale - 1.0) < 1e-12:
        return loop
    k = str(loop.get("k", "p"))
    if k in ("g", "gi"):
        out = dict(loop)
        out["rot"] = float(loop.get("rot", 0.0) or 0.0) + rot
        return out
    c, s_ = math.cos(rot), math.sin(rot)
    pts = [(scale * (x * c - y * s_), scale * (x * s_ + y * c)) for x, y in _pts(loop)]
    return {"k": "p", "pts": pts}


# ------------------------------------------------------------------ the worm
def worm_section(m: float, q: float, starts: int, pa: float = 20.0, back: float = 0.0):
    """The worm's transverse section at z = 0 (ZA / Archimedean worm).

    The axial section is the straight-flank rack of the wheel's pressure angle, so in
    a transverse plane every flank is an Archimedean spiral (radius linear in angle),
    the crest a tip arc and the gap a root arc. Turning this section about the axis
    by one turn per lead while it rises gives the exact helicoid thread."""
    TAU_ = 2.0 * math.pi
    rp = q * m / 2.0
    ra, rf = rp + m, rp - 1.25 * m
    px = math.pi * m
    lead = starts * px
    t = math.tan(math.radians(pa))
    hw = px / 4.0 - back / 2.0            # half thread thickness on the pitch line
    da, df = hw - m * t, hw + 1.25 * m * t
    if da <= 0 or df >= px / 2.0 or rf <= 0:
        raise ValueError("worm thread does not fit: check module, q and pressure angle")
    k = TAU_ / lead                       # radians per mm of axial travel
    r_of = lambda d: rp + (hw - abs(d)) / t
    P_ = lambda r, ang: cq.Vector(r * math.cos(ang), r * math.sin(ang), 0)
    arc = lambda r, a0, a1: cq.Edge.makeCircle(r, ORIGIN, ZAXIS, math.degrees(a0), math.degrees(a1))
    N = 12
    edges = []
    for s in range(starts):
        c = s * px * k
        A = lambda d, c=c: c + d * k
        edges.append(arc(ra, A(-da), A(da)))
        edges.append(cq.Edge.makeSpline([P_(r_of(d), A(d)) for d in
                                         [da + (df - da) * i / N for i in range(N + 1)]]))
        edges.append(arc(rf, A(df), A(px - df)))
        edges.append(cq.Edge.makeSpline([P_(r_of(d - px), A(d)) for d in
                                         [px - df + (df - da) * i / N for i in range(N + 1)]]))
    return cq.Wire.assembleEdges(edges), lead, rf, ra


def build_worm(spec: dict) -> cq.Solid:
    """A real worm from its design parameters: helicoid thread flanks, round bore.

    spec: m, q, starts, pa, back, z0, z1, bore (mm, 0 = solid), flat (D-flat depth
    in mm, 0 = round), phase (radians: thread turned about the axis)."""
    m = float(spec["m"])
    q = float(spec["q"])
    starts = max(1, int(round(float(spec.get("starts", 1)))))
    pa = float(spec.get("pa", 20.0) or 20.0)
    back = float(spec.get("back", 0.0) or 0.0)
    z0, z1 = float(spec.get("z0", -15.0)), float(spec.get("z1", 15.0))
    L = z1 - z0
    w, lead, rf, ra = worm_section(m, q, starts, pa, back)
    # the section is laid down at z0 and turns 360 deg per lead from there: start it already
    # turned by 2*pi*z0/lead, so the crest sits at angle `phase` in the plane z = 0
    ph = float(spec.get("phase", 0.0) or 0.0) + 2.0 * math.pi * z0 / lead
    w = w.rotate(ORIGIN, ZAXIS, math.degrees(ph))
    w = w.translate(cq.Vector(0, 0, z0))
    body = cq.Solid.extrudeLinearWithRotation(w, [], cq.Vector(0, 0, z0), cq.Vector(0, 0, L),
                                              360.0 * L / lead)
    if isinstance(body, cq.Compound) and len(body.Solids()) == 1:
        body = body.Solids()[0]
    # chamfer-like lead-in: trim the thread tips at both ends with 45 degree cones so the
    # first turn is not a knife edge on the printer (the root cylinder is untouched)
    cham = min(m, 0.4 * (ra - rf))
    if cham > 0.05:
        try:
            r0 = ra - cham
            up = cq.Solid.makeCone(r0, r0 + L, L, cq.Vector(0, 0, z0))       # grows from the z0 end
            dn = cq.Solid.makeCone(r0 + L, r0, L, cq.Vector(0, 0, z0))       # shrinks to the z1 end
            keep = up.intersect(dn)
            trimmed = body.intersect(keep)
            if trimmed.isValid() and trimmed.Volume() > 0.8 * body.Volume():
                body = trimmed
        except Exception:
            pass
    page_holes = [h for h in (spec.get("holes") or []) if isinstance(h, dict)]
    if page_holes:
        for h in page_holes:
            hw = _wire(h)
            if hw is None:
                continue
            cutter = cq.Solid.extrudeLinear(_face_from_wire(hw), cq.Vector(0, 0, L + 4.0)) \
                .translate(cq.Vector(0, 0, z0 - 2.0))
            body = body.cut(cutter)
        if isinstance(body, cq.Compound) and len(body.Solids()) == 1:
            body = body.Solids()[0]
        return body
    bore = float(spec.get("bore", 0.0) or 0.0)
    if bore > 0:
        if bore / 2.0 > rf - 0.8:
            raise ValueError(f"bore Ø{bore:.2f} leaves no wall under the worm root Ø{2 * rf:.2f}")
        flat = float(spec.get("flat", 0.0) or 0.0)
        cutter = cq.Solid.makeCylinder(bore / 2.0, L + 4.0, cq.Vector(0, 0, z0 - 2.0))
        if flat > 0:
            # D-bore: keep the material beyond the flat (x > r - flat)
            keep = cq.Solid.makeBox(bore, bore + 2, L + 6, cq.Vector(bore / 2.0 - flat, -bore / 2.0 - 1, z0 - 3))
            cutter = cutter.cut(keep)
        body = body.cut(cutter)
    if isinstance(body, cq.Compound) and len(body.Solids()) == 1:
        body = body.Solids()[0]
    return body


def build_revolve(spec: dict) -> cq.Solid:
    """A lathe profile [[r, z], ...] revolved about Z: spacers, bushes, bearing rings."""
    loop = [(max(0.0, float(r)), float(z)) for r, z in (spec.get("loop") or [])]
    loop = _clean(loop)
    if len(loop) < 3:
        raise ValueError("the lathe profile has fewer than three points")
    pts = [cq.Vector(r, 0, z) for r, z in loop]
    w = cq.Wire.makePolygon(pts, close=True)
    f = cq.Face.makeFromWires(w)
    s = cq.Solid.revolve(f, 360.0, cq.Vector(0, 0, 0), cq.Vector(0, 0, 1))
    if isinstance(s, cq.Compound) and len(s.Solids()) == 1:
        s = s.Solids()[0]
    return s


# ---------------------------------------------------------------- helical sweeps
def build_helix(spec: dict) -> cq.Solid:
    """A thread/profile swept along a helix, repeated `starts` times around the axis.

    This is what turns a worm into something a CAD program recognises: the thread is
    a real helical sweep (Helix + sweep along path), not a stack of revolved rows.
    The profile is a closed 2D loop in the (z, r) plane of the axial section; it is
    swept along a helix of the given pitch, then the result is fused with the core
    cylinder and (optionally) bored for the shaft.
    """
    from OCP.BRepOffsetAPI import BRepOffsetAPI_MakePipeShell
    from OCP.BRepBuilderAPI import BRepBuilderAPI_MakeEdge, BRepBuilderAPI_MakeWire
    from OCP.Geom import Geom_TrimmedCurve
    from OCP.GC import GC_MakeArcOfCircle
    from OCP.gp import gp_Ax2, gp_Dir, gp_Pnt, gp_Vec

    prof = spec.get("profile") or {}
    d = float(spec.get("pitchDiameter", 0.0))      # thread pitch diameter (mm)
    lead = float(spec.get("lead", 0.0))            # axial advance per turn
    z0 = float(spec.get("z0", 0.0))
    z1 = float(spec.get("z1", 0.0))
    starts = max(1, int(spec.get("starts", 1)))
    core = spec.get("core") or None
    bore = float(spec.get("bore", 0.0) or 0.0)
    if d <= 0 or lead == 0 or z1 <= z0:
        raise ValueError("helical sweep needs a pitch diameter, a lead and a length")

    turns = (z1 - z0) / abs(lead) + 1.0 / starts
    parts = []
    for k in range(starts):
        phase = 360.0 * k / starts
        # the helix starts one lead below the part, so the sweep covers both ends
        # Build the helix edge directly (a polyline of the exact helix is a line
        # approximation, so use the analytic BSpline of the helix instead).
        pts = []
        nseg = max(24, int(24 * turns))
        for i in range(nseg + 1):
            ang = 360.0 * turns * i / nseg
            zz = z0 - abs(lead) + abs(lead) * ang / 360.0
            a = math.radians(ang + phase)
            pts.append(gp_Pnt(d / 2.0 * math.cos(a), d / 2.0 * math.sin(a), zz))
        from OCP.TColgp import TColgp_Array1OfPnt
        from OCP.GeomAPI import GeomAPI_PointsToBSpline
        arr = TColgp_Array1OfPnt(1, len(pts))
        for i, P in enumerate(pts, 1):
            arr.SetValue(i, P)
        curve = GeomAPI_PointsToBSpline(arr).Curve()
        path_edge = BRepBuilderAPI_MakeEdge(curve).Edge()
        path_wire = BRepBuilderAPI_MakeWire(path_edge).Wire()

        # the tooth section, standing on the helix at its start
        ang0 = math.radians(phase)
        c0 = gp_Pnt(d / 2.0 * math.cos(ang0), d / 2.0 * math.sin(ang0), z0 - abs(lead))
        radial = gp_Dir(math.cos(ang0), math.sin(ang0), 0.0)
        tangent = gp_Dir(-math.sin(ang0), math.cos(ang0), abs(lead) / (2 * math.pi * d / 2.0))
        normal = radial.Crossed(tangent)
        plane = gp_Ax2(c0, tangent, radial)
        prof_wire = _wire_in_plane(prof, plane)
        if prof_wire is None:
            raise ValueError("the thread profile could not be built")

        pipe = BRepOffsetAPI_MakePipeShell(path_wire)
        pipe.SetMode(gp_Dir(0, 0, 1))       # keep the section upright: no twist about the path
        pipe.Add(prof_wire)
        pipe.Build()
        if not pipe.IsDone():
            raise ValueError("the helical sweep failed")
        pipe.MakeSolid()
        swept = cq.Shape.cast(pipe.Shape())
        parts.append(swept if swept.ShapeType() == "Solid" else cq.Solid(swept))

    body = None
    for p in parts:
        body = p if body is None else body.fuse(p)
    if core:
        # The thread solid is the only body worth keeping: its swept section reaches
        # the axis, so it already IS the worm shaft; a separate core cylinder only
        # adds a second body that cannot be fused with it. Only add the core when the
        # sweep has no body at all.
        try:
            if not body.Solids():
                raise ValueError("no swept body")
        except Exception:
            cyl = cq.Solid.makeCylinder(core / 2.0, z1 - z0, cq.Vector(0, 0, z0), cq.Vector(0, 0, 1))
            body = cyl
    # one swept thread arrives as a compound of one solid: unwrap it here
    if isinstance(body, cq.Compound) and len(body.Solids()) == 1:
        body = body.Solids()[0]
    # the swept thread is a shell of a swept face: close it into a solid body
    if body is not None and body.ShapeType() == "Shell":
        try:
            body = cq.Solid(body.wrapped)
        except Exception:
            pass
    if isinstance(body, cq.Compound) and len(body.Solids()) > 1:
        # The thread section starts on the pitch cylinder, so a "core" smaller than
        # the pitch diameter never touches it. Grow a core that reaches into the
        # thread root, so the worm is one body with one continuous thread.
        root = float(spec.get("root") or 0.0)
        reach = max(root, d / 2.0 - 0.6 * abs(d / 2.0 - (root or d / 2.0 - 2.0)))
        cyl = cq.Solid.makeCylinder(reach / 2.0, z1 - z0, cq.Vector(0, 0, z0), cq.Vector(0, 0, 1))
        body = body.fuse(cyl)
        if isinstance(body, cq.Compound) and len(body.Solids()) > 1:
            body = body.Solids()[0].fuse(*body.Solids()[1:])
        if body.ShapeType() == "Compound":
            # overlapping pieces can leave more than one solid after a fuse; the
            # thread is the part that matters, and its solid contains the core.
            sols = sorted(body.Solids(), key=lambda x: -x.Volume())
            body = sols[0]
    if bore > 0:
        b = cq.Solid.makeCylinder(bore / 2.0, (z1 - z0) + 4.0,
                                  cq.Vector(0, 0, z0 - 2.0), cq.Vector(0, 0, 1))
        body = body.cut(b)
    return body


def _wire_in_plane(loop: dict, plane) -> object:
    """A closed wire from a 2D loop, placed on a plane (u = radial, v = axial)."""
    from OCP.BRepBuilderAPI import BRepBuilderAPI_MakeEdge, BRepBuilderAPI_MakeWire
    from OCP.gp import gp_Pnt

    def P(u, v):
        loc = plane.Location()
        xd, yd = plane.XDirection(), plane.YDirection()
        return gp_Pnt(loc.X() + u * xd.X() + v * yd.X(),
                      loc.Y() + u * xd.Y() + v * yd.Y(),
                      loc.Z() + u * xd.Z() + v * yd.Z())

    pts = loop.get("pts") if isinstance(loop, dict) else loop
    if not pts or len(pts) < 3:
        return None
    w = BRepBuilderAPI_MakeWire()
    n = len(pts)
    for i in range(n):
        a, b = pts[i], pts[(i + 1) % n]
        if abs(a[0] - b[0]) < 1e-9 and abs(a[1] - b[1]) < 1e-9:
            continue
        w.Add(BRepBuilderAPI_MakeEdge(P(a[0], a[1]), P(b[0], b[1])).Edge())
    return w.Wire() if w.IsDone() else None


def build_rings(rings: list[dict]) -> cq.Solid:
    """A bought part drawn as concentric rings (bearings, rings, bushings)."""
    body = None
    for R in rings or []:
        r0 = float(R.get("r0", 0.0))
        r1 = float(R.get("r1", 0.0))
        a = float(R.get("z0", 0.0))
        b = float(R.get("z1", 0.0))
        if r1 <= r0 + 1e-9 or b <= a + 1e-9:
            continue
        outer = cq.Workplane("XY").circle(r1).extrude(b - a).translate((0, 0, a))
        inner = cq.Workplane("XY").circle(r0).extrude(b - a).translate((0, 0, a))
        ring = outer.cut(inner).val()
        body = ring if body is None else body.fuse(ring)
    if body is None:
        raise ValueError("the part has no rings")
    return body


def build_solid(spec: dict) -> cq.Solid:
    """Any part description → one solid, placed in its own coordinates."""
    kind = str(spec.get("kind", "disc"))
    if kind == "worm":
        return build_worm(spec)
    if kind == "bevel":
        from mtd_bevel import build_bevel
        return build_bevel(spec)
    if kind == "revolve":
        return build_revolve(spec)
    if kind == "multi":
        # several placed pieces of one bought part (a set of pins): one compound
        pieces = []
        for sub in spec.get("parts") or []:
            try:
                pieces.append(apply_xf(build_solid(sub), sub.get("xf")))
            except Exception:
                continue
        if not pieces:
            raise ValueError("no piece of the part could be built")
        return pieces[0] if len(pieces) == 1 else cq.Compound.makeCompound(pieces)
    if kind == "helix":
        if spec.get("m") and spec.get("q"):
            return build_worm(spec)
        return build_helix(spec)
    if kind == "rings":
        return build_rings(spec.get("rings") or [])
    layers = spec.get("layers") or []
    if not layers and spec.get("outer"):
        layers = [{"z0": float(spec.get("z0", 0.0)), "z1": float(spec.get("z1", 1.0)),
                   "outer": spec["outer"], "holes": spec.get("holes") or []}]
    z0 = float(spec.get("z0", min((float(L.get("z0", 0)) for L in layers), default=0.0)))
    z1 = float(spec.get("z1", max((float(L.get("z1", 1)) for L in layers), default=1.0)))
    return build_layers(layers, z0, z1)


# --------------------------------------------------------------------- placement
def apply_xf(solid: cq.Solid, xf: dict | None) -> cq.Solid:
    """Place a solid with a 3×3 rotation (row-major) and a translation, both in mm.

    The page sends the same matrix it uses for the mesh, so the STEP sits exactly
    where the part sits in the 3D view.
    """
    if not xf:
        return solid
    R = xf.get("R") or [1, 0, 0, 0, 1, 0, 0, 0, 1]
    T = xf.get("T") or [0, 0, 0]
    # The page's matrix is a rotation with a unit scale, so a rigid transform is exact.
    trsf = gp_Trsf()
    trsf.SetValues(float(R[0]), float(R[3]), float(R[6]), 0.0,
                   float(R[1]), float(R[4]), float(R[7]), 0.0,
                   float(R[2]), float(R[5]), float(R[8]), 0.0)
    out = solid.transformShape(cq.Matrix(trsf))
    return out.translate(cq.Vector(float(T[0]), float(T[1]), float(T[2])))
