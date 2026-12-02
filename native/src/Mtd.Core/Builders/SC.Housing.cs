using Mtd.Core.Data;
using Mtd.Core.Geometry;
using Mtd.Core.Model;
using static Mtd.Core.Builders.Features;
using static Mtd.Core.Geometry.Mx;

namespace Mtd.Core.Builders;

public static partial class SC
{
    /// <summary>A shaft seat for a housing: centre, clearance radius of what turns on it, its bearing.</summary>
    public sealed record ShaftSeat(double X, double Y, double R, Bearing B);

    public sealed class BoxResult
    {
        public List<Part> Parts = new(); public double Tw, Bw, W, H, Cx, Cy, T, Comp, MAng;
        public Loop? Outer; public List<double[]> Bolts = new(), Dw = new(), MIns = new(); public Nema? Mf;
        public List<(string, string)> Notes = new(); public bool Collide; public AdBolts? AdBolts;
    }

    public static BoxResult? BoxHousing(BuildState S, List<ShaftSeat> sh, double zB, double zF, bool motor = true, bool noSplit = false)
    {
        double t = S.WallT > 0 ? S.WallT : 3, comp = S.Comp; var scr = Catalog.ScrewFor(S.Screw); double cl = 2, Bw = sh.Max(s => s.B.B), tw = Bw + LIP;
        double Ext(ShaftSeat s) => Math.Max(s.R + cl, s.B.D / 2 + comp / 2 + t - 1);
        double x0 = sh.Min(s => s.X - Ext(s)), x1 = sh.Max(s => s.X + Ext(s)), y0 = sh.Min(s => s.Y - Ext(s)), y1 = sh.Max(s => s.Y + Ext(s));
        double cw = x1 - x0, ch = y1 - y0, cx = (x0 + x1) / 2, cy = (y0 + y1) / 2, rc = Math.Max(2, Math.Min(6, Math.Min(cw / 4, ch / 4)));
        double W = cw + 2 * t, H = ch + 2 * t;
        if (Math.Max(W, H) > 236 && sh.Count == 2 && !noSplit) return null;
        for (int i = 0; i < sh.Count; i++)
            for (int j = i + 1; j < sh.Count; j++)
            {
                var a = sh[i]; var b = sh[j]; double dd = Hypot(a.X - b.X, a.Y - b.Y), need = (a.B.D + b.B.D) / 2 + comp + 1.2;
                if (dd < need - 1e-9)
                    return new BoxResult
                    {
                        Notes = { ("fail", $"Bearing pockets collide: shafts {i + 1}–{j + 1} are {Fu(dd, 1)} mm apart but bearings {a.B.Name} + {b.B.Name} need ≥ {Fu(need, 1)} mm (OD/2 + OD/2 + FDM + 1.2 mm web). Housing not generated — restore auto (the ratio solver enforces this spacing), use more teeth / a larger module, or smaller bearings.") },
                        Tw = tw, Bw = Bw, Collide = true,
                    };
            }
        var cav = G3.RRect(cw, ch, rc, 8, cx, cy); double er = scr.Clr / 2 + 2.4, dr = 1.5;
        var bolts = RectPattern(W, H, cx, cy);
        var dw = new List<double[]> { new[] { cx - W / 2 - dr - 1.6 + t, cy }, new[] { cx + W / 2 + dr + 1.6 - t, cy } };
        var mf = Catalog.MotorFrame(S.Motor); var mScr = Catalog.Screws["M3"]; var notes = new List<(string, string)>();
        var mIns = new List<double[]>(); double mAng = 0;
        if (motor)
        {
            var rp = sh.Select(s => s.B.D / 2 + comp / 2).ToList();
            for (int k = 0; k < 36 && mIns.Count == 0; k++)
            {
                double ph = k * 5 * DEG; var pts = FlangeEars(mf, sh[0].X, sh[0].Y, ph);
                var msq = Catalog.ScrewFor(mf.Screw);
                var sqq = RectPattern(mf.Sq, mf.Sq, 0, 0).Select(p => new[] { sh[0].X + p[0] * Math.Cos(ph) - p[1] * Math.Sin(ph), sh[0].Y + p[0] * Math.Sin(ph) + p[1] * Math.Cos(ph) }).ToList();
                bool okP = sqq.All(q => bolts.All(b => Hypot(q[0] - b[0], q[1] - b[1]) >= (msq.Head + .6 + scr.Head + .8) / 2 + 1.2))
                    && pts.All(p => sh.Select((s, i) => Hypot(p[0] - s.X, p[1] - s.Y) >= rp[i] + mScr.Ins / 2 + 1.2).All(v => v)
                        && bolts.All(q => Hypot(p[0] - q[0], p[1] - q[1]) >= (scr.Clr + mScr.Ins) / 2 + 1.6)
                        && dw.All(q => Hypot(p[0] - q[0], p[1] - q[1]) >= (3 + mScr.Ins) / 2 + 1.6));
                if (okP) { mIns = pts; mAng = ph; }
            }
            if (mIns.Count == 0) notes.Add(("warn", $"{mf.Label} adapter-flange screws collide with the bearing pockets / bolts at every orientation — mount the motor on a separate bracket (no motor adapter generated)."));
        }
        var earPts = G3.RRect(W, H, rc + t, 8, cx, cy).Concat(bolts.SelectMany(p => G3.Circle(er, 20, p[0], p[1])))
            .Concat(dw.SelectMany(p => G3.Circle(dr + 1.8, 20, p[0], p[1]))).Concat(mIns.SelectMany(p => G3.Circle(mScr.Ins / 2 + 2, 20, p[0], p[1])));
        var outer = G3.Hull(earPts);
        var boltH = Keyed(HolesAt(bolts, scr.Clr + comp * .5), "bolt"); var dowB = Keyed(HolesAt(dw, 3 - .05), "dw"); var dowC = Keyed(HolesAt(dw, 3 + .1 + comp * .5), "dwc");
        KLoop Pocket(ShaftSeat s, int i) => new("pk" + i, G3.Circle(s.B.D / 2 + comp / 2, 64, s.X, s.Y));
        KLoop LipH(ShaftSeat s, int i) => new("lp" + i, G3.Circle(Math.Max(s.B.d / 2 + 1, s.B.D / 2 - Math.Min(1.6, (s.B.D - s.B.d) / 5)), 48, s.X, s.Y));
        var O = new KLoop("o", outer); var mHok = Keyed(HolesAt(mIns, mScr.Ins), "mi");
        List<KLoop> L(params IEnumerable<KLoop>[] xs) => xs.SelectMany(x => x).ToList();
        var body = G3.Layered(new[]
        {
            new LayeredSolid.Level(zB - tw, zB - Bw, O, L(sh.Select(LipH), boltH, dowB)),
            new LayeredSolid.Level(zB - Bw, zB, O, L(sh.Select(Pocket), boltH, dowB)),
            new LayeredSolid.Level(zB, zF, O, L(new[] { new KLoop("cav", cav) }, boltH, dowB)),
        });
        var cover = G3.Layered(new[]
        {
            new LayeredSolid.Level(zF, zF + Bw, O, L(sh.Select(Pocket), boltH, dowC, mHok)),
            new LayeredSolid.Level(zF + Bw, zF + tw, O, L(sh.Select(LipH), boltH, dowC, mHok)),
        });
        var parts = new List<Part>
        {
            new()
            {
                Name = "Housing body (back wall + walls)", Role = "housing", Geo = body, Printable = true, Kind = "block", Explode = new[] { 0, 0, -.9 }, Group = "Housing",
                PrintNote = $"print back wall down (no supports) · {sh.Count} bearing pockets Ø{string.Join("/", sh.Select(s => Fu(s.B.D + comp, 2)))} (OD + {Fu(comp, 2)} FDM) with {JsNum(LIP)} mm lips · wall {Fu(t, 1)} mm",
            },
            new()
            {
                Name = "Housing cover (front wall)", Role = "housing", Geo = cover, Printable = true, Kind = "block", Explode = new[] { 0, 0, 1.3 }, Group = "Housing",
                PrintNote = "print outer face down (pockets open upwards, no supports) · heat-set inserts for the motor screws",
            },
        };
        parts[0].Extra["mfg"] = new Dictionary<string, object> { ["minWall"] = Math.Min(t, LIP), ["support"] = false, ["orient"] = "back wall on the bed" };
        parts[1].Extra["mfg"] = new Dictionary<string, object> { ["minWall"] = LIP, ["support"] = false, ["orient"] = "outer face on the bed" };
        parts.AddRange(BoltParts(S, bolts, _ => zF + tw, zB - tw));
        parts.Add(Hw("Dowel pins ISO 8734 Ø3m6", G3.Cyl(1.5, G3.JsRound(2 * tw), 0, 16), dw.Select(p => M(p[0], p[1], zF - tw + .01)).ToList(),
            $"ISO 8734 Ø3 m6 × {G3.JsRound(2 * tw)} hardened dowel ×2 (press into the body, slip into the cover)", explode: new double[] { 0, 0, 1.5 }, dia: 3));
        return new BoxResult
        {
            Parts = parts, Tw = tw, Bw = Bw, W = W, H = H, Cx = cx, Cy = cy, Outer = outer, Bolts = bolts, Dw = dw, MIns = mIns, MAng = mAng, Mf = mf, Notes = notes, T = t, Comp = comp,
            AdBolts = new AdBolts { All = bolts, Head = scr.Head, Hh = ScrewNum(S.Screw ?? "M3") },
        };
    }

