using LibTessDotNet;
using static Mtd.Core.Geometry.Mx;

namespace Mtd.Core.Geometry;

/// <summary>Triangle mesh: flat-shaded where creased, smooth along curved walls.</summary>
public sealed class MeshData
{
    public List<float> P = new(), N = new(); public List<int> I = new();
    public int V(double x, double y, double z, double nx, double ny, double nz)
    {
        P.Add((float)x); P.Add((float)y); P.Add((float)z); N.Add((float)nx); N.Add((float)ny); N.Add((float)nz); return P.Count / 3 - 1;
    }
    public void T(int a, int b, int c) { if (a != b && b != c && a != c) { I.Add(a); I.Add(b); I.Add(c); } }
    public int Triangles => I.Count / 3;
    public void Append(MeshData m, Mat4? xf)
    {
        int b = P.Count / 3;
        for (int i = 0; i < m.P.Count; i += 3)
        {
            if (xf == null) { P.Add(m.P[i]); P.Add(m.P[i + 1]); P.Add(m.P[i + 2]); N.Add(m.N[i]); N.Add(m.N[i + 1]); N.Add(m.N[i + 2]); continue; }
            var (x, y, z) = xf.Apply(m.P[i], m.P[i + 1], m.P[i + 2]); var (nx, ny, nz) = xf.ApplyDir(m.N[i], m.N[i + 1], m.N[i + 2]);
            P.Add((float)x); P.Add((float)y); P.Add((float)z); N.Add((float)nx); N.Add((float)ny); N.Add((float)nz);
        }
        foreach (var i in m.I) I.Add(b + i);
    }
}

/// <summary>
/// Preview meshes from the same design descriptions the kernel gets (so what you see is what exports).
/// Layers are drawn as closed prisms (twist / taper sliced), revolves as lathes; STEP is always built by the kernel.
/// </summary>
public static class Mesher
{
    const double Crease = 0.85;   // cos ≈ 32°: sharper corners get split normals

    public static MeshData Build(Solid s)
    {
        var m = new MeshData();
        switch (s)
        {
            case PrismSolid p: Layer(m, p.Outer, p.Holes, p.Z0, p.Z0 + p.H, p.Twist, p.ScaleTop); break;
            case LayersSolid ls: foreach (var l in ls.Layers) Layer(m, l.Outer, l.Holes, l.Z0, l.Z1, l.Twist, l.ScaleTop); break;
            case StackSolid st: foreach (var l in st.Layers) Layer(m, l.Outer, st.Holes, l.Z0, l.Z1, 0, 1); break;
            case LayeredSolid ly: foreach (var l in ly.Levels) Layer(m, l.Outer.L, l.Holes.Select(h => h.L).ToList(), l.Z0, l.Z1, 0, 1); break;
            case SteppedSolid sp:
                Layer(m, sp.BaseOuter, sp.BaseHoles.Concat(sp.Islands.Where(i => i.Side < 0 && false).SelectMany(i => i.Holes)).ToList(), sp.Z0, sp.Z1, 0, 1);
                foreach (var I in sp.Islands)
                {
                    bool top = I.Side > 0; double za = top ? sp.Z1 : sp.Z0 - I.H, zb = top ? sp.Z1 + I.H : sp.Z0;
                    Layer(m, I.Outer, I.Holes, za, zb, 0, 1);
                }
                break;
            case LatheSolid lt: Lathe(m, lt.Loop, lt.Seg); break;
            case PrimitiveSolid pr:
                if (pr.Kind == PrimitiveSolid.Kinds.Sphere) Sphere(m, pr.R, 14, 10);
                else Lathe(m, new() { new[] { 0.0, -pr.L / 2 }, new[] { pr.R2, -pr.L / 2 }, new[] { pr.R, pr.L / 2 }, new[] { 0.0, pr.L / 2 } }, 10);
                break;
            case WormSolid w: Worm(m, w); break;
        }
        return m;
    }

    // ---------------- extruded layer (with twist / taper) ----------------
    static void Layer(MeshData m, Loop outer, List<Loop> holes, double z0, double z1, double tw, double sT)
    {
        var O = G3.Ccw(outer); if (O.Count < 3) return;
        var H = holes.Select(h => G3.Cw(h)).Where(h => h.Count >= 3).ToList();
        int S = (tw != 0 || sT != 1) ? (int)Math.Min(160, Math.Max(4, Math.Ceiling(Math.Abs(tw) / (4 * DEG)))) : 1;
        double h = z1 - z0;
        (double x, double y, double z) Xf(double[] p, int i)
        {
            double f = (double)i / S, a = tw * f, s = 1 + (sT - 1) * f, c = Math.Cos(a), sn = Math.Sin(a);
            return (s * (p[0] * c - p[1] * sn), s * (p[0] * sn + p[1] * c), z0 + h * f);
        }
        foreach (var L in new[] { O }.Concat(H)) Walls(m, L, S, Xf);
        Caps(m, O, H, Xf, 0, false); Caps(m, O, H, Xf, S, true);
    }

