using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;

namespace HtmlAppHost;

/// <summary>
/// One-time copy of the saved project from the old random-port origins to the fixed one.
///
/// Before data version 2 the page was served on a new port at every launch, and the browser
/// keeps localStorage per origin (host + port). The data is still in the profile, just under
/// old origins. This reads those origins through the DevTools protocol (no navigation) and
/// copies the newest one that holds a project into the current origin, without overwriting
/// anything already there.
/// </summary>
internal static class StorageRescue
{
    public const string PendingFile = "storage-rescue-ports.txt";

    private static readonly string[] ProjectKeys = { "mtd.project.v1", "precisiondrive.project.v6" };

    /// <summary>Ports from app.log "start http://127.0.0.1:PORT/" lines, newest first.</summary>
    public static List<int> PortsFromLog()
    {
        var ports = new List<int>();
        foreach (var name in new[] { "app.log", "app.log.1" })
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
        return ports.Distinct().Take(50).ToList();
    }

    /// <summary>Returns a short description of what was copied, or null if nothing was done.</summary>
    public static async Task<string?> RunIfPendingAsync(CoreWebView2 core, int currentPort)
    {
        var pending = Path.Combine(AppPaths.Data, PendingFile);
        if (!File.Exists(pending)) return null;
        try
        {
            var ports = File.ReadAllText(pending).Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => int.TryParse(s.Trim(), out var p) ? p : 0).Where(p => p > 0 && p != currentPort).ToList();
            await core.CallDevToolsProtocolMethodAsync("DOMStorage.enable", "{}");

            var target = await ReadItems(core, currentPort);
            if (target.Keys.Any(k => ProjectKeys.Contains(k))) { File.Delete(pending); return null; }

            foreach (var port in ports)
            {
                var items = await ReadItems(core, port);
                if (!items.Keys.Any(k => ProjectKeys.Contains(k))) continue;
                var copied = 0;
                foreach (var (k, v) in items)
                {
                    if (target.ContainsKey(k)) continue;
                    var args = new JsonObject
                    {
                        ["storageId"] = StorageId(currentPort),
                        ["key"] = k,
                        ["value"] = v,
                    };
                    await core.CallDevToolsProtocolMethodAsync("DOMStorage.setDOMStorageItem", args.ToJsonString());
                    copied++;
                }
                File.Delete(pending);
                return $"restored the saved project from an earlier session (port {port}, {copied} item(s))";
            }
            File.Delete(pending);
            return null;
        }
        catch (Exception ex)
        {
            // Leave the marker so a later launch can try again; never block the app.
            return "storage rescue skipped: " + ex.Message;
        }
    }

    private static JsonObject StorageId(int port) => new()
    {
        ["securityOrigin"] = $"http://127.0.0.1:{port}",
        ["isLocalStorage"] = true,
    };

    private static async Task<Dictionary<string, string>> ReadItems(CoreWebView2 core, int port)
    {
        var res = new Dictionary<string, string>();
        var args = new JsonObject { ["storageId"] = StorageId(port) };
        var json = await core.CallDevToolsProtocolMethodAsync("DOMStorage.getDOMStorageItems", args.ToJsonString());
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("entries", out var entries)) return res;
        foreach (var e in entries.EnumerateArray())
        {
            if (e.GetArrayLength() < 2) continue;
            var k = e[0].GetString();
            var v = e[1].GetString();
            if (k != null && v != null) res[k] = v;
        }
        return res;
    }
}
