using Mtd.Core.Data;
using Mtd.Core.Geometry;
using Mtd.Core.Model;
using static Mtd.Core.Builders.Features;
using static Mtd.Core.Geometry.Mx;

namespace Mtd.Core.Builders;

/// <summary>Shared assembly-builder helpers (page: const SC=(()=>{…})): bearings, shafts, housings, fasteners, motor mount.</summary>
public static partial class SC
{
    public const double LIP = 1.6;

    public static Mat4 M(double x = 0, double y = 0, double z = 0, double rx = 0, double ry = 0, double rz = 0, double s = 1) => Mat4.Compose(x, y, z, rx, ry, rz, s);

    public static Part P(string name, string role, Solid? geo) => new() { Name = name, Role = role, Geo = geo };

    static string Fmt(double v) => JsNum(v);
    public static string FmtB(Bearing b) =>
        $"{b.Name} ({Fmt(b.d)}×{Fmt(b.D)}×{Fmt(b.B)} mm{(b.C != 0 ? $", C {Fmt(b.C)} kN, C0 {Fmt(b.C0)} kN — {Catalog.SrcLabel(b.Src)}" : "")}) {Catalog.BTypeLabel(b.Type)}";

    /// <summary>Mesh phase of gear B (zB) meshing gear A (angle θA, zA) at direction ψ (A→B).</summary>
    public static double MeshPhase(double thA, double zA, double zB, double psi) { double f = (psi - thA) * zA / TAU; return psi + Math.PI - (.5 - f) * TAU / zB; }

    public static Loop Bore(double d, bool hex) => hex ? G3.HexAF(d) : G3.Circle(d / 2, 36);

    public static Loop RotL(Loop L, double a) => new(L.Select(p => new[] { p[0] * Math.Cos(a) - p[1] * Math.Sin(a), p[0] * Math.Sin(a) + p[1] * Math.Cos(a) }), L.Gear);

    public static double FB(BuildState S) => S.Fit?.Bore ?? .25;
    public static double FS(BuildState S) => S.Fit?.Seat ?? S.Comp;
    public static double FX(BuildState S) => S.Fit?.Boss ?? .15;

    // ---------------- gears ----------------
    public static Solid GearGeo(double m, double z, double face, double boreD, double pa = 20, double back = 0, bool hex = false, double twist = 0, double scaleTop = 1)
    {
        if (!(z >= 3 && z <= 2500) || !(m > 0) || !(face > 0)) throw new InvalidOperationException("gear outside the renderable range (z " + z + ")");
        var o = G3.GearOutline(m, z, pa, back);
        return G3.Prism(o, boreD > 0 ? new[] { Bore(boreD, hex) } : null, face, -face / 2, twist, scaleTop);
    }

    // ---------------- shafts & bearings ----------------
    public sealed class ShaftOpts
    {
        public string? Spin, Group; public double[]? Explode; public List<double>? Grooves; public List<double[]>? Flats;
    }

    public static Part Shaft(double x, double y, double z0, double z1, double d, string name = "Shaft", ShaftOpts? o = null)
    {
        o ??= new ShaftOpts();
        var geo = (o.Grooves != null || o.Flats != null) ? ShaftSolid(d, z0, z1, o.Grooves, o.Flats) : G3.Cyl(d / 2, z1 - z0, z0, 28);
        var g = Catalog.Din471For(d);
        var feat = string.Join(", ", new[]
        {
            (o.Flats?.Count ?? 0) > 0 ? $"D-flat {Fu(FlatDepth(d), 1)} mm deep" : "",
            (o.Grooves?.Count ?? 0) > 0 && g != null ? $"{o.Grooves!.Count}× DIN 471 groove Ø{Fmt(g[1])}×{Fmt(g[2])}" : "",
        }.Where(s => s.Length > 0));
        var p = new Part
        {
            Name = name, Role = "shaft", Geo = geo, Pos = new[] { x, y, 0.0 },
            Std = $"Ø{Fu(d, 1)} mm ground steel shaft (h6), L ≈ {G3.JsRound(z1 - z0)} mm{(feat.Length > 0 ? " · " + feat : "")}",
            Bought = true, Kind = "shaft", Explode = o.Explode ?? new double[] { 0, 0, 0 }, SpinAxis = true, ShaftPart = true, D = d, Len = z1 - z0,
            Spin = o.Spin, Group = o.Group,
        };
        p.Extra["grooves"] = o.Grooves; p.Extra["flats"] = o.Flats;
        return p;
    }

