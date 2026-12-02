using Mtd.Core.Data;
using Mtd.Core.Geometry;
using static Mtd.Core.Geometry.Mx;

namespace Mtd.Core.Builders;

/// <summary>Machine-element feature library (page: ROUND 3 feature library): D-flats, shafts, bores, hubs, patterns.</summary>
public static class Features
{
    /// <summary>D-flat loop: circle radius r with a flat at (r − depth) on +Y.</summary>
    public static Loop DLoop(double r, double depth, int n = 48, double shrink = 0, double cx = 0, double cy = 0)
    {
        double R = r - shrink, yf = r - depth;
        if (yf >= R) return G3.Circle(R, n, cx, cy);
        double a0 = Math.Asin(Clamp(yf / R, -1, 1)), start = a0, end = Math.PI - a0;
        var o = new Loop();
        for (int i = 0; i <= n; i++) { double a = end + (TAU - (end - start)) * i / n; o.Add(new[] { cx + R * Math.Cos(a), cy + R * Math.Sin(a) }); }
        return o;
    }

    public static double FlatDepth(double d) => Math.Max(.4, .1 * d);

    /// <summary>Shaft as one closed body: round Ø d, DIN 471 grooves at z centres, D-flats over z ranges.</summary>
    public static Solid ShaftSolid(double d, double z0, double z1, IList<double>? grooves, IList<double[]>? flats)
    {
        double r = d / 2;
        var ev = new List<(double za, double zb, Loop loop)>();
        foreach (var zc in grooves ?? Array.Empty<double>())
        {
            var g = Catalog.Din471For(d); if (g == null) continue;
            ev.Add((zc - g[2] / 2, zc + g[2] / 2, G3.Circle(g[1] / 2, 40)));
        }
        foreach (var f in flats ?? Array.Empty<double[]>()) ev.Add((f[0], f[1], DLoop(r, FlatDepth(d), 48, .02)));
        ev = ev.OrderBy(e => e.za).ToList();   // stable, like Array.sort
        var full = G3.Circle(r, 40); var layers = new List<(Loop, double, double)>(); double z = z0;
        foreach (var e in ev)
        {
            double za = Clamp(e.za, z0, z1), zb = Clamp(e.zb, z0, z1);
            if (za < z + .05) { if (zb - z < .05) continue; za = z; }
            if (zb - za < .05) continue;
            if (za > z) layers.Add((full, z, za));
            layers.Add((e.loop, za, zb)); z = zb;
        }
        if (z1 - z > .05) layers.Add((full, z, z1));
        else if (layers.Count > 0) { var l = layers[^1]; layers[^1] = (l.Item1, l.Item2, z1); }
        if (layers.Count <= 1) return G3.Cyl(r, z1 - z0, z0, 40);
        return G3.Stack(layers);
    }

    /// <summary>Bore loop for a printed hub: round + clearance, matching D-flat, or hex across flats.</summary>
    public static Loop BoreLoop(double d, double clr, string type)
    {
        if (type == "hex") return G3.HexAF(d + clr);
        if (type == "D") return DLoop(d / 2 + clr / 2, FlatDepth(d), 48);
        return G3.Circle(d / 2 + clr / 2, 40);
    }

    public sealed class Hub { public double D, L; public bool Ok; }
    /// <summary>Hub OD for a printed gear/pulley on bore b, never beyond the root circle minus 0.6 mm.</summary>
    public static Hub HubFor(double b, double df)
    {
        double want = b + 2 * Math.Max(2, .4 * b), max = df - 1.2;
        return new Hub { D = Math.Min(want, max), Ok = want <= max + 1e-9, L = Math.Max(3, .6 * b) };
    }

    /// <summary>Spur gear with a hub boss on +Z: one closed body (gear level + hub level, common bore).</summary>
    public static Solid GearHubGeo(double m, double z, double face, Loop bore, Hub? hub, double pa = 20, double back = 0)
    {
        var o = G3.GearOutline(m, z, pa, back);
        if (hub == null || !(hub.D > 0) || hub.L <= 0) return G3.Prism(o, new[] { bore }, face, -face / 2);
        return G3.Layered(new[]
        {
            new LayeredSolid.Level(-face / 2, face / 2, new KLoop("g", o), new() { new KLoop("b", bore) }),
            new LayeredSolid.Level(face / 2, face / 2 + hub.L, new KLoop("h", G3.Circle(hub.D / 2, 64)), new() { new KLoop("b", bore) }),
        });
    }

    public static List<double[]> BoltCircle(double R, int N, double ph = 0, double cx = 0, double cy = 0) =>
        Enumerable.Range(0, N).Select(i => new[] { cx + R * Math.Cos(ph + TAU * i / N), cy + R * Math.Sin(ph + TAU * i / N) }).ToList();
    public static List<double[]> RectPattern(double w, double h, double cx = 0, double cy = 0) =>
        new() { new[] { cx - w / 2, cy - h / 2 }, new[] { cx + w / 2, cy - h / 2 }, new[] { cx + w / 2, cy + h / 2 }, new[] { cx - w / 2, cy + h / 2 } };
    public static List<Loop> HolesAt(IEnumerable<double[]> pts, double d, int n = 24) => pts.Select(p => G3.Circle(d / 2, n, p[0], p[1])).ToList();
    public static List<KLoop> Keyed(IEnumerable<Loop> loops, string k) => loops.Select((l, i) => new KLoop(k + i, l)).ToList();
}
