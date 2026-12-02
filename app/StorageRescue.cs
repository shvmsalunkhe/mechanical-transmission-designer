using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;

namespace HtmlAppHost;

/// <summary>
/// One-time copy of the saved project from the old random-port origins to the fixed one.
///
/// Before data version 2 the page was served on a new port at every launch, and the browser
/// keeps localStorage per origin (host + port). The data is still in the profile, just under
/// old origins. This briefly serves a blank page on each old port (newest first), reads that
/// origin's localStorage, and copies the newest one that holds a project into the fixed
/// origin, without overwriting anything already there.
/// </summary>
internal static class StorageRescue
{
    public const string PendingFile = "storage-rescue-ports.txt";
    public const string BlankPath = "__blank";

    public static bool Pending => File.Exists(Path.Combine(AppPaths.Data, PendingFile));

    private static readonly string[] ProjectKeys = { "mtd.project.v1", "precisiondrive.project.v6" };

    /// <summary>Ports from app.log "start http://127.0.0.1:PORT/" lines, newest first.</summary>
    public static List<int> PortsFromLog()
    {
        var ports = new List<int>();
        foreach (var name in new[] { "app.log.1", "app.log" })
        {
            var log = Path.Combine(AppPaths.Data, name);
            if (!File.Exists(log)) continue;
            try
            {
                using var fs = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var r = new StreamReader(fs);
                string? line;
                while ((line = r.ReadLine()) != null)
                {
                    var m = Regex.Match(line, @"start http://127\.0\.0\.1:(\d+)/");
                    if (m.Success && int.TryParse(m.Groups[1].Value, out var p)) ports.Add(p);
                }
            }
            catch { }
        }
        ports.Reverse();
        return ports.Distinct().Take(12).ToList();
    }

    /// <summary>Returns a short description of what happened, or null if nothing was done.
    /// Call before the app page is opened; leaves the view on a blank page.</summary>
    public static async Task<string?> RunIfPendingAsync(CoreWebView2 core, string root, int currentPort)
    {
        var pending = Path.Combine(AppPaths.Data, PendingFile);
        if (!File.Exists(pending)) return null;
        try
        {
            var ports = File.ReadAllText(pending).Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => int.TryParse(s.Trim(), out var p) ? p : 0).Where(p => p > 0 && p != currentPort).ToList();

            var target = await ReadAsync(core, $"http://127.0.0.1:{currentPort}");
            if (target == null) return "storage rescue skipped: the page server did not answer";
            if (target.Keys.Any(k => ProjectKeys.Contains(k))) { File.Delete(pending); return null; }

            foreach (var port in ports)
            {
                Dictionary<string, string>? items;
                using (var old = new FileServer(root))
                {
                    try { if (old.Start(port) == "" || old.Port != port) continue; }
                    catch { continue; }
                    items = await ReadAsync(core, $"http://127.0.0.1:{port}");
                }
                if (items == null || !items.Keys.Any(k => ProjectKeys.Contains(k))) continue;

                var copy = items.Where(kv => !target.ContainsKey(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
                if (!await NavigateAsync(core, $"http://127.0.0.1:{currentPort}/{BlankPath}"))
                    return "storage rescue skipped: could not open the current origin";
                var js = "(()=>{const d=" + JsonSerializer.Serialize(copy) +
                         ";for(const k in d){if(localStorage.getItem(k)===null)localStorage.setItem(k,d[k]);}return Object.keys(d).length;})()";
                var n = await core.ExecuteScriptAsync(js);
                File.Delete(pending);
                return $"restored the saved project from an earlier session (port {port}, {n} item(s))";
            }
            File.Delete(pending);
            return "storage rescue: no earlier saved project found";
        }
        catch (Exception ex)
        {
            // Leave the marker so a later launch can try again; never block the app.
            return "storage rescue skipped: " + ex.Message;
        }
    }

    private static async Task<Dictionary<string, string>?> ReadAsync(CoreWebView2 core, string origin)
    {
        if (!await NavigateAsync(core, origin + "/" + BlankPath)) return null;
        var json = await core.ExecuteScriptAsync(
            "JSON.stringify(Object.fromEntries(Object.keys(localStorage).map(k=>[k,localStorage.getItem(k)])))");
        var inner = JsonSerializer.Deserialize<string>(json);   // ExecuteScript returns a JSON-encoded string
        return inner == null ? new() : JsonSerializer.Deserialize<Dictionary<string, string>>(inner) ?? new();
    }

    private static async Task<bool> NavigateAsync(CoreWebView2 core, string url)
    {
        var tcs = new TaskCompletionSource<bool>();
        void Done(object? s, CoreWebView2NavigationCompletedEventArgs a) => tcs.TrySetResult(a.IsSuccess);
        core.NavigationCompleted += Done;
        try
        {
            core.Navigate(url);
            var t = await Task.WhenAny(tcs.Task, Task.Delay(10000));
            return t == tcs.Task && tcs.Task.Result;
        }
        finally { core.NavigationCompleted -= Done; }
    }
}
