using Mtd.Core.Calc;
using Mtd.Core.Geometry;
using Xunit.Abstractions;

namespace Mtd.Tests;

public class MesherTests(ITestOutputHelper log)
{
    /// <summary>Every part of the spur and helical assemblies meshes, and every triangle faces the way its normals say (outward).</summary>
    [Theory]
    [InlineData("spur")]
    [InlineData("helical")]
    public void Assembly_meshes_with_outward_faces(string mech)
    {
        var d = Designer.Run(new Project { Mechanism = mech })!;
        int tris = 0; var bad = new List<string>();
        foreach (var p in d.Asm.Parts)
            foreach (var it in p.DrawItems)
            {
                var m = Mesher.Build(it.Geo);
                Assert.True(m.Triangles > 0, p.Name + " has no triangles");
                int wrong = 0;
                for (int t = 0; t < m.I.Count; t += 3)
                {
                    int a = m.I[t] * 3, b = m.I[t + 1] * 3, c = m.I[t + 2] * 3;
                    double ux = m.P[b] - m.P[a], uy = m.P[b + 1] - m.P[a + 1], uz = m.P[b + 2] - m.P[a + 2];
                    double vx = m.P[c] - m.P[a], vy = m.P[c + 1] - m.P[a + 1], vz = m.P[c + 2] - m.P[a + 2];
                    double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
                    double sx = m.N[a] + m.N[b] + m.N[c], sy = m.N[a + 1] + m.N[b + 1] + m.N[c + 1], sz = m.N[a + 2] + m.N[b + 2] + m.N[c + 2];
                    if (nx * sx + ny * sy + nz * sz < 0) wrong++;
                }
                tris += m.Triangles;
                if (wrong > 0) bad.Add($"{p.Name} ({it.Geo.GetType().Name}): {wrong}/{m.Triangles} triangles face inward");
            }
        log.WriteLine($"{mech}: {d.Asm.Parts.Count} parts, {tris} triangles");
        foreach (var b in bad) log.WriteLine(b);
        Assert.Empty(bad);
    }
}
