using System.Reflection;

namespace HtmlAppHost;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        var args = UpdateApplier.ParseArgs(Environment.GetCommandLineArgs().Skip(1).ToArray());
        if (args.ContainsKey("apply-update")) { Application.Run(new UpdateApplier(args)); return; }
        if (args.ContainsKey("health-check")) { Application.Run(new HealthCheck()); return; }
        if (Environment.GetEnvironmentVariable("MTD_SELFTEST") == "1") { Application.Run(new WebViewSelfTest()); return; }
        if (Environment.GetEnvironmentVariable("MTD_AGENT") == "1") { Application.Run(new TestAgent()); return; }
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

        // One copy at a time: the app keeps its data in a single profile folder.
        using var single = new Mutex(true, "MechanicalTransmissionDesigner.SingleInstance", out var isFirst);
        if (!isFirst)
        {
            MessageBox.Show(
                "Mechanical Transmission Designer is already running.",
                "Mechanical Transmission Designer",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        // The license agreement must be accepted (once per user and EULA version) before anything else.
        if (!Consent.EnsureAccepted()) return;

        try { DataGuard.EnsureCurrent(); }
        catch (Exception ex)
        {
            MessageBox.Show(
                "Your saved data could not be upgraded for this version, so it was restored from the automatic backup " +
                "and left untouched.\n\n" + ex.Message + "\n\nData folder: " + AppPaths.Data,
                AppPaths.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        Application.Run(new MainForm());
    }
}
