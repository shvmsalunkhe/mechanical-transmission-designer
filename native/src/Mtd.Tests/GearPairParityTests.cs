using System.Text.Json.Nodes;
using Mtd.Core.Builders;
using Mtd.Core.Geometry;
using Mtd.Core.Kernel;
using Mtd.Core.Model;
using Xunit.Abstractions;

namespace Mtd.Tests;

/// <summary>
/// The ported spur/helical builder must hand the kernel exactly what the original page hands it:
/// same parts, same names, same per-part specs (own frame) and the same placements.
/// </summary>
public class GearPairParityTests(ITestOutputHelper log)
{
    [Theory]
    [InlineData("spur")]
    [InlineData("helical")]
    public void Builder_matches_page(string mech)
    {
        var gold = Golden.Load(mech);
        var S = BuildState.FromJson(gold["S"]!.AsObject());
        var asm = GearPair.Build(S);

        var goldParts = gold["parts"]!.AsArray();
        Assert.Equal(goldParts.Select(p => (string)p!["name"]!), asm.Parts.Select(p => p.Name));

        var problems = new List<string>();
        var partJobs = gold["partJobs"]!.AsObject();
        int knownFixes = 0;
        foreach (var p in asm.Parts)
        {
            var mine = KernelSpec.Place(p, new Mat4(), false);
            var exp = partJobs[p.Name]?.DeepClone();
            knownFixes += Golden.NormaliseKeyedLoops(exp, mine);
            problems.AddRange(Golden.Diff(exp, mine, p.Name));
        }
        log.WriteLine($"v2 bridge bug fixed in the port (keyed 'c' hole sent as a zero circle): {knownFixes} loop(s)");
        var job = KernelSpec.Job(asm, null, withDyn: false)!;
        var gp = gold["asmJob"]!["parts"]!.AsArray();
        var mp = job["parts"]!.AsArray();
        Assert.Equal(gp.Count, mp.Count);
        for (int i = 0; i < gp.Count; i++) problems.AddRange(Golden.Diff(gp[i]!["xf"], mp[i]!["xf"], $"asm[{i}] {asm.Parts[i].Name}.xf"));
        foreach (var l in problems.Take(40)) log.WriteLine(l);
        Assert.True(problems.Count == 0, $"{problems.Count} differences, first: {problems.FirstOrDefault()}");
    }
}