    public static Part BearingPart(double x, double y, double zc, Bearing b, string name, double[]? ex, double[]? rot = null)
    {
        var pt = Bearing0(x, y, zc, b, name, ex, rot);
        if (b.K != null) pt.PlanKey = b.K;
        if (b.Placeholder)
        {
            pt.Name = (pt.Name ?? "Bearing") + " · NO VALID BEARING"; pt.Placeholder = true;
            pt.Std = $"NO VALID BEARING — placeholder envelope {Fmt(b.d)}×{Fmt(b.D)}×{Fmt(b.B)} mm{(b.Near != null ? $" (nearest catalogue row {b.Near} fails the duty)" : "")}: choose a bearing in step 4";
        }
        return pt;
    }

    static Part Bearing0(double x, double y, double zc, Bearing b, string name, double[]? ex, double[]? rot)
    {
        double d = b.d, D = b.D, w = b.B; string ty = b.Type ?? "DGBB"; double t = (D - d) / 2;
        var ro = G3.Tube(D / 2 - t * .36, D / 2, w, -w / 2, 40); var ri = G3.Tube(d / 2, d / 2 + t * .36, w, -w / 2, 40);
        double dm = (d + D) / 4; var inst = new List<Mat4>(); Solid el; var cage = G3.Tube(dm - t * .08, dm + t * .08, w * .5, -w * .25, 40);
        if (ty == "DGBB" || ty == "ACBB")
        {
            double db = t * .42; int nb = (int)Math.Max(6, Math.Floor(Math.PI * 2 * dm / (db * 1.25)));
            el = new PrimitiveSolid { Kind = PrimitiveSolid.Kinds.Sphere, R = db / 2 };
            for (int i = 0; i < nb; i++) { double a = TAU * i / nb; inst.Add(M(dm * Math.Cos(a), dm * Math.Sin(a), ty == "ACBB" ? w * .06 : 0)); }
        }
        else
        {
            double dr = ty == "HK" ? Math.Max(.8, t * .7) : t * .36, lr = ty == "HK" ? w * .8 : w * .62; int nb = (int)Math.Max(8, Math.Floor(Math.PI * 2 * dm / (dr * 1.15)));
            el = new PrimitiveSolid { Kind = PrimitiveSolid.Kinds.CylinderX, R = dr / 2 * (ty == "TRB" ? .85 : 1), R2 = dr / 2, L = lr };
            for (int i = 0; i < nb; i++) { double a = TAU * i / nb; inst.Add(M(dm * Math.Cos(a), dm * Math.Sin(a), 0)); }
            if (ty == "HK")
                return new Part
                {
                    Name = name ?? "Needle bearing", Role = "bearing", Pos = new[] { x, y, zc }, Rot = rot,
                    Items = new() { new Item { Geo = G3.Tube(D / 2 - .4, D / 2, w, -w / 2, 40), Role = "bearing" }, new Item { Geo = el, Role = "bearing", Inst = inst } },
                    Std = FmtB(b), Bought = true, Explode = ex ?? new double[] { 0, 0, 0 }, Cat = "bearing", Group = "Shafts & bearings",
                };
        }
        return new Part
        {
            Name = name ?? "Ball bearing", Role = "bearing", Pos = new[] { x, y, zc }, Rot = rot,
            Items = new()
            {
                new Item { Geo = ro, Role = "bearing" }, new Item { Geo = ri, Role = "bearing" },
                new Item { Geo = el, Role = "bearing", Inst = inst }, new Item { Geo = cage, Role = "pin" },
            },
            Std = FmtB(b), Bought = true, Explode = ex ?? new double[] { 0, 0, 0 }, Cat = "bearing", Group = "Shafts & bearings",
        };
    }

