using System.Diagnostics;
using Microsoft.Win32;

namespace HtmlAppHost;

/// <summary>
/// Installs a downloaded update with rollback. Runs from a temporary copy of the
/// currently installed (known-good) exe, so it can replace the install folder:
///
///   1. wait for the app to exit
///   2. back up the user data folder
///   3. move the install folder aside (instant rename, kept for rollback)
///   4. run the verified installer silently into the same folder
///   5. start the new build in --health-check mode (page loads, data migrates, kernel answers)
///   6. healthy  → delete the old folder, start the new app
///      unhealthy → delete the new files, move the old folder back, restore the data backup
///                  and the uninstall entry, mark the version as skipped, start the old app
/// </summary>
internal sealed class UpdateApplier : Form
{
    public const string AppId = "{8C3B5E1A-6F2D-4B7E-9A41-3D2C7F0B9E55}";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + AppId + "_is1";

    private readonly Label _label = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter };
    private readonly Dictionary<string, string> _args;

    public UpdateApplier(Dictionary<string, string> args)
    {
        _args = args;
        Text = AppPaths.ProductName + " — updating";
        Size = new Size(460, 140);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ControlBox = false;
        Controls.Add(_label);
        Shown += async (_, _) =>
        {
            int code;
            try { code = await Task.Run(Run); }
            catch (Exception ex) { Updater.Log("update: unexpected failure: " + ex); code = 9; }
            Environment.ExitCode = code;
            Close();
        };
    }

    private void Say(string s)
    {
        Updater.Log("update: " + s);
        try { BeginInvoke(() => _label.Text = s); } catch { }
    }

    /// <summary>Parse "--key value" pairs.</summary>
    public static Dictionary<string, string> ParseArgs(string[] argv)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < argv.Length; i++)
        {
            if (!argv[i].StartsWith("--")) continue;
            var key = argv[i][2..];
            var val = i + 1 < argv.Length && !argv[i + 1].StartsWith("--") ? argv[++i] : "1";
            d[key] = val;
        }
        return d;
    }

    private int Run()
    {
        var installer = _args["installer"];
        var installDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_args["install-dir"]));
        var from = _args.GetValueOrDefault("from", "?");
        var to = _args.GetValueOrDefault("to", "?");
        var relaunch = _args.GetValueOrDefault("relaunch", "1") == "1";
        var exeName = "MechanicalTransmissionDesigner.exe";
        var aside = installDir + ".rollback";

        Say($"Updating from {from} to {to}…");

        // 1. wait for the running app to close
        if (int.TryParse(_args.GetValueOrDefault("wait-pid", "0"), out var pid) && pid > 0)
        {
            try { using var p = Process.GetProcessById(pid); p.WaitForExit(60_000); } catch { /* already gone */ }
        }
        Thread.Sleep(1500); // let the browser processes release the profile

        // re-check the installer we are about to run
        if (_args.TryGetValue("sha256", out var sha) && Updater.Sha256(installer) != sha.ToLowerInvariant())
        {
            Say("The update file changed after it was checked — update cancelled.");
            Relaunch(Path.Combine(installDir, exeName), relaunch, null);
            return 2;
        }

        // 2. data backup
        Say("Backing up your data…");
        string backup;
        try { backup = DataGuard.Backup($"before-update-{from}-to-{to}"); }
        catch (Exception ex)
        {
            Say("Could not back up your data (" + ex.Message + ") — update cancelled.");
            Relaunch(Path.Combine(installDir, exeName), relaunch, null);
            return 3;
        }

        // 3. keep the current version for rollback
        var regBefore = ReadUninstallEntry();
        try
        {
            if (Directory.Exists(aside)) Directory.Delete(aside, true);
            Retry(() => Directory.Move(installDir, aside), 15);
        }
        catch (Exception ex)
        {
            Say("The program folder is in use (" + ex.Message + ") — update cancelled.");
            Relaunch(Path.Combine(installDir, exeName), relaunch, null);
            return 4;
        }

        // 4. install
        Say($"Installing {to}…");
        var installLog = Path.Combine(AppPaths.Updates, $"install-{to}.log");
        var ok = false;
        string why = "";
        try
        {
            var psi = new ProcessStartInfo(installer)
            {
                UseShellExecute = false,
                Arguments = $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /NOCANCEL /DIR=\"{installDir}\" /LOG=\"{installLog}\" /UPDATE=1",
            };
            using var p = Process.Start(psi)!;
            if (!p.WaitForExit(20 * 60_000)) { try { p.Kill(true); } catch { } why = "the installer did not finish"; }
            else if (p.ExitCode != 0) why = "the installer failed (code " + p.ExitCode + ")";
            else ok = true;
        }
        catch (Exception ex) { why = "the installer could not start: " + ex.Message; }

        // 5. health check of the new build
        var newExe = Path.Combine(installDir, exeName);
        if (ok)
        {
            Say($"Checking {to}…");
            (ok, why) = HealthCheck.RunExternal(newExe, TimeSpan.FromSeconds(150));
        }

        // 6. commit or roll back
        if (ok)
        {
            try { Directory.Delete(aside, true); } catch { /* removed on the next update */ }
            Updater.Log($"update: {from} -> {to} installed and healthy (data backup {backup})");
            Relaunch(newExe, relaunch, $"--updated-from {from}");
            return 0;
        }

        Say($"Update to {to} failed ({why}) — restoring {from}…");
        try
        {
            if (Directory.Exists(installDir)) Retry(() => Directory.Delete(installDir, true), 15);
            Retry(() => Directory.Move(aside, installDir), 15);
            WriteUninstallEntry(regBefore);
            DataGuard.Restore(backup);
            if (Version.TryParse(to, out var bad)) Updater.Skip(bad);
            Updater.Log($"update: rolled back to {from}: {why}");
        }
        catch (Exception ex)
        {
            Updater.Log($"update: ROLLBACK FAILED: {ex}. Old program files are in {aside}, data backup in {backup}");
            MessageBox.Show(this,
                $"The update failed and the previous version could not be restored automatically.\n\n" +
                $"Previous program files: {aside}\nData backup: {backup}\n\nReinstall from the download page; your data backup is safe.",
                AppPaths.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 6;
        }
        Relaunch(newExe, relaunch, $"--update-failed {to}");
        return 5;
    }

    private static void Relaunch(string exe, bool relaunch, string? args)
    {
        if (!relaunch || !File.Exists(exe)) return;
        try
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
            if (args != null) psi.Arguments = args;
            psi.Environment.Remove("MTD_SIMULATE_BAD_UPDATE");
            Process.Start(psi);
        }
        catch (Exception ex) { Updater.Log("update: could not restart the app: " + ex.Message); }
    }

    private static void Retry(Action a, int tries)
    {
        for (var i = 1; ; i++)
        {
            try { a(); return; }
            catch when (i < tries) { Thread.Sleep(1000); }
        }
    }

    private static Dictionary<string, object>? ReadUninstallEntry()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(UninstallKey);
            if (k == null) return null;
            return k.GetValueNames().ToDictionary(n => n, n => k.GetValue(n)!);
        }
        catch { return null; }
    }

    private static void WriteUninstallEntry(Dictionary<string, object>? values)
    {
        if (values == null) return;
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(UninstallKey);
            foreach (var (n, v) in values) k.SetValue(n, v);
        }
        catch { }
    }
}
