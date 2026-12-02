using System.Windows;

namespace Mtd.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, ex) =>
        {
            MessageBox.Show(ex.Exception.Message, "Mechanical Transmission Designer", MessageBoxButton.OK, MessageBoxImage.Error);
            ex.Handled = true;
        };
        var w = new MainWindow();
        // MTD_AGENT=1 (or --agent): run the native self-test, write the report and close
        w.AgentMode = Environment.GetEnvironmentVariable("MTD_AGENT") == "1" || e.Args.Contains("--agent");
        w.OpenOnStart = e.Args.FirstOrDefault(a => a.EndsWith(".mtd", StringComparison.OrdinalIgnoreCase));
        MainWindow = w;
        w.Show();
    }
}
