using System.Net;
using System.Text;

namespace HtmlAppHost;

/// <summary>
/// A tiny local HTTPS server: serves the page folder to WebView2 over https://127.0.0.1:port.
/// No virtual hostnames, no file:// restrictions — localStorage, downloads and the
/// app's own "save project as HTML" all work exactly as in a browser.
/// </summary>
internal sealed class FileServer : IDisposable
{
    private readonly string _root;
    private System.Net.HttpListener _listener = new();
    private bool _running;
    private string _base = string.Empty;

    public FileServer(string root) { _root = Path.GetFullPath(root); }

    /// <summary>The port this install serves the page on. It must stay the same between
    /// launches: the browser keeps localStorage (the saved project) per host and port.</summary>
    public const int DefaultPort = 38517;

    public static int PreferredPort()
    {
        var file = Path.Combine(AppPaths.Data, "server-port.txt");
        try
        {
            if (File.Exists(file) && int.TryParse(File.ReadAllText(file).Trim(), out var p) && p is > 1024 and < 65536) return p;
            Directory.CreateDirectory(AppPaths.Data);
            File.WriteAllText(file, DefaultPort.ToString());
        }
        catch { }
        return DefaultPort;
    }

    public int Port { get; private set; }

    /// <summary>Start on the preferred port; only if it is taken, fall back to a random one
    /// (that session's changes then live under another origin, so it is logged).</summary>
    public string Start(int preferredPort = 0)
    {
        for (var attempt = 0; attempt < 21; attempt++)
        {
            var port = attempt == 0 && preferredPort > 0 ? preferredPort : new Random().Next(49152, 65000);
            if (attempt == 0 && preferredPort <= 0) continue;
            var prefix = $"http://127.0.0.1:{port}/";
            try
            {
                try { _listener.Close(); } catch { }
                _listener = new System.Net.HttpListener();
                _listener.Prefixes.Add(prefix);
                _listener.Start();
                _base = prefix.TrimEnd('/');
                Port = port;
                _running = true;
                _ = Task.Run(LoopAsync);
                return _base;
            }
            catch
            {
                // port busy — try another one
            }
        }
        throw new InvalidOperationException("Could not start the local page server.");
    }

    private async Task LoopAsync()
    {
        while (_running)
        {
            HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync(); }
            catch { return; }

            try
            {
                var rel = Uri.UnescapeDataString(ctx.Request.Url!.AbsolutePath).Trim('/');
                if (rel == StorageRescue.BlankPath)
                {
                    var blank = Encoding.UTF8.GetBytes("<!doctype html><title>.</title>");
                    ctx.Response.ContentType = "text/html; charset=utf-8";
                    ctx.Response.ContentLength64 = blank.Length;
                    await ctx.Response.OutputStream.WriteAsync(blank);
                    ctx.Response.OutputStream.Close();
                    continue;
                }
                if (rel.Length == 0) rel = "app.html";
                if (rel.Equals("app.html", StringComparison.OrdinalIgnoreCase) && !File.Exists(Path.Combine(_root, "app.html"))) rel = "index.html";
                var full = Path.GetFullPath(Path.Combine(_root, rel.Replace('/', Path.DirectorySeparatorChar)));
                if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
                {
                    // Unknown paths answer with the app page, never a 404 screen.
                    full = Path.Combine(_root, "app.html");
                    if (!File.Exists(full)) full = Path.Combine(_root, "index.html");
                    if (!File.Exists(full)) { ctx.Response.StatusCode = 404; ctx.Response.Close(); continue; }
                }
                var bytes = await File.ReadAllBytesAsync(full);
                ctx.Response.ContentType = ContentType(full);
                ctx.Response.Headers["Cache-Control"] = "no-store";
                ctx.Response.ContentLength64 = bytes.Length;
                await ctx.Response.OutputStream.WriteAsync(bytes);
                ctx.Response.OutputStream.Close();
            }
            catch
            {
                try { ctx.Response.StatusCode = 500; ctx.Response.Close(); } catch { }
            }
        }
    }

    private static string ContentType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".html" or ".htm" => "text/html; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".js" or ".mjs" => "text/javascript; charset=utf-8",
        ".json" => "application/json; charset=utf-8",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".svg" => "image/svg+xml",
        ".webp" => "image/webp",
        ".pdf" => "application/pdf",
        ".woff" => "font/woff",
        ".woff2" => "font/woff2",
        ".ttf" => "font/ttf",
        ".csv" => "text/csv; charset=utf-8",
        ".step" or ".stp" => "application/step",
        ".stl" => "model/stl",
        _ => "application/octet-stream",
    };

    public void Dispose()
    {
        _running = false;
        try { _listener.Stop(); _listener.Close(); } catch { }
    }
}
