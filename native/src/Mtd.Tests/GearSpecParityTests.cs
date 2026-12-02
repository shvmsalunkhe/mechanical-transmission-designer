using Mtd.Core.Calc;
using Xunit.Abstractions;

namespace Mtd.Tests;

/// <summary>Default inputs → builder state S must equal the page's S (geometry, bearing plan, housing fields).</summary>
public class GearSpecParityTests(ITestOutputHelper log)
{
    [Theory]
    [InlineData("spur")]
    [InlineData("helical")]
    public void Spec_matches_page(string mech)
    {
        var gold = Golden.Load(mech); var gs = gold["S"]!.AsObject();
        Mtd.Core.Model.BuildState S; List<PlanRow> plan;
        if (mech == "spur")
        {
            var d = Designer.Run(new Project { Mechanism = mech })!;
            S = d.S; plan = d.Plan; log.WriteLine($"design passes: {d.Passes}");
        }
        else
        {
            // the golden helical state was taken while the journey's mechanism was spur, so the page's shaft card held the
            // SPUR seed (probed: load 53.21 N, span 22.2, position 11.1) — reproduce exactly that state
            var R = new Requirements { ShLoad = 53.21, ShSpan = 22.2, ShPos = 11.1 };
            S = GearSpec.Spec(new GearInputs { Family = mech }, R, out plan)!;
        }
        void Eq(string what, double exp, double act) { log.WriteLine($"{what}: {exp} / {act}"); Assert.True(Math.Abs(exp - act) < 1e-9 * Math.Max(1, Math.Abs(exp)), $"{what}: page {exp}, port {act}"); }
        var g = gs["g"]!;
        Eq("mt", (double)g["mt"]!, S.G!.Mt); Eq("d1", (double)g["d1"]!, S.G.D1); Eq("cd", (double)g["cd"]!, S.G.Cd); Eq("beta", (double)g["beta"]!, S.G.Beta);
        Assert.Equal((string)gs["B1"]![0]!, S.B1.Name); Assert.Equal((string)gs["B2"]![0]!, S.B2.Name);
        Eq("sh1", (double)gs["sh1"]!, S.Sh1); Eq("bore2", (double)gs["bore2"]!, S.Bore2);
        Eq("wallT", (double)gs["wallT"]!, S.WallT); Eq("comp", (double)gs["comp"]!, S.Comp);
        Assert.Equal((bool)gs["hex"]!, S.Hex);
        var gp = gold["plan"]!.AsArray();
        for (int i = 0; i < 2; i++)
        {
            Eq($"plan[{i}].dMin", (double)gp[i]!["dMin"]!, plan[i].DMin);
            Eq($"plan[{i}].Fr", (double)gp[i]!["load"]!["Fr"]!, plan[i].Load!.Fr);
            Eq($"plan[{i}].L10", (double)gp[i]!["ev"]!["L10"]!, plan[i].Ev!.L10);
        }
    }
}
