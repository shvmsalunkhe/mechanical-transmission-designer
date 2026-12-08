using System.Diagnostics;
using System.Reflection;
using System.Text;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace HtmlAppHost;

/// <summary>
/// A desktop window around a single-file HTML application.
/// The page is served to WebView2 from an in-memory virtual host (app.local),
/// so localStorage, IndexedDB and normal relative links behave exactly as they
/// do in a browser, and the page keeps its saved data between launches.
/// </summary>
internal sealed class MainForm : Form
{
    private const string VirtualHost = "app.local";
    private const string StartUrl = $"https://{VirtualHost}/index.html";
    private const string ResourceName = "app.html";

    private readonly WebView2 _webView = new() { Dock = DockStyle.Fill };
    private readonly ToolStripStatusLabel _status = new("Starting…");
    private readonly ToolStripStatusLabel _zoom = new(string.Empty);
    private readonly string _userDataFolder;
    private static readonly string ProfileFolder = AppPaths.Data;
    private static readonly string PageFile = Path.Combine(ProfileFolder, "app.html");

    /// <summary>Writes the embedded page to the profile folder (always, on every start).</summary>
    public static string EnsurePageFile()
    {
        Directory.CreateDirectory(ProfileFolder);
        var html = ReadEmbeddedHtml();
        File.WriteAllText(PageFile, html, new UTF8Encoding(false));
        return PageFile;
    }
    private string _title;
    private string _html = string.Empty;
    private string _pagePath = string.Empty;
    private FileServer? _server;
    private string? _pendingSave;
    private string _startUrl = string.Empty;
    private bool _firstLoadDone;

    public MainForm()
    {
        _title = "Mechanical Transmission Designer";
        Text = _title;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(900, 600);
        Size = new Size(1440, 900);
        BackColor = Color.FromArgb(18, 20, 24);
        Icon = LoadAppIcon();
        DoubleBuffered = true;

        _userDataFolder = ProfileFolder;

        BuildStatusStrip();
        BuildUpdateBar();
        Controls.Add(_webView);
        _webView.BringToFront();   // docked last, so it fills what the bars leave

        Load += async (_, _) => await InitialiseAsync();
        FormClosing += OnFormClosing;
    }

    // ---------------------------------------------------------------- chrome

    private void BuildStatusStrip()
    {
        var strip = new StatusStrip
        {
            BackColor = Color.FromArgb(26, 29, 34),
            ForeColor = Color.FromArgb(200, 205, 212),
            SizingGrip = false,
            RenderMode = ToolStripRenderMode.System,
        };

        _status.Spring = false;
        _status.TextAlign = ContentAlignment.MiddleLeft;

        var spring = new ToolStripStatusLabel { Spring = true, Text = string.Empty };
        _zoom.BorderSides = ToolStripStatusLabelBorderSides.Left;
        _zoom.Text = "100%";
        _zoom.ForeColor = Color.FromArgb(150, 158, 168);

        strip.Items.Add(_status);
        strip.Items.Add(spring);
        strip.Items.Add(_zoom);
        Controls.Add(strip);
    }

    private readonly Panel _updateBar = new()
    {
        Dock = DockStyle.Top, Height = 40, Visible = false, BackColor = Color.FromArgb(242, 140, 40),
    };
    private readonly Label _updateText = new()
    {
        Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(12, 0, 0, 0),
        ForeColor = Color.FromArgb(18, 20, 24), Font = new Font("Segoe UI Semibold", 10f), AutoEllipsis = true,
    };
    private readonly ProgressBar _updateProgress = new() { Dock = DockStyle.Right, Width = 220 };
    private readonly Button _updateButton = new()
    {
        Dock = DockStyle.Right, Width = 130, Text = "Install now", FlatStyle = FlatStyle.System,
    };

    private void BuildUpdateBar()
    {
        _updateButton.Click += (_, _) => { if (_readyUpdate != null) OfferInstall(_readyUpdate); };
        _updateBar.Padding = new Padding(0, 6, 10, 6);
        _updateBar.Controls.Add(_updateText);
        _updateBar.Controls.Add(_updateProgress);
        _updateBar.Controls.Add(_updateButton);
        Controls.Add(_updateBar);
    }

    /// <summary>percent: 0-100 shows the progress bar; null hides it.</summary>
    private void ShowUpdateBar(string text, int? percent = null, bool canInstall = false)
    {
        if (IsDisposed) return;
        _updateText.Text = text;
        _updateProgress.Visible = percent != null;
        if (percent != null) _updateProgress.Value = Math.Clamp(percent.Value, 0, 100);
        _updateButton.Visible = canInstall;
        _updateBar.Visible = true;
    }

