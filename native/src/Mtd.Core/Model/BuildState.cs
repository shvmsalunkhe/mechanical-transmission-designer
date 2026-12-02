using System.Text.Json.Nodes;
using Mtd.Core.Data;

namespace Mtd.Core.Model;

public sealed class GearState
{
    public string Fam = "spur"; public double M, Mt; public int Z1, Z2; public double Beta, Pa = 20, D1, D2, Cd, Face, Bl, Starts = 1, Q = 1;
}

public sealed class FitAllow { public double Seat, Bore, Boss, Hc, Xy; public string Mat = "PETG"; }

/// <summary>The builder state S (Journey.spec + finishSpec): everything a 3D builder reads.</summary>
public sealed class BuildState
{
    public bool Housing = true, Lite = true, Hex;
    public GearState? G;
    public double Sh1 = 5, Sh2 = 5, Bore1, Bore2, ShaftAngle = 90, Clr;
    public string Builder = "gearpair";
    public Bearing B1 = null!, B2 = null!;
    public Dictionary<string, Bearing> BK = new();
    public string ShaftKind = "steel", Mat = "PETG", Screw = "M3";
    public string? Motor;
    public double WallT = 3, Comp = .3;
    public FitAllow? Fit;
    public JsonObject? Plan;

    /// <summary>Reads S as written by native/golden/extract.js (for parity tests and fixtures).</summary>
    public static BuildState FromJson(JsonObject s)
    {
        var S = new BuildState
        {
            Housing = (bool?)s["housing"] ?? true,
            Sh1 = (double?)s["sh1"] ?? 5, Sh2 = (double?)s["sh2"] ?? 5, Hex = (bool?)s["hex"] ?? false,
            Bore1 = (double?)s["bore1"] ?? 0, Bore2 = (double?)s["bore2"] ?? 0, ShaftAngle = (double?)s["shaftAngle"] ?? 90,
            Clr = (double?)s["clr"] ?? 0, Builder = (string?)s["builder"] ?? "gearpair",
            ShaftKind = (string?)s["shaftKind"] ?? "steel", Mat = (string?)s["mat"] ?? "PETG", Screw = (string?)s["screw"] ?? "M3",
            Motor = (string?)s["motor"], WallT = (double?)s["wallT"] ?? 3, Comp = (double?)s["comp"] ?? .3,
        };
        if (s["g"] is JsonObject g)
            S.G = new GearState
            {
                Fam = (string)g["fam"]!, M = (double)g["m"]!, Mt = (double)g["mt"]!, Z1 = (int)(double)g["z1"]!, Z2 = (int)(double)g["z2"]!,
                Beta = (double)g["beta"]!, Pa = (double)g["pa"]!, D1 = (double)g["d1"]!, D2 = (double)g["d2"]!, Cd = (double)g["cd"]!,
                Face = (double)g["face"]!, Bl = (double)g["bl"]!, Starts = (double?)g["starts"] ?? 1, Q = (double?)g["q"] ?? 1,
            };
        S.B1 = Bear(s["B1"]); S.B2 = Bear(s["B2"]);
        if (s["BK"] is JsonObject bk) foreach (var kv in bk) S.BK[kv.Key] = Bear(kv.Value);
        if (s["fit"] is JsonObject f)
            S.Fit = new FitAllow { Seat = (double)f["seat"]!, Bore = (double)f["bore"]!, Boss = (double)f["boss"]!, Hc = (double)f["hc"]!, Xy = (double)f["xy"]!, Mat = (string?)f["mat"] ?? "PETG" };
        return S;
    }

    static Bearing Bear(JsonNode? n) => n == null ? Catalog.PickBearing(5) : Catalog.FromJson(n);
}
