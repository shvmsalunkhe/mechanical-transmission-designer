using System.Text.Json.Nodes;
using Mtd.Core.Data;
using static Mtd.Core.Geometry.Mx;

namespace Mtd.Core.Calc;

/// <summary>Shaft sizing (page: shaftMinDiaStress, shaftReqFor, DE-Goodman fatigue) and printed-material strength.</summary>
public static class Shafts
{
    public static double ShaftMinDiaStress(double M, double T, double Sy, double sf) =>
        Math.Pow(Math.Sqrt(Math.Pow(32 * M, 2) + 3 * Math.Pow(16 * T, 2)) * sf / (Math.PI * Sy), 1.0 / 3);

    /// <summary>Journey.shaftReqFor(T): minimum Ø from the shaft card (stress + deflection), ≥ 3 mm.</summary>
    public static double ShaftReqFor(Requirements R, double T)
    {
        double F = R.ShLoad, L = R.ShSpan, a = R.ShPos, Sy = R.ShYield, sf = R.ShSF, allow = R.ShDef, E = R.ShE * 1000;
        if (!(L > 0 && a >= 0 && a <= L && sf >= 1 && Sy > 0 && E > 0 && allow > 0 && T >= 0 && F >= 0)) return double.NaN;
        double b = L - a, M = F * a * b / L, dS = ShaftMinDiaStress(M, T * 1000, Sy, sf), Ic = F * a * a * b * b / (3 * E * L), dD = Math.Pow(64 * Ic / (Math.PI * allow), .25);
        return Math.Max(Math.Max(dS, dD), 3);
    }

    static JsonObject? Mat(string? key) => key != null ? Catalog.Raw["MATDB"]?[key] as JsonObject : null;

    public static double TempFactor(JsonObject m, double Tserv)
    {
        var hdt = (double?)m["hdt"]; double margin = hdt.HasValue && double.IsFinite(hdt.Value) ? hdt.Value - Tserv : 30;
        return margin >= 25 ? 1 : margin <= 5 ? 0 : .5 + .5 * (margin - 5) / 20;
    }

    public static (double n, double Se, double Sut) ShaftFatigue(double d, double M, double T, string kind, string mat, double Tserv)
    {
        if (!(d > 0)) return (double.NaN, 0, 0);
        double Se, Sut, Kf, Kfs;
        if (kind == "steel")
        {
            Sut = 580; double ka = 1.58 * Math.Pow(Sut, -.085), kb = d <= 51 ? 1.24 * Math.Pow(Math.Max(d, 2.79), -.107) : 1.51 * Math.Pow(d, -.157), ke = .814;
            Se = ka * kb * ke * .5 * Sut; Kf = 2.14; Kfs = 3.0;
        }
        else
        {
            var m = Mat(mat); if (m == null || !((double?)m["tensile"] > 0) || m["flex"] == null) return (0, 0, 0);
            Sut = (double)m["tensile"]! * (double)m["zf"]! * TempFactor(m, Tserv); Se = .25 * Sut; Kf = 1.5; Kfs = 1.5;
        }
        if (!(Se > 0 && Sut > 0)) return (0, Se, Sut);
        double inv = 16 / (Math.PI * d * d * d) * (2 * Kf * M / Se + Math.Sqrt(3) * Kfs * T / Sut);
        return (inv > 0 ? 1 / inv : double.PositiveInfinity, Se, Sut);
    }

    public static double ShaftFatigueMinD(double M, double T, string kind, string mat, double Tserv, double nReq = 1.5)
    {
        double d = 5;
        for (int i = 0; i < 40; i++)
        {
            var f = ShaftFatigue(d, M, T, kind, mat, Tserv);
            if (!(f.n > 0) || !double.IsFinite(f.n)) return f.n == double.PositiveInfinity ? 3 : double.NaN;
            double d2 = d * Math.Cbrt(nReq / f.n);
            if (Math.Abs(d2 - d) < 1e-9) { d = d2; break; }
            d = d2;
        }
        return d;
    }

    /// <summary>Journey.shaftFatigueReq(t).</summary>
    public static double ShaftFatigueReq(Requirements R, double t)
    {
        double F = R.ShLoad, L = R.ShSpan, a = R.ShPos;
        if (!(L > 0 && a >= 0 && a <= L && F >= 0 && double.IsFinite(t))) return double.NaN;
        return ShaftFatigueMinD(F * a * (L - a) / L, Math.Abs(t) * 1000, R.Shaft == "printed" ? "printed" : "steel", R.Mat, R.Tserv);
    }

    /// <summary>printedDesignStrength(key, duty, Tserv).Sy</summary>
    public static double PrintedSy(string mat, string duty, double Tserv)
    {
        var m = Mat(mat); if (m == null) return double.NaN;
        if (m["flex"] == null || !((double?)m["E"] > 0)) return 0;
        var ck = Catalog.Raw["CREEP_K"]![(string?)m["creep"] ?? "med"] ?? Catalog.Raw["CREEP_K"]!["med"];
        double kc = (double?)ck![duty] ?? .6;
        return (double)m["tensile"]! * (double)m["zf"]! * kc * TempFactor(m, Tserv);
    }

    /// <summary>wallFor(material, bearing OD): housing wall thickness.</summary>
    public static double WallFor(string? key, double bearingOD = 22)
    {
        var m = Mat(key) ?? Mat("PETG")!; double k = Math.Sqrt(45 / Math.Max(10, (double)m["tensile"]!));
        return Clamp(Math.Max(2.4, 1.2 + .12 * bearingOD) * k, 2.4, 9);
    }

    public static double XyComp(string mat) => (double?)Catalog.Raw["XY_COMP"]?[mat] ?? .15;
}