    static void Walls(MeshData m, Loop L, int S, Func<double[], int, (double x, double y, double z)> Xf)
    {
        int n = L.Count; var nrm = new double[n][];
        for (int j = 0; j < n; j++) { var a = L[j]; var b = L[(j + 1) % n]; double dx = b[0] - a[0], dy = b[1] - a[1], l = Hypot(dx, dy); if (l == 0) l = 1; nrm[j] = new[] { dy / l, -dx / l }; }
        for (int j = 0; j < n; j++)
        {
            var a = L[j]; var b = L[(j + 1) % n];
            // vertex normals: average with the neighbour edge when the corner is smooth
            var na = nrm[j]; var np = nrm[(j - 1 + n) % n]; var nn = nrm[(j + 1) % n];
            double[] nA = na[0] * np[0] + na[1] * np[1] > Crease ? Norm2(na[0] + np[0], na[1] + np[1]) : na;
            double[] nB = na[0] * nn[0] + na[1] * nn[1] > Crease ? Norm2(na[0] + nn[0], na[1] + nn[1]) : na;
            int prevA = -1, prevB = -1;
            for (int i = 0; i <= S; i++)
            {
                var qa = Xf(a, i); var qb = Xf(b, i);
                var (ax, ay) = RotN(nA, a, i, Xf); var (bx, by) = RotN(nB, b, i, Xf);
                int va = m.V(qa.x, qa.y, qa.z, ax, ay, 0), vb = m.V(qb.x, qb.y, qb.z, bx, by, 0);
                if (i > 0) { m.T(prevA, prevB, vb); m.T(prevA, vb, va); }
                prevA = va; prevB = vb;
            }
        }
    }

    // the normal turns with the twist (taper slope is ignored for shading)
    static (double, double) RotN(double[] n, double[] p, int i, Func<double[], int, (double x, double y, double z)> Xf)
    {
        var q0 = Xf(new[] { 1.0, 0.0 }, i); var c0 = Xf(new[] { 0.0, 0.0 }, i);
        double cx = q0.x - c0.x, cy = q0.y - c0.y, l = Hypot(cx, cy); if (l == 0) return (n[0], n[1]);
        cx /= l; cy /= l; return (n[0] * cx - n[1] * cy, n[0] * cy + n[1] * cx);
    }

    static double[] Norm2(double x, double y) { double l = Hypot(x, y); return l > 0 ? new[] { x / l, y / l } : new[] { x, y }; }

    static void Caps(MeshData m, Loop O, List<Loop> H, Func<double[], int, (double x, double y, double z)> Xf, int i, bool up)
    {
        var tess = new Tess();
        foreach (var L in new[] { O }.Concat(H))
            tess.AddContour(L.Select(p => new ContourVertex(new Vec3((float)p[0], (float)p[1], 0))).ToArray(), ContourOrientation.Original);
        tess.Tessellate(WindingRule.EvenOdd, ElementType.Polygons, 3);
        if (tess.Elements == null) return;
        var ids = new int[tess.VertexCount];
        for (int k = 0; k < tess.VertexCount; k++)
        {
            var v = tess.Vertices[k].Position; var q = Xf(new double[] { v.X, v.Y }, i);
            ids[k] = m.V(q.x, q.y, q.z, 0, 0, up ? 1 : -1);
        }
        for (int t = 0; t < tess.ElementCount; t++)
        {
            int a = tess.Elements[t * 3], b = tess.Elements[t * 3 + 1], c = tess.Elements[t * 3 + 2];
            if (a < 0 || b < 0 || c < 0) continue;
            var A = tess.Vertices[a].Position; var B = tess.Vertices[b].Position; var C = tess.Vertices[c].Position;
            double cr = (B.X - A.X) * (C.Y - A.Y) - (B.Y - A.Y) * (C.X - A.X);
            bool ccw = cr > 0;
            if (ccw == up) m.T(ids[a], ids[b], ids[c]); else m.T(ids[a], ids[c], ids[b]);
        }
    }

