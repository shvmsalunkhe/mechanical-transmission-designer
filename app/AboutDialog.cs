using System.Diagnostics;

namespace HtmlAppHost;

/// <summary>Help → About &amp; licenses: version, copyright, license terms, disclaimer,
/// privacy, credits for the open-source components, and the full notices.</summary>
internal sealed class AboutDialog : Form
{
    private const string RepoUrl = "https://github.com/shvmsalunkhe/mechanical-transmission-designer";

    public AboutDialog(string details)
    {
        Text = "About " + AppPaths.ProductName;
        Icon = Icon.ExtractAssociatedIcon(AppPaths.ExePath);
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(720, 640);
        MinimumSize = new Size(520, 420);
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        Font = new Font("Segoe UI", 9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;

        var text =
            $"{AppPaths.ProductName}\r\nVersion {AppPaths.CurrentVersionText}\r\n" +
            "Copyright (c) 2026 Shivam Kishor Salunkhe. All rights reserved.\r\n\r\n" +
            "LICENSE\r\n" +
            "Free for non-commercial use only (personal, hobby, study, teaching, non-profit research). " +
            "Commercial use, resale and redistribution need a separate written license; write to shvmsalunkhe@gmail.com. " +
            "The source code is available under the PolyForm Noncommercial License 1.0.0.\r\n\r\n" +
            "RESULTS ARE ESTIMATES\r\n" +
            "All results are estimates. Verify them yourself before you build, print, sell or rely on anything made with " +
            "this tool. It is a preliminary design aid: results are not certified for any use and may contain errors, and a " +
            "PASS mark only means a simplified screening check was met. Check loads, stresses, tolerances, materials and " +
            "failure modes independently, and never rely on it alone for safety-critical parts.\r\n\r\n" +
            "PRIVACY\r\n" +
            "No telemetry, analytics or accounts; your projects stay on this PC. The only automatic connection is the " +
            "update check to GitHub (api.github.com), which sends the app name, its version and your IP address, and which " +
            "you can turn off under Help → Automatic updates. Full details: Privacy notice.\r\n\r\n" +
            "PROVIDER AND CONTACT\r\n" +
            "Shivam Kishor Salunkhe · shvmsalunkhe@gmail.com\r\n\r\n" +
            "TRADEMARKS\r\n" +
            "SOLIDWORKS, Fusion and the bearing, fastener and machine-element brands mentioned in the app belong to their " +
            "owners and are named only for compatibility or as reference sources. This app is not affiliated with or " +
            "endorsed by any of them.\r\n\r\n" +
            "CREDITS\r\n" +
            "Built with open-source software, each under its own license (full texts: Third-party notices):\r\n" +
            "  • Open CASCADE Technology (LGPL-2.1 with exception) — this application makes use of facilities provided by the Open CASCADE Technology software\r\n" +
            "  • CadQuery and OCP (Apache-2.0)\r\n" +
            "  • Python (PSF License), NumPy (BSD-3-Clause), CasADi (LGPL-3.0), NLopt, ezdxf, VTK and others\r\n" +
            "  • three.js (MIT) — 3D view\r\n" +
            "  • .NET runtime (MIT) and Microsoft Edge WebView2\r\n" +
            "  • FreeType, libpng, libjpeg-turbo (based in part on the work of the Independent JPEG Group), zlib, FreeImage and other image libraries\r\n\r\n" +
            "THIS INSTALLATION\r\n" + details;

        var box = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
            Text = text, BackColor = SystemColors.Window, BorderStyle = BorderStyle.None,
        };
        box.Select(0, 0);
        var middle = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 12, 14, 4) };
        middle.Controls.Add(box);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(8), FlowDirection = FlowDirection.LeftToRight };
        Button B(string t, Action a) { var b = new Button { Text = t, AutoSize = true, Padding = new Padding(6, 2, 6, 2) }; b.Click += (_, _) => a(); buttons.Controls.Add(b); return b; }
        B("License agreement", () => OpenDoc("EULA.txt", Consent.EulaText));
        B("Privacy notice", () => OpenDoc("PRIVACY.txt", Consent.PrivacyText));
        B("Third-party notices", () => OpenDoc("THIRD-PARTY-NOTICES.txt", null));
        B("Source code && license", () => Open(RepoUrl));
        var close = B("Close", Close);
        CancelButton = close;

        var header = new Panel { Dock = DockStyle.Top, Height = 84, BackColor = Color.FromArgb(10, 13, 18) };
        try
        {
            using var ls = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("logo.png");
            if (ls != null)
                header.Controls.Add(new PictureBox { Image = Image.FromStream(ls), SizeMode = PictureBoxSizeMode.Zoom, Left = 16, Top = 10, Width = 64, Height = 64 });
        }
        catch { }
        header.Controls.Add(new Label
        {
            Text = AppPaths.ProductName, ForeColor = Color.FromArgb(233, 239, 243), AutoSize = true, Left = 92, Top = 18,
            Font = new Font("Segoe UI Semibold", 15f),
        });
        header.Controls.Add(new Label
        {
            Text = "Version " + AppPaths.CurrentVersionText, ForeColor = Color.FromArgb(135, 150, 164), AutoSize = true, Left = 94, Top = 50,
        });

        Controls.Add(middle);
        Controls.Add(buttons);
        Controls.Add(header);
    }

    /// <summary>Open a text file shipped next to the exe; if it is missing, write the embedded copy to the data folder.</summary>
    private void OpenDoc(string name, string? fallback)
    {
        var path = Path.Combine(AppPaths.InstallDir, name);
        try
        {
            if (!File.Exists(path))
            {
                if (fallback == null)
                {
                    MessageBox.Show(this, $"{name} is not in the program folder. It is also available at {RepoUrl}/blob/main/{name}",
                        Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                path = Path.Combine(AppPaths.Data, name);
                File.WriteAllText(path, fallback);
            }
            Open(path);
        }
        catch (Exception ex) { MessageBox.Show(this, "Could not open " + name + ": " + ex.Message, Text); }
    }

    private static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { }
    }
}
