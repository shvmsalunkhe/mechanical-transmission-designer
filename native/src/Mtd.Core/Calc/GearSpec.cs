using Mtd.Core.Data;
using Mtd.Core.Model;
using static Mtd.Core.Geometry.Mx;

namespace Mtd.Core.Calc;

/// <summary>One shaft of the bearing plan (step 4).</summary>
public sealed class PlanRow
{
    public required string K, Label; public double DDes, DMin, T, Need, D, L10Req; public Bearing B = null!;
    public bool Auto, Norec, Fail, NoStrength; public string By = "design"; public Bearings.Loads? Load; public Bearings.Eval? Ev; public Bearings.Selection? Res;
}

/// <summary>Inputs → builder state S for the gear tab (page: Journey.spec + the P2 finishSpec bearing plan).</summary>
public static class GearSpec
{
    public static double L10Req(Requirements R) =>
        R.L10h is > 0 ? R.L10h.Value : (double?)Catalog.Raw["L10H_DEFAULT"]?[R.Duty] ?? 2000;

    public static FitAllow FitAllow(Requirements R)
    {
        double xy = Shafts.XyComp(R.Mat); if (xy == 0) xy = .15; double hc = Math.Max(R.HoleComp, xy);
        return new FitAllow { Seat = hc + .1, Bore = hc + .05, Boss = xy, Hc = hc, Xy = xy, Mat = R.Mat };
    }

    public static BuildState? Spec(GearInputs gi, Requirements R, out List<PlanRow> plan)
    {
        plan = new();
        string fam = gi.Family; double m = gi.M; int z1 = (int)G3Round(gi.Z1), z2 = (int)G3Round(gi.Z2);
        double beta = fam == "helical" ? gi.Beta * DEG : 0, mt = fam == "helical" ? m / Math.Cos(beta) : m, pa = gi.Pa, bl = gi.Backlash;
        double at = Math.Atan(Math.Tan(pa * DEG) / Math.Cos(beta)), d1 = mt * z1, d2 = mt * z2, cd = (d1 + d2) / 2 + (bl > 0 ? bl / (2 * Math.Tan(at)) : 0);
        if (!(m > 0 && z1 >= 6 && z2 >= 6)) return null;
        double clr = gi.BoreClearance;
        var S = new BuildState
        {
            Housing = R.Housing,
            G = new GearState { Fam = fam, M = m, Mt = mt, Z1 = z1, Z2 = z2, Beta = beta, Pa = pa, D1 = d1, D2 = d2, Cd = cd, Face = gi.Face, Bl = bl, Starts = Math.Max(1, gi.Starts), Q = Math.Max(1, gi.Q) },
            Sh1 = gi.ShaftDia1 > 0 ? gi.ShaftDia1 : 5, Sh2 = gi.ShaftDia2 > 0 ? gi.ShaftDia2 : 5, Hex = gi.BoreType == "hex", Clr = clr,
        };
        S.Bore1 = S.Sh1 + clr; S.Bore2 = S.Sh2 + clr;
        double sa = gi.ShaftAngle; S.ShaftAngle = fam == "bevel" && sa >= 30 && sa <= 150 ? sa : 90;
        S.Builder = fam == "bevel" ? "bevel" : fam == "worm" ? "worm" : "gearpair";
        plan = FinishSpec(S, gi, R);
        return S;
    }

    static double G3Round(double x) => Math.Floor(x + .5);

