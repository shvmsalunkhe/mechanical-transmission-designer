using Mtd.Core.Data;
using Mtd.Core.Model;
using static Mtd.Core.Geometry.Mx;

namespace Mtd.Core.Calc;

/// <summary>Bearing selection (page: BEARING CATALOGUE + SELECTION): equivalent load, life, static safety, type choice.</summary>
public static class Bearings
{
    public const double C_INDICATIVE_FACTOR = .9;
    public static double CEff(Bearing r) => r.C * (r.Src == "V" ? 1 : C_INDICATIVE_FACTOR);
    static double TypeP(string t) => t is "NU" or "TRB" or "HK" ? 10.0 / 3 : 3;

    static (double e, double Y) DgbbEY(double Fa, double C0)
    {
        var T = Catalog.Raw["DGBB_EY"]!.AsArray().Select(r => r!.AsArray().Select(v => (double)v!).ToArray()).ToList();
        double x = 13 * Fa / Math.Max(1e-9, C0 * 1000);
        if (x <= T[0][0]) return (T[0][1], T[0][2]);
        for (int i = 1; i < T.Count; i++)
        {
            double a = T[i - 1][0], e1 = T[i - 1][1], y1 = T[i - 1][2], b = T[i][0], e2 = T[i][1], y2 = T[i][2];
            if (x <= b) { double t = (x - a) / (b - a); return (e1 + t * (e2 - e1), y1 + t * (y2 - y1)); }
        }
        return (.44, 1);
    }

    public sealed record Equiv(double P, double P0, bool NoAxial = false, bool NoRadial = false);
    public static Equiv EquivLoad(Bearing r, double Fr, double Fa)
    {
        string t = r.Type ?? "DGBB"; Fr = Math.Max(0, Fr); Fa = Math.Max(0, Fa);
        if (t == "DGBB")
        {
            if (Fa <= 0) return new(Fr, Fr);
            var (e, Y) = DgbbEY(Fa, r.C0);
            return new(Fa / Math.Max(Fr, 1e-9) <= e ? Fr : .56 * Fr + Y * Fa, Math.Max(Fr, .6 * Fr + .5 * Fa));
        }
        if (t == "ACBB") return new(Fa / Math.Max(Fr, 1e-9) <= 1.14 ? Fr : .35 * Fr + .57 * Fa, Math.Max(Fr, .5 * Fr + .26 * Fa));
        if (t == "TRB") { double e = r.E ?? .37, Y = r.Y ?? 1.6; return new(Fa / Math.Max(Fr, 1e-9) <= e ? Fr : .4 * Fr + Y * Fa, Math.Max(Fr, .5 * Fr + .9 * Fa)); }
        if (t is "NU" or "HK") return new(Fr, Fr, NoAxial: Fa > 0);
        if (t == "TBB") return new(Fa, Fa, NoRadial: Fr > 0);
        return new(Fr, Fr);
    }

    public sealed class Eval { public bool Ok; public List<string> Why = new(); public double P, P0, L10, Creq, S0; public string Type = "DGBB"; }

    public static Eval BearingEval(Bearing r, double need, double Fr, double Fa, double n, double L10req, double spaceOD)
    {
        string t = r.Type ?? "DGBB"; var q = EquivLoad(r, Fr, Fa); double p = TypeP(t), C = CEff(r) * 1000, C0 = r.C0 * 1000;
        double L10 = q.P > 0 ? Math.Pow(C / q.P, p) * 1e6 / (60 * Math.Max(n, 1e-6)) : double.PositiveInfinity;
        double Creq = q.P * Math.Pow(60 * Math.Max(n, 0) * L10req / 1e6, 1 / p), s0 = q.P0 > 0 ? C0 / q.P0 : double.PositiveInfinity;
        var why = new List<string>();
        if (r.d < need - 1e-9) why.Add($"bore {JsNum(r.d)} < required Ø{Fu(need, 2)}");
        if (C < Creq - 1e-9) why.Add($"C {Fu(C / 1000, 2)} kN < required {Fu(Creq / 1000, 2)} kN (L10h {Fu(L10, 0)} h < {Fu(L10req, 0)} h)");
        if (s0 < 1) why.Add($"static safety s0 = {Fu(s0, 2)} < 1");
        if (n > r.NLim) why.Add($"speed {Fu(n, 0)} > limiting {JsNum(r.NLim)} r/min");
        if (q.NoAxial) why.Add($"{t} carries no axial load (Fa {Fu(Fa, 0)} N)");
        if (q.NoRadial) why.Add($"thrust bearing carries no radial load (Fr {Fu(Fr, 0)} N)");
        if (double.IsFinite(spaceOD) && r.D > spaceOD + 1e-9) why.Add($"OD {JsNum(r.D)} > available Ø{Fu(spaceOD, 1)}");
        return new Eval { Ok = why.Count == 0, Why = why, P = q.P, P0 = q.P0, L10 = L10, Creq = Creq, S0 = s0, Type = t };
    }

    public sealed class Selection { public Bearing? Row; public Eval? Ev; public string Reason = ""; public bool Ok; public (Bearing r, Eval ev)? Near; }

    static string ShortLabel(string t) => Catalog.BTypeLabel(t).Split(" (")[0];