    // ---------------- hardware ----------------
    public static Part Hw(string name, Solid geo, List<Mat4> inst, string std, string role = "pin", double[]? explode = null, string? cat = null,
        string group = "Hardware", bool noBom = false, double? dia = null)
    {
        return new Part
        {
            Name = name, Role = role, Items = new() { new Item { Geo = geo, Inst = inst, Role = role } }, Bought = true, Std = std, NoPrint = true,
            Explode = explode ?? new double[] { 0, 0, 0 }, Cat = cat ?? "hardware", Group = group, NoBom = noBom, Dia = dia,
        };
    }

    static readonly double[] StdLens = { 6, 8, 10, 12, 16, 20, 25, 30, 35, 40, 45, 50, 55, 60, 65, 70, 80, 90, 100, 110, 120, 130, 140, 150, 160, 180, 200 };
    public static double StdLen(double L) { foreach (var x in StdLens) if (x >= L) return x; return Math.Ceiling(L / 10) * 10; }
    public static double StdLenMax(double L) { var c = StdLens.Take(12).Where(x => x <= L).ToList(); return c.Count > 0 ? c[^1] : 6; }

    static double ScrewNum(string s) => double.Parse(s.Substring(1), System.Globalization.CultureInfo.InvariantCulture);

    public static List<Part> BoltParts(BuildState S, List<double[]> pts, Func<int, double> zHead, double zNutTop)
    {
        var scr = Catalog.ScrewFor(S.Screw); string sn = S.Screw ?? "M3"; double sc = ScrewNum(sn), nutH = .8 * sc;
        var groups = new List<(double L, List<int> ids)>();
        for (int i = 0; i < pts.Count; i++)
        {
            double L = StdLen(zHead(i) - zNutTop + nutH + 1);
            var g = groups.FindIndex(x => x.L == L);
            if (g < 0) groups.Add((L, new List<int> { i })); else groups[g].ids.Add(i);
        }
        var o = new List<Part>();
        foreach (var (L, ids) in groups)
            o.Add(Hw($"Housing screws ISO 4762 {sn}×{Fmt(L)}", G3.Cyl(scr.Clr / 2 - .2, L, 0, 16), ids.Select(i => M(pts[i][0], pts[i][1], zHead(i) - L + .01)).ToList(),
                $"ISO 4762 {sn}×{Fmt(L)} socket-head cap screw, 8.8 ×{ids.Count}", explode: new double[] { 0, 0, 1.8 }, dia: scr.Clr - .4));
        o.Add(Hw("Screw heads (ISO 4762)", G3.Cyl(scr.Head / 2, sc, 0, 20), pts.Select((p, i) => M(p[0], p[1], zHead(i) + .01)).ToList(), "", noBom: true, explode: new double[] { 0, 0, 1.8 }));
        var nut = Hw($"Hex nuts ISO 4032 {sn}", G3.Prism(G3.HexAF(scr.NutAF), new[] { G3.Circle(scr.Clr / 2 - .2, 16) }, nutH, 0), pts.Select(p => M(p[0], p[1], zNutTop - nutH - .01)).ToList(),
            $"ISO 4032 {sn} hex nut ×{pts.Count}", explode: new double[] { 0, 0, -1.6 }, dia: scr.Clr - .5);
        nut.Extra["threadedOn"] = "Housing screws";
        o.Add(nut);
        return o;
    }

    // ---------------- motor mount ----------------
    public static List<double[]> FlangeEars(Nema mf, double x, double y, double ang)
    {
        double r = mf.Body / 2 + 5.5;
        return new() { new[] { x + r * Math.Cos(ang), y + r * Math.Sin(ang) }, new[] { x - r * Math.Cos(ang), y - r * Math.Sin(ang) } };
    }
    static double MotorCb(Nema mf) => ScrewNum(mf.Screw) + .6;

    public static double SegDist(double px, double py, double[] a, double[] b)
    {
        double dx = b[0] - a[0], dy = b[1] - a[1], l = dx * dx + dy * dy, t = l != 0 ? Math.Max(0, Math.Min(1, ((px - a[0]) * dx + (py - a[1]) * dy) / l)) : 0;
        return Hypot(px - a[0] - t * dx, py - a[1] - t * dy);
    }

    public sealed class AdBolts { public required List<double[]> All; public double Head, Hh; }

