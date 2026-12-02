namespace HtmlAppHost;

/// <summary>
/// Protects the per-user data folder across updates: a data-format version number,
/// backups before any migration or update, and restore for rollback.
///
/// Backups hold everything the user could lose (the WebView2 profile with the saved
/// project in localStorage, the kernel setting, the page-server port) and skip what is
/// rebuilt on its own (browser caches, cad-out, test output, logs).
/// </summary>
internal static class DataGuard
{
    /// <summary>Data format this build writes. Bump it (and add a step to Migrate) when
    /// a release changes how data is stored.
    /// 1 = original layout (page server on a random port each launch)
    /// 2 = fixed page-server port (server-port.txt), so the saved project persists.</summary>
    public const int CurrentDataVersion = 2;

    private const int KeepBackups = 5;

    private static string VersionFile => Path.Combine(AppPaths.Data, "data-version.txt");

    private static readonly string[] SkipTop =
    {
        "backups", "updates", "cad-out", "app.html", "app.log", "app.log.1", "selftest.txt", "requests.txt",
    };

    private static readonly string[] SkipAnywhere =
    {
        "Cache", "Code Cache", "GPUCache", "GrShaderCache", "ShaderCache", "DawnCache", "DawnGraphiteCache",
        "DawnWebGPUCache", "Crashpad", "component_crx_cache", "CacheStorage", "ScriptCache", "BrowserMetrics",
    };

    public static int ReadDataVersion()
    {
        try
        {
            if (File.Exists(VersionFile) && int.TryParse(File.ReadAllText(VersionFile).Trim(), out var v)) return v;
        }
        catch { }
        // A data folder without a version file is from before versioning (1); no folder = fresh.
        // (The license-acceptance record, which the installer may write first, does not count.)
        return Directory.Exists(AppPaths.Data) && Directory.EnumerateFileSystemEntries(AppPaths.Data)
            .Any(p => !string.Equals(Path.GetFileName(p), Consent.RecordName, StringComparison.OrdinalIgnoreCase)) ? 1 : 0;
    }

    /// <summary>Run at startup, before the browser opens the profile. Backs up, then
    /// migrates older data to the current format. A newer data version (the user went
    /// back to an older build) is left alone.</summary>
    public static void EnsureCurrent()
    {
        Directory.CreateDirectory(AppPaths.Data);
        var v = ReadDataVersion();
        if (v == 0) { WriteVersion(CurrentDataVersion); return; }
        if (v >= CurrentDataVersion) return;

        var backup = Backup($"before-data-v{v}-to-v{CurrentDataVersion}");
        try
        {
            Migrate(v);
            WriteVersion(CurrentDataVersion);
            AppPaths.AppendLog(AppPaths.UpdateLog, $"data migrated v{v} -> v{CurrentDataVersion} (backup {backup})");
        }
        catch (Exception ex)
        {
            AppPaths.AppendLog(AppPaths.UpdateLog, $"data migration v{v} failed: {ex.Message}; restoring {backup}");
            Restore(backup);
            throw;
        }
    }

    private static void Migrate(int from)
    {
        if (from < 2)
        {
            // The page used to be served on a new random port at every launch, so each launch
            // had its own empty localStorage. Remember the last port used so the first run on the
            // fixed port can copy that session's saved project across (MainForm.RescueOldStorage).
            var ports = StorageRescue.PortsFromLog();
            if (ports.Count > 0)
                File.WriteAllText(Path.Combine(AppPaths.Data, StorageRescue.PendingFile), string.Join(",", ports));
        }
    }

    private static void WriteVersion(int v) => File.WriteAllText(VersionFile, v.ToString());

    /// <summary>Copy the data folder into backups\&lt;stamp&gt;-&lt;reason&gt;. Returns the backup path.</summary>
    public static string Backup(string reason)
    {
        var name = $"{DateTime.Now:yyyyMMdd-HHmmss}-{Safe(reason)}";
        var dest = Path.Combine(AppPaths.Backups, name);
        Directory.CreateDirectory(dest);
        if (Directory.Exists(AppPaths.Data)) CopyTree(AppPaths.Data, dest, top: true);
        File.WriteAllText(Path.Combine(dest, ".backup-info.txt"),
            $"reason={reason}\napp={AppPaths.CurrentVersionText}\ndata={ReadDataVersion()}\ntime={DateTime.Now:O}\n");
        Prune();
        return dest;
    }

    /// <summary>Put a backup back: removes the current data (except backups, updates and
    /// the update log) and copies the backup in its place.</summary>
    public static void Restore(string backup)
    {
        if (!Directory.Exists(backup)) throw new DirectoryNotFoundException(backup);
        foreach (var entry in Directory.EnumerateFileSystemEntries(AppPaths.Data))
        {
            var n = Path.GetFileName(entry);
            if (n.Equals("backups", StringComparison.OrdinalIgnoreCase) ||
                n.Equals("updates", StringComparison.OrdinalIgnoreCase) ||
                n.StartsWith("update.log", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                if (Directory.Exists(entry)) Directory.Delete(entry, true); else File.Delete(entry);
            }
            catch { /* best effort: the copy below overwrites what is left */ }
        }
        CopyTree(backup, AppPaths.Data, top: false);
        var info = Path.Combine(AppPaths.Data, ".backup-info.txt");
        if (File.Exists(info)) File.Delete(info);
    }

    private static void Prune()
    {
        try
        {
            var dirs = new DirectoryInfo(AppPaths.Backups).GetDirectories().OrderByDescending(d => d.Name).ToList();
            foreach (var d in dirs.Skip(KeepBackups)) d.Delete(true);
        }
        catch { }
    }

    private static void CopyTree(string src, string dst, bool top)
    {
        Directory.CreateDirectory(dst);
        foreach (var f in Directory.EnumerateFiles(src))
        {
            var n = Path.GetFileName(f);
            if (top && (SkipTop.Contains(n, StringComparer.OrdinalIgnoreCase) ||
                        n.EndsWith(".step", StringComparison.OrdinalIgnoreCase) ||
                        n.StartsWith("agent-report", StringComparison.OrdinalIgnoreCase))) continue;
            if (n.Equals("LOCK", StringComparison.Ordinal) || n.Equals("lockfile", StringComparison.OrdinalIgnoreCase)) continue;
            try { File.Copy(f, Path.Combine(dst, n), true); }
            catch (IOException) { /* a file held open by a crashed browser process: skip it */ }
        }
        foreach (var d in Directory.EnumerateDirectories(src))
        {
            var n = Path.GetFileName(d);
            if (top && (SkipTop.Contains(n, StringComparer.OrdinalIgnoreCase) ||
                        n.StartsWith("agent-steps", StringComparison.OrdinalIgnoreCase))) continue;
            if (SkipAnywhere.Contains(n, StringComparer.OrdinalIgnoreCase)) continue;
            CopyTree(d, Path.Combine(dst, n), top: false);
        }
    }

    private static string Safe(string s)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s.Replace(' ', '_');
    }
}
