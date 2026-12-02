using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HtmlAppHost;

/// <summary>
/// The CAD kernel bridge: runs <c>cq/step_service.py</c> (CadQuery / OpenCascade) with
/// this app's own Python and returns the STEP file it wrote.
///
/// Why a separate process: OpenCascade is a native kernel. Keeping it out of the UI
/// process means a heavy gear (400 teeth) can never freeze the window, and a kernel
/// crash is reported as a message instead of taking the app down.
/// </summary>
internal static class CadKernel
{
    /// <summary>The folder holding step_service.py (set from the menu: CAD → Set folder).</summary>
    public static string? Folder { get; set; }

    public static string ProfileFolder => AppPaths.Data;

    /// <summary>The frozen kernel the installer puts beside the app (kernel\mtd-kernel.exe):
    /// CadQuery + OpenCascade + Python in one folder, so users need no Python install.
    /// MTD_KERNEL=python forces the Python scripts instead (development).</summary>
    public static string? BundledExe
    {
        get
        {
            if (Environment.GetEnvironmentVariable("MTD_KERNEL") == "python") return null;
            var p = Path.Combine(AppContext.BaseDirectory, "kernel", "mtd-kernel.exe");
            return File.Exists(p) ? p : null;
        }
    }

    /// <summary>Run "mtd-kernel.exe version"; returns its JSON line or null.</summary>
    public static string? KernelVersion(TimeSpan timeout)
    {
        var exe = BundledExe;
        if (exe == null) return null;
        try
        {
            var psi = new ProcessStartInfo(exe, "version")
            {
                RedirectStandardOutput = true, RedirectStandardError = true,
                UseShellExecute = false, CreateNoWindow = true,
            };
            using var p = Process.Start(psi)!;
            var o = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit((int)timeout.TotalMilliseconds)) { try { p.Kill(true); } catch { } return null; }
            return o.Result;
        }
        catch (Exception ex) { return "error: " + ex.Message; }
    }

    private static string SettingsFile => Path.Combine(ProfileFolder, "cadkernel.txt");

    public static void LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsFile))
            {
                var line = File.ReadAllText(SettingsFile).Trim();
                if (line.Length > 0 && File.Exists(Path.Combine(line, "step_service.py"))) Folder = line;
            }
        }
        catch { /* ignore a broken settings file */ }
        if (Folder != null) return;
        var found = Discover();
        if (found != null) { Folder = found; TrySave(found); }
    }

    public static void TrySave(string folder)
    {
        try
        {
            Directory.CreateDirectory(ProfileFolder);
            File.WriteAllText(SettingsFile, folder);
        }
        catch { /* ignore */ }
    }

    /// <summary>Look for the cq folder beside the exe, in the user's projects, and on the desktop.</summary>
    private static string? Discover()
    {
        var roots = new List<string>();
        var exeDir = AppContext.BaseDirectory;
        roots.Add(exeDir);
        roots.Add(Path.Combine(exeDir, ".."));
        roots.Add(Path.Combine(exeDir, "..", ".."));
        roots.Add(Path.Combine(exeDir, "..", "..", ".."));
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        roots.Add(Path.Combine(home, "Desktop", "AI Projects", "MechanicalTransmissionDesigner"));
        roots.Add(Path.Combine(home, "Desktop", "MechanicalTransmissionDesigner"));
        roots.Add(Path.Combine(home, "Documents", "MechanicalTransmissionDesigner"));

        foreach (var r in roots)
        {
            try
            {
                var cq = Path.GetFullPath(Path.Combine(r, "cq"));
                if (File.Exists(Path.Combine(cq, "step_service.py"))) return cq;
            }
            catch { /* bad path */ }
        }
        return null;
    }

    public static bool Ready => BundledExe != null || (Folder != null && File.Exists(Path.Combine(Folder, "step_service.py")));

    public static string Describe()
        => BundledExe != null ? "built-in kernel (" + Path.GetDirectoryName(BundledExe) + ")"
         : Ready ? Folder! : "not set (CAD → Set CAD kernel folder…)";

    /// <summary>The interpreter: this app's bundled Python first, then whatever is on PATH.</summary>
    private static string Python()
    {
        var candidates = new List<string>();
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        // AbacusAI Bot's own Python 3 (what built and tested this kernel), then a normal install.
        candidates.Add(Path.Combine(home, ".abacusai-bot", "shell-python", "Scripts", "python.exe"));
        candidates.Add(Path.Combine(home, ".abacusai-bot", "shell-python", "python.exe"));
        candidates.Add(Path.Combine(local, "AbacusAI", "python", "python.exe"));
        candidates.Add(Path.Combine(local, "abacusai-bot", "python", "python.exe"));
        candidates.Add(Path.Combine(local, "Programs", "Python", "Python313", "python.exe"));
        candidates.Add(Path.Combine(local, "Programs", "Python", "Python312", "python.exe"));
        candidates.Add(Path.Combine(roaming, "Python", "Python313", "python.exe"));
        candidates.Add("python");

        foreach (var c in candidates)
        {
            try
            {
                if (c.Contains(Path.DirectorySeparatorChar) && !File.Exists(c)) continue;
                var psi = new ProcessStartInfo(c)
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                psi.ArgumentList.Add("-c");
                psi.ArgumentList.Add("import cadquery");
                using var p = Process.Start(psi);
                if (p == null) continue;
                p.StandardOutput.ReadToEnd();
                p.WaitForExit(30000);
                if (p.HasExited && p.ExitCode == 0) return c;
            }
            catch { /* try the next one */ }
        }
        return "python";
    }

    public sealed record Result(bool Ok, string? StepPath, JsonObject? Report, string? Error, string Log);

    /// <summary>Build one gear job (the page's JSON payload) and return the STEP path.</summary>
    public static Result Build(string jobJson, string outDir, CancellationToken cancel)
    {
        if (!Ready) return new Result(false, null, null, "CAD kernel folder not set", "");

        JsonObject job;
        try { job = JsonNode.Parse(jobJson) as JsonObject ?? new JsonObject(); }
        catch (Exception ex) { return new Result(false, null, null, "bad job: " + ex.Message, ""); }

        Directory.CreateDirectory(outDir);
        job["outDir"] = outDir;

        var bundled = BundledExe;
        var psi = new ProcessStartInfo(bundled ?? Python())
        {
            WorkingDirectory = bundled != null ? Path.GetDirectoryName(bundled)! : Folder!,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        if (bundled == null) psi.ArgumentList.Add(Path.Combine(Folder!, "step_service.py"));
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PYTHONUTF8"] = "1";

        using var p = new Process { StartInfo = psi };
        var log = new StringBuilder();
        var stderr = new StringBuilder();
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) stderr.AppendLine(e.Data); };
        p.Start();
        p.BeginErrorReadLine();
        try
        {
            p.StandardInput.Write(job.ToJsonString());
            p.StandardInput.Close();
        }
        catch { /* the process may already have exited */ }

        var stdout = p.StandardOutput.ReadToEnd();
        var finished = p.WaitForExit(10 * 60 * 1000);
        if (!finished)
        {
            try { p.Kill(true); } catch { }
            return new Result(false, null, null, "the kernel took longer than 10 minutes and was stopped", log.ToString());
        }

        log.Append(stdout);
        if (stderr.Length > 0) log.Append(stderr);
        var line = stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .LastOrDefault(l => l.TrimStart().StartsWith("{"));
        if (line == null)
            return new Result(false, null, null, "the kernel printed no result" +
                (stderr.Length > 0 ? ": " + FirstLines(stderr.ToString(), 3) : ""), log.ToString());
        try
        {
            var obj = JsonNode.Parse(line) as JsonObject;
            if (obj == null) return new Result(false, null, null, "unreadable kernel result", log.ToString());
            var ok = obj["ok"]?.GetValue<bool>() ?? false;
            if (!ok)
                return new Result(false, null, null, obj["error"]?.GetValue<string>() ?? "unknown error", log.ToString());
            return new Result(true, obj["step"]?.GetValue<string>(), obj["report"] as JsonObject, null, log.ToString());
        }
        catch (Exception ex)
        {
            return new Result(false, null, null, "unreadable kernel result: " + ex.Message, log.ToString());
        }
    }

    /// <summary>Run one of the kernel folder's Python tools (e.g. check_step.py) with the
    /// kernel's own interpreter, in its own process, and return what it printed.</summary>
    public static string RunTool(string script, IEnumerable<string> args, int timeoutMs = 10 * 60 * 1000)
    {
        if (!Ready) return "CAD kernel folder not set";
        var bundled = BundledExe;
        var psi = new ProcessStartInfo(bundled ?? Python())
        {
            WorkingDirectory = bundled != null ? Path.GetDirectoryName(bundled)! : Folder!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        if (bundled != null)
        {
            // the frozen kernel knows one tool: "check" (check_step.py)
            if (!script.StartsWith("check_step", StringComparison.OrdinalIgnoreCase)) return "tool not in the built-in kernel: " + script;
            psi.ArgumentList.Add("check");
        }
        else psi.ArgumentList.Add(Path.Combine(Folder!, script));
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        using var p = Process.Start(psi);
        if (p == null) return "could not start Python";
        var err = new StringBuilder();
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) err.AppendLine(e.Data); };
        p.BeginErrorReadLine();
        var output = p.StandardOutput.ReadToEnd();
        if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { } return output + "\n(timed out)"; }
        return output + (err.Length > 0 && output.Trim().Length == 0 ? FirstLines(err.ToString(), 4) : "");
    }

    private static string FirstLines(string s, int n)
    {
        var lines = s.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(" / ", lines.Take(n).Select(l => l.Trim()));
    }
}