    private static Icon? LoadAppIcon()
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            using var s = asm.GetManifestResourceStream("app.ico");
            return s is null ? null : new Icon(s);
        }
        catch
        {
            return null;
        }
    }

    private static string ReadEmbeddedHtml()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{ResourceName}' is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    // ------------------------------------------------------------ startup

    private async Task InitialiseAsync()
    {
        try
        {
            Directory.CreateDirectory(_userDataFolder);

            _status.Text = "Loading engine…";
            var env = await CoreWebView2Environment.CreateAsync(null, _userDataFolder);
            await _webView.EnsureCoreWebView2Async(env);

            _html = ReadEmbeddedHtml();
            _pagePath = EnsurePageFile();   // a real file on disk: no "File not found"
            _title = ReadTitle(_html) ?? _title;
            Text = _title;

            var core = _webView.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = true;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = true;
            core.Settings.IsZoomControlEnabled = true;
            core.Settings.IsSwipeNavigationEnabled = false;

            // Serve the page from a private https:// virtual host backed by the profile folder
            // (also as an in-memory fallback in case the file could not be written).

            core.NewWindowRequested += OnNewWindowRequested;
            core.DownloadStarting += OnDownloadStarting;
            core.WebMessageReceived += (_, e) =>
            {
                var msg = e.TryGetWebMessageAsString();
                if (msg == null) return;

                if (msg.StartsWith("SAVE|", StringComparison.Ordinal))
                {
                    var name = msg.Substring(5);
                    if (string.IsNullOrWhiteSpace(name)) return;
                    Invoke(() => ShowSaveDialog(name));
                    return;
                }

                if (msg.StartsWith("CADBUILD|", StringComparison.Ordinal))
                {
                    var job = msg.Substring("CADBUILD|".Length);
                    // CADBUILD|jobId|json → the page waits for the STEP itself (STEP buttons)
                    // CADBUILD|json        → ask where to save, then write it (Real gear solids)
                    var bar = job.IndexOf('|');
                    var head = bar > 0 ? job.Substring(0, bar) : "";
                    if (head.Length > 0 && head.Length < 40 && head[0] == 'j' && !head.Contains('{'))
                    {
                        var id = head;
                        var body = job.Substring(bar + 1);
                        Log("cad job " + id + " (" + body.Length + " chars)");
                        _ = Task.Run(() => RunCadForPage(id, body));
                        return;
                    }
                    Log("cad message received (" + job.Length + " chars)");
                    try
                    {
                        BeginInvoke(new Action(() => StartCadJob(job)));
                    }
                    catch (Exception ex)
                    {
                        Log("cad dispatch failed: " + ex.Message);
                    }
                    return;
                }

                if (msg.StartsWith("SAVE_DATA|", StringComparison.Ordinal) && _pendingSave != null)
                {
                    var target = _pendingSave;
                    _pendingSave = null;
                    var b64 = msg.Substring("SAVE_DATA|".Length);
                    try
                    {
                        var bytes = Convert.FromBase64String(b64);
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        File.WriteAllBytes(target, bytes);
                        _status.Text = $"Saved {Path.GetFileName(target)} ({bytes.Length / 1024:N0} KB)";
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(this, "Could not save the file: " + ex.Message, "Export",
                            MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    return;
                }
            };
            core.PermissionRequested += OnPermissionRequested;
            core.DocumentTitleChanged += (_, _) =>
            {
                var newTitle = core.DocumentTitle;
                Invoke(() =>
                {
                    if (string.IsNullOrWhiteSpace(newTitle) || newTitle == VirtualHost) return;
                    Text = newTitle;
                });
            };

            core.ProcessFailed += OnProcessFailed;
            core.NavigationStarting += (_, e) => Log("navigate " + e.Uri);
            core.WebMessageReceived += (_, e) =>
            {
                try { Log("page: " + e.TryGetWebMessageAsString()); } catch { }
            };
            core.NavigationCompleted += OnNavigationCompleted;
            core.ProcessFailed += OnProcessFailed;

            BuildMenu(core);
            CleanCadOut();
            CadKernel.LoadSettings();
            if (!CadKernel.Ready) Log("cad kernel: folder not found — set it from the CAD menu");
            else Log("cad kernel: " + CadKernel.Describe());

            _status.Text = "Ready";
            Text = _title;
            // Load from real files (a local web server over https) — never from a virtual host,
            // whose name could collide with an existing DNS entry and fail to resolve.
            _server?.Dispose();
            _server = new FileServer(_userDataFolder);
            var preferred = FileServer.PreferredPort();
            var url = _server.Start(preferred) + "/app.html";
            if (_server.Port != preferred)
                Log($"port {preferred} is in use by another program; this session's changes are kept under port {_server.Port}");
            string? rescued = null;
            if (StorageRescue.Pending)
                rescued = await StorageRescue.RunIfPendingAsync(core, _userDataFolder, _server.Port);
            if (rescued != null) Log(rescued);
            _startUrl = url;
            core.Navigate(url);
            Log("start " + url);
        }
        catch (Exception ex)
        {
            ShowStartupError(ex);
        }
    }

    private static string? ReadTitle(string html)
    {
        var m = System.Text.RegularExpressions.Regex.Match(
            html, @"<title[^>]*>(.*?)</title>", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var t = m.Success ? System.Net.WebUtility.HtmlDecode(m.Groups[1].Value).Trim() : null;
        return string.IsNullOrWhiteSpace(t) ? null : t;
    }

    private void ShowStartupError(Exception ex)
    {
        var missingRuntime = ex is WebView2RuntimeNotFoundException;
        var message = missingRuntime
            ? "This app needs the Microsoft Edge WebView2 runtime, which is not installed on this PC.\n\n" +
              "Install it once (free, from Microsoft) and start the app again:\n" +
              "https://go.microsoft.com/fwlink/p/?LinkId=2124703"
            : "The app could not start.\n\n" + ex.Message;

        _status.Text = "Failed to start";
        var result = MessageBox.Show(this, message, _title, MessageBoxButtons.RetryCancel,
            missingRuntime ? MessageBoxIcon.Warning : MessageBoxIcon.Error);

        if (result == DialogResult.Retry)
            _ = InitialiseAsync();
        else
            Close();
    }

    // ------------------------------------------------------------ serving

    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        try
        {
            var core = _webView.CoreWebView2;
            Log("resource " + e.Request.Uri);
            var fileName = "index.html";
            try { fileName = Path.GetFileName(new Uri(e.Request.Uri).AbsolutePath); } catch { }
            if (string.IsNullOrEmpty(fileName)) fileName = "index.html";

            // The page itself: always answered from memory, so it can never be "not found".
            if (fileName.Equals("index.html", StringComparison.OrdinalIgnoreCase) ||
                fileName.Equals("app.html", StringComparison.OrdinalIgnoreCase))
            {
                _html = string.IsNullOrEmpty(_html) ? ReadEmbeddedHtml() : _html;
                e.Response = core.Environment.CreateWebResourceResponse(
                    new MemoryStream(Encoding.UTF8.GetBytes(_html)),
                    200, "OK", "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
                return;
            }

            // Anything else the page asks for: serve it from the profile folder.
            var local = Path.GetFullPath(Path.Combine(_userDataFolder, fileName));
            var root = Path.GetFullPath(_userDataFolder) + Path.DirectorySeparatorChar;
            if (local.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(local))
            {
                e.Response = core.Environment.CreateWebResourceResponse(
                    new MemoryStream(File.ReadAllBytes(local)),
                    200, "OK", $"Content-Type: {ContentTypeFor(local)}\r\nCache-Control: no-cache");
                return;
            }

            // Unknown sub-resources are answered empty — never with an error page.
            e.Response = core.Environment.CreateWebResourceResponse(
                new MemoryStream(Array.Empty<byte>()), 200, "OK", $"Content-Type: {ContentTypeFor(fileName)}");
        }
        catch (Exception ex)
        {
            Log("resource failed: " + ex.Message);
        }
    }

    private void Log(string message)
    {
        try
        {
            AppPaths.AppendLog(Path.Combine(_userDataFolder, "app.log"), message);
        }
        catch { /* logging must never break the app */ }
    }

    private static string ContentTypeFor(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".svg" => "image/svg+xml",
            ".webp" => "image/webp",
            ".css" => "text/css",
            ".js" or ".mjs" => "text/javascript",
            ".json" => "application/json",
            ".pdf" => "application/pdf",
            ".woff" => "font/woff",
            ".woff2" => "font/woff2",
            ".ttf" => "font/ttf",
            ".csv" => "text/csv",
            _ => "application/octet-stream",
        };

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (_startUrl.Length == 0) return;   // the blank page used before the app page loads
        if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
        {
            _status.Text = $"Could not load the page ({e.WebErrorStatus}) — {_webView.Source}";
            Log($"navigation failed {e.WebErrorStatus} at {_webView.Source}");
            return;
        }

        _status.Text = "Ready";
        _zoom.Text = $"{_webView.ZoomFactor * 100:0}%";

        if (!_firstLoadDone)
        {
            _firstLoadDone = true;
            _webView.Focus();
            ShowUpdateOutcome();
            _ = AutoUpdateAsync();
            try
            {
                _webView.CoreWebView2.ExecuteScriptAsync(
                    "window.addEventListener('error',function(ev){" +
                    "try{window.chrome.webview.postMessage('JS ERROR '+ev.message+' @ '+(ev.filename||'')+':'+(ev.lineno||0));}catch(e){}" +
                    "});'ok'");
            }
            catch { }
        }
    }

    // ------------------------------------------------------------ behaviour

    private void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        // The app never needs a second window: links to the web open in the default browser.
        e.Handled = true;
        OpenExternal(e.Uri);
    }

    private static void OpenExternal(string url)
    {
        try
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeMailto))
            {
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            }
        }
        catch
        {
            // A blocked or malformed link is simply ignored.
        }
    }

    private void OnDownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs e)
    {
        // CSV / BOM exports go to the normal Downloads folder, then open the folder's file.
        var downloads = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        try
        {
            Directory.CreateDirectory(downloads);
            var name = Path.GetFileName(e.ResultFilePath);
            if (string.IsNullOrWhiteSpace(name)) name = "export.csv";
            e.ResultFilePath = UniquePath(downloads, name);
            e.Handled = true;

            var target = e.ResultFilePath;
            e.DownloadOperation.StateChanged += (_, _) =>
            {
                if (e.DownloadOperation.State == CoreWebView2DownloadState.Completed)
                    Invoke(() => _status.Text = $"Saved {Path.GetFileName(target)} to Downloads");
            };
            _status.Text = $"Saving {Path.GetFileName(target)}…";
        }
        catch
        {
            // Fall back to WebView2's own download handling.
            e.Handled = false;
        }
    }

    /// <summary>
    /// Save-as dialog for exported files. The page asks for it through
    /// window.chrome.webview.postMessage('SAVE|name.ext'), which always works
    /// (an &lt;a download&gt; click is unreliable inside an embedded browser).
    /// </summary>
    private void ShowSaveDialog(string suggestedName)
    {
        using var dlg = new SaveFileDialog
        {
            FileName = suggestedName,
            Filter = suggestedName.EndsWith(".step", StringComparison.OrdinalIgnoreCase)
                ? "STEP model (*.step)|*.step|All files (*.*)|*.*"
                : "All files (*.*)|*.*",
            OverwritePrompt = true,
            AddExtension = true,
        };
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (Directory.Exists(dir)) dlg.InitialDirectory = dir;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            // Ask the page for the file content; it answers with SAVE_DATA|base64.
            _pendingSave = dlg.FileName;
            _webView.CoreWebView2.PostWebMessageAsString("SAVE_TARGET|" + dlg.FileName);
            _status.Text = "Saving " + Path.GetFileName(dlg.FileName) + "…";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not save the file: " + ex.Message, "Export",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    // ------------------------------------------------------------ CAD kernel (OpenCascade)

    /// <summary>
    /// The page asked for a real gear solid. Run the CadQuery job off the UI thread,
    /// then ask for a place to save it and hand the bytes back to the page, which saves
    /// them through the same message channel as every other export.
    /// </summary>
    private async void StartCadJob(string jobJson)
    {
        Log("cad job start, kernel=" + CadKernel.Describe());
        if (!CadKernel.Ready)
        {
            Log("cad: kernel not ready");
            MessageBox.Show(this,
                "The CAD kernel (CadQuery / OpenCascade) is not set up yet.\n\n" +
                "Use the CAD menu → \"Set CAD kernel folder…\" and pick the folder that " +
                "holds step_service.py (normally MechanicalTransmissionDesigner\\cq).",
                "Real STEP", MessageBoxButtons.OK, MessageBoxIcon.Information);
            _webView.CoreWebView2.PostWebMessageAsString("CADFAIL|CAD kernel folder not set (CAD menu)");
            return;
        }

        string name = "gear";
        try
        {
            var n = System.Text.Json.Nodes.JsonNode.Parse(jobJson)?["name"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(n)) name = SafeFileName(n!);
        }
        catch { /* keep the default name */ }

        // Where it goes: the test file, or a Save dialog. Nothing is built before this,
        // so a cancelled dialog costs no kernel time.
        string target;
        if (Environment.GetEnvironmentVariable("MTD_CADSELFTEST") == "1")
        {
            target = Path.Combine(ProfileFolder, "cad-test.step");
        }
        else
        {
            using var dlg = new SaveFileDialog
            {
                FileName = name + ".step",
                Filter = "STEP model (*.step)|*.step|All files (*.*)|*.*",
                OverwritePrompt = true,
                AddExtension = true,
            };
            var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            if (Directory.Exists(downloads)) dlg.InitialDirectory = downloads;
            if (dlg.ShowDialog(this) != DialogResult.OK)
            {
                _webView.CoreWebView2.PostWebMessageAsString("CADFAIL|save cancelled");
                _status.Text = "Save cancelled — nothing was built";
                return;
            }
            target = dlg.FileName;
        }
        Log("cad target " + target);

        await RunCadJob(jobJson, target);
    }

    /// <summary>Build the job and write it to <paramref name="target"/>. Shared by the button and the test.</summary>
    private async Task RunCadJob(string jobJson, string target)
    {
        var workDir = Path.Combine(Path.GetTempPath(), "MechDesigner-CAD", Guid.NewGuid().ToString("N")[..8]);
        _status.Text = "Building the gear in OpenCascade…";
        CadKernel.Result res;
        try
        {
            res = await Task.Run(() => CadKernel.Build(jobJson, workDir, CancellationToken.None));
        }
        catch (Exception ex)
        {
            _status.Text = "CAD kernel failed";
            Log("cad kernel threw: " + ex);
            PostCad("CADFAIL|" + ex.Message);
            return;
        }

        if (!res.Ok || res.StepPath == null)
        {
            _status.Text = "CAD kernel failed";
            Log("cad kernel: " + (res.Error ?? "unknown") + " | " + res.Log);
            PostCad("CADFAIL|" + (res.Error ?? "unknown error"));
            return;
        }

        // Copy it to the chosen place, then let the page report what was built.
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(res.StepPath, target, true);
        }
        catch (Exception ex)
        {
            _status.Text = "Could not save the STEP";
            MessageBox.Show(this, "Could not save the STEP:\n\n" + ex.Message,
                "Real STEP", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            PostCad("CADFAIL|could not save: " + ex.Message);
            return;
        }
        finally
        {
            TryDelete(res.StepPath);
        }

        var kb = new FileInfo(target).Length / 1024;
        _status.Text = $"Saved {Path.GetFileName(target)} ({kb:N0} KB, real STEP)";
        Log("cad saved " + target + " " + kb + " KB report " + res.Report?.ToJsonString());

        var report = res.Report ?? new System.Text.Json.Nodes.JsonObject();
        report["file"] = target;
        report["kb"] = kb;
        PostCad("CADINFO|Real STEP saved: " + Path.GetFileName(target) + " — " +
            (report["solids"]?.ToJsonString() ?? "?") + " solid(s), " +
            (report["faces"]?.ToJsonString() ?? "?") + " faces, " + kb.ToString("N0") + " KB" +
            (report["centreDistance"] != null
                ? ", centre distance " + report["centreDistance"]!.GetValue<double>().ToString("0.###") + " mm"
                : "") + " → " + target);
    }

    /// <summary>The folder (under the page server's root) where the kernel writes STEP files
    /// for the page: the page fetches them from its own local server by relative path.</summary>
    private string CadOutRoot => Path.Combine(_userDataFolder, "cad-out");

    /// <summary>Build a job for the page and answer with the PATH of the STEP it wrote.
    /// v2: the STEP is no longer sent as base64 over the message channel (a multi-MB
    /// message never reached the page, so every build waited out its timeout); the page
    /// fetches "file:cad-out/&lt;id&gt;/&lt;name&gt;.step" from the app's local server.</summary>
    private async Task RunCadForPage(string id, string jobJson)
    {
        var safeId = new string(id.Where(ch => char.IsLetterOrDigit(ch) || ch == '_').ToArray());
        var workDir = Path.Combine(CadOutRoot, safeId);
        CadKernel.Result res;
        try
        {
            SetStatus("Building the model in OpenCascade…");
            res = await Task.Run(() => CadKernel.Build(jobJson, workDir, CancellationToken.None));
        }
        catch (Exception ex)
        {
            PostCad("CADERR|" + id + "|" + ex.Message);
            return;
        }
        if (!res.Ok || res.StepPath == null)
        {
            Log("cad job " + id + " failed: " + (res.Error ?? "unknown"));
            SetStatus("CAD kernel failed");
            PostCad("CADERR|" + id + "|" + (res.Error ?? "unknown error"));
            return;
        }
        try
        {
            var full = Path.GetFullPath(res.StepPath);
            var root = Path.GetFullPath(_userDataFolder) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                // the kernel wrote elsewhere: copy it under the page server's root
                Directory.CreateDirectory(workDir);
                var copy = Path.Combine(workDir, Path.GetFileName(full));
                File.Copy(full, copy, true);
                full = copy;
            }
            var rel = full.Substring(root.Length).Replace(Path.DirectorySeparatorChar, '/');
            var kb = new FileInfo(full).Length / 1024;
            SetStatus($"Real STEP built ({kb:N0} KB)");
            Log("cad job " + id + " ok " + rel + " " + res.Report?.ToJsonString());
            PostCad("CADOK|" + id + "|file:" + string.Join("/", rel.Split('/').Select(Uri.EscapeDataString)));
        }
        catch (Exception ex)
        {
            PostCad("CADERR|" + id + "|could not hand over the STEP: " + ex.Message);
        }
    }

    /// <summary>Status text from any thread (the kernel runs on the thread pool).</summary>
    private void SetStatus(string text)
    {
        try
        {
            if (!IsHandleCreated) return;
            if (InvokeRequired) BeginInvoke(new Action(() => _status.Text = text));
            else _status.Text = text;
        }
        catch { /* closing */ }
    }

    /// <summary>STEP files the page has fetched are not needed after a day.</summary>
    private void CleanCadOut()
    {
        try
        {
            if (!Directory.Exists(CadOutRoot)) return;
            foreach (var d in Directory.GetDirectories(CadOutRoot))
                if (Directory.GetLastWriteTimeUtc(d) < DateTime.UtcNow.AddDays(-1))
                    try { Directory.Delete(d, true); } catch { }
        }
        catch { }
    }

    /// <summary>Post a message to the page. Deferred on purpose: never post from inside the
    /// WebMessageReceived handler, where WebView2 is still completing the current message.</summary>
    private void PostCad(string message)
    {
        try
        {
            if (!IsHandleCreated) { Log("cad post skipped: no window handle"); return; }
            BeginInvoke(new Action(() =>
            {
                try
                {
                    _webView.CoreWebView2.PostWebMessageAsString(message);
                    Log("cad post ok: " + message.Substring(0, Math.Min(40, message.Length)));
                }
                catch (Exception ex) { Log("cad post failed: " + ex.Message); }
            }));
        }
        catch (Exception ex) { Log("cad post queue failed: " + ex.Message); }
    }

    /// <summary>Test hook: run a CAD job and write the STEP to a fixed path (no dialog).</summary>
    public static void RunCadJobForTest(string jobJson, string target, List<string> trace)
    {
        trace.Add("test: starting kernel job");
        var res = CadKernel.Build(jobJson, Path.Combine(Path.GetTempPath(), "MechDesigner-CAD", "test"), CancellationToken.None);
        trace.Add("test: ok=" + res.Ok + " err=" + res.Error + " step=" + res.StepPath);
        if (res.Ok && res.StepPath != null)
        {
            File.Copy(res.StepPath, target, true);
            trace.Add("test: copied " + new FileInfo(target).Length + " bytes to " + target);
        }
    }

    /// <summary>Send a message to the page straight away (inside the message handler is fine:
    /// PostWebMessageAsString queues it on the browser side).</summary>
    private void PostCadNow(string message)
    {
        try
        {
            _webView.CoreWebView2.PostWebMessageAsString(message);
            Log("posted now: " + message.Substring(0, Math.Min(40, message.Length)));
        }
        catch (Exception ex) { Log("post failed: " + ex.Message); }
    }

    /// <summary>Test hook (MTD_CADSELFTEST=1): build the job to a fixed file without a dialog.</summary>
    public static string BuildCadJobForTest(string jobJson, string target)
    {
        var work = Path.Combine(Path.GetTempPath(), "MechDesigner-CAD", Guid.NewGuid().ToString("N")[..8]);
        var res = CadKernel.Build(jobJson, work, CancellationToken.None);
        if (!res.Ok || res.StepPath == null) return "kernel: " + (res.Error ?? "unknown");
        File.Copy(res.StepPath, target, true);
        TryDelete(res.StepPath);
        return "kernel ok, " + new FileInfo(target).Length + " bytes, report " + res.Report?.ToJsonString();
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static string UniquePath(string folder, string fileName)
    {
        var path = Path.Combine(folder, fileName);
        if (!File.Exists(path)) return path;

        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (var i = 2; ; i++)
        {
            path = Path.Combine(folder, $"{stem} ({i}){ext}");
            if (!File.Exists(path)) return path;
        }
    }

    private void OnPermissionRequested(object? sender, CoreWebView2PermissionRequestedEventArgs e)
    {
        // A calculator page has no reason to ask for a camera or location.
        e.State = CoreWebView2PermissionState.Deny;
    }

    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
            return; // WebView2 restarts itself.

        Invoke(() =>
        {
            _status.Text = "The page stopped responding — reloading…";
            try { _webView.Reload(); }
            catch { /* ignore */ }
        });
    }

    // ---------------------------------------------------------------- menu

    private void BuildMenu(CoreWebView2 core)
    {
        var menu = new MenuStrip
        {
            BackColor = Color.FromArgb(26, 29, 34),
            ForeColor = Color.FromArgb(220, 224, 230),
            Renderer = new ToolStripProfessionalRenderer(new DarkColorTable()),
        };

        var file = new ToolStripMenuItem("&File");
        file.DropDownItems.Add(Item("&Save page as HTML…", Keys.Control | Keys.S, async () =>
        {
            using var dlg = new SaveFileDialog
            {
                Filter = "HTML page (*.html)|*.html",
                FileName = SafeFileName(_title) + ".html",
            };
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                await File.WriteAllTextAsync(dlg.FileName, _html, Encoding.UTF8);
                _status.Text = $"Saved {Path.GetFileName(dlg.FileName)}";
            }
        }));
        file.DropDownItems.Add(Item("&Print…", Keys.Control | Keys.P, async () =>
        {
            try
            {
                // Print the page as it is on screen now (the app's own print styles apply).
                var settings = core.Environment.CreatePrintSettings();
                settings.ShouldPrintBackgrounds = true;
                settings.ShouldPrintHeaderAndFooter = false;
                var path = Path.Combine(Path.GetTempPath(), SafeFileName(_title) + "-print.pdf");
                var ok = await core.PrintToPdfAsync(path, settings);
                if (ok) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Printing is not available: " + ex.Message, _title);
            }
        }));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(Item("&Open data folder", Keys.None, () =>
        {
            Directory.CreateDirectory(_userDataFolder);
            Process.Start(new ProcessStartInfo(_userDataFolder) { UseShellExecute = true });
        }));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(Item("E&xit", Keys.Alt | Keys.F4, Close));

        var view = new ToolStripMenuItem("&View");
        view.DropDownItems.Add(Item("&Reload", Keys.F5, () => core.Reload()));
        view.DropDownItems.Add(Item("Zoom &in", Keys.Control | Keys.Oemplus, () => SetZoom(_webView.ZoomFactor * 1.1)));
        view.DropDownItems.Add(Item("Zoom &out", Keys.Control | Keys.OemMinus, () => SetZoom(_webView.ZoomFactor / 1.1)));
        view.DropDownItems.Add(Item("&Reset zoom (100%)", Keys.Control | Keys.D0, () => SetZoom(1.0)));
        view.DropDownItems.Add(new ToolStripSeparator());
        view.DropDownItems.Add(Item("&Full screen", Keys.F11, ToggleFullScreen));
        view.DropDownItems.Add(Item("&Developer tools", Keys.F12, () => core.OpenDevToolsWindow()));

        var cad = new ToolStripMenuItem("&CAD");
        cad.DropDownItems.Add(Item("Set CAD kernel folder…", Keys.None, ChooseCadFolder));
        cad.DropDownItems.Add(Item("CAD kernel status", Keys.None, () =>
            MessageBox.Show(this,
                "Kernel folder: " + CadKernel.Describe() + "\n\n" +
                "The real gear STEP is built by cq/step_service.py with CadQuery / OpenCascade.\n" +
                "Buttons: \"Real STEP (OpenCascade)\" in the Gear pair and Rack & pinion cards.",
                "CAD kernel", MessageBoxButtons.OK, MessageBoxIcon.Information)));
        cad.DropDownItems.Add(new ToolStripSeparator());
        cad.DropDownItems.Add(Item("Open kernel folder", Keys.None, () =>
        {
            if (CadKernel.BundledExe != null)
            { Process.Start(new ProcessStartInfo(Path.GetDirectoryName(CadKernel.BundledExe)!) { UseShellExecute = true }); return; }
            if (!CadKernel.Ready) { ChooseCadFolder(); return; }
            Process.Start(new ProcessStartInfo(CadKernel.Folder!) { UseShellExecute = true });
        }));

        var help = new ToolStripMenuItem("&Help");
        help.DropDownItems.Add(Item("Check for &updates…", Keys.None, () => _ = CheckForUpdatesManuallyAsync()));
        var auto = new ToolStripMenuItem("&Automatic updates") { Checked = !Updater.Disabled, CheckOnClick = true };
        auto.Click += (_, _) => SetAutoUpdate(auto.Checked);
        help.DropDownItems.Add(auto);
        help.DropDownItems.Add(Item("Open &backups folder", Keys.None, () =>
        {
            Directory.CreateDirectory(AppPaths.Backups);
            Process.Start(new ProcessStartInfo(AppPaths.Backups) { UseShellExecute = true });
        }));
        help.DropDownItems.Add(new ToolStripSeparator());
        help.DropDownItems.Add(Item("&About && licenses", Keys.None, () =>
        {
            using var about = new AboutDialog(
                $"Program: {AppPaths.InstallDir}\r\n" +
                $"Your data (projects, settings, backups): {_userDataFolder}\r\n" +
                $"CAD kernel: {CadKernel.Describe()}\r\n" +
                $"License agreement: version {Consent.EulaVersion}, accepted (version {Consent.AcceptedVersion()})\r\n" +
                $"https://github.com/{Updater.Owner}/{Updater.Repo}");
            about.ShowDialog(this);
        }));

        menu.Items.AddRange(new ToolStripItem[] { file, view, cad, help });
        MainMenuStrip = menu;
        Controls.Add(menu);
    }

    /// <summary>Pick the folder that holds step_service.py (normally the project's cq folder).</summary>
    private void ChooseCadFolder()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "Folder that holds step_service.py (CadQuery / OpenCascade gear kernel)",
            UseDescriptionForTitle = true,
            SelectedPath = CadKernel.Folder ?? AppContext.BaseDirectory,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (!File.Exists(Path.Combine(dlg.SelectedPath, "step_service.py")))
        {
            MessageBox.Show(this, "That folder does not contain step_service.py.", "CAD kernel",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        CadKernel.Folder = dlg.SelectedPath;
        CadKernel.TrySave(dlg.SelectedPath);
        _status.Text = "CAD kernel: " + dlg.SelectedPath;
    }

    private static ToolStripMenuItem Item(string text, Keys keys, Action action)
    {
        var item = new ToolStripMenuItem(text) { ShortcutKeys = keys, ShowShortcutKeys = keys != (Keys.Alt | Keys.F4) };
        item.Click += (_, _) => action();
        return item;
    }

    private void SetZoom(double factor)
    {
        _webView.ZoomFactor = Math.Clamp(factor, 0.4, 3.0);
        _zoom.Text = $"{_webView.ZoomFactor * 100:0}%";
    }

    private FormWindowState _stateBeforeFullScreen = FormWindowState.Normal;

    private void ToggleFullScreen()
    {
        if (FormBorderStyle == FormBorderStyle.None)
        {
            FormBorderStyle = FormBorderStyle.Sizable;
            WindowState = _stateBeforeFullScreen;
            MainMenuStrip!.Visible = true;
        }
        else
        {
            _stateBeforeFullScreen = WindowState;
            MainMenuStrip!.Visible = false;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Maximized;
        }
    }

    private static string SafeFileName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '-');
        return name.Trim();
    }

    // ------------------------------------------------------------ updates

    private static bool IsInstalled => File.Exists(Path.Combine(AppPaths.InstallDir, "unins000.exe"));

    private void ShowUpdateOutcome()
    {
        var a = UpdateApplier.ParseArgs(Environment.GetCommandLineArgs().Skip(1).ToArray());
        if (a.TryGetValue("updated-from", out var from))
            _status.Text = $"Updated from {from} to {AppPaths.CurrentVersionText}. Your data was backed up first (Help → Open backups folder).";
        if (a.TryGetValue("update-failed", out var bad))
            BeginInvoke(() => MessageBox.Show(this,
                $"Version {bad} could not be installed, so {AppPaths.CurrentVersionText} was put back as it was, " +
                "with your data unchanged. It will not be offered again; a later version will.\n\nDetails: " + AppPaths.UpdateLog,
                "Update", MessageBoxButtons.OK, MessageBoxIcon.Warning));
        CleanUpdaterCopies();
    }

    private static void CleanUpdaterCopies()
    {
        try
        {
            foreach (var f in Directory.GetFiles(Path.GetTempPath(), "MTD-updater-*.exe"))
                try { File.Delete(f); } catch { /* still running */ }
        }
        catch { }
    }

    private Updater.Ready? _readyUpdate;
    private bool _updateBusy;

    /// <summary>Background check a few seconds after start. Never blocks, never nags when offline.</summary>
    private async Task AutoUpdateAsync()
    {
        if (Updater.Disabled || !IsInstalled) return;
        await Task.Delay(4000);
        await CheckAndOfferAsync(manual: false);
    }

    private async Task CheckForUpdatesManuallyAsync()
    {
        if (!IsInstalled)
        {
            MessageBox.Show(this, "Updates are only installed for the installed app (this copy runs from " + AppPaths.InstallDir + ").",
                "Check for updates", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        await CheckAndOfferAsync(manual: true);
    }

    private async Task CheckAndOfferAsync(bool manual)
    {
        if (_updateBusy) return;
        _updateBusy = true;
        try
        {
            if (_readyUpdate == null)
            {
                if (manual) SetStatus("Checking for updates…");
                var (rel, err) = await Updater.CheckAsync(CancellationToken.None);
                if (rel == null)
                {
                    if (err != null) Updater.Log("check: " + err);
                    if (manual)
                    {
                        SetStatus("Ready");
                        MessageBox.Show(this, err == null
                                ? $"You have the latest version ({AppPaths.CurrentVersionText})."
                                : "Could not check for updates: " + err + ".",
                            "Check for updates", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    return;
                }
                Updater.Log($"check: {rel.Tag} available (running {AppPaths.CurrentVersionText})");
                var downloading = true;   // late progress reports must not overwrite the outcome
                void Downloading(int pct)
                {
                    if (downloading)
                        ShowUpdateBar($"Downloading update {rel.Version}: {pct}%. Keep working; if you close the app, it continues next time.", pct);
                }
                Downloading(0);
                _readyUpdate = await Updater.DownloadAsync(rel, new Progress<int>(Downloading), CancellationToken.None);
                downloading = false;
                if (_readyUpdate == null)
                {
                    ShowUpdateBar($"Update {rel.Version} did not finish downloading. It will try again the next time you open the app.");
                    if (manual) MessageBox.Show(this, "The update could not be downloaded or failed its checksum. Details: " + AppPaths.UpdateLog,
                        "Check for updates", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                ShowUpdateBar($"Version {rel.Version} is ready to install.", canInstall: true);
            }
            OfferInstall(_readyUpdate);
        }
        finally { _updateBusy = false; }
    }

    private void OfferInstall(Updater.Ready r)
    {
        var notes = r.Release.Notes.Length > 600 ? r.Release.Notes[..600] + "…" : r.Release.Notes;
        var answer = MessageBox.Show(this,
            $"Version {r.Release.Version} is downloaded and verified (you have {AppPaths.CurrentVersionText}).\n\n" +
            (notes.Trim().Length > 0 ? notes.Trim() + "\n\n" : "") +
            "Restart now to install it? Your data is backed up first, and if the new version does not start " +
            "the current one is put back automatically.",
            "Update ready", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
        if (answer != DialogResult.Yes) return;
        try
        {
            var tmp = Path.Combine(Path.GetTempPath(), $"MTD-updater-{Guid.NewGuid():N}.exe");
            File.Copy(AppPaths.ExePath, tmp, true);
            var psi = new ProcessStartInfo(tmp) { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() };
            foreach (var a in new[] { "--apply-update", "--installer", r.InstallerPath, "--sha256", Updater.Sha256(r.InstallerPath),
                                      "--install-dir", AppPaths.InstallDir, "--wait-pid", Environment.ProcessId.ToString(),
                                      "--from", AppPaths.CurrentVersionText, "--to", r.Release.Version.ToString() })
                psi.ArgumentList.Add(a);
            Process.Start(psi);
            Updater.Log($"update: handing over to {tmp}");
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not start the update: " + ex.Message, "Update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private static void SetAutoUpdate(bool on)
    {
        var f = Path.Combine(AppPaths.Data, "no-auto-update.txt");
        try { if (on) File.Delete(f); else File.WriteAllText(f, "automatic update checks are off"); } catch { }
    }

    // ----------------------------------------------------------- shutdown

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_webView.CoreWebView2 is not null)
        {
            try
            {
                _server?.Dispose();
                _webView.CoreWebView2.NewWindowRequested -= OnNewWindowRequested;
            }
            catch { /* already gone */ }
        }
    }

    private sealed class DarkColorTable : ProfessionalColorTable
    {
        public override Color MenuStripGradientBegin => Color.FromArgb(26, 29, 34);
        public override Color MenuStripGradientEnd => Color.FromArgb(26, 29, 34);
        public override Color MenuItemSelected => Color.FromArgb(52, 58, 68);
        public override Color MenuItemBorder => Color.FromArgb(70, 78, 90);
        public override Color MenuBorder => Color.FromArgb(70, 78, 90);
        public override Color ToolStripDropDownBackground => Color.FromArgb(32, 36, 43);
        public override Color ImageMarginGradientBegin => Color.FromArgb(32, 36, 43);
        public override Color ImageMarginGradientMiddle => Color.FromArgb(32, 36, 43);
        public override Color ImageMarginGradientEnd => Color.FromArgb(32, 36, 43);
        public override Color SeparatorDark => Color.FromArgb(70, 78, 90);
        public override Color SeparatorLight => Color.FromArgb(45, 50, 58);
    }
}
