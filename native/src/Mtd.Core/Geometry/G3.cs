using static Mtd.Core.Geometry.Mx;

namespace Mtd.Core.Geometry;

/// <summary>Port of the page's G3 geometry library: 2D outline helpers and solid descriptions.</summary>
public static class G3
{
    // ---------------- 2D helpers ----------------
    public static double Area(IReadOnlyList<double[]> pts)
    {
        double a = 0;
        for (int i = 0; i < pts.Count; i++) { var p = pts[i]; var q = pts[(i + 1) % pts.Count]; a += p[0] * q[1] - q[0] * p[1]; }
        return a / 2;
    }

    public static Loop Clean(IEnumerable<double[]> pts)
    {
        var o = new List<double[]>();
        foreach (var p in pts)
        {
            if (!double.IsFinite(p[0]) || !double.IsFinite(p[1])) continue;
            var l = o.Count > 0 ? o[^1] : null;
            if (l == null || Hypot(p[0] - l[0], p[1] - l[1]) > 1e-5) o.Add(new[] { p[0], p[1] });
        }
        while (o.Count > 2 && Hypot(o[0][0] - o[^1][0], o[0][1] - o[^1][1]) <= 1e-5) o.RemoveAt(o.Count - 1);
        bool changed = true;
        while (changed && o.Count > 3)
        {
            changed = false; int n = o.Count; var keep = new List<double[]>();
            for (int i = 0; i < n; i++)
            {
                var a = o[(i - 1 + n) % n]; var b = o[i]; var c = o[(i + 1) % n];
                double cr = (b[0] - a[0]) * (c[1] - b[1]) - (b[1] - a[1]) * (c[0] - b[0]);
                double L = Hypot(b[0] - a[0], b[1] - a[1]) * Hypot(c[0] - b[0], c[1] - b[1]);
                if (Math.Abs(cr) <= 1e-9 * Math.Max(L, 1e-12) && (b[0] - a[0]) * (c[0] - b[0]) + (b[1] - a[1]) * (c[1] - b[1]) > 0) { changed = true; continue; }
                keep.Add(b);
            }
            o = keep;
        }
        return new Loop(o);
    }
    public static Loop Ccw(IEnumerable<double[]> pts) { var c = Clean(pts); if (Area(c) < 0) c.Reverse(); return c; }
    public static Loop Cw(IEnumerable<double[]> pts) { var c = Clean(pts); if (Area(c) > 0) c.Reverse(); return c; }

    public static Loop Circle(double r, int n = 48, double cx = 0, double cy = 0, double ph = 0) =>
        new(Enumerable.Range(0, n).Select(i => new[] { cx + r * Math.Cos(ph + TAU * i / n), cy + r * Math.Sin(ph + TAU * i / n) }));

    public static Loop HexAF(double af, double cx = 0, double cy = 0)
    {
        double R = af / Math.Sqrt(3);
        return new(Enumerable.Range(0, 6).Select(i => new[] { cx + R * Math.Cos(Math.PI / 6 + TAU * i / 6), cy + R * Math.Sin(Math.PI / 6 + TAU * i / 6) }));
    }

    public static Loop RRect(double w, double h, double r, int n = 6, double cx = 0, double cy = 0)
    {
        r = Math.Max(.01, Math.Min(r, Math.Min(w / 2 - .01, h / 2 - .01)));
        var o = new Loop();
        double[][] corners = { new[] { w / 2 - r, h / 2 - r, 0 }, new[] { -w / 2 + r, h / 2 - r, 1 }, new[] { -w / 2 + r, -h / 2 + r, 2 }, new[] { w / 2 - r, -h / 2 + r, 3 } };
        foreach (var c in corners)
            for (int i = 0; i <= n; i++) { double a = c[2] * Math.PI / 2 + Math.PI / 2 * i / n; o.Add(new[] { cx + c[0] + r * Math.Cos(a), cy + c[1] + r * Math.Sin(a) }); }
        return o;
    }

    public static Loop Stadium(double L, double w, int n = 16)
    {
        var o = new Loop(); double r = w / 2;
        for (int i = 0; i <= n; i++) { double a = -Math.PI / 2 + Math.PI * i / n; o.Add(new[] { L + r * Math.Cos(a), r * Math.Sin(a) }); }
        for (int i = 0; i <= n; i++) { double a = Math.PI / 2 + Math.PI * i / n; o.Add(new[] { r * Math.Cos(a), r * Math.Sin(a) }); }
        return o;
    }

