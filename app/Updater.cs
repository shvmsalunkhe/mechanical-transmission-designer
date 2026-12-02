using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace HtmlAppHost;

/// <summary>
/// Checks GitHub for a newer stable release and downloads its installer.
///
/// - Only the repository's "latest" release is considered; GitHub never returns drafts or
///   pre-releases from that endpoint, and a release flagged as a pre-release is skipped anyway.
/// - Short timeouts and every error swallowed: offline, rate-limited or a broken release just
///   means "no update", the app keeps running.
/// - The installer is checked against SHA256SUMS.txt from the same release before it is used.
/// </summary>
internal static class Updater
{
    public const string Owner = "shvmsalunkhe";
    public const string Repo = "mechanical-transmission-designer";
    public const string InstallerPrefix = "MechanicalTransmissionDesigner-Setup";
    public const string SumsName = "SHA256SUMS.txt";

    /// <summary>MTD_UPDATE_API points the check at another server (used by the update tests).</summary>
    private static string LatestUrl =>
        Environment.GetEnvironmentVariable("MTD_UPDATE_API") is { Length: > 0 } u
            ? u : $"https://api.github.com/repos/{Owner}/{Repo}/releases/latest";

    public static bool Disabled =>
        Environment.GetEnvironmentVariable("MTD_NO_UPDATE") == "1" ||
        File.Exists(Path.Combine(AppPaths.Data, "no-auto-update.txt"));

    public sealed record Release(Version Version, string Tag, string InstallerUrl, string InstallerName,
                                 long InstallerSize, string SumsUrl, string Notes);

    public sealed record Ready(Release Release, string InstallerPath);

    private static HttpClient NewClient(TimeSpan timeout)
    {
        var h = new HttpClient { Timeout = timeout };
        h.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("MechanicalTransmissionDesigner", AppPaths.CurrentVersionText));
        h.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return h;
    }

    /// <summary>The newest stable release if it is newer than this build, else null.
    /// Never throws; 'error' explains a failed check (for the menu command).</summary>
    public static async Task<(Release? release, string? error)> CheckAsync(CancellationToken ct)
    {
        try
        {
            using var http = NewClient(TimeSpan.FromSeconds(6));
            using var resp = await http.GetAsync(LatestUrl, ct);
            if (!resp.IsSuccessStatusCode) return (null, $"update server answered {(int)resp.StatusCode}");
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            var r = doc.RootElement;
            if (r.TryGetProperty("draft", out var d) && d.GetBoolean()) return (null, null);
            if (r.TryGetProperty("prerelease", out var p) && p.GetBoolean()) return (null, null);
            var tag = r.GetProperty("tag_name").GetString() ?? "";
            if (!Version.TryParse(tag.TrimStart('v', 'V'), out var v)) return (null, "unreadable release tag " + tag);
            v = Normalize(v);
            if (v <= Normalize(AppPaths.CurrentVersion)) return (null, null);
            if (IsSkipped(v)) return (null, null);

            string? instUrl = null, instName = null, sumsUrl = null; long size = 0;
            foreach (var a in r.GetProperty("assets").EnumerateArray())
            {
                var name = a.GetProperty("name").GetString() ?? "";
                var url = a.GetProperty("browser_download_url").GetString() ?? "";
                if (name.StartsWith(InstallerPrefix, StringComparison.OrdinalIgnoreCase) && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                { instUrl = url; instName = name; size = a.TryGetProperty("size", out var s) ? s.GetInt64() : 0; }
                else if (name.Equals(SumsName, StringComparison.OrdinalIgnoreCase)) sumsUrl = url;
            }
            if (instUrl == null || instName == null || sumsUrl == null)
                return (null, $"release {tag} has no installer or checksum file");
            var notes = r.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
            return (new Release(v, tag, instUrl, instName, size, sumsUrl, notes), null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            return (null, "no connection to the update server");
        }
        catch (Exception ex)
        {
            return (null, ex.Message);
        }
    }

    /// <summary>Download (or reuse an earlier download of) the installer and verify it.</summary>
    public static async Task<Ready?> DownloadAsync(Release rel, IProgress<string>? progress, CancellationToken ct)
    {
        try
        {
            using var http = NewClient(TimeSpan.FromMinutes(30));
            var sums = await http.GetStringAsync(rel.SumsUrl, ct);
            var expected = ExpectedHash(sums, rel.InstallerName);
            if (expected == null) { Log($"{rel.Tag}: {rel.InstallerName} missing from {SumsName}"); return null; }

            var dir = Path.Combine(AppPaths.Updates, rel.Version.ToString());
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, rel.InstallerName);
            if (File.Exists(path) && Sha256(path) == expected) return new Ready(rel, path);

            var part = path + ".part";
            using (var resp = await http.GetAsync(rel.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                resp.EnsureSuccessStatusCode();
                var total = resp.Content.Headers.ContentLength ?? rel.InstallerSize;
                await using var src = await resp.Content.ReadAsStreamAsync(ct);
                await using var dst = File.Create(part);
                var buf = new byte[1 << 20];
                long got = 0; int n; var lastPct = -1;
                while ((n = await src.ReadAsync(buf, ct)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), ct);
                    got += n;
                    var pct = total > 0 ? (int)(got * 100 / total) : -1;
                    if (pct != lastPct && pct % 5 == 0) { lastPct = pct; progress?.Report($"Downloading update {rel.Version}… {pct}%"); }
                }
            }
            var actual = Sha256(part);
            if (actual != expected)
            {
                File.Delete(part);
                Log($"{rel.Tag}: checksum mismatch (expected {expected}, got {actual}) — download discarded");
                return null;
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(part, path);
            Log($"{rel.Tag}: downloaded and verified {rel.InstallerName} ({new FileInfo(path).Length:N0} bytes)");
            CleanOldDownloads(rel.Version);
            return new Ready(rel, path);
        }
        catch (Exception ex)
        {
            Log($"{rel.Tag}: download failed: {ex.Message}");
            return null;
        }
    }

    public static string? ExpectedHash(string sums, string fileName)
    {
        foreach (var raw in sums.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length < 66) continue;
            var hash = line[..64].ToLowerInvariant();
            var name = line[64..].Trim().TrimStart('*').Trim();
            if (name.Equals(fileName, StringComparison.OrdinalIgnoreCase) && hash.All(Uri.IsHexDigit)) return hash;
        }
        return null;
    }

    public static string Sha256(string path)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }

    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    // A version whose update was rolled back is not offered again (a newer one will be).
    private static string SkipFile => Path.Combine(AppPaths.Data, "update-skip.txt");

    public static void Skip(Version v) { try { File.WriteAllText(SkipFile, Normalize(v).ToString()); } catch { } }

    private static bool IsSkipped(Version v)
    {
        try { return File.Exists(SkipFile) && Version.TryParse(File.ReadAllText(SkipFile).Trim(), out var s) && Normalize(s) >= v; }
        catch { return false; }
    }

    private static void CleanOldDownloads(Version keep)
    {
        try
        {
            foreach (var d in Directory.GetDirectories(AppPaths.Updates))
                if (Path.GetFileName(d) != keep.ToString()) Directory.Delete(d, true);
        }
        catch { }
    }

    public static void Log(string line) => AppPaths.AppendLog(AppPaths.UpdateLog, line);
}