    public sealed class ParHousing { public List<Part> Parts = new(); public double W, H, Cx, Cy, Y0; public bool Split; }

    /// <summary>Parallel-shaft housing (round-2 layout): two plates with bearing seats + base, or bearing blocks on a rail when too long.</summary>
    public static ParHousing ParallelHousing(List<ShaftSeat> sh, double zF, double zB, double tp, double margin, bool noSplit = false, bool noBase = false)
    {
        double x0 = sh.Min(s => s.X - s.R) - margin, x1 = sh.Max(s => s.X + s.R) + margin, y0 = sh.Min(s => s.Y - s.R) - margin, y1 = sh.Max(s => s.Y + s.R) + margin;
        double w = x1 - x0, h = y1 - y0, cx = (x0 + x1) / 2, cy = (y0 + y1) / 2, rr = Math.Min(8, Math.Min(w / 6, h / 6));
        if (Math.Max(w, h) > 236 && sh.Count == 2 && !noSplit)
        {
            var parts = new List<Part>();
            for (int i = 0; i < sh.Count; i++)
            {
                var s = sh[i]; double bw = s.B.D + 18, bh = s.Y - y0 + s.B.D / 2 + 10, ocy = y0 + bh / 2; var o = G3.RRect(bw, bh, 4, 6, s.X, ocy);
                var hole = new[] { G3.Circle(s.B.D / 2 + .15, 40, s.X, s.Y) }; string nm = i > 0 ? "output" : "input";
                parts.Add(new Part { Name = $"Bearing block · {nm} front", Role = "housing", Geo = G3.Prism(o, hole, tp, 0), Pos = new[] { 0, 0, zF }, Printable = true, Kind = "block", Explode = new[] { 0, 0, 1.1 } });
                parts.Add(new Part { Name = $"Bearing block · {nm} back", Role = "housing", Geo = G3.Prism(o, hole, tp, -tp), Pos = new[] { 0, 0, zB }, Printable = true, Kind = "block", Explode = new[] { 0, 0, -1.1 } });
            }
            double bl0 = zF - zB + 2 * tp, bt0 = Math.Max(4, tp * .8);
            parts.Add(new Part
            {
                Name = "Base rail (aluminium extrusion / plate)", Role = "frame", Geo = G3.Prism(G3.RRect(w, bl0, Math.Min(6, w / 8), 6), null, bt0, 0),
                Pos = new[] { cx, y0, (zF + zB) / 2 }, Rot = new[] { Math.PI / 2, 0, 0 }, Bought = true,
                Std = $"base rail ≈ {G3.JsRound(w)} × {G3.JsRound(bl0)} mm (e.g. 2020 extrusion pair or 4 mm plate)", Explode = new[] { 0, -.7, 0 },
            });
            return new ParHousing { Parts = parts, W = w, H = h, Cx = cx, Cy = cy, Y0 = y0, Split = true };
        }
        var outline = G3.RRect(w, h, rr, 6, cx, cy); var holes = sh.Select(s => G3.Circle(s.B.D / 2 + .15, 40, s.X, s.Y)).ToList();
        var plateF = new Part { Name = "Housing front plate", Role = "housing", Geo = G3.Prism(outline, holes, tp, 0), Pos = new[] { 0, 0, zF }, Printable = true, Kind = "block", Explode = new[] { 0, 0, 1.1 }, PrintNote = "bearing seats perpendicular to the bed" };
        var plateB = new Part { Name = "Housing back plate", Role = "housing", Geo = G3.Prism(outline, holes, tp, -tp), Pos = new[] { 0, 0, zB }, Printable = true, Kind = "block", Explode = new[] { 0, 0, -1.1 } };
        double bl = zF - zB + 2 * tp, bt = Math.Max(4, tp * .8);
        var bas = new Part { Name = "Housing base", Role = "housing", Geo = G3.Prism(G3.RRect(w, bl, Math.Min(6, w / 8), 6), null, bt, 0), Pos = new[] { cx, y0, (zF + zB) / 2 }, Rot = new[] { Math.PI / 2, 0, 0 }, Printable = true, Kind = "block", Explode = new[] { 0, -.7, 0 } };
        return new ParHousing { Parts = noBase ? new() { plateF, plateB } : new() { plateF, plateB, bas }, W = w, H = h, Cx = cx, Cy = cy, Y0 = y0 };
    }