    /// <summary>Convex hull (monotone chain).</summary>
    public static Loop Hull(IEnumerable<double[]> pts)
    {
        var P = pts.Select(p => new[] { p[0], p[1] }).ToList();
        // JS sort with comparator (a[0]-b[0] || a[1]-b[1]) — stable, same order
        P = P.OrderBy(p => p[0]).ThenBy(p => p[1]).ToList();
        if (P.Count < 3) return new Loop(P);
        static double Cr(double[] o, double[] a, double[] b) => (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0]);
        var lo = new List<double[]>(); var up = new List<double[]>();
        foreach (var p in P) { while (lo.Count >= 2 && Cr(lo[^2], lo[^1], p) <= 0) lo.RemoveAt(lo.Count - 1); lo.Add(p); }
        for (int i = P.Count - 1; i >= 0; i--) { var p = P[i]; while (up.Count >= 2 && Cr(up[^2], up[^1], p) <= 0) up.RemoveAt(up.Count - 1); up.Add(p); }
        lo.RemoveAt(lo.Count - 1); up.RemoveAt(up.Count - 1);
        return new Loop(lo.Concat(up));
    }

    public static bool PointInPoly(double x, double y, IReadOnlyList<double[]> P)
    {
        bool ins = false;
        for (int i = 0, j = P.Count - 1; i < P.Count; j = i++)
        {
            var a = P[i]; var b = P[j];
            if (((a[1] > y) != (b[1] > y)) && (x < (b[0] - a[0]) * (y - a[1]) / (b[1] - a[1]) + a[0])) ins = !ins;
        }
        return ins;
    }

    // ---------------- gear outlines ----------------
    /// <summary>involuteToothPts(m, z, paDeg, count, back): one tooth, centred on +X.</summary>
    public static List<double[]> InvoluteToothPts(double m, double z, double paDeg, int count = 12, double back = 0)
    {
        double pa = paDeg * DEG, rp = m * z / 2, rb = rp * Math.Cos(pa), ra = rp + m, rf = Math.Max(.05, rp - 1.25 * m);
        double half = Math.PI / (2 * z) - back / (2 * rp * 2), rot = half + (Math.Tan(pa) - pa);
        double tMax = Math.Sqrt(Math.Max(0, Math.Pow(ra / rb, 2) - 1)), tMin = rf > rb ? Math.Sqrt(Math.Pow(rf / rb, 2) - 1) : 0;
        var L = new List<double[]>(); var R = new List<double[]>();
        for (int i = 0; i <= count; i++)
        {
            double t = tMin + (tMax - tMin) * i / count, x = rb * (Math.Cos(t) + t * Math.Sin(t)), y = rb * (Math.Sin(t) - t * Math.Cos(t));
            R.Add(new[] { x * Math.Cos(rot) + y * Math.Sin(rot), -x * Math.Sin(rot) + y * Math.Cos(rot) });
            L.Add(new[] { x * Math.Cos(rot) + y * Math.Sin(rot), x * Math.Sin(rot) - y * Math.Cos(rot) });
        }
        var o = new List<double[]>();
        if (rf < rb) { double a = Math.Atan2(R[0][1], R[0][0]); o.Add(new[] { rf * Math.Cos(a), rf * Math.Sin(a) }); }
        o.AddRange(R); L.Reverse(); o.AddRange(L);
        if (rf < rb) { double a = Math.Atan2(L[^1][1], L[^1][0]); o.Add(new[] { rf * Math.Cos(a), rf * Math.Sin(a) }); }
        return o;
    }

    /// <summary>gearPts fallback outline (trapezoidal teeth).</summary>
    public static Loop GearPts(double cx, double cy, double rp, double z, double m, double ang, bool internalGear = false)
    {
        var pts = new Loop(); double pa = TAU / z, ra = internalGear ? rp - m : rp + m, rf = internalGear ? rp + 1.25 * m : rp - 1.25 * m;
        int zi = (int)Math.Max(3, Math.Round(z, MidpointRounding.AwayFromZero));
        double[][] prof = { new[] { rf, -.30 }, new[] { ra, -.12 }, new[] { ra, .12 }, new[] { rf, .30 } };
        for (int i = 0; i < zi; i++) { double a = ang + i * pa; foreach (var q in prof) pts.Add(new[] { cx + q[0] * Math.Cos(a + q[1] * pa), cy + q[0] * Math.Sin(a + q[1] * pa) }); }
        return pts;
    }

    /// <summary>External involute outline, tagged with its gear parameters (as the kernel bridge does).</summary>
    public static Loop GearOutline(double m, double z, double paDeg = 20, double back = 0)
    {
        int zi = (int)Math.Max(3, JsRound(z));
        var tag = new GearTag("g", m, zi, paDeg, back);
        int cnt = zi > 120 ? 3 : zi > 60 ? 5 : zi > 30 ? 7 : 9;
        List<double[]>? tooth;
        try { tooth = InvoluteToothPts(m, zi, paDeg, cnt, back); } catch { tooth = null; }
        double rp = m * zi / 2;
        if (tooth == null || tooth.Any(p => !double.IsFinite(p[0]))) return new Loop(GearPts(0, 0, rp, zi, m, 0), tag);
        var o = new Loop(Array.Empty<double[]>(), tag);
        for (int k = 0; k < zi; k++)
        {
            double a = TAU * k / zi, c = Math.Cos(a), s = Math.Sin(a);
            foreach (var p in tooth) o.Add(new[] { p[0] * c - p[1] * s, p[0] * s + p[1] * c });
            var last = tooth[^1]; double a0 = Math.Atan2(last[1], last[0]) + a; var first = tooth[0];
            double a1 = Math.Atan2(first[1], first[0]) + a + TAU / zi, d = a1 - a0; while (d < 0) d += TAU;
            double r0 = Hypot(last[0], last[1]);
            for (int i = 1; i < 4; i++) { double aa = a0 + d * i / 4; o.Add(new[] { r0 * Math.Cos(aa), r0 * Math.Sin(aa) }); }
        }
        return o;
    }

    /// <summary>Internal (ring) tooth contour: radial reflection of the external outline about the pitch circle.</summary>
    public static Loop InternalOutline(double m, double z, double paDeg = 20)
    {
        double rp = m * z / 2; int zi = (int)Math.Max(3, JsRound(z));
        var g = GearOutline(m, z, paDeg, 0);
        return new Loop(g.Select(p => { double r = Hypot(p[0], p[1]), a = Math.Atan2(p[1], p[0]), r2 = 2 * rp - r; return new[] { r2 * Math.Cos(a), r2 * Math.Sin(a) }; }),
            new GearTag("gi", m, zi, paDeg, 0));
    }

    /// <summary>JS Math.round (half up toward +∞).</summary>
    public static double JsRound(double x) => Math.Floor(x + 0.5);

    // ---------------- solids ----------------
    public static PrismSolid Prism(Loop outer, IEnumerable<Loop>? holes = null, double h = 1, double z0 = 0, double twist = 0, double scaleTop = 1) =>
        new() { Outer = outer, Holes = holes?.ToList() ?? new(), H = h, Z0 = z0, Twist = twist, ScaleTop = scaleTop };

    public static LatheSolid Lathe(List<double[]> loop, int seg = 48) => new() { Loop = loop, Seg = seg };
    public static List<double[]> RingLoop(double ri, double ro, double z0, double z1) =>
        new() { new[] { ri, z0 }, new[] { ro, z0 }, new[] { ro, z1 }, new[] { ri, z1 } };
    public static LatheSolid Tube(double ri, double ro, double len, double z0 = 0, int seg = 48) => Lathe(RingLoop(ri, ro, z0, z0 + len), seg);
    public static LatheSolid Cyl(double r, double len, double z0 = 0, int seg = 40) =>
        Lathe(new() { new[] { 0.0, z0 }, new[] { r, z0 }, new[] { r, z0 + len }, new[] { 0.0, z0 + len } }, seg);

    public static StackSolid Stack(List<(Loop, double, double)> layers, List<Loop>? holes = null) => new() { Layers = layers, Holes = holes ?? new() };
    public static LayeredSolid Layered(IEnumerable<LayeredSolid.Level> levels) => new() { Levels = levels.ToList() };
}
