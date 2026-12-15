using System.Reflection;

namespace HtmlAppHost;

/// <summary>
/// The license agreement (legal/EULA.txt, embedded) must be accepted once per user and per
/// EULA version before the app opens. Acceptance is kept in the per-user data folder
/// (eula-accepted.txt), so updates keep it; a release that changes the EULA bumps
/// "EULA version:" in the text and every user is asked again. The installer writes the same
/// record when the user accepts the agreement on its license page, so a normal install
/// does not ask twice. Declining closes the app and leaves the data untouched.
/// </summary>
internal static class Consent
{
    public const string RecordName = "eula-accepted.txt";
    public static string RecordFile => Path.Combine(AppPaths.Data, RecordName);

    public static string EulaText { get; } = ReadResource("EULA.txt");
    public static string PrivacyText { get; } = ReadResource("PRIVACY.txt");

    /// <summary>The number after "EULA version:" in the agreement (0 if missing).</summary>
    public static int EulaVersion { get; } = ParseVersion(EulaText);

    private static string ReadResource(string name)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        if (s == null) return string.Empty;
        using var r = new StreamReader(s);
        return r.ReadToEnd().Replace("\r\n", "\n").Replace("\n", "\r\n");
    }

    private static int ParseVersion(string text)
    {
        foreach (var line in text.Split('\n'))
        {
            var t = line.Trim();
            if (t.StartsWith("EULA version:", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(t["EULA version:".Length..].Trim(), out var v)) return v;
        }
        return 0;
    }

    /// <summary>The EULA version this user accepted (0 = never).</summary>
    public static int AcceptedVersion()
    {
        try
        {
            if (!File.Exists(RecordFile)) return 0;
            foreach (var line in File.ReadAllLines(RecordFile))
                if (line.StartsWith("version=") && int.TryParse(line[8..].Trim(), out var v)) return v;
        }
        catch { }
        return 0;
    }

    public static bool IsAccepted => EulaVersion > 0 && AcceptedVersion() >= EulaVersion;

    public static void RecordAcceptance(string how)
    {
        Directory.CreateDirectory(AppPaths.Data);
        File.WriteAllText(RecordFile,
            $"version={EulaVersion}\r\naccepted={DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}\r\nby={how}\r\napp={AppPaths.CurrentVersionText}\r\n");
    }

    /// <summary>True if the user has accepted (now or earlier); false = declined, quit.</summary>
    public static bool EnsureAccepted()
    {
        if (IsAccepted) return true;
        if (string.IsNullOrEmpty(EulaText)) return true;   // build without the resource: nothing to show
        using var dlg = new ConsentDialog(AcceptedVersion() > 0);
        if (dlg.ShowDialog() != DialogResult.OK) return false;
        try { RecordAcceptance("app"); }
        catch (Exception ex)
        {
            MessageBox.Show("Your acceptance could not be saved (" + ex.Message + "), so you will be asked again next time.",
                AppPaths.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        return true;
    }

    private sealed class ConsentDialog : Form
    {
        public ConsentDialog(bool changed)
        {
            Text = AppPaths.ProductName + " — License agreement";
            Icon = Icon.ExtractAssociatedIcon(AppPaths.ExePath);
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(860, 680);
            MinimumSize = new Size(560, 420);
            MinimizeBox = MaximizeBox = false;
            ShowInTaskbar = true;
            Font = new Font("Segoe UI", 9.5f);
            AutoScaleMode = AutoScaleMode.Dpi;

            var intro = new Label
            {
                Dock = DockStyle.Top, Height = 58, Padding = new Padding(12, 10, 12, 0),
                Text = (changed
                        ? "The license agreement has changed since you last accepted it. "
                        : "Before you start, please read the license agreement. ") +
                       "Mechanical Transmission Designer is free for non-commercial use only, and its results " +
                       "must be checked by you before anything is made or used.",
            };
            var box = new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
                Font = new Font("Consolas", 9f), Text = EulaText, BackColor = SystemColors.Window,
            };
            box.Select(0, 0);
            var check = new CheckBox
            {
                Text = "I have read and accept the license agreement: non-commercial use only, and I will check every result myself",
                AutoSize = false, Dock = DockStyle.Top, Height = 44, Padding = new Padding(12, 6, 12, 0),
            };
            var accept = new Button { Text = "I accept", Enabled = false, AutoSize = true, Padding = new Padding(10, 2, 10, 2), DialogResult = DialogResult.OK };
            var decline = new Button { Text = "Decline and close", AutoSize = true, Padding = new Padding(10, 2, 10, 2), DialogResult = DialogResult.Cancel };
            check.CheckedChanged += (_, _) => accept.Enabled = check.Checked;
            var buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 48, Padding = new Padding(8),
            };
            buttons.Controls.Add(decline);
            buttons.Controls.Add(accept);
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 92 };
            bottom.Controls.Add(buttons);
            bottom.Controls.Add(check);
            var middle = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 4, 12, 0) };
            middle.Controls.Add(box);
            Controls.Add(middle);
            Controls.Add(bottom);
            Controls.Add(intro);
            AcceptButton = accept;
            CancelButton = decline;
            Shown += (_, _) => { Activate(); check.Focus(); };
        }
    }
}
