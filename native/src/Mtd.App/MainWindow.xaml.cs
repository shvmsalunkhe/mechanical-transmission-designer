using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using HelixToolkit.Wpf.SharpDX;
using Microsoft.Win32;
using Mtd.Core;
using Mtd.Core.Calc;
using Mtd.Core.Data;
using Mtd.Core.Geometry;
using Mtd.Core.Kernel;
using Mtd.Core.Model;
using SharpDX;
using Color = System.Windows.Media.Color;
using MeshGeometry3D = HelixToolkit.Wpf.SharpDX.MeshGeometry3D;
using PerspectiveCamera = HelixToolkit.Wpf.SharpDX.PerspectiveCamera;

namespace Mtd.App;

public partial class MainWindow : Window
{
    public bool AgentMode; public string? OpenOnStart;

    Project _project = new();
    string? _projectPath;
    readonly KernelClient _kernel = KernelClient.Discover();
    Design? _design;
    readonly Dictionary<Part, MeshGeometryModel3D> _models = new();
    Part? _selected;
    double _radius = 50, _theta;
    readonly DispatcherTimer _recalc = new() { Interval = TimeSpan.FromMilliseconds(220) };
    CancellationTokenSource? _jobCts;
    int _designSeq;
    TaskCompletionSource? _firstRender = new();

    static readonly Dictionary<string, (uint c, double o)> Roles = new()
    {
        ["driver"] = (0x22d3c5, 1), ["driven"] = (0xffad42, 1), ["aux"] = (0x8b7cff, 1), ["shaft"] = (0xaab4bd, 1), ["bearing"] = (0xdfe6ec, 1),
        ["housing"] = (0x8fb1e6, .22), ["frame"] = (0x5b6b7d, 1), ["belt"] = (0x262d35, 1), ["pin"] = (0x9aa3ab, 1), ["motor"] = (0x30363d, 1), ["rubber"] = (0x3a3f46, 1),
    };
    static readonly (string id, string label)[] Mechs =
    {
        ("spur", "Spur gear pair"), ("helical", "Helical gear pair"), ("bevel", "Straight bevel pair"), ("worm", "Worm + wheel"),
        ("compound", "Compound gear train"), ("planetary", "Planetary gearset"), ("cycloidal", "Cycloidal drive"), ("harmonic", "Harmonic drive"),
    };

    public MainWindow()
    {
        InitializeComponent();
        View.EffectsManager = new DefaultEffectsManager();
        View.Camera = new PerspectiveCamera { Position = new Point3D(160, -220, 140), LookDirection = new Vector3D(-160, 220, -140), UpDirection = new Vector3D(0, 0, 1), FarPlaneDistance = 50000, NearPlaneDistance = .5 };
        View.MouseDown3D += OnMouseDown3D;
        foreach (var (id, label) in Mechs)
            MechBox.Items.Add(new ComboBoxItem { Content = Designer.Supported.Contains(id) ? label : label + "  (not ported yet)", Tag = id });
        _recalc.Tick += (_, _) => { _recalc.Stop(); _ = RecalcAsync(); };
        CompositionTarget.Rendering += OnFrame;
        KernelText.Text = "CAD kernel: " + (_kernel.Ready ? Path.GetFileName(_kernel.Describe()) : "not found");
        KernelText.ToolTip = _kernel.Describe();
        Loaded += async (_, _) =>
        {
            if (OpenOnStart != null && File.Exists(OpenOnStart)) LoadProject(OpenOnStart);
            else SelectMech(_project.Mechanism);
            BuildFields();
            await RecalcAsync();
            if (AgentMode) await RunAgentAsync(closeAfter: true);
        };
    }

    // =========================================================== inputs
    void SelectMech(string id)
    {
        foreach (ComboBoxItem it in MechBox.Items) if ((string)it.Tag == id) { MechBox.SelectedItem = it; break; }
    }

    void OnMechChanged(object s, SelectionChangedEventArgs e)
    {
        if (MechBox.SelectedItem is not ComboBoxItem it) return;
        _project.Mechanism = (string)it.Tag;
        if (_project.Mechanism is "spur" or "helical") _project.Gear.Family = _project.Mechanism;
        if (IsLoaded) { BuildFields(); ScheduleRecalc(); }
    }

    void ScheduleRecalc() { _recalc.Stop(); _recalc.Start(); }

