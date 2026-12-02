using System.Globalization;

namespace Mtd.Core.Geometry;

/// <summary>Numeric helpers with the page's exact semantics (TAU, DEG, clamp, fu).</summary>
public static class Mx
{
    public const double TAU = 2 * Math.PI, DEG = Math.PI / 180;
    public static double Clamp(double x, double a, double b) => Math.Min(b, Math.Max(a, x));
    public static double Hypot(double x, double y) => Math.Sqrt(x * x + y * y);

    /// <summary>JS fu(): fixed decimals, "—" for non-finite, tiny values print as 0.</summary>
    public static string Fu(double x, int d = 2, string unit = "")
    {
        if (!double.IsFinite(x)) return "—";
        if (Math.Abs(x) < 5e-13) x = 0;
        return ToFixed(x, d) + (unit.Length > 0 ? " " + unit : "");
    }

    /// <summary>JS Number.prototype.toFixed (round half away from zero on the decimal value).</summary>
    public static string ToFixed(double x, int d) =>
        Math.Round((decimal)x, d, MidpointRounding.AwayFromZero).ToString("F" + d, CultureInfo.InvariantCulture);

    /// <summary>+(+v).toFixed(5) as used by the kernel bridge for loop points.</summary>
    public static double Round5(double v) => double.IsFinite(v) ? (double)Math.Round((decimal)v, 5, MidpointRounding.AwayFromZero) : v;

    /// <summary>JS String(number) for labels (integers without decimals).</summary>
    public static string JsNum(double v) => v.ToString("R", CultureInfo.InvariantCulture);
}

/// <summary>Tag carried by a gear outline: the kernel rebuilds the teeth from these parameters (mtd_gear).</summary>
public sealed record GearTag(string K, double M, int Z, double Pa, double Back);

/// <summary>A closed 2D outline: points [x, y]; a gear outline also carries its parameters.</summary>
public sealed class Loop : List<double[]>
{
    public GearTag? Gear { get; init; }
    public Loop() { }
    public Loop(IEnumerable<double[]> pts, GearTag? gear = null) : base(pts) { Gear = gear; }
    public Loop Map(Func<double[], double[]> f) => new(this.Select(f));
}

/// <summary>A keyed loop of a layered solid (same key in adjacent levels = the same wall continuing).</summary>
public sealed record KLoop(string K, Loop L);

/// <summary>4×4 matrix, column-major like THREE.Matrix4 (elements e[0..15]).</summary>
public sealed class Mat4
{
    public readonly double[] E = new double[16];
    public Mat4() { E[0] = E[5] = E[10] = E[15] = 1; }
    public Mat4 Clone() { var m = new Mat4(); Array.Copy(E, m.E, 16); return m; }

    public static Mat4 Translation(double x, double y, double z) { var m = new Mat4(); m.E[12] = x; m.E[13] = y; m.E[14] = z; return m; }
    public static Mat4 RotX(double t) { var m = new Mat4(); double c = Math.Cos(t), s = Math.Sin(t); m.E[5] = c; m.E[9] = -s; m.E[6] = s; m.E[10] = c; return m; }
    public static Mat4 RotY(double t) { var m = new Mat4(); double c = Math.Cos(t), s = Math.Sin(t); m.E[0] = c; m.E[8] = s; m.E[2] = -s; m.E[10] = c; return m; }
    public static Mat4 RotZ(double t) { var m = new Mat4(); double c = Math.Cos(t), s = Math.Sin(t); m.E[0] = c; m.E[4] = -s; m.E[1] = s; m.E[5] = c; return m; }

    /// <summary>THREE compose(position, quaternion from Euler XYZ, scale s).</summary>
    public static Mat4 Compose(double x, double y, double z, double rx = 0, double ry = 0, double rz = 0, double s = 1)
    {
        var m = new Mat4(); var te = m.E;
        double a = Math.Cos(rx), b = Math.Sin(rx), c = Math.Cos(ry), d = Math.Sin(ry), e = Math.Cos(rz), f = Math.Sin(rz);
        double ae = a * e, af = a * f, be = b * e, bf = b * f;
        te[0] = c * e * s; te[4] = -c * f * s; te[8] = d * s;
        te[1] = (af + be * d) * s; te[5] = (ae - bf * d) * s; te[9] = -b * c * s;
        te[2] = (bf - ae * d) * s; te[6] = (be + af * d) * s; te[10] = a * c * s;
        te[12] = x; te[13] = y; te[14] = z;
        return m;
    }
    public static Mat4 Compose(double[]? pos, double[]? rot) =>
        Compose(pos?[0] ?? 0, pos?[1] ?? 0, pos?[2] ?? 0, rot?[0] ?? 0, rot?[1] ?? 0, rot?[2] ?? 0);

    /// <summary>this = this × b</summary>
    public Mat4 Multiply(Mat4 b) { Mul(E, b.E, E); return this; }
    /// <summary>this = a × this</summary>
    public Mat4 Premultiply(Mat4 a) { Mul(a.E, E, E); return this; }
    public static Mat4 operator *(Mat4 a, Mat4 b) { var m = new Mat4(); Mul(a.E, b.E, m.E); return m; }

    static void Mul(double[] a, double[] b, double[] o)
    {
        var r = new double[16];
        for (int col = 0; col < 4; col++)
            for (int row = 0; row < 4; row++)
            {
                double s = 0;
                for (int k = 0; k < 4; k++) s += a[k * 4 + row] * b[col * 4 + k];
                r[col * 4 + row] = s;
            }
        Array.Copy(r, o, 16);
    }

    public (double x, double y, double z) Apply(double x, double y, double z) =>
        (E[0] * x + E[4] * y + E[8] * z + E[12], E[1] * x + E[5] * y + E[9] * z + E[13], E[2] * x + E[6] * y + E[10] * z + E[14]);
    public (double x, double y, double z) ApplyDir(double x, double y, double z) =>
        (E[0] * x + E[4] * y + E[8] * z, E[1] * x + E[5] * y + E[9] * z, E[2] * x + E[6] * y + E[10] * z);

    /// <summary>Euler XYZ from the rotation part (THREE Euler.setFromRotationMatrix, order XYZ).</summary>
    public double[] EulerXYZ()
    {
        double m11 = E[0], m12 = E[4], m13 = E[8], m22 = E[5], m23 = E[9], m32 = E[6], m33 = E[10];
        double y = Math.Asin(Mx.Clamp(m13, -1, 1)), x, z;
        if (Math.Abs(m13) < 0.9999999) { x = Math.Atan2(-m23, m33); z = Math.Atan2(-m12, m11); }
        else { x = Math.Atan2(m32, m22); z = 0; }
        return new[] { x, y, z };
    }
}