    public static Selection SelectBearing(double need, double Fr = 0, double Fa = 0, double n = 0, double L10req = 2000, double spaceOD = double.PositiveInfinity, bool twoSupports = true, string? prefer = null)
    {
        double ratio = Fa / Math.Max(Fr, 1e-9); string[] order; string reason;
        if (Fr < 1 && Fa > 1) { order = new[] { "TBB", "ACBB", "DGBB" }; reason = "pure axial load → thrust ball bearing (needs a radial guide bearing)"; }
        else if (ratio > .5 && twoSupports) { order = new[] { "ACBB", "TRB", "DGBB" }; reason = $"Fa/Fr = {Fu(ratio, 2)} > 0.5 → angular-contact (or tapered) pair in X arrangement"; }
        else if (ratio > .5) { order = new[] { "DGBB", "ACBB" }; reason = $"Fa/Fr = {Fu(ratio, 2)} on a single support → deep-groove (a single angular-contact bearing would need a second, opposed one)"; }
        else { order = new[] { "DGBB", "NU", "TRB", "HK" }; reason = Fa > 0 ? $"Fa/Fr = {Fu(ratio, 2)} ≤ 0.5 → deep-groove ball bearing (combined load)" : "radial load → deep-groove ball bearing (default), roller types only if it cannot carry the load"; }
        if (double.IsFinite(spaceOD) && !Catalog.Bearings.Any(r => r.Type == "DGBB" && r.d >= need && r.D <= spaceOD))
        { order = new[] { "HK" }.Concat(order.Where(t => t != "HK")).ToArray(); reason += " · radial space tight → needle roller bearing"; }
        if (prefer != null) order = new[] { prefer }.Concat(order.Where(t => t != prefer)).ToArray();
        foreach (var t in order)
        {
            var rows = Catalog.Bearings.Where(r => r.Type == t && r.d >= need - 1e-9).OrderBy(r => r.d).ThenBy(r => r.D).ThenBy(r => r.B);
            foreach (var r in rows)
            {
                var ev = BearingEval(r, need, Fr, Fa, n, L10req, spaceOD);
                if (ev.Ok) return new Selection { Row = r, Ev = ev, Ok = true, Reason = reason + (t != order[0] ? $" · {ShortLabel(order[0])} cannot meet it → {ShortLabel(t)}" : "") };
            }
        }
        var alt = Catalog.Bearings.Where(r => r.d >= need - 1e-9).Select(r => (r, ev: BearingEval(r, need, Fr, Fa, n, L10req, spaceOD)))
            .OrderBy(x => x.ev.Why.Count).ThenByDescending(x => x.r.C).Cast<(Bearing, Eval)?>().FirstOrDefault();
        return new Selection { Row = null, Ok = false, Reason = reason, Near = alt };
    }

    public static Bearing PlaceholderBearing(double need)
    {
        double d = Math.Ceiling(need);
        return new Bearing { Name = "NO VALID BEARING", d = d, D = Math.Ceiling(d * 1.5 + 6), B = Math.Ceiling(d * .22 + 5), Type = "DGBB", C = 0, C0 = 0, NLim = 1e5, Src = "placeholder", Placeholder = true };
    }

    public sealed record Loads(double Fr, double Fa, double N, bool Two, string Note);

    /// <summary>bearingLoads for the gear builders (gearpair, bevel, worm).</summary>
    public static Loads BearingLoads(BuildState S, string k, IReadOnlyDictionary<string, double> T, double ratio, double rpm)
    {
        double Ti = T.GetValueOrDefault("1"), To = T.GetValueOrDefault("2"), n1 = rpm, n2 = rpm / Math.Max(1e-9, Math.Abs(ratio == 0 ? 1 : ratio));
        double F = 0, Fa = 0, n = k == "1" ? n1 : n2; bool two = true; string note = "";
        var b = S.Builder; var g = S.G;
        if (b == "gearpair" && g != null)
        {
            double at = Math.Atan(Math.Tan(g.Pa * DEG) / Math.Cos(g.Beta)), Ft = 2000 * Ti / g.D1; F = Ft / Math.Cos(at); Fa = Ft * Math.Tan(g.Beta);
            note = $"mesh Ft {Fu(Ft, 0)} N, Fr {Fu(Ft * Math.Tan(at), 0)} N{(g.Beta != 0 ? $", Fa {Fu(Fa, 0)} N (helix)" : "")}";
        }
        else if (b == "bevel" && g != null)
        {
            double Sig = S.ShaftAngle * DEG, del1 = Math.Atan(Math.Sin(Sig) / ((double)g.Z2 / g.Z1 + Math.Cos(Sig))), dl = k == "1" ? del1 : Sig - del1, Ft = 2000 * Ti / (g.D1 * .85), ta = Math.Tan(g.Pa * DEG);
            F = Hypot(Ft, Ft * ta * Math.Cos(dl)); Fa = Ft * ta * Math.Sin(dl); two = false; note = $"bevel Ft {Fu(Ft, 0)} N, Fa {Fu(Fa, 0)} N (cone angle {Fu(dl / DEG, 1)}°)";
        }
        else if (b == "worm" && g != null)
        {
            double dw = g.Q * g.M, dW = g.M * g.Z2, Ftw = 2000 * Ti / dw, FtW = 2000 * To / dW, Fr0 = FtW * Math.Tan(g.Pa * DEG);
            if (k == "1") { F = Hypot(Ftw, Fr0); Fa = FtW; } else { F = Hypot(FtW, Fr0); Fa = Ftw; }
            note = $"worm Ft {Fu(Ftw, 0)} N, wheel Ft {Fu(FtW, 0)} N → {(k == "1" ? "worm" : "wheel")} shaft axial {Fu(Fa, 0)} N";
        }
        double Fr = two ? F / 2 : F;
        return new Loads(Fr, Fa, n, two, note);
    }
}