    void BuildFields()
    {
        Fields.Children.Clear();
        var g = _project.Gear; var r = _project.Req;
        Section("GEAR GEOMETRY");
        Num("Module m", "mm", () => g.M, v => g.M = v, .1, 20);
        Num("Driver teeth z₁", "", () => g.Z1, v => g.Z1 = v, 6, 400);
        Num("Driven teeth z₂", "", () => g.Z2, v => g.Z2 = v, 6, 1000);
        Num("Pressure angle α", "°", () => g.Pa, v => g.Pa = v, 14.5, 25);
        Num("Face width b", "mm", () => g.Face, v => g.Face = v, 1, 200);
        if (_project.Mechanism == "helical") Num("Helix angle β", "°", () => g.Beta, v => g.Beta = v, 0, 45);
        Num("Backlash", "mm", () => g.Backlash, v => g.Backlash = v, 0, 2);
        Choice("Bore", new[] { ("hex", "Hexagonal drive bore"), ("round", "Round bore + D-flat") }, () => g.BoreType, v => g.BoreType = v);
        Num("Input shaft Ø (design)", "mm", () => g.ShaftDia1, v => g.ShaftDia1 = v, 2, 60);
        Num("Output shaft Ø (design)", "mm", () => g.ShaftDia2, v => g.ShaftDia2 = v, 2, 60);
        Num("Bore clearance", "mm", () => g.BoreClearance, v => g.BoreClearance = v, 0, 2);
        Section("DUTY & MANUFACTURING");
        Num("Input torque", "N·m", () => r.T, v => r.T = v, 0, 500);
        Num("Input speed", "r/min", () => r.Rpm, v => r.Rpm = v, 0, 30000);
        var mats = Catalog.Raw["MATDB"]!.AsObject().Select(kv => (kv.Key, (string?)kv.Value!["label"] ?? kv.Key)).ToArray();
        Choice("Printed material", mats, () => r.Mat, v => r.Mat = v);
        Choice("Duty", new[] { ("intermittent", "Intermittent (2 000 h)"), ("regular", "Regular (8 000 h)"), ("continuous", "Continuous (20 000 h)") }, () => r.Duty, v => r.Duty = v);
        Choice("Shafts", new[] { ("steel", "Bought steel (h6)"), ("printed", "Printed") }, () => r.Shaft, v => r.Shaft = v);
        Choice("Housing screws", new[] { ("M2.5", "M2.5"), ("M3", "M3"), ("M4", "M4"), ("M5", "M5") }, () => r.Screw, v => r.Screw = v);
        Choice("Motor frame", new[] { ("nema17", "NEMA 17"), ("nema23", "NEMA 23") }, () => r.Motor ?? "nema17", v => r.Motor = v == "nema17" && r.Motor == null ? null : v);
        Num("Hole compensation", "mm", () => r.HoleComp, v => r.HoleComp = v, 0, 1);
        Choice("Housing", new[] { ("on", "Printed box housing"), ("off", "No housing") }, () => r.Housing ? "on" : "off", v => r.Housing = v == "on");
        Section("BEARINGS (step 4)");
        foreach (var k in new[] { "1", "2" })
        {
            var opts = new List<(string, string)> { ("", "Auto (solver)") };
            opts.AddRange(Catalog.Bearings.Select(b => (b.Name, $"{b.Name} · {b.d}×{b.D}×{b.B} · {b.Type}")));
            string kk = k;
            Choice(k == "1" ? "Input shaft bearing" : "Output shaft bearing", opts.ToArray(),
                () => r.BearingSel.TryGetValue("b" + kk, out var v) ? v : "", v => { if (v == "") r.BearingSel.Remove("b" + kk); else r.BearingSel["b" + kk] = v; });
        }
    }

    void Section(string t) => Fields.Children.Add(new TextBlock { Text = t, Style = (Style)FindResource("Section") });