    // ---------------- lathe ----------------
    static void Lathe(MeshData m, List<double[]> loop0, int seg)
    {
        var loop = G3.Clean(loop0.Select(p => new[] { Math.Max(0, p[0]), p[1] })).ToList();
        // orientation: the (r, z) loop must be CCW for outward normals
        if (G3.Area(loop) < 0) loop.Reverse();
        int n = loop.Count;
        for (int j = 0; j < n; j++)
        {
            var a = loop[j]; var b = loop[(j + 1) % n];
            double dr = b[0] - a[0], dz = b[1] - a[1], l = Hypot(dr, dz); if (l < 1e-12) continue;
            double nr = dz / l, nz = -dr / l;   // outward normal in the (r, z) plane of a CCW loop
            int pa = -1, pb = -1, fa = -1, fb = -1;
            for (int s = 0; s <= seg; s++)
            {
                double ang = TAU * s / seg, c = Math.Cos(ang), sn = Math.Sin(ang);
                int va = m.V(a[0] * c, a[0] * sn, a[1], nr * c, nr * sn, nz), vb = m.V(b[0] * c, b[0] * sn, b[1], nr * c, nr * sn, nz);
                if (s > 0) { m.T(pa, vb, pb); m.T(pa, va, vb); }
                else { fa = va; fb = vb; }
                pa = va; pb = vb;
            }
        }
    }

    static void Sphere(MeshData m, double r, int nu, int nv)
    {
        var rows = new List<int[]>();
        for (int i = 0; i <= nv; i++)
        {
            double th = Math.PI * i / nv; var row = new int[nu + 1];
            for (int j = 0; j <= nu; j++) { double ph = TAU * j / nu, x = Math.Sin(th) * Math.Cos(ph), y = Math.Sin(th) * Math.Sin(ph), z = Math.Cos(th); row[j] = m.V(r * x, r * y, r * z, x, y, z); }
            rows.Add(row);
        }
        for (int i = 0; i < nv; i++) for (int j = 0; j < nu; j++) { m.T(rows[i][j], rows[i + 1][j], rows[i + 1][j + 1]); m.T(rows[i][j], rows[i + 1][j + 1], rows[i][j + 1]); }
    }

    // ---------------- worm (approximate thread surface for the preview) ----------------
    static void Worm(MeshData m, WormSolid w)
    {
        double rp = w.Q * w.M / 2, ra = rp + w.M, rf = rp - 1.25 * w.M, lead = w.Starts * Math.PI * w.M;
        int nz = (int)Math.Clamp(Math.Ceiling((w.Z1 - w.Z0) / (lead / 24)), 24, 800), nphi = 64;
        Func<double, double, double> R = (z, a) =>
        {
            double u = ((a / TAU * w.Starts - (z / lead) * w.Starts - w.Phase / TAU * w.Starts) % 1 + 1) % 1;
            double tri = Math.Abs(u - .5) * 2;   // 0 at the flank centre … 1
            return rf + (ra - rf) * Math.Clamp((1 - tri) * 1.6 - .3, 0, 1);
        };
        var rows = new List<int[]>();
        for (int i = 0; i <= nz; i++)
        {
            double z = w.Z0 + (w.Z1 - w.Z0) * i / nz; var row = new int[nphi + 1];
            for (int j = 0; j <= nphi; j++) { double a = TAU * j / nphi, r = R(z, a); row[j] = m.V(r * Math.Cos(a), r * Math.Sin(a), z, Math.Cos(a), Math.Sin(a), 0); }
            rows.Add(row);
        }
        for (int i = 0; i < nz; i++) for (int j = 0; j < nphi; j++) { m.T(rows[i][j], rows[i][j + 1], rows[i + 1][j + 1]); m.T(rows[i][j], rows[i + 1][j + 1], rows[i + 1][j]); }
        var bore = w.Bore > 0 ? w.Bore / 2 : 0.0;
        foreach (var (z, up) in new[] { (w.Z0, false), (w.Z1, true) })
        {
            var o = new Loop(Enumerable.Range(0, nphi).Select(j => { double a = TAU * j / nphi, r = R(z, a); return new[] { r * Math.Cos(a), r * Math.Sin(a) }; }));
            var holes = bore > 0 ? new List<Loop> { G3.Circle(bore, 32) } : new List<Loop>();
            Caps(m, G3.Ccw(o), holes.Select(h => G3.Cw(h)).ToList(), (p, _) => (p[0], p[1], z), 0, up);
        }
    }
}
