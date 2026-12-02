using System.Text;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace HtmlAppHost;

/// <summary>One-off self test: load the page, then ask the page itself what it sees.</summary>
internal sealed class WebViewSelfTest : Form
{
    private readonly WebView2 _w = new() { Dock = DockStyle.Fill };
    private string _html = string.Empty;
    private string? _saveTarget;
    private static readonly string _cadTarget = Path.Combine(AppPaths.Data, "cad-test.step");

    public WebViewSelfTest() { Size = new Size(900, 600); Controls.Add(_w); Load += async (_, _) => await Run(); }

    private async Task Run()
    {
        var folder = MainForm.EnsurePageFile() is var p ? Path.GetDirectoryName(p)! : "";
        var lines = new List<string>();
        CadKernel.LoadSettings();
        lines.Add("kernel: " + CadKernel.Describe());
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, folder);
            await _w.EnsureCoreWebView2Async(env);
            _html = File.ReadAllText(MainForm.EnsurePageFile(), Encoding.UTF8);
            var core = _w.CoreWebView2;
            core.WebMessageReceived += (_, e) =>
            {
                var msg = e.TryGetWebMessageAsString() ?? "";
                lines.Add("from page: " + msg.Substring(0, Math.Min(40, msg.Length)));
                if (msg.StartsWith("CADBUILD|", StringComparison.Ordinal))
                {
                    // the window would ask where to save; the test builds straight to a fixed path
                    lines.Add(MainForm.BuildCadJobForTest(msg.Substring("CADBUILD|".Length), _cadTarget));
                    core.PostWebMessageAsString("CADINFO|test build done");
                    return;
                }
                if (msg.StartsWith("CADINFO|", StringComparison.Ordinal))
                {
                    lines.Add("cad info: " + msg);
                    return;
                }
                if (msg.StartsWith("CADFAIL|", StringComparison.Ordinal))
                {
                    lines.Add("cad fail: " + msg);
                    return;
                }
                if (msg.StartsWith("SAVE|", StringComparison.Ordinal))
                {
                    if (_saveTarget == null) _saveTarget = Path.Combine(folder, msg.Substring(5));
                }
                if (msg.StartsWith("SAVE|", StringComparison.Ordinal) && _saveTarget != null)
                {
                    // the window would show a Save dialog here; in the test write to the target
                    lines.Add("posting target " + _saveTarget);
                    core.PostWebMessageAsString("SAVE_TARGET|" + _saveTarget);
                    lines.Add("posted");
                }
            };
            var server = new FileServer(folder);
            var baseUrl = server.Start();
            lines.Add("server " + baseUrl);
            core.NavigationCompleted += async (_, e) =>
            {
                lines.Add($"completed success={e.IsSuccess} status={e.WebErrorStatus}");
                try
                {
                    await Task.Delay(3000);
                    lines.Add("page: " + await core.ExecuteScriptAsync(
                        "JSON.stringify({step:typeof window.MTD_STEP,cadgear:typeof window.MTD_CADGEAR,host:!!(window.chrome&&window.chrome.webview)})"));
                    lines.Add("gear cards: " + await core.ExecuteScriptAsync(
                        "(()=>{const J=window.Journey;if(J&&J.go){J.go(3);}return JSON.stringify(window.MTD_CADGEAR?window.MTD_CADGEAR.debug():null);})()"));
                    await Task.Delay(4000);

                    // 1) the real gear job, straight through the kernel (no dialog)
                    lines.Add("cad job: " + await core.ExecuteScriptAsync(
                        "(()=>{try{const j=window.MTD_CADGEAR.gearPairJob();window.__cadJob=j;" +
                        "window.chrome.webview.postMessage('CADBUILD|'+JSON.stringify(j));" +
                        "return JSON.stringify(j);}catch(e){return 'ERR '+e.message;}})()"));
                    for (var i = 0; i < 40 && !File.Exists(_cadTarget); i++) await Task.Delay(500);
                    lines.Add("cad file: " + (File.Exists(_cadTarget)
                        ? new FileInfo(_cadTarget).Length + " bytes" : "missing"));

                    // 2) the button in the gear card does the same from the UI
                    lines.Add("button: " + await core.ExecuteScriptAsync(
                        "(function(){const c=document.getElementById('cadGearBuild');if(!c)return 'no card';" +
                        "const b=c;" +
                        "if(!b)return 'no button';b.click();return 'clicked';})()"));
                    for (var i = 0; i < 40 && !File.Exists(_cadTarget); i++) await Task.Delay(500);
                    lines.Add("button file: " + (File.Exists(_cadTarget)
                        ? new FileInfo(_cadTarget).Length + " bytes" : "missing"));
                }
                catch (Exception ex) { lines.Add("execute failed: " + ex.Message); }
                File.WriteAllLines(Path.Combine(folder, "selftest.txt"), lines);
                Close();
            };
            core.Navigate(baseUrl + "/app.html");
            var logPath = Path.Combine(folder, "requests.txt");
            var t = new System.Windows.Forms.Timer { Interval = 3000 };
            t.Tick += (_, _) => { t.Stop(); File.WriteAllLines(logPath, lines); };
            t.Start();
            await Task.Delay(25000);
        }
        catch (Exception ex)
        {
            lines.Add("exception: " + ex);
            try { File.WriteAllLines(Path.Combine(folder, "selftest.txt"), lines); } catch { }
            Close();
        }
    }
}