    Grid Row(string label, string unit, UIElement editor)
    {
        var gr = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        gr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        gr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(118) });
        var lb = new TextBlock { Text = unit.Length > 0 ? $"{label} ({unit})" : label, Style = (Style)FindResource("FieldLabel") };
        gr.Children.Add(lb); Grid.SetColumn(editor, 1); gr.Children.Add(editor);
        Fields.Children.Add(gr); return gr;
    }

    void Num(string label, string unit, Func<double> get, Action<double> set, double min, double max)
    {
        var tb = new TextBox { Text = get().ToString("0.###", CultureInfo.InvariantCulture) };
        tb.TextChanged += (_, _) =>
        {
            if (double.TryParse(tb.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v >= min && v <= max)
            { tb.ClearValue(Control.BorderBrushProperty); set(v); ScheduleRecalc(); }
            else tb.BorderBrush = (Brush)FindResource("Bad");
        };
        tb.ToolTip = $"{min} … {max}";
        Row(label, unit, tb);
    }

    void Choice(string label, (string id, string text)[] opts, Func<string> get, Action<string> set)
    {
        var cb = new ComboBox();
        foreach (var (id, text) in opts) cb.Items.Add(new ComboBoxItem { Content = text, Tag = id });
        var cur = get(); cb.SelectedItem = cb.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == cur) ?? cb.Items[0];
        cb.SelectionChanged += (_, _) => { if (cb.SelectedItem is ComboBoxItem it) { set((string)it.Tag); ScheduleRecalc(); } };
        Row(label, "", cb);
    }

    // =========================================================== design + view
    sealed record Built(Design? D, Dictionary<Part, MeshData> Meshes, double Radius, string? Error, TimeSpan Took);

    async Task RecalcAsync()
    {
        int seq = ++_designSeq;
        var mech = _project.Mechanism;
        if (!Designer.Supported.Contains(mech))
        {
            ClearScene(); _design = null;
            NotPorted.Visibility = Visibility.Visible;
            NotPortedText.Text = $"{Mechs.First(m => m.id == mech).label} has not been ported to the native app yet (stage 3).\n\nThe v2 app (dist\\MechanicalTransmissionDesigner.exe) still designs and exports it.";
            ViewTitle.Text = Mechs.First(m => m.id == mech).label; ViewSub.Text = "not ported yet";
            Results.Children.Clear(); Checks.Children.Clear(); PartTree.Items.Clear();
            _firstRender?.TrySetResult(); return;
        }
        NotPorted.Visibility = Visibility.Collapsed;
        StatusText.Text = "Designing…";
        // snapshot the inputs so the background pass never sees a half-edited project
        var snap = JsonSerializer.Deserialize<Project>(JsonSerializer.Serialize(_project, JsonOpts), JsonOpts)!;
        var built = await Task.Run(() =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var d = Designer.Run(snap);
                var meshes = new Dictionary<Part, MeshData>();
                if (d != null)
                    foreach (var p in d.Asm.Parts)
                    {
                        var all = new MeshData();
                        foreach (var it in p.DrawItems)
                        {
                            var m = Mesher.Build(it.Geo);
                            if (it.Inst != null) foreach (var inst in it.Inst) all.Append(m, (it.Matrix ?? new Mat4()) * inst);
                            else all.Append(m, it.Matrix);
                        }
                        meshes[p] = all;
                    }
                double R = 50;
                if (d != null)
                {
                    double mx = 0; foreach (var p in d.Asm.Parts) if (p.Pos != null) mx = Math.Max(mx, Math.Sqrt(p.Pos[0] * p.Pos[0] + p.Pos[1] * p.Pos[1] + p.Pos[2] * p.Pos[2]));
                    R = Math.Max(30, mx + (d.S.G?.D2 ?? 40) / 2);
                }
                return new Built(d, meshes, R, d == null ? "invalid inputs (module > 0 and at least 6 teeth)" : null, sw.Elapsed);
            }
            catch (Exception ex) { return new Built(null, new(), 50, ex.Message, sw.Elapsed); }
        });
        if (seq != _designSeq) return;   // a newer edit is already on its way
        if (built.D == null) { StatusText.Text = "Not built: " + built.Error; _firstRender?.TrySetResult(); return; }
        bool first = _design == null || _design.Asm.Mech != built.D.Asm.Mech;
        _design = built.D; _radius = built.Radius; _theta = 0;
        ShowAssembly(built.Meshes);
        ShowResults();
        if (first) ZoomIso();
        StatusText.Text = $"{built.D.Asm.Parts.Count} parts · designed and meshed in {built.Took.TotalMilliseconds:0} ms";
        _firstRender?.TrySetResult();
    }

    void ClearScene() { Root.Children.Clear(); _models.Clear(); }

    void ShowAssembly(Dictionary<Part, MeshData> meshes)
    {
        ClearScene();
        foreach (var (p, m) in meshes)
        {
            var geo = new MeshGeometry3D
            {
                Positions = new Vector3Collection(Enumerable.Range(0, m.P.Count / 3).Select(i => new Vector3(m.P[3 * i], m.P[3 * i + 1], m.P[3 * i + 2]))),
                Normals = new Vector3Collection(Enumerable.Range(0, m.N.Count / 3).Select(i => new Vector3(m.N[3 * i], m.N[3 * i + 1], m.N[3 * i + 2]))),
                Indices = new IntCollection(m.I),
            };
            var model = new MeshGeometryModel3D { Geometry = geo, Material = MaterialFor(p, false), CullMode = SharpDX.Direct3D11.CullMode.None, Tag = p };
            if (Roles.TryGetValue(p.Role, out var rc) && rc.o < 1) model.IsTransparent = true;
            _models[p] = model; Root.Children.Add(model);
        }
        UpdateTransforms(); ApplyHousingVisibility();
        ViewTitle.Text = Mechs.First(x => x.id == _project.Mechanism).label;
        var g = _design!.S.G!;
        ViewSub.Text = $"z{g.Z1} : z{g.Z2} · m {g.M} · ratio {Mx.Fu((double)g.Z2 / g.Z1, 3)} : 1 · a = {Mx.Fu(g.Cd, 2)} mm";
        FillTree();
    }

    PhongMaterial MaterialFor(Part p, bool hl)
    {
        var (c, o) = Roles.TryGetValue(p.Role, out var v) ? v : (0x888888u, 1.0);
        var col = new Color4(((c >> 16) & 255) / 255f, ((c >> 8) & 255) / 255f, (c & 255) / 255f, (float)o);
        if (hl) col = new Color4(Math.Min(1, col.Red * .6f + .4f), Math.Min(1, col.Green * .6f + .1f), Math.Min(1, col.Blue * .6f + .1f), Math.Max(col.Alpha, .6f));
        return new PhongMaterial
        {
            DiffuseColor = col, AmbientColor = new Color4(col.Red * .35f, col.Green * .35f, col.Blue * .35f, 1),
            SpecularColor = p.Role is "shaft" or "bearing" or "pin" ? new Color4(.85f, .85f, .85f, 1) : new Color4(.25f, .25f, .25f, 1),
            SpecularShininess = p.Role is "shaft" or "bearing" or "pin" ? 60 : 24, EmissiveColor = hl ? new Color4(.25f, .08f, .02f, 1) : new Color4(0, 0, 0, 1),
        };
    }

    void UpdateTransforms()
    {
        if (_design == null) return;
        double k = ExplodeSlider.Value, s = _radius * .55;
        var flip = Mat4.RotX(Math.PI / 2);
        foreach (var (p, model) in _models)
        {
            var e = p.Explode ?? new double[3];
            var m = flip * Mat4.Translation(e[0] * k * s, e[1] * k * s, e[2] * k * s) * KernelSpec.Placement(p, true);
            var E = m.E;
            model.Transform = new MatrixTransform3D(new Matrix3D(E[0], E[1], E[2], E[3], E[4], E[5], E[6], E[7], E[8], E[9], E[10], E[11], E[12], E[13], E[14], E[15]));
        }
    }

    void OnFrame(object? s, EventArgs e)
    {
        if (AnimateBox.IsChecked != true || _design?.Asm.Update == null) return;
        _theta += .02; _design.Asm.Update(_theta); UpdateTransforms();
    }

    void OnAnimate(object s, RoutedEventArgs e)
    {
        if (AnimateBox.IsChecked != true && _design?.Asm.Update != null) { _theta = 0; _design.Asm.Update(0); UpdateTransforms(); }
    }

    void OnExplode(object s, RoutedPropertyChangedEventArgs<double> e) => UpdateTransforms();
    void OnHousingVis(object s, RoutedEventArgs e) => ApplyHousingVisibility();
    void ApplyHousingVisibility()
    {
        if (HousingBox == null) return;
        bool show = HousingBox.IsChecked == true;
        foreach (var (p, m) in _models) if (p.Role == "housing" || p.Group == "Hardware") m.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    void ZoomIso()
    {
        double R = _radius * 2.6;
        View.Camera.Position = new Point3D(R * .62, -R * .78, R * .55); View.Camera.LookDirection = new Vector3D(-R * .62, R * .78, -R * .55); View.Camera.UpDirection = new Vector3D(0, 0, 1);
        View.ZoomExtents(0);
    }
    void OnViewIso(object s, RoutedEventArgs e) => ZoomIso();
    void OnViewFront(object s, RoutedEventArgs e) { View.Camera.LookDirection = new Vector3D(0, 1, 0); View.Camera.UpDirection = new Vector3D(0, 0, 1); View.ZoomExtents(300); }
    void OnViewTop(object s, RoutedEventArgs e) { View.Camera.LookDirection = new Vector3D(0, 0, -1); View.Camera.UpDirection = new Vector3D(0, 1, 0); View.ZoomExtents(300); }
    void OnViewFit(object s, RoutedEventArgs e) => View.ZoomExtents(300);

    // =========================================================== results / checks / parts
    void ShowResults()
    {
        Results.Children.Clear(); Checks.Children.Clear();
        var d = _design!; var g = d.S.G!;
        void R(string k, string v) { var gr = Row2(k, v); Results.Children.Add(gr); }
        R("Ratio", $"{Mx.Fu((double)g.Z2 / g.Z1, 3)} : 1");
        R("Centre distance (assembly)", $"{Mx.Fu(g.Cd, 3)} mm");
        R("Pitch diameters", $"{Mx.Fu(g.D1, 2)} / {Mx.Fu(g.D2, 2)} mm");
        R("Output torque (η = 1)", $"{Mx.Fu(_project.Req.T * g.Z2 / g.Z1, 2)} N·m");
        foreach (var row in d.Plan)
            R(row.Label, $"Ø{Mx.Fu(row.D, 0)} · {row.B.Name} ({row.B.d}×{row.B.D}×{row.B.B}) · L10h {(double.IsFinite(row.Ev?.L10 ?? double.NaN) ? Mx.Fu(Math.Min(row.Ev!.L10, 9.99e6), 0) : "∞")} h");
        R("Housing wall", $"{Mx.Fu(d.S.WallT, 2)} mm ({d.S.Mat})");
        R("Fit allowances", $"seat +{Mx.Fu(d.S.Fit!.Seat, 2)} · bore +{Mx.Fu(d.S.Fit.Bore, 2)} mm");
        R("Bearing span", $"{Mx.Fu(d.Asm.Span, 1)} mm");

        void C(string level, string text)
        {
            var b = new Border { Margin = new Thickness(0, 2, 0, 2), Padding = new Thickness(8, 4, 8, 4), CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(level == "fail" ? Color.FromRgb(0xFD, 0xEC, 0xEC) : level == "warn" ? Color.FromRgb(0xFE, 0xF5, 0xE0) : Color.FromRgb(0xE8, 0xF7, 0xF3)) };
            b.Child = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
            Checks.Children.Add(b);
        }
        foreach (var row in d.Plan)
        {
            if (row.Fail) C("fail", $"{row.Label}: {row.B.Name} — {string.Join("; ", row.Ev?.Why ?? new())}");
            else C("pass", $"{row.Label}: {row.B.Name} ≥ Ø{Mx.Fu(row.Need, 2)}{(double.IsFinite(row.DMin) ? $" (min Ø{Mx.Fu(row.DMin, 2)} @ {Mx.Fu(row.T, 2)} N·m)" : "")} · {row.Res?.Reason ?? (row.Auto ? "auto" : "your choice")}");
        }
        if (g.Z1 < 17 || g.Z2 < 17) C("warn", "Low tooth count: standard 20° full-depth involute may undercut. Consider profile shift or more teeth.");
        if (g.Face < 6 * g.M) C("warn", "Face width is below 6 modules; check load capacity and print quality.");
        if (g.Fam == "helical" && Math.Abs(g.Beta / Mx.DEG) > 30) C("warn", "Large helix angle increases axial thrust and complicates printing.");
        foreach (var (lvl, t) in d.Asm.Notes) C(lvl, t);
    }

    Grid Row2(string k, string v)
    {
        var gr = new Grid { Margin = new Thickness(0, 1, 0, 1) };
        gr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        gr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
        gr.Children.Add(new TextBlock { Text = k, Foreground = (Brush)FindResource("Muted"), TextWrapping = TextWrapping.Wrap });
        var t = new TextBlock { Text = v, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("Ink") }; Grid.SetColumn(t, 1); gr.Children.Add(t);
        return gr;
    }

    void FillTree()
    {
        PartTree.Items.Clear();
        foreach (var grp in _design!.Asm.Parts.GroupBy(p => p.Group ?? (p.Role == "housing" ? "Housing" : "Other")))
        {
            var gi = new TreeViewItem { Header = new TextBlock { Text = $"{grp.Key} ({grp.Count()})", FontWeight = FontWeights.SemiBold }, IsExpanded = true };
            foreach (var p in grp)
            {
                var (c, _) = Roles.TryGetValue(p.Role, out var v) ? v : (0x888888u, 1.0);
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                sp.Children.Add(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 6, 0),
                    Background = new SolidColorBrush(Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c)) });
                sp.Children.Add(new TextBlock { Text = p.Name + (p.Printable ? "  · print" : p.Bought ? "  · buy" : "") });
                gi.Items.Add(new TreeViewItem { Header = sp, Tag = p });
            }
            PartTree.Items.Add(gi);
        }
    }

    void OnPartSelected(object s, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is TreeViewItem { Tag: Part p }) Select(p, fromTree: true);
    }

    void OnMouseDown3D(object? s, RoutedEventArgs e)
    {
        if (e is MouseDown3DEventArgs a && a.HitTestResult?.ModelHit is MeshGeometryModel3D m && m.Tag is Part p) Select(p, fromTree: false);
    }

    void Select(Part? p, bool fromTree)
    {
        if (_selected != null && _models.TryGetValue(_selected, out var old)) old.Material = MaterialFor(_selected, false);
        _selected = p;
        ExportPartBtn.IsEnabled = p != null;
        if (p == null) { PartInfo.Text = ""; return; }
        if (_models.TryGetValue(p, out var mm)) mm.Material = MaterialFor(p, true);
        var sb = new StringBuilder();
        sb.AppendLine(p.Name);
        sb.AppendLine(p.Printable ? "Printed part" : p.Bought ? "Bought part" : p.Role);
        if (!string.IsNullOrEmpty(p.Std)) sb.AppendLine(p.Std);
        if (p.Extra.TryGetValue("info", out var info) && info is Dictionary<string, object> di) foreach (var (k, v) in di) sb.AppendLine($"{k}: {v}");
        if (p.Extra.TryGetValue("mfg", out var mfg) && mfg is Dictionary<string, object> dm)
            sb.AppendLine($"print: {dm.GetValueOrDefault("orient")} · min wall {Mx.Fu(Convert.ToDouble(dm.GetValueOrDefault("minWall") ?? 0.0), 2)} mm · supports {((bool)(dm.GetValueOrDefault("support") ?? false) ? "yes" : "no")}");
        if (!string.IsNullOrEmpty(p.PrintNote)) sb.AppendLine(p.PrintNote);
        var spec = KernelSpec.PartSpec(p);
        if (spec != null) sb.AppendLine($"CAD: {(string?)spec["kind"]}{(spec["layers"] is System.Text.Json.Nodes.JsonArray L ? $", {L.Count} layer(s)" : "")}{(spec["layers"]?.ToJsonString().Contains("\"k\":\"g") == true ? ", involute teeth" : "")}");
        PartInfo.Text = sb.ToString().TrimEnd();
        if (!fromTree)
            foreach (TreeViewItem g in PartTree.Items) foreach (TreeViewItem it in g.Items) if (it.Tag == p) { it.IsSelected = true; it.BringIntoView(); }
    }

    // =========================================================== export through the kernel
    void SetBusy(bool on, string text)
    {
        Busy.Visibility = on ? Visibility.Visible : Visibility.Collapsed; CancelBtn.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        ExportBtn.IsEnabled = !on; StatusText.Text = text;
    }
    void OnCancel(object s, RoutedEventArgs e) => _jobCts?.Cancel();

    string JobDir() => Path.Combine(KernelClient.ProfileFolder, "cad-out", DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));

    async Task<KernelClient.Result?> RunJob(System.Text.Json.Nodes.JsonObject job, string label)
    {
        if (!_kernel.Ready) { MessageBox.Show(this, "The CAD kernel was not found. Use CAD kernel → Set kernel location… and pick mtd-kernel.exe (or a folder with step_service.py).", "STEP export"); return null; }
        _jobCts = new CancellationTokenSource();
        SetBusy(true, $"Building {label} in the CAD kernel…");
        try { return await _kernel.BuildAsync(job, JobDir(), _jobCts.Token); }
        finally { SetBusy(false, StatusText.Text); }
    }

    async void OnExportAssembly(object s, RoutedEventArgs e)
    {
        if (_design == null) return;
        var dlg = new SaveFileDialog { Filter = "STEP (*.step)|*.step", FileName = $"{_project.Mechanism}_assembly.step" };
        if (dlg.ShowDialog(this) != true) return;
        var job = KernelSpec.Job(_design.Asm, null)!; job["name"] = Path.GetFileNameWithoutExtension(dlg.FileName);
        var r = await RunJob(job, "the assembly");
        Report(r, dlg.FileName);
    }

    async void OnExportPart(object s, RoutedEventArgs e)
    {
        if (_selected == null) { MessageBox.Show(this, "Select a part first (click it in the 3D view or the parts list).", "STEP export"); return; }
        var job = KernelSpec.Job(null, _selected);
        if (job == null) { MessageBox.Show(this, "This part has no CAD description.", "STEP export"); return; }
        var dlg = new SaveFileDialog { Filter = "STEP (*.step)|*.step", FileName = Safe(_selected.Name) + ".step" };
        if (dlg.ShowDialog(this) != true) return;
        job["name"] = Path.GetFileNameWithoutExtension(dlg.FileName);
        Report(await RunJob(job, _selected.Name), dlg.FileName);
    }

    async void OnExportPrinted(object s, RoutedEventArgs e)
    {
        if (_design == null) return;
        var dlg = new OpenFolderDialog { Title = "Folder for the printed parts' STEP files" };
        if (dlg.ShowDialog(this) != true) return;
        int ok = 0, bad = 0;
        foreach (var p in _design.Asm.Parts.Where(p => p.Printable))
        {
            var job = KernelSpec.Job(null, p); if (job == null) { bad++; continue; }
            job["name"] = Safe(p.Name);
            var r = await RunJob(job, p.Name);
            if (r is { Ok: true, StepPath: not null }) { File.Copy(r.StepPath, Path.Combine(dlg.FolderName, Safe(p.Name) + ".step"), true); ok++; } else bad++;
            if (_jobCts?.IsCancellationRequested == true) break;
        }
        StatusText.Text = $"{ok} printed part(s) exported to {dlg.FolderName}" + (bad > 0 ? $", {bad} failed" : "");
    }

    void Report(KernelClient.Result? r, string target)
    {
        if (r == null) return;
        if (!r.Ok || r.StepPath == null) { StatusText.Text = "STEP export failed: " + r.Error; MessageBox.Show(this, r.Error, "STEP export failed", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        File.Copy(r.StepPath, target, true);
        var rep = r.Report;
        StatusText.Text = $"STEP written: {Path.GetFileName(target)} · {(int?)rep?["solids"]} solid(s), {(int?)rep?["faces"]} faces, valid {(bool?)rep?["valid"]} · {r.Elapsed.TotalSeconds:0.0} s";
    }

    static string Safe(string s) => string.Concat(s.Select(ch => char.IsLetterOrDigit(ch) || ch is '.' or '_' or '-' or ' ' ? ch : '_')).Trim();

    // =========================================================== kernel / agent
    void OnKernelStatus(object s, RoutedEventArgs e) =>
        MessageBox.Show(this, $"CAD kernel: {_kernel.Describe()}\n\nThe kernel runs in its own process; STEP files are built from the same design data the 3D view shows.", "CAD kernel");

    void OnKernelSet(object s, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "CAD kernel (mtd-kernel.exe; step_service.py)|mtd-kernel.exe;step_service.py", Title = "Pick mtd-kernel.exe or step_service.py" };
        if (dlg.ShowDialog(this) != true) return;
        var path = dlg.FileName.EndsWith(".py", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(dlg.FileName)! : dlg.FileName;
        if (_kernel.TrySet(path)) { _kernel.Save(); KernelText.Text = "CAD kernel: " + Path.GetFileName(_kernel.Describe()); KernelText.ToolTip = _kernel.Describe(); }
        else MessageBox.Show(this, "That is not a CAD kernel.", "CAD kernel");
    }

    async void OnRunAgent(object s, RoutedEventArgs e) => await RunAgentAsync(false);

    async Task RunAgentAsync(bool closeAfter)
    {
        if (_firstRender != null) await _firstRender.Task;
        var agent = new Agent(line => Dispatcher.Invoke(() => StatusText.Text = line));
        agent.Extra.Add(("window opened and the 3D view shows the assembly", _models.Count > 0 && _design != null && _models.Count == _design.Asm.Parts.Count,
            $"{_models.Count} models for {_design?.Asm.Parts.Count ?? 0} parts, {_models.Values.Sum(m => (m.Geometry as MeshGeometry3D)?.Indices?.Count ?? 0) / 3} triangles"));
        // the UI must stay responsive while the kernel works: measure the dispatcher's latency during the run
        var lat = new List<double>(); var probe = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) }; var last = DateTime.Now;
        var t0 = DateTime.Now; var stalls = new List<string>(); probe.Tick += (_, _) => { var now = DateTime.Now; var d = (now - last).TotalMilliseconds - 100; lat.Add(d); if (d > 300) stalls.Add($"{d:0} ms at +{(now - t0).TotalSeconds:0.0} s"); last = now; }; probe.Start();
        SetBusy(true, "Self-test running…");
        var (pass, fail, path) = await Task.Run(() => agent.RunAsync(_kernel));
        probe.Stop(); SetBusy(false, "");
        double worst = lat.Count > 0 ? lat.Max() : 0;
        File.AppendAllText(path, $"[{(worst < 500 ? "PASS" : "FAIL")}] window stayed responsive during kernel jobs — worst UI-thread delay {worst:0} ms over {lat.Count} probes; stalls: {string.Join(" ; ", stalls)}{Environment.NewLine}");
        if (worst >= 500) fail++; else pass++;
        File.AppendAllText(path, $"RESULT (with window checks): {pass} passed, {fail} failed{Environment.NewLine}");
        StatusText.Text = $"Self-test: {pass} passed, {fail} failed — {path}";
        if (closeAfter) Close();
    }

    // =========================================================== project files
    static readonly JsonSerializerOptions JsonOpts = new() { IncludeFields = true, WriteIndented = true };

    void OnNew(object s, RoutedEventArgs e) { _project = new Project(); _projectPath = null; SelectMech(_project.Mechanism); BuildFields(); ScheduleRecalc(); Title = "Mechanical Transmission Designer"; }

    void OnOpen(object s, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "MTD project (*.mtd)|*.mtd" };
        if (dlg.ShowDialog(this) == true) { LoadProject(dlg.FileName); BuildFields(); ScheduleRecalc(); }
    }

    void LoadProject(string path)
    {
        try
        {
            _project = JsonSerializer.Deserialize<Project>(File.ReadAllText(path), JsonOpts) ?? new Project();
            _projectPath = path; Title = $"{Path.GetFileNameWithoutExtension(path)} — Mechanical Transmission Designer";
            SelectMech(_project.Mechanism);
        }
        catch (Exception ex) { MessageBox.Show(this, "Could not open the project: " + ex.Message, "Open"); }
    }

    void OnSave(object s, RoutedEventArgs e) { if (_projectPath == null) OnSaveAs(s, e); else SaveTo(_projectPath); }
    void OnSaveAs(object s, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog { Filter = "MTD project (*.mtd)|*.mtd", FileName = (_project.Name ?? "project") + ".mtd" };
        if (dlg.ShowDialog(this) == true) SaveTo(dlg.FileName);
    }
    void SaveTo(string path)
    {
        File.WriteAllText(path, JsonSerializer.Serialize(_project, JsonOpts)); _projectPath = path;
        Title = $"{Path.GetFileNameWithoutExtension(path)} — Mechanical Transmission Designer"; StatusText.Text = "Saved " + path;
    }

    void OnExit(object s, RoutedEventArgs e) => Close();
    void OnAbout(object s, RoutedEventArgs e) =>
        MessageBox.Show(this, "Mechanical Transmission Designer — native Windows app (preview)\n\nWPF + DirectX 3D view; STEP built by the OpenCascade (CadQuery) kernel in its own process.\nPorted mechanisms: spur and helical gear pairs.", "About");

    protected override void OnClosed(EventArgs e) { CompositionTarget.Rendering -= OnFrame; _jobCts?.Cancel(); base.OnClosed(e); }
}
