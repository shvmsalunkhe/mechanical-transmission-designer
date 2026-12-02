using System.Text;
using System.Text.Json.Nodes;
using Mtd.Core.Calc;
using Mtd.Core.Geometry;
using Mtd.Core.Kernel;

namespace Mtd.Core;

/// <summary>
/// Native self-test (the MTD_AGENT run of the native app): designs every supported mechanism, meshes every part, exports
/// every toothed part and the whole assembly through the kernel, imports every STEP back, and writes a PASS/FAIL report.
/// </summary>
public sealed class Agent
{
    readonly StringBuilder _log = new();
    int _pass, _fail;
    readonly Action<string>? _say;
    public Agent(Action<string>? say = null) { _say = say; }
    /// <summary>Checks made by the host before the run (e.g. the window's 3D view), reported first.</summary>
    public List<(string what, bool ok, string detail)> Extra = new();

    void Say(string s) { _log.AppendLine(s); _say?.Invoke(s); }
    void Check(string what, bool ok, string detail = "") { if (ok) _pass++; else _fail++; Say((ok ? "[PASS] " : "[FAIL] ") + what + (detail.Length > 0 ? " — " + detail : "")); }

    public static string ReportFolder => KernelClient.ProfileFolder;

    public async Task<(int pass, int fail, string reportPath)> RunAsync(KernelClient kernel, CancellationToken cancel = default)
    {
        var outDir = Path.Combine(ReportFolder, "agent-steps");
        try { if (Directory.Exists(outDir)) Directory.Delete(outDir, true); } catch { }
        Directory.CreateDirectory(outDir);
        Say("Mechanical Transmission Designer — native self-test");
        Say("date: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
        Say("kernel: " + kernel.Describe());
        Check("CAD kernel found", kernel.Ready, kernel.Describe());
        foreach (var (what, ok, detail) in Extra) Check(what, ok, detail);
        var steps = new List<string>();
        foreach (var mech in Designer.GearMechs)
        {
            if (!Designer.Supported.Contains(mech)) { Say($"(skip) {mech}: not ported yet"); continue; }
            Say($"== {mech} ==");
            Design? d = null;
            try { d = Designer.Run(new Project { Mechanism = mech }); } catch (Exception ex) { Check($"{mech} designs", false, ex.Message); continue; }
            Check($"{mech} designs and builds", d != null && d.Asm.Parts.Count > 0, d == null ? "null" : $"{d.Asm.Parts.Count} parts, bearings {d.S.B1.Name}/{d.S.B2.Name}, {d.Passes} passes");
            if (d == null) continue;
            int tris = 0; var empty = new List<string>();
            foreach (var p in d.Asm.Parts) foreach (var it in p.DrawItems) { var m = Mesher.Build(it.Geo); tris += m.Triangles; if (m.Triangles == 0) empty.Add(p.Name); }
            Check($"{mech}: every part meshes for the 3D view", empty.Count == 0, $"{tris} triangles" + (empty.Count > 0 ? "; empty: " + string.Join(", ", empty) : ""));
            var noSpec = d.Asm.Parts.Where(p => KernelSpec.PartSpec(p) == null).Select(p => p.Name).ToList();
            Check($"{mech}: every part has a kernel spec", noSpec.Count == 0, noSpec.Count > 0 ? string.Join(", ", noSpec) : $"{d.Asm.Parts.Count} specs");
            if (!kernel.Ready) continue;
            foreach (var p in d.Asm.Parts.Where(p => p.Toothed))
            {
                var job = KernelSpec.Job(null, p)!;
                var r = await kernel.BuildAsync(job, Path.Combine(outDir, mech), cancel);
                var faces = r.Report?["faceTypes"]?.ToJsonString() ?? "";
                bool involute = (job["parts"]![0]!["layers"] as JsonArray)?.Any(L => ((string?)L!["outer"]!["k"])?.StartsWith("g") == true) == true || (string?)job["parts"]![0]!["kind"] == "worm";
                Check($"{mech}: {p.Name} exports as a solid", r.Ok && (int?)r.Report?["solids"] == 1 && (bool?)r.Report?["valid"] == true,
                    r.Ok ? $"{(involute ? "involute" : "profile")} · {r.Elapsed.TotalSeconds:0.0} s · faces {faces}" : r.Error ?? "");
                if (r.StepPath != null) steps.Add(r.StepPath);
            }
            var asmJob = KernelSpec.Job(d.Asm, null)!; asmJob["name"] = mech + "_assembly";
            var ra = await kernel.BuildAsync(asmJob, Path.Combine(outDir, mech), cancel);
            int nParts = (int?)ra.Report?["parts"] ?? 0; var skipped = ra.Report?["skipped"] as JsonArray;
            Check($"{mech}: assembly STEP", ra.Ok && nParts == d.Asm.Parts.Count && (skipped == null || skipped.Count == 0),
                ra.Ok ? $"{nParts}/{d.Asm.Parts.Count} parts, {(int?)ra.Report?["solids"]} solids, {ra.Elapsed.TotalSeconds:0.0} s" + (skipped?.Count > 0 ? ", skipped: " + skipped.ToJsonString() : "") : ra.Error ?? "");
            if (ra.StepPath != null) steps.Add(ra.StepPath);
        }
        if (kernel.Ready && steps.Count > 0)
        {
            var chk = await kernel.CheckAsync(steps, cancel);
            int bad = chk.Count(c => !((bool?)c["valid"] ?? false) || ((int?)c["solids"] ?? 0) == 0);
            Check("every STEP imports back as valid solids", chk.Count == steps.Count && bad == 0, $"{chk.Count}/{steps.Count} files read, {bad} bad");
            foreach (var c in chk) Say("      " + c.ToJsonString());
        }
        Say($"RESULT: {_pass} passed, {_fail} failed");
        Directory.CreateDirectory(ReportFolder);
        var path = Path.Combine(ReportFolder, "agent-report.txt");
        File.WriteAllText(path, _log.ToString());
        return (_pass, _fail, path);
    }
}
