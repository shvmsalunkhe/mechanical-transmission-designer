using Mtd.Core.Geometry;
using Mtd.Core.Model;
using static Mtd.Core.Builders.Features;
using static Mtd.Core.Builders.SC;
using static Mtd.Core.Geometry.Mx;

namespace Mtd.Core.Builders;

/// <summary>Spur / helical gear pair in a box housing (page: B.gearpair).</summary>
public static class GearPair
{
    public static Assembly Build(BuildState S)
    {
        var g = S.G ?? throw new InvalidOperationException("no gear state");
        var parts = new List<Part>();
        double r1 = g.D1 / 2, r2 = g.D2 / 2, mn = g.M, face = g.Face; bool hel = g.Fam == "helical";
        double tw1 = hel ? face * Math.Tan(g.Beta) / r1 : 0, tw2 = hel ? -face * Math.Tan(g.Beta) / r2 : 0;
        double ph2 = MeshPhase(0, g.Z1, g.Z2, 0); string bt = S.Hex ? "hex" : "D";
        var bl1 = BoreLoop(S.Sh1, S.Clr, bt); var bl2 = RotL(BoreLoop(S.Sh2, S.Clr, bt), -ph2);
        double Env(int k) => (k == 1 ? S.Bore1 : S.Bore2) * (S.Hex ? 1 / Math.Cos(Math.PI / 6) : 1);
        var h1 = hel ? null : HubFor(Env(1), g.Mt * (g.Z1 - 2.5)); var h2 = hel ? null : HubFor(Env(2), g.Mt * (g.Z2 - 2.5));
        Hub? HubOk(Hub? h, int k) => h != null && h.D > 0 && h.D >= Env(k) + 2.4 ? h : null;
        var H1 = HubOk(h1, 1); var H2 = HubOk(h2, 2); double hubL = Math.Max(H1?.L ?? 0, H2?.L ?? 0);
        if (H1 != null) H1.L = hubL; if (H2 != null) H2.L = hubL;
        Solid Geo(int z, Loop bl, Hub? H, double tw) => hel
            ? G3.Prism(G3.GearOutline(g.Mt, z, g.Pa, g.Bl), new[] { bl }, face, -face / 2, tw)
            : GearHubGeo(g.Mt, z, face, bl, H, g.Pa, g.Bl);
        string boreTxt(double sh) => $"{(bt == "hex" ? "hex AF" : "D-flat")} Ø{Fu(sh, 1)} + {Fu(S.Clr, 2)}";
        var G1 = new Part
        {
            Name = $"Gear 1 · driver z{g.Z1}", Role = "driver", Geo = Geo(g.Z1, bl1, H1, tw1), Printable = true, Kind = "disc", Explode = new[] { 0, 0, .55 },
            Spin = "in", PrintIdx = 0, Toothed = true, Group = "Gear stage",
        };
        G1.Extra["mfg"] = new Dictionary<string, object> { ["minWall"] = (g.Mt * (g.Z1 - 2.5) - Env(1)) / 2, ["support"] = false, ["orient"] = "face on the bed" };
        G1.Extra["info"] = new Dictionary<string, object> { ["teeth"] = g.Z1, ["module"] = g.Mt, ["bore"] = boreTxt(S.Sh1), ["hub"] = H1 != null ? $"hub Ø{Fu(H1.D, 1)} × {Fu(H1.L, 1)}" : "no hub" };
        var G2 = new Part
        {
            Name = $"Gear 2 · driven z{g.Z2}", Role = "driven", Geo = Geo(g.Z2, bl2, H2, tw2), Pos = new[] { g.Cd, 0, 0 }, Printable = true, Kind = "disc",
            Explode = new[] { 0, 0, .55 }, Spin = "out", PrintIdx = 1, Toothed = true, Group = "Gear stage",
        };
        G2.Extra["mfg"] = new Dictionary<string, object> { ["minWall"] = (g.Mt * (g.Z2 - 2.5) - Env(2)) / 2, ["support"] = false, ["orient"] = "face on the bed" };
        G2.Extra["info"] = new Dictionary<string, object> { ["teeth"] = g.Z2, ["module"] = g.Mt, ["bore"] = boreTxt(S.Sh2), ["hub"] = H2 != null ? $"hub Ø{Fu(H2.D, 1)} × {Fu(H2.L, 1)}" : "no hub" };
        parts.Add(G1); parts.Add(G2);
        var seat = new List<double[]> { new[] { -face / 2 - .5, face / 2 + hubL + .5 } };
        var L = TwoShaft(S, parts, new ShaftC(0, 0, r1 + mn), new ShaftC(g.Cd, 0, r2 + mn), face,
            new TwoShaftOpts { HubL = hubL, Flats1 = bt == "D" ? seat : new(), Flats2 = bt == "D" ? seat.Select(x => x.ToArray()).ToList() : new() });
        var asm = new Assembly { Parts = parts, Span = L.Span, Notes = L.Notes };
        asm.Update = t =>
        {
            SpinParts(parts, "in", t); SpinParts(parts, "out", -t * g.Z1 / g.Z2);
            G1.DynRotZ = t; G2.DynRotZ = ph2 - t * g.Z1 / g.Z2;
        };
        return asm;
    }
}