    /// <summary>Printed spacer sleeve that clamps a hub against a bearing's inner ring.</summary>
    public static Part? Spacer(double x, double y, double z0, double z1, double d, double D, string name)
    {
        if (!(z1 - z0 > .4)) return null;
        var p = new Part
        {
            Name = name, Role = "aux", Geo = G3.Tube(d / 2 + .15, Math.Min(d / 2 + 2, d / 2 + .3 * (D - d)), z1 - z0, z0, 40), Pos = new[] { x, y, 0 },
            Printable = true, Kind = "hub", Explode = new[] { 0, 0, z0 > 0 ? .7 : -.7 }, Group = "Shafts & bearings",
        };
        p.Extra["mfg"] = new Dictionary<string, object> { ["minWall"] = Math.Min(2, .3 * (D - d)) - .15, ["support"] = false, ["orient"] = "upright" };
        return p;
    }

    public static Part? RingP(double x, double y, IList<double> zs, double d, string name)
    {
        var g = Catalog.Din471For(d); if (g == null) return null;
        var geo = G3.Tube(g[1] / 2, g[1] / 2 + Math.Max(1, d * .14), g[2] * .9, -g[2] * .45, 32);
        var p = Hw(name, geo, zs.Select(z => M(x, y, z)).ToList(), $"DIN 471 retaining ring {JsNum(d)} mm ×{zs.Count}", role: "pin", explode: new double[] { 0, 0, 0 }, dia: d);
        p.Extra["fitsDia"] = d; p.Extra["fitKind"] = "groove";
        return p;
    }

