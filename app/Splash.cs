using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace HtmlAppHost;

/// <summary>
/// Start-up animation: the orange TRANSMOPAL block fades in, PRECISION MOTION appears under it, then the card fades out
/// (about 2.4 s). It runs on its own thread with its own message loop, so it never waits for,
/// or slows down, the real start-up (WebView2, data check, ...) and keeps animating even when
/// the main thread is busy. Click or any key skips it. When Windows "animation effects" are
/// off it shows the finished logo briefly with no motion. Disable with MTD_NO_SPLASH=1 or
/// --no-splash. The consent dialog (if needed) waits for it with <see cref="WaitUntilDone"/>.
/// </summary>
internal static class Splash
{
    private static readonly ManualResetEventSlim Finished = new(true);

    /// <summary>Raised on the splash thread when the animation has ended (also if it failed).</summary>
    public static event Action? Done;

    public static void Start(string[] args)
    {
        if (Environment.GetEnvironmentVariable("MTD_NO_SPLASH") == "1") return;
        if (args.Contains("--no-splash", StringComparer.OrdinalIgnoreCase)) return;
        Finished.Reset();
        var t = new Thread(() =>
        {
            try { Application.Run(new SplashForm()); }
            catch { /* a cosmetic feature must never take the app down */ }
            finally { Finished.Set(); try { Done?.Invoke(); } catch { } }
        }) { IsBackground = true, Name = "Splash" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    /// <summary>Blocks until the animation is over (or skipped). Returns at once if there is none.</summary>
    public static void WaitUntilDone(int timeoutMs = 5000) => Finished.Wait(timeoutMs);

    private sealed class SplashForm : Form
    {
        private const double Total = 2.4, FadeStart = 2.1, SpinTime = 2.1;
        private const int DesignW = 600, DesignH = 360;

        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
        private readonly bool _still = !SystemInformation.UIEffectsEnabled;
        private readonly double _total, _fadeStart;
        private double _skipAt = -1;
        private readonly string _version = "Version " + AppPaths.CurrentVersionText;

        public SplashForm()
        {
            _total = _still ? 1.0 : Total;
            _fadeStart = _still ? 0.7 : FadeStart;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(10, 10, 10);
            Text = AppPaths.ProductName;
            try { Icon = Icon.ExtractAssociatedIcon(AppPaths.ExePath); } catch { }

            var scale = Math.Max(1f, GetDpiForSystem() / 96f);
            ClientSize = new Size((int)(DesignW * scale), (int)(DesignH * scale));
            var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
            Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + (wa.Height - Height) / 2);

            MouseDown += (_, _) => Skip();
            KeyDown += (_, _) => Skip();
            _timer.Tick += (_, _) => Tick();
            Load += (_, _) => _timer.Start();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { int pref = 2; DwmSetWindowAttribute(Handle, 33, ref pref, sizeof(int)); } catch { }   // rounded corners on Windows 11
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _clock.Restart();
        }

        private void Skip()
        {
            double now = _clock.Elapsed.TotalSeconds;
            if (_skipAt < 0 && now < _fadeStart) _skipAt = now;
        }

        private double FadeStartEffective => _skipAt >= 0 ? _skipAt : _fadeStart;
        private double FadeLen => _skipAt >= 0 ? 0.15 : _total - _fadeStart;

        private void Tick()
        {
            double t = _clock.Elapsed.TotalSeconds;
            double f = FadeStartEffective;
            if (t >= f + FadeLen) { _timer.Stop(); Close(); return; }
            if (t > f) Opacity = Math.Clamp(1 - (t - f) / FadeLen, 0, 1);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            double t = _clock.Elapsed.TotalSeconds;
            float k = ClientSize.Width / (float)DesignW;
            g.ScaleTransform(k, k);

            using (var bg = new LinearGradientBrush(new Rectangle(0, 0, DesignW, DesignH), Color.FromArgb(26, 26, 26), Color.FromArgb(0, 0, 0), 45f))
                g.FillRectangle(bg, 0, 0, DesignW, DesignH);
            using (var edge = new Pen(Color.FromArgb(40, 255, 255, 255), 1.5f))
                g.DrawRectangle(edge, 0.75f, 0.75f, DesignW - 1.5f, DesignH - 1.5f);

            // Gears: fade/scale in, spin up and ease to rest, still meshed the whole time.
            double a = _still ? 1 : Ease(Math.Clamp(t / 0.55, 0, 1));
            double u = _still ? 1 : Math.Clamp(t / SpinTime, 0, 1);
            float rot = _still ? 0f : (float)((1 - Math.Pow(1 - u, 3)) * 140.0 * Math.PI / 180.0);
            DrawGears(g, rot, (float)a);

            // Name and version
            double ta = _still ? 1 : Ease(Math.Clamp((t - 0.55) / 0.5, 0, 1));
            int alpha = (int)(255 * ta);
            using var f1 = new Font("Segoe UI Semibold", 19f, FontStyle.Regular, GraphicsUnit.Pixel);
            using var f2 = new Font("Segoe UI", 12f, FontStyle.Regular, GraphicsUnit.Pixel);
            using var b1 = new SolidBrush(Color.FromArgb(alpha, 255, 255, 255));
            using var b2 = new SolidBrush(Color.FromArgb((int)(alpha * 0.8), 255, 154, 31));
            var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(_version, f2, b2, new RectangleF(0, 300, DesignW, 22), center);
        }

        private static double Ease(double x) => 1 - Math.Pow(1 - x, 3);

        private void DrawGears(Graphics g, float rot, float alpha)
        {
            // Wordmark: orange block with black TRANSMOPAL, PRECISION MOTION in spaced white capitals below.
            int a8 = (int)(255 * alpha);
            float grow = 0.94f + 0.06f * alpha;
            var st = g.Save();
            g.TranslateTransform(DesignW / 2f, 140f);
            g.ScaleTransform(grow, grow);
            var block = new RectangleF(-190f, -45f, 380f, 90f);
            using (var orange = new SolidBrush(Color.FromArgb(a8, 255, 90, 0)))
                g.FillRectangle(orange, block);
            using var f = new Font("Segoe UI Black", 46f, FontStyle.Regular, GraphicsUnit.Pixel);
            using var ink = new SolidBrush(Color.FromArgb(a8, 10, 10, 10));
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("TRANSMOPAL", f, ink, new RectangleF(block.Left, block.Top - 2, block.Width, block.Height + 4), sf);
            g.Restore(st);

            // tagline with letter spacing
            double ta = Math.Clamp((alpha - 0.4) / 0.6, 0, 1);
            using var ft = new Font("Segoe UI Semibold", 14f, FontStyle.Regular, GraphicsUnit.Pixel);
            using var bt = new SolidBrush(Color.FromArgb((int)(255 * ta), 255, 255, 255));
            const string tag = "PRECISION MOTION";
            const float track = 5.5f;
            float total = 0f;
            var widths = new float[tag.Length];
            for (int i = 0; i < tag.Length; i++)
            {
                widths[i] = tag[i] == ' ' ? 7f : g.MeasureString(tag[i].ToString(), ft, PointF.Empty, StringFormat.GenericTypographic).Width;
                total += widths[i] + (i < tag.Length - 1 ? track : 0f);
            }
            float x = DesignW / 2f - total / 2f;
            for (int i = 0; i < tag.Length; i++)
            {
                if (tag[i] != ' ') g.DrawString(tag[i].ToString(), ft, bt, x, 218f, StringFormat.GenericTypographic);
                x += widths[i] + track;
            }
        }

        protected override bool ShowWithoutActivation => false;

        [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    }
}
