using Mtd.Core.Builders;
using Mtd.Core.Model;
using static Mtd.Core.Geometry.Mx;

namespace Mtd.Core.Calc;

/// <summary>The result of one design pass: builder state, bearing plan and the built assembly.</summary>
public sealed class Design
{
    public required BuildState S; public required List<PlanRow> Plan; public required Assembly Asm; public int Passes;
}

/// <summary>
/// Inputs → S → assembly, with the page's shaft-card seeding (Journey.shaftSeed): the shaft card takes the mesh force and the
/// span of the built assembly, the plan is sized from it, and the assembly is rebuilt until the span settles (the page
/// converges the same way across its refreshes).
/// </summary>
public static class Designer
{
    public static readonly string[] GearMechs = { "spur", "helical", "bevel", "worm", "compound", "planetary", "cycloidal", "harmonic" };
    public static readonly string[] Supported = { "spur", "helical" };

    static double ToPrecision4(double v)
    {
        if (v == 0 || !double.IsFinite(v)) return v;
        int digits = 4 - 1 - (int)Math.Floor(Math.Log10(Math.Abs(v)));
        return digits >= 0 ? (double)Math.Round((decimal)v, Math.Min(digits, 28), MidpointRounding.AwayFromZero) : Math.Round(v / Math.Pow(10, -digits)) * Math.Pow(10, -digits);
    }

    /// <summary>shaftSeed for the gear tab: T = input torque, F = Ft / cos αt, span from the last assembly.</summary>
    public static void SeedShaftCard(GearInputs gi, Requirements R, double? span)
    {
        string fam = gi.Family; double m = gi.M, z1 = gi.Z1, pa = gi.Pa * DEG, beta = gi.Beta * DEG;
        double mt = fam == "helical" ? m / Math.Cos(beta) : m, at = fam == "helical" ? Math.Atan(Math.Tan(pa) / Math.Cos(beta)) : pa;
        double d1 = fam == "worm" ? gi.Q * m : mt * z1, Tq = R.T;
        double F = (fam == "spur" || fam == "helical") && d1 > 0 ? 2 * Tq * 1000 / d1 / Math.Cos(at) : 0;
        R.ShLoad = ToPrecision4(F);
        if (span is double s && double.IsFinite(s) && s > 5)
        {
            double sp = double.Parse(Fu(s, 1), System.Globalization.CultureInfo.InvariantCulture);
            R.ShSpan = sp; R.ShPos = double.Parse(Fu(sp / 2, 1), System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    public static Design? Run(Project p)
    {
        if (!Supported.Contains(p.Mechanism)) return null;
        var gi = p.Gear; gi.Family = p.Mechanism == "helical" ? "helical" : p.Mechanism == "spur" ? "spur" : gi.Family;
        double? span = null; Design? d = null;
        for (int pass = 1; pass <= 4; pass++)
        {
            SeedShaftCard(gi, p.Req, span);
            var S = GearSpec.Spec(gi, p.Req, out var plan); if (S == null) return null;
            var asm = GearPair.Build(S); asm.Mech = p.Mechanism;
            d = new Design { S = S, Plan = plan, Asm = asm, Passes = pass };
            double ns = asm.Span;
            if (span.HasValue && Fu(span.Value, 1) == Fu(ns, 1)) break;
            span = ns;
        }
        d!.Asm.Update?.Invoke(0);
        return d;
    }
}
