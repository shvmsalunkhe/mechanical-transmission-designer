using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mtd.Core.Data;

/// <summary>A catalogue bearing row: [designation, d, D, B, type, C kN, C0 kN, limiting speed, source, extra].</summary>
public sealed class Bearing
{
    public required string Name; public double d, D, B; public string Type = "DGBB"; public double C, C0, NLim; public string Src = "I";
    public double? E, Y;
    public string? K; public bool Placeholder; public string? Near;
    public Bearing With(string? k = null, bool? placeholder = null) =>
        new() { Name = Name, d = d, D = D, B = B, Type = Type, C = C, C0 = C0, NLim = NLim, Src = Src, E = E, Y = Y, K = k ?? K, Placeholder = placeholder ?? Placeholder, Near = Near };
    public double this[int i] => i switch { 1 => d, 2 => D, 3 => B, 5 => C, 6 => C0, 7 => NLim, _ => throw new IndexOutOfRangeException() };
}

public sealed record Screw(double Clr, double Ins, double Head, double NutAF, double InsL);
public sealed record Nema(double Sq, string Screw, double Pilot, double Body, double Shaft, string Label);

/// <summary>Tables copied verbatim from the page (Data/catalog.json, written by native/golden/dump_data.js).</summary>
public static class Catalog
{
    public static readonly JsonObject Raw;
    public static readonly List<Bearing> Bearings;
    public static readonly List<Bearing> BearingData;            // the deep-groove quick list (page: bearingData)
    public static readonly List<double[]> Din471;
    public static readonly Dictionary<string, Screw> Screws;
    public static readonly Dictionary<string, Nema> NemaFrames;

    static Catalog()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Mtd.Core.Data.catalog.json")!;
        Raw = JsonNode.Parse(s)!.AsObject();
        Bearings = Raw["BEARING_CAT"]!.AsArray().Select(r =>
        {
            var a = r!.AsArray();
            var b = new Bearing
            {
                Name = (string)a[0]!, d = (double)a[1]!, D = (double)a[2]!, B = (double)a[3]!, Type = (string)a[4]!,
                C = (double)a[5]!, C0 = (double)a[6]!, NLim = (double)a[7]!, Src = (string)a[8]!
            };
            if (a.Count > 9 && a[9] is JsonObject x) { b.E = (double?)x["e"]; b.Y = (double?)x["Y"]; }
            return b;
        }).ToList();
        BearingData = Bearings.Where(b => b.Type == "DGBB").ToList();
        Din471 = Raw["DIN471"]!.AsArray().Select(r => r!.AsArray().Select(v => (double)v!).ToArray()).ToList();
        Screws = Raw["SCREW"]!.AsObject().ToDictionary(kv => kv.Key, kv => new Screw(
            (double)kv.Value!["clr"]!, (double)kv.Value!["ins"]!, (double)kv.Value!["head"]!, (double)kv.Value!["nutAF"]!, (double)kv.Value!["insL"]!));
        NemaFrames = Raw["NEMA"]!.AsObject().ToDictionary(kv => kv.Key, kv => new Nema(
            (double)kv.Value!["sq"]!, (string)kv.Value!["screw"]!, (double)kv.Value!["pilot"]!, (double)kv.Value!["body"]!, (double)kv.Value!["shaft"]!, (string)kv.Value!["label"]!));
    }

    public static double[]? Din471For(double d) => Din471.FirstOrDefault(r => Math.Abs(r[0] - d) < 1e-6);
    public static Screw ScrewFor(string? s) => s != null && Screws.TryGetValue(s, out var v) ? v : Screws["M3"];
    public static Nema MotorFrame(string? key) => key != null && NemaFrames.TryGetValue(key, out var v) ? v : NemaFrames["nema17"];
    public static string BTypeLabel(string t) => (string?)Raw["BTYPE"]?[t]?["label"] ?? "";
    public static string SrcLabel(string s) => s == "V" ? "SKF verified" : s == "VS" ? "speed SKF-verified, C/C0 indicative" : s == "placeholder" ? "PLACEHOLDER — no valid bearing" : "indicative";
    public static string MotorLabel(string? key) => key != null ? (string?)Raw["MOTORS"]?[key]?["label"] ?? "motor" : "motor";

    /// <summary>pickBearing: smallest standard bore ≥ d (deep-groove list), smallest OD for that bore.</summary>
    public static Bearing PickBearing(double d, string? pref = null)
    {
        var rows = BearingData;
        if (pref != null) { var r = rows.FirstOrDefault(x => x.Name == pref); if (r != null) return r; }
        double need = double.IsFinite(d) ? d : 0;
        var ok = rows.Where(x => x.d >= need - 1e-9).OrderBy(x => x.d).ThenBy(x => x.D).ThenBy(x => x.B).ToList();
        return ok.FirstOrDefault() ?? rows.OrderByDescending(x => x.d).ThenBy(x => x.D).First();
    }

    public static Bearing FromJson(JsonNode n)
    {
        var a = n.AsArray();
        return new Bearing
        {
            Name = (string)a[0]!, d = (double)a[1]!, D = (double)a[2]!, B = (double)a[3]!, Type = a.Count > 4 ? (string?)a[4] ?? "DGBB" : "DGBB",
            C = a.Count > 5 ? (double?)a[5] ?? 0 : 0, C0 = a.Count > 6 ? (double?)a[6] ?? 0 : 0, NLim = a.Count > 7 ? (double?)a[7] ?? 0 : 0,
            Src = a.Count > 8 ? (string?)a[8] ?? "I" : "I"
        };
    }
}
