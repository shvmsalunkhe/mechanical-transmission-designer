using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace HtmlAppHost;

/// <summary>
/// Start-up animation: two gears mesh and spin up, the name fades in, then the card fades out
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
        // Logo geometry, same as assets/logo.svg (512 x 512 design box).
        private const int N1 = 14, N2 = 9;
        private const float M = 20f;
        private static readonly PointF C1 = new(190f, 330f);
        private static readonly float Ang = -38f * MathF.PI / 180f;
        private static readonly PointF C2 = new(C1.X + M * (N1 + N2) / 2f * MathF.Cos(Ang), C1.Y + M * (N1 + N2) / 2f * MathF.Sin(Ang));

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
            BackColor = Color.FromArgb(10, 13, 18);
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

            using (var bg = new LinearGradientBrush(new Rectangle(0, 0, DesignW, DesignH), Color.FromArgb(18, 26, 36), Color.FromArgb(6, 8, 11), 45f))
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
            using var b1 = new SolidBrush(Color.FromArgb(alpha, 233, 239, 243));
            using var b2 = new SolidBrush(Color.FromArgb((int)(alpha * 0.8), 135, 150, 164));
            var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("Mechanical Transmission Designer", f1, b1, new RectangleF(0, 262, DesignW, 34), center);
            g.DrawString(_version, f2, b2, new RectangleF(0, 296, DesignW, 22), center);
        }

        private static double Ease(double x) => 1 - Math.Pow(1 - x, 3);

        private void DrawGears(Graphics g, float rot, float alpha)
        {
            var st = g.Save();
            float s = 0.40f * (0.88f + 0.12f * alpha);        // logo box 512 -> about 205 px, tiny zoom-in
            g.TranslateTransform(DesignW / 2f, 125f);
            g.ScaleTransform(s, s);
            g.TranslateTransform(-257f, -285f);

            int a8 = (int)(255 * alpha);
            var box = new RectangleF(30, 70, 460, 430);
            using var br1 = new LinearGradientBrush(new PointF(box.Left, box.Bottom), new PointF(box.Right, box.Top),
                Color.FromArgb(a8, 45, 226, 200), Color.FromArgb(a8, 56, 189, 248));
            using var br2 = new LinearGradientBrush(new PointF(box.Left, box.Top), new PointF(box.Right, box.Bottom),
                Color.FromArgb(a8, 125, 211, 252), Color.FromArgb(a8, 45, 226, 200));

            float r1 = M * N1 / 2f, r2 = M * N2 / 2f, add = 0.72f * M, ded = 0.85f * M;
            using var p1 = new GraphicsPath(FillMode.Alternate);
            p1.AddPolygon(GearPoints(C1, N1, r1 + add, r1 - ded, Ang + rot));
            p1.AddEllipse(C1.X - r1 * 0.34f, C1.Y - r1 * 0.34f, r1 * 0.68f, r1 * 0.68f);
            for (int i = 0; i < 5; i++)
            {
                float aa = Ang + i * 2 * MathF.PI / 5 + MathF.PI / 5 + rot, rr = r1 * 0.66f, hr = r1 * 0.115f;
                p1.AddEllipse(C1.X + rr * MathF.Cos(aa) - hr, C1.Y + rr * MathF.Sin(aa) - hr, 2 * hr, 2 * hr);
            }
            using var p2 = new GraphicsPath(FillMode.Alternate);
            p2.AddPolygon(GearPoints(C2, N2, r2 + add, r2 - ded, Ang + MathF.PI + MathF.PI / N2 - rot * N1 / N2));
            p2.AddEllipse(C2.X - r2 * 0.34f, C2.Y - r2 * 0.34f, r2 * 0.68f, r2 * 0.68f);
            g.FillPath(br1, p1);
            g.FillPath(br2, p2);
            g.Restore(st);
        }

        /// <summary>Trapezoid-tooth outline, root arcs approximated by short segments.</summary>
        private static PointF[] GearPoints(PointF c, int n, float rTip, float rRoot, float phase)
        {
            const float tipW = 0.19f, rootW = 0.34f;
            float p = 2 * MathF.PI / n;
            var pts = new List<PointF>();
            PointF P(float r, float a) => new(c.X + r * MathF.Cos(a), c.Y + r * MathF.Sin(a));
            for (int k = 0; k < n; k++)
            {
                float a = phase + k * p;
                pts.Add(P(rRoot, a - rootW * p));
                pts.Add(P(rTip, a - tipW * p));
                pts.Add(P(rTip, a + tipW * p));
                pts.Add(P(rRoot, a + rootW * p));
                // root arc to the next tooth
                float from = a + rootW * p, to = a + p - rootW * p;
                for (int j = 1; j <= 3; j++) pts.Add(P(rRoot, from + (to - from) * j / 4f));
            }
            return pts.ToArray();
        }

        protected override bool ShowWithoutActivation => false;

        [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    }
}