    /// <summary>finishSpec: torques → shaft minimum Ø → loads → bearing per shaft → housing/fit fields.</summary>
    public static List<PlanRow> FinishSpec(BuildState S, GearInputs gi, Requirements R)
    {
        var g = S.G!;
        double Ti = R.T, To = S.Builder == "worm" ? Ti * g.Z2 / Math.Max(1, g.Starts) : Ti * (double)g.Z2 / g.Z1;
        var T = new Dictionary<string, double> { ["1"] = Ti, ["2"] = double.IsFinite(To) ? To : Ti };
        double ratio = gi.Family == "worm" ? gi.Z2 / Math.Max(1, gi.Starts) : gi.Z2 / gi.Z1; if (!double.IsFinite(ratio)) ratio = 1;
        double rpm = R.Rpm, L10 = L10Req(R);
        var design = new (string k, string label, double dDes)[] { ("1", "Input / gear 1 shaft", S.Sh1), ("2", "Output / gear 2 shaft", S.Sh2) };
        bool printed = R.Shaft == "printed";
        var plan = new List<PlanRow>();
        foreach (var (k, label, dDes0) in design)
        {
            double dDes = double.IsFinite(dDes0) && dDes0 > 0 ? dDes0 : 5;
            bool noStr = printed && !(Shafts.PrintedSy(R.Mat, R.Duty, R.Tserv) > 0);
            double t = T[k], dm = noStr ? double.NaN : (double.IsFinite(t) ? Math.Max(Shafts.ShaftReqFor(R, t), NanTo0(Shafts.ShaftFatigueReq(R, t))) : double.NaN);
            double need = Math.Max(dDes, double.IsFinite(dm) ? dm : 0); string by = double.IsFinite(dm) && dm > dDes ? "torque" : "design";
            var ld = Bearings.BearingLoads(S, k, T, ratio, rpm);
            R.BearingSel.TryGetValue("b" + k, out var pref);
            Bearing? b = null; Bearings.Eval? ev = null; Bearings.Selection? res = null; bool auto = true, fail = false;
            if (!string.IsNullOrEmpty(pref))
            {
                b = Catalog.Bearings.FirstOrDefault(x => x.Name == pref);
                if (b != null) { ev = Bearings.BearingEval(b, need, ld.Fr, ld.Fa, ld.N, L10, double.PositiveInfinity); auto = false; fail = !ev.Ok; }
            }
            if (b == null)
            {
                res = Bearings.SelectBearing(need, ld.Fr, ld.Fa, ld.N, L10, twoSupports: ld.Two); fail = !res.Ok;
                b = res.Row ?? Bearings.PlaceholderBearing(need);
                ev = Bearings.BearingEval(res.Row ?? res.Near?.r ?? b, need, ld.Fr, ld.Fa, ld.N, L10, double.PositiveInfinity);
                if (res.Row == null && res.Near == null) { ev.Ok = false; ev.L10 = double.NaN; ev.S0 = double.NaN; ev.Why = new() { $"no catalogue bearing has a bore ≥ Ø{Fu(need, 2)} (required C {Fu(ev.Creq / 1000, 2)} kN)" }; }
            }
            b = b.With(k: k, placeholder: b.Placeholder || (auto && fail));
            if (b.Placeholder && b.Name != "NO VALID BEARING") { var near = b.Name; b = Bearings.PlaceholderBearing(Math.Max(need, b.d)).With(k: k); b.Near = near; }
            plan.Add(new PlanRow { K = k, Label = label, DDes = dDes, DMin = dm, T = t, Need = need, B = b, D = b.d, Auto = auto, By = by, Load = ld, Ev = ev, Res = res, Fail = fail || noStr, NoStrength = noStr, L10Req = L10 });
        }
        S.B1 = plan[0].B; S.B2 = plan.Count > 1 ? plan[1].B : S.B1;
        S.BK = plan.ToDictionary(r => r.K, r => r.B);
        S.Sh1 = S.B1.d; S.Sh2 = S.B2.d; S.Bore1 = S.Sh1 + S.Clr; S.Bore2 = S.Sh2 + S.Clr;
        S.ShaftKind = printed ? "printed" : "steel"; S.Mat = R.Mat ?? "PETG";
        S.WallT = Shafts.WallFor(S.Mat, Math.Max(plan.Max(r => r.B.D), 22));
        S.Screw = R.Screw ?? "M3"; S.Motor = R.Motor; S.Fit = FitAllow(R); S.Comp = S.Fit.Seat;
        return plan;
    }

    static double NanTo0(double v) => double.IsNaN(v) ? 0 : v;
}