    public sealed record ShaftC(double X, double Y, double R);
    public sealed class TwoShaftOpts
    {
        public double HubL, HubLb; public List<double[]>? Flats1, Flats2; public double? Ext, Ext2, Margin, ZTop1, ZBot1, ZTop2, ZBot2; public bool Motor = true, NoSplit;
    }
    public sealed class TwoShaftResult { public Bearing B1 = null!, B2 = null!; public double Tp, ZF, ZB, Span; public BoxResult? H; public bool Split; public List<(string, string)> Notes = new(); }

    /// <summary>Generic two-shaft layout (gears / pulleys / sprockets): box housing, D-flat grooved shafts, spacers, rings, motor mount.</summary>
    public static TwoShaftResult TwoShaft(BuildState S, List<Part> parts, ShaftC c1, ShaftC c2, double face, TwoShaftOpts o)
    {
        var b1 = S.B1; var b2 = S.B2; double hubL = o.HubL, sp = 2, zF = face / 2 + hubL + sp, zB = -face / 2 - o.HubLb - sp;
        var seats = new List<ShaftSeat> { new(c1.X, c1.Y, c1.R, b1), new(c2.X, c2.Y, c2.R, b2) };
        var H = S.Housing ? BoxHousing(S, seats, zB, zF, o.Motor, o.NoSplit) : null;
        if (S.Housing && H == null)
        {
            double tp = Math.Max(b1.B, b2.B) + 3; var Hs = ParallelHousing(seats, zF, zB, tp, o.Margin ?? 7); parts.AddRange(Hs.Parts);
            parts.Add(Shaft(c1.X, c1.Y, zB - tp - 2, zF + tp + (o.Ext ?? 16), b1.d, "Input shaft", new ShaftOpts { Spin = "in", Flats = o.Flats1 }));
            parts.Add(Shaft(c2.X, c2.Y, zB - tp - (o.Ext2 ?? 12), zF + tp + 2, b2.d, "Output shaft", new ShaftOpts { Spin = "out", Flats = o.Flats2 }));
            parts.Add(BearingPart(c1.X, c1.Y, zF + tp / 2, b1, "Bearing · input front", new[] { 0, 0, 1.25 }));
            parts.Add(BearingPart(c1.X, c1.Y, zB - tp / 2, b1, "Bearing · input back", new[] { 0, 0, -1.25 }));
            parts.Add(BearingPart(c2.X, c2.Y, zF + tp / 2, b2, "Bearing · output front", new[] { 0, 0, 1.25 }));
            parts.Add(BearingPart(c2.X, c2.Y, zB - tp / 2, b2, "Bearing · output back", new[] { 0, 0, -1.25 }));
            return new TwoShaftResult { B1 = b1, B2 = b2, Tp = tp, ZF = zF, ZB = zB, Span = zF - zB + tp, Split = true };
        }
        double Bw = H?.Bw ?? Math.Max(b1.B, b2.B), tw = H?.Tw ?? Bw + LIP;
        double Gw(double d) => (Catalog.Din471For(d) ?? new double[] { 0, 0, 1 })[2];
        double ZbB(int k) => zB - (k == 1 ? b2 : b1).B / 2;
        double ZbF(int k) => zF + (k == 1 ? b2 : b1).B / 2;
        List<double> Grooves(Bearing b) => new() { zB - b.B - Gw(b.d) / 2 - .05, zF + b.B + Gw(b.d) / 2 + .05 };
        double zcov = zF + tw, inEnd = S.Housing ? zcov + 2 + 10 : zF + tw + (o.Ext ?? 16), outEnd = zB - tw - (o.Ext2 ?? 22);
        parts.Add(Shaft(c1.X, c1.Y, zB - b1.B - Gw(b1.d) - 1.2, inEnd, b1.d, "Input shaft",
            new ShaftOpts { Spin = "in", Grooves = Grooves(b1), Flats = (o.Flats1 ?? new()).Concat(new[] { new[] { zcov + 2, inEnd } }).ToList(), Group = "Shafts & bearings" }));
        parts.Add(Shaft(c2.X, c2.Y, outEnd, Math.Min(zF + b2.B + Gw(b2.d) + 1.2, zF + tw - .3), b2.d, "Output shaft",
            new ShaftOpts { Spin = "out", Grooves = Grooves(b2), Flats = (o.Flats2 ?? new()).Concat(new[] { new[] { outEnd, outEnd + Math.Min(16, (zB - tw) - outEnd - 2) } }).ToList(), Group = "Output", Explode = new[] { 0, 0, -.4 } }));
        parts.Add(BearingPart(c1.X, c1.Y, ZbF(0), b1, "Bearing · input front", new[] { 0, 0, 1.25 }));
        parts.Add(BearingPart(c1.X, c1.Y, ZbB(0), b1, "Bearing · input back", new[] { 0, 0, -1.25 }));
        parts.Add(BearingPart(c2.X, c2.Y, ZbF(1), b2, "Bearing · output front", new[] { 0, 0, 1.25 }));
        parts.Add(BearingPart(c2.X, c2.Y, ZbB(1), b2, "Bearing · output back", new[] { 0, 0, -1.25 }));
        foreach (var (c, b, nm, zt, zb) in new[] { (c1, b1, "input", o.ZTop1 ?? face / 2 + hubL, o.ZBot1 ?? -face / 2), (c2, b2, "output", o.ZTop2 ?? face / 2 + hubL, o.ZBot2 ?? -face / 2) })
        {
            var a = Spacer(c.X, c.Y, zt + .1, zF - .1, b.d, b.D, $"Spacer · {nm} front"); var bk = Spacer(c.X, c.Y, zB + .1, zb - .1, b.d, b.D, $"Spacer · {nm} back");
            if (a != null) parts.Add(a); if (bk != null) parts.Add(bk);
            var r = RingP(c.X, c.Y, Grooves(b), b.d, $"Retaining rings DIN 471-{JsNum(b.d)} · {nm}"); if (r != null) parts.Add(r);
        }
        var notes = new List<(string, string)>();
        if (H != null)
        {
            parts.AddRange(H.Parts); notes = H.Notes;
            if (o.Motor && H.MIns.Count > 0 && !H.Collide) MotorMount(S, c1.X, c1.Y, zF + tw, b1.d, parts, H.MAng, false, H.AdBolts);
        }
        return new TwoShaftResult { B1 = b1, B2 = b2, Tp = tw, ZF = zF, ZB = zB, Span = zF - zB + tw, H = H, Notes = notes };
    }

    public static void SpinParts(IEnumerable<Part> parts, string tag, double a) { foreach (var p in parts) if (p.Spin == tag) p.DynRotZ = a; }
}