    public static (double cpl, double La) MotorMount(BuildState S, double x, double y, double zc, double dShaft, List<Part> parts, double ang = 0, bool noAdapter = false, AdBolts? adB = null)
    {
        var mf = Catalog.MotorFrame(S.Motor); var ms = Catalog.ScrewFor(mf.Screw); var fsc = Catalog.Screws["M3"];
        double cpl = 20, cOD = Math.Max(14, dShaft + 8), La = cpl + 4, msd = ScrewNum(mf.Screw);
        Func<IEnumerable<double[]>, Loop> rot = L => new Loop(L.Select(p => new[] { x + (p[0] - x) * Math.Cos(ang) - (p[1] - y) * Math.Sin(ang), y + (p[0] - x) * Math.Sin(ang) + (p[1] - y) * Math.Cos(ang) }));
        var sqP = rot(RectPattern(mf.Sq, mf.Sq, x, y)); var ears = FlangeEars(mf, x, y, ang); double cbD = MotorCb(mf);
        if (!noAdapter)
        {
            double hr = Math.Max(cbD, (adB?.Hh ?? 3) + .4), tf = Math.Max(cbD, hr) + 2.4;
            var bas = rot(G3.RRect(mf.Body, mf.Body, 4, 6, x, y)).Concat(ears.SelectMany(p => G3.Circle(fsc.Clr / 2 + 2.8, 20, p[0], p[1]))).ToList();
            var abp = new List<double[]>(); var fo = G3.Hull(bas);
            for (int it = 0; it < 3; it++)
            {
                var foC = fo;
                abp = adB != null && adB.All != null ? adB.All.Where(p => G3.PointInPoly(p[0], p[1], foC) || foC.Select((q, j) => SegDist(p[0], p[1], q, foC[(j + 1) % foC.Count]) < adB.Head / 2 + .4).Any(v => v)).ToList() : new();
                fo = G3.Hull(bas.Concat(abp.SelectMany(p => G3.Circle(adB!.Head / 2 + 2.4, 20, p[0], p[1]))));
            }
            var FO = new KLoop("f", fo); var UO = new KLoop("u", rot(G3.RRect(mf.Body - .6, mf.Body - .6, 4, 6, x, y)));
            var cen = new KLoop("c", G3.Circle(Math.Max(mf.Pilot / 2 + .25, cOD / 2 + 1.5), 64, x, y));
            List<KLoop> K(List<double[]> pts, double d, string k) => Keyed(HolesAt(pts, d), k);
            var cb = K(sqP, ms.Head + .6, "cb"); var mc = K(sqP, ms.Clr, "mc"); var eh = K(ears, fsc.Clr, "e"); var rc = K(abp, (adB?.Head ?? 5.5) + .8, "r");
            var levels = new List<LayeredSolid.Level> { new(zc, zc + Math.Min(cbD, hr), FO, Cat(cen, cb, eh, rc)) };
            if (hr > cbD) levels.Add(new(zc + cbD, zc + hr, FO, Cat(cen, mc, eh, rc)));
            else if (cbD > hr) levels.Add(new(zc + hr, zc + cbD, FO, Cat(cen, cb, eh)));
            levels.Add(new(zc + Math.Max(cbD, hr), zc + tf, FO, Cat(cen, mc, eh)));
            levels.Add(new(zc + tf, zc + La, UO, Cat(cen, mc)));
            var adapter = new Part
            {
                Name = $"Motor adapter ({mf.Label})", Role = "housing", Geo = G3.Layered(levels), Printable = true, Kind = "block", Explode = new double[] { 0, 0, 2 }, Group = "Motor mount",
                PrintNote = $"flange with 2 × M3 to the cover inserts; {mf.Screw} counterbores Ø{Fu(ms.Head + .6, 1)} on the underside for the motor screws{(abp.Count > 0 ? $"; {abp.Count} recesses for housing-bolt heads" : "")}; pilot Ø{Fu(mf.Pilot, 1)}",
            };
            adapter.Extra["mfg"] = new Dictionary<string, object> { ["minWall"] = Math.Min(2.4, (mf.Body - Math.Max(mf.Pilot, cOD + 3)) / 2), ["support"] = false, ["orient"] = "flange down" };
            parts.Add(adapter);
            double fL = StdLenMax(tf + 5);
            parts.Add(Hw("Adapter flange screws ISO 4762 M3×" + Fmt(fL), G3.Cyl(fsc.Clr / 2 - .2, fL, 0, 14), ears.Select(p => M(p[0], p[1], zc + tf - fL)).ToList(),
                $"ISO 4762 M3×{Fmt(fL)} ×2 + M3 heat-set inserts ×2 in the cover", explode: new double[] { 0, 0, 2.2 }, dia: fsc.Clr - .4));
            parts.Add(Hw("Adapter flange screw heads", G3.Cyl(fsc.Head / 2, 3, 0, 20), ears.Select(p => M(p[0], p[1], zc + tf + .01)).ToList(), "", noBom: true, explode: new double[] { 0, 0, 2.2 }));
        }
        parts.Add(new Part
        {
            Name = $"Shaft coupling Ø{Fu(mf.Shaft, 2)} → Ø{Fu(dShaft, 0)}", Role = "frame", Geo = G3.Tube(Math.Max(mf.Shaft, dShaft) / 2, cOD / 2, cpl, 0, 32),
            Pos = new[] { x, y, zc + 2 }, Bought = true, Std = $"jaw / beam coupling {Fu(mf.Shaft, 2)} × {Fu(dShaft, 0)} mm, L {Fmt(cpl)}", Explode = new double[] { 0, 0, 2.3 }, Spin = "in",
            Group = "Motor mount", Dia = Math.Max(mf.Shaft, dShaft),
        });
        var motorGeo = G3.Layered(new[]
        {
            new LayeredSolid.Level(0, 2, new KLoop("p", G3.Circle(mf.Pilot / 2, 48)), new()),
            new LayeredSolid.Level(2, 6.5, new KLoop("b", G3.RRect(mf.Body, mf.Body, 4, 6)), Keyed(HolesAt(RectPattern(mf.Sq, mf.Sq, 0, 0), ms.Clr - .4), "t")),
            new LayeredSolid.Level(6.5, 42, new KLoop("b", G3.RRect(mf.Body, mf.Body, 4, 6)), new()),
        });
        parts.Add(new Part
        {
            Name = $"Motor ({mf.Label})", Role = "motor", Geo = motorGeo, Pos = new[] { x, y, zc + La - 2 }, Rot = new[] { 0, 0, ang },
            Bought = true, Std = $"{mf.Label} stepper ({Catalog.MotorLabel(S.Motor)})", Explode = new double[] { 0, 0, 2.8 }, Group = "Motor mount",
        });
        parts.Add(new Part
        {
            Name = "Motor shaft", Role = "shaft", Geo = G3.Cyl(mf.Shaft / 2, La - 2 - (zc + 2 + cpl / 2 - zc), -(La - (2 + cpl / 2)), 20), Pos = new[] { x, y, zc + La },
            Bought = true, NoBom = true, Spin = "in", Explode = new double[] { 0, 0, 2.8 }, Group = "Motor mount", Dia = mf.Shaft,
        });
        double Lm = StdLen(La - cbD + 4);
        parts.Add(Hw($"Motor screws ISO 4762 {mf.Screw}×{Fmt(Lm)}", G3.Cyl(ms.Clr / 2 - .2, La - cbD + 4, 0, 14), sqP.Select(p => M(p[0], p[1], zc + cbD)).ToList(),
            $"ISO 4762 {mf.Screw}×{Fmt(Lm)} ×4 from the adapter underside into the motor's tapped holes", explode: new double[] { 0, 0, 2.5 }, dia: ms.Clr - .4));
        parts.Add(Hw("Motor screw heads", G3.Cyl(ms.Head / 2, msd, 0, 20), sqP.Select(p => M(p[0], p[1], zc + cbD - msd - .01)).ToList(), "", noBom: true, explode: new double[] { 0, 0, 2.5 }));
        return (cpl, La);
    }

    static List<KLoop> Cat(KLoop first, params List<KLoop>[] rest) { var l = new List<KLoop> { first }; foreach (var r in rest) l.AddRange(r); return l; }
}
