using System.Diagnostics;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace HtmlAppHost;

/// <summary>
/// "--health-check": proves a freshly installed build works with the user's real data
/// before an update is committed. Exit 0 = healthy. The reason for a failure is written
/// to &lt;data&gt;\health.txt.
///   - data folder migrates to this build's format
///   - the page loads in WebView2 from the fixed origin and its scripts run
///   - the bundled CAD kernel starts and reports its version
/// </summary>
internal sealed class HealthCheck : Form
{
    private readonly WebView2 _w = new() { Dock = DockStyle.Fill };
    private readonly List<string> _lines = new();
    private int _code = 1;

    public static string ResultFile => Path.Combine(AppPaths.Data, "health.txt");

    public HealthCheck()
    {
        ShowInTaskbar = false;
        Opacity = 0;
        StartPosition = FormStartPosition.Manual;
        Location = new Point(-32000, -32000);
        Size = new Size(800, 600);
        Controls.Add(_w);
        Shown += async (_, _) =>
        {
            try { _code = await RunAsync(); }
            catch (Exception ex) { _lines.Add("FAIL " + ex.Message); _code = 1; }
            try { File.WriteAllLines(ResultFile, _lines.Prepend($"version {AppPaths.CurrentVersionText} exit {_code}")); } catch { }
            Environment.ExitCode = _code;
            Close();
        };
    }

    private async Task<int> RunAsync()
    {
        if (Environment.GetEnvironmentVariable("MTD_SIMULATE_BAD_UPDATE") == "1")
        {
            _lines.Add("FAIL simulated bad build (MTD_SIMULATE_BAD_UPDATE=1)");
            return 7;
        }

        DataGuard.EnsureCurrent();
        _lines.Add($"ok data version {DataGuard.ReadDataVersion()}");

        // kernel
        CadKernel.LoadSettings();
        if (CadKernel.BundledExe != null)
        {
            var v = CadKernel.KernelVersion(TimeSpan.FromSeconds(90));
            if (v == null || !v.Contains("cadquery")) { _lines.Add("FAIL kernel did not answer: " + v); return 3; }
            _lines.Add("ok kernel " + v.Trim());
        }
        else _lines.Add("skip kernel (no bundled kernel in this build)");

        // page
        var page = MainForm.EnsurePageFile();
        var env = await CoreWebView2Environment.CreateAsync(null, AppPaths.Data);
        await _w.EnsureCoreWebView2Async(env);
        using var server = new FileServer(AppPaths.Data);
        var url = server.Start(FileServer.PreferredPort()) + "/app.html";
        var done = new TaskCompletionSource<bool>();
        _w.CoreWebView2.NavigationCompleted += (_, e) => done.TrySetResult(e.IsSuccess);
        _w.CoreWebView2.Navigate(url);
        var finished = await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(60)));
        if (finished != done.Task || !done.Task.Result) { _lines.Add("FAIL page did not load from " + url); return 4; }

        string probe = "";
        for (var i = 0; i < 30; i++)
        {
            await Task.Delay(1000);
            probe = await _w.CoreWebView2.ExecuteScriptAsync(
                "JSON.stringify({cad:typeof window.MTD_CADGEAR,step:typeof window.MTD_STEP,title:document.title})");
            if (probe.Contains("\\\"cad\\\":\\\"object\\\"")) break;
        }
        if (!probe.Contains("\\\"cad\\\":\\\"object\\\"")) { _lines.Add("FAIL page scripts did not start: " + probe); return 5; }
        _lines.Add("ok page " + probe);
        _lines.Add("PASS");
        return 0;
    }

    /// <summary>Run another installed exe in health-check mode; true if it reports healthy.</summary>
    public static (bool ok, string why) RunExternal(string exe, TimeSpan timeout)
    {
        try
        {
            if (!File.Exists(exe)) return (false, "the new program file is missing");
            try { File.Delete(ResultFile); } catch { }
            var psi = new ProcessStartInfo(exe, "--health-check") { UseShellExecute = false };
            psi.Environment["MTD_NO_UPDATE"] = "1";
            using var p = Process.Start(psi)!;
            if (!p.WaitForExit((int)timeout.TotalMilliseconds))
            {
                try { p.Kill(true); } catch { }
                return (false, "the new version did not start in time");
            }
            var detail = File.Exists(ResultFile) ? string.Join(" | ", File.ReadAllLines(ResultFile)) : "no health report";
            Updater.Log("update: health check: " + detail);
            return p.ExitCode == 0 ? (true, "") : (false, "health check failed: " +
                (File.Exists(ResultFile) ? File.ReadAllLines(ResultFile).FirstOrDefault(l => l.StartsWith("FAIL")) ?? detail : detail));
        }
        catch (Exception ex) { return (false, "the new version could not start: " + ex.Message); }
    }
}
