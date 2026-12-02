using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Mtd.Tests;

/// <summary>Loads golden files written by native/golden/extract.js (the original page) and compares JSON with a tolerance.</summary>
public static class Golden
{
    public static string NativeDir
    {
        get
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d != null && !(d.Name == "native" && Directory.Exists(Path.Combine(d.FullName, "golden")))) d = d.Parent;
            return d?.FullName ?? throw new DirectoryNotFoundException("native folder not found");
        }
    }

    public static JsonObject Load(string mech) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(NativeDir, "golden", "out", mech + ".json")))!.AsObject();

    /// <summary>Returns a list of differences (path: expected vs actual); empty when equal within tol.</summary>
    public static List<string> Diff(JsonNode? exp, JsonNode? act, string path = "$", double tol = 1e-6, List<string>? o = null, int max = 20)
    {
        o ??= new();
        if (o.Count >= max) return o;
        if (exp == null || act == null)
        {
            if (!(exp == null && act == null) && !(IsDefaultish(exp) && act == null) && !(IsDefaultish(act) && exp == null)) o.Add($"{path}: {Short(exp)} vs {Short(act)}");
            return o;
        }
        switch (exp)
        {
            case JsonObject eo:
                if (act is not JsonObject ao) { o.Add($"{path}: object vs {Short(act)}"); return o; }
                foreach (var k in eo.Select(kv => kv.Key).Union(ao.Select(kv => kv.Key)))
                    Diff(eo[k], ao[k], path + "." + k, tol, o, max);
                return o;
            case JsonArray ea:
                if (act is not JsonArray aa) { o.Add($"{path}: array vs {Short(act)}"); return o; }
                if (ea.Count != aa.Count) { o.Add($"{path}: length {ea.Count} vs {aa.Count}"); return o; }
                for (int i = 0; i < ea.Count; i++) Diff(ea[i], aa[i], $"{path}[{i}]", tol, o, max);
                return o;
            default:
                var ev = (JsonValue)exp; var av = act as JsonValue;
                if (av == null) { o.Add($"{path}: {Short(exp)} vs {Short(act)}"); return o; }
                if (ev.TryGetValue(out double ed) && av.TryGetValue(out double ad))
                {
                    if (Math.Abs(ed - ad) > tol * Math.Max(1, Math.Abs(ed))) o.Add($"{path}: {ed.ToString(CultureInfo.InvariantCulture)} vs {ad.ToString(CultureInfo.InvariantCulture)}");
                    return o;
                }
                if (ev.ToJsonString() != av.ToJsonString()) o.Add($"{path}: {Short(exp)} vs {Short(act)}");
                return o;
        }
    }

    /// <summary>
    /// The v2 bridge reads a layered solid's loop KEY as a loop KIND: key "o" became an offset copy with dx = dy = 0
    /// (same geometry → unwrapped here) and key "c" (the motor adapter's centre bore) became a circle with r = 0,
    /// i.e. the bore was lost. The port sends the real loop; for "c" the expected value is replaced by ours and counted.
    /// </summary>
    public static int NormaliseKeyedLoops(JsonNode? exp, JsonNode? act)
    {
        int fixes = 0;
        void Walk(JsonNode? e, JsonNode? a, Action<JsonNode?> set)
        {
            if (e is JsonObject eo)
            {
                if ((string?)eo["k"] == "o" && eo["loop"] is JsonObject inner && (double?)eo["dx"] == 0 && (double?)eo["dy"] == 0)
                { var c = inner.DeepClone(); set(c); Walk(c, a, set); return; }
                if ((string?)eo["k"] == "c" && (double?)eo["r"] == 0 && a is JsonObject ao && ao["pts"] != null)
                { set(ao.DeepClone()); fixes++; return; }
                foreach (var k in eo.Select(kv => kv.Key).ToList()) { var key = k; Walk(eo[key], (a as JsonObject)?[key], v => eo[key] = v); }
            }
            else if (e is JsonArray ea)
                for (int i = 0; i < ea.Count; i++) { int idx = i; Walk(ea[idx], a is JsonArray aa && idx < aa.Count ? aa[idx] : null, v => ea[idx] = v); }
        }
        Walk(exp, act, _ => { });
        return fixes;
    }

    // keys the page leaves out when they hold their default
    static bool IsDefaultish(JsonNode? n) => n is JsonValue v && (v.ToJsonString() is "0" or "false" or "1" or "null");

    static string Short(JsonNode? n) { var s = n?.ToJsonString() ?? "null"; return s.Length > 80 ? s[..80] + "…" : s; }

    public static string Report(IEnumerable<string> lines) { var sb = new StringBuilder(); foreach (var l in lines) sb.AppendLine(l); return sb.ToString(); }
}
