using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace Mtd.Core.Kernel;

/// <summary>
/// Runs the CAD kernel in its own process: the frozen <c>mtd-kernel.exe</c> shipped with the app (no Python needed), or a
/// kernel folder with <c>step_service.py</c> and a CadQuery Python for development. A heavy job never blocks the caller's
/// thread and a kernel crash comes back as a message.
/// </summary>
public sealed class KernelClient
{
    public sealed record Result(bool Ok, string? StepPath, JsonObject? Report, string? Error, string Log, TimeSpan Elapsed);

    public string? Exe { get; private set; }          // frozen kernel
    public string? ScriptFolder { get; private set; }  // or: folder with step_service.py
    public string? Python { get; private set; }

    public static string ProfileFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MechDesignerNative");
    static string SettingsFile => Path.Combine(ProfileFolder, "kernel.txt");

    public bool Ready => Exe != null || (ScriptFolder != null && Python != null);
    public string Describe() => Exe != null ? Exe : ScriptFolder != null ? $"{ScriptFolder} (Python {Python ?? "not found"})" : "not found";

    public static KernelClient Discover()
    {
        var k = new KernelClient();
        try
        {
            if (File.Exists(SettingsFile) && k.TrySet(File.ReadAllText(SettingsFile).Trim())) return k;
        }
        catch { }
        var b = AppContext.BaseDirectory;
        foreach (var c in new[]
        {
            Path.Combine(b, "kernel", "mtd-kernel.exe"),
            Path.Combine(b, "..", "kernel", "mtd-kernel.exe"),
            Path.Combine(b, "..", "..", "..", "..", "..", "kernel", "out", "mtd-kernel", "mtd-kernel.exe"),     // dev: native/src/<proj>/bin/<cfg>/<tfm>
            Path.Combine(b, "..", "..", "..", "..", "..", "..", "kernel", "out", "mtd-kernel", "mtd-kernel.exe"),
        })
            if (k.TrySet(c)) return k;
        return k;
    }

    /// <summary>Accepts a kernel exe, a folder holding mtd-kernel.exe, or a folder holding step_service.py.</summary>
    public bool TrySet(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try { path = Path.GetFullPath(path); } catch { return false; }
        if (File.Exists(path) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { Exe = path; ScriptFolder = null; return true; }
        if (Directory.Exists(path))
        {
            var e = Path.Combine(path, "mtd-kernel.exe");
            if (File.Exists(e)) { Exe = e; ScriptFolder = null; return true; }
            if (File.Exists(Path.Combine(path, "step_service.py"))) { ScriptFolder = path; Exe = null; Python = FindPython(); return true; }
        }
        return false;
    }

    public void Save()
    {
        try { Directory.CreateDirectory(ProfileFolder); File.WriteAllText(SettingsFile, Exe ?? ScriptFolder ?? ""); } catch { }
    }

    static string? FindPython()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var c in new[]
        {
            Path.Combine(home, ".abacusai-bot", "shell-python", "Scripts", "python.exe"),
            Path.Combine(local, "Programs", "Python", "Python313", "python.exe"),
            Path.Combine(local, "Programs", "Python", "Python312", "python.exe"),
        })
            if (File.Exists(c)) return c;
        return null;
    }

    ProcessStartInfo Start(IEnumerable<string> args)
    {
        ProcessStartInfo psi;
        if (Exe != null) psi = new ProcessStartInfo(Exe) { WorkingDirectory = Path.GetDirectoryName(Exe)! };
        else
        {
            psi = new ProcessStartInfo(Python!) { WorkingDirectory = ScriptFolder! };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add(Path.Combine(ScriptFolder!, args.FirstOrDefault() == "check" ? "check_step.py" : "step_service.py"));
            args = args.FirstOrDefault() == "check" ? args.Skip(1) : args;
        }
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.RedirectStandardInput = true; psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
        psi.UseShellExecute = false; psi.CreateNoWindow = true;
        psi.StandardOutputEncoding = Encoding.UTF8; psi.StandardErrorEncoding = Encoding.UTF8;
        psi.Environment["PYTHONIOENCODING"] = "utf-8"; psi.Environment["PYTHONUTF8"] = "1";
        return psi;
    }

    /// <summary>Builds one job (KernelSpec.Job) into outDir and returns the STEP path and the kernel's own report.</summary>
    public async Task<Result> BuildAsync(JsonObject job, string outDir, CancellationToken cancel = default, TimeSpan? timeout = null)
    {
        var sw = Stopwatch.StartNew();
        if (!Ready) return new Result(false, null, null, "CAD kernel not found", "", sw.Elapsed);
        Directory.CreateDirectory(outDir);
        var payload = (JsonObject)job.DeepClone(); payload["outDir"] = outDir;
        using var p = new Process { StartInfo = Start(Array.Empty<string>()) };
        var err = new StringBuilder();
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (err) err.AppendLine(e.Data); };
        try { p.Start(); try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { } } catch (Exception ex) { return new Result(false, null, null, "could not start the kernel: " + ex.Message, "", sw.Elapsed); }
        p.BeginErrorReadLine();
        try { await p.StandardInput.WriteAsync(payload.ToJsonString()); p.StandardInput.Close(); } catch { }
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        cts.CancelAfter(timeout ?? TimeSpan.FromMinutes(10));
        string stdout;
        try
        {
            var read = p.StandardOutput.ReadToEndAsync(cts.Token);
            await p.WaitForExitAsync(cts.Token);
            stdout = await read;
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            return new Result(false, null, null, cancel.IsCancellationRequested ? "cancelled" : "the kernel took too long and was stopped", err.ToString(), sw.Elapsed);
        }
        var log = stdout + err;
        var line = stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault(l => l.TrimStart().StartsWith("{"));
        if (line == null) return new Result(false, null, null, "the kernel printed no result" + (err.Length > 0 ? ": " + First(err.ToString(), 3) : ""), log, sw.Elapsed);
        try
        {
            var o = JsonNode.Parse(line)!.AsObject();
            if (!((bool?)o["ok"] ?? false)) return new Result(false, null, o["report"] as JsonObject, (string?)o["error"] ?? "unknown kernel error", log, sw.Elapsed);
            return new Result(true, (string?)o["step"], o["report"] as JsonObject, null, log, sw.Elapsed);
        }
        catch (Exception ex) { return new Result(false, null, null, "unreadable kernel result: " + ex.Message, log, sw.Elapsed); }
    }

    /// <summary>Imports STEP files back (kernel 'check'): one JSON line per file.</summary>
    public async Task<List<JsonObject>> CheckAsync(IEnumerable<string> files, CancellationToken cancel = default)
    {
        var o = new List<JsonObject>();
        if (!Ready) return o;
        using var p = new Process { StartInfo = Start(new[] { "check" }.Concat(files)) };
        p.Start(); p.StandardInput.Close();
        var outp = await p.StandardOutput.ReadToEndAsync(cancel); await p.WaitForExitAsync(cancel);
        foreach (var l in outp.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            if (l.TrimStart().StartsWith("{")) try { o.Add(JsonNode.Parse(l)!.AsObject()); } catch { }
        return o;
    }

    static string First(string s, int n) => string.Join(" / ", s.Split('\n', StringSplitOptions.RemoveEmptyEntries).Take(n).Select(x => x.Trim()));
}
