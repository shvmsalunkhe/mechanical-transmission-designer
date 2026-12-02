using System.Reflection;

namespace HtmlAppHost;

/// <summary>
/// Where things live. The install folder only holds program files and is replaced on
/// every update; everything the user makes or changes lives in the per-user data folder,
/// which installs, updates and uninstalls never delete.
/// </summary>
internal static class AppPaths
{
    public const string ProductName = "Mechanical Transmission Designer";

    /// <summary>Per-user data: %LOCALAPPDATA%\MechDesigner (WebView2 profile with the saved
    /// project, kernel setting, logs, backups). MTD_DATA_DIR overrides it for tests so a
    /// self-test never touches the user's real data.</summary>
    public static string Data { get; } = ResolveData();

    public static string Backups => Path.Combine(Data, "backups");
    public static string Updates => Path.Combine(Data, "updates");
    public static string UpdateLog => Path.Combine(Data, "update.log");

    /// <summary>The folder the running exe is in (the install folder once installed).</summary>
    public static string InstallDir => Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);

    public static string ExePath => Environment.ProcessPath ?? Path.Combine(InstallDir, "MechanicalTransmissionDesigner.exe");

    public static Version CurrentVersion { get; } = ReadVersion();

    public static string CurrentVersionText => $"{CurrentVersion.Major}.{CurrentVersion.Minor}.{Math.Max(0, CurrentVersion.Build)}";

    private static string ResolveData()
    {
        var o = Environment.GetEnvironmentVariable("MTD_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(o)) return Path.GetFullPath(o);
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MechDesigner");
    }

    private static Version ReadVersion()
    {
        var info = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (info != null)
        {
            var core = info.Split('+', '-')[0];
            if (Version.TryParse(core, out var v)) return v;
        }
        return Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
    }

    /// <summary>Append one line to a log file, keeping it under ~2 MB.</summary>
    public static void AppendLog(string file, string line)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var fi = new FileInfo(file);
            if (fi.Exists && fi.Length > 2 * 1024 * 1024)
            {
                var old = file + ".1";
                if (File.Exists(old)) File.Delete(old);
                File.Move(file, old);
            }
            File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {line}{Environment.NewLine}");
        }
        catch { /* logging must never break the app */ }
    }
}
