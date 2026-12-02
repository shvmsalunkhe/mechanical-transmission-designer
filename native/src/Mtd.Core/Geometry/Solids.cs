namespace Mtd.Core.Geometry;

/// <summary>
/// A part body as its design description (the page's G3 "record"): what the kernel builds the STEP from
/// and what the preview mesher triangulates. Nothing here is a mesh.
/// </summary>
public abstract class Solid { }

/// <summary>G3.prism: outline + holes extruded over h from z0, optional twist (rad over h) and top scale.</summary>
public sealed class PrismSolid : Solid
{
    public required Loop Outer; public List<Loop> Holes = new(); public double H = 1, Z0, Twist, ScaleTop = 1;
}

/// <summary>G3.stack: layers along Z with common through-holes.</summary>
public sealed class StackSolid : Solid
{
    public List<(Loop Outer, double Z0, double Z1)> Layers = new(); public List<Loop> Holes = new();
}

/// <summary>G3.layered: Z levels with keyed outer and hole loops.</summary>
public sealed class LayeredSolid : Solid
{
    public sealed record Level(double Z0, double Z1, KLoop Outer, List<KLoop> Holes);
    public List<Level> Levels = new();
}

/// <summary>G3.stepped: base plate with islands rising (side +1) or hanging (side −1).</summary>
public sealed class SteppedSolid : Solid
{
    public sealed record Island(Loop Outer, List<Loop> Holes, int Side, double H);
    public required Loop BaseOuter; public double Z0, Z1; public List<Island> Islands = new(); public List<Loop> BaseHoles = new();
}

/// <summary>A part merged from several builders (bevel gear + back body): explicit layers.</summary>
public sealed class LayersSolid : Solid
{
    public sealed record Layer(double Z0, double Z1, Loop Outer, List<Loop> Holes, double Twist = 0, double ScaleTop = 1, bool HolesFinal = false);
    public List<Layer> Layers = new();
}

/// <summary>G3.lathe: closed (r, z) loop revolved about Z.</summary>
public sealed class LatheSolid : Solid
{
    public required List<double[]> Loop; public int Seg = 48;
}

/// <summary>Preview-only primitives (bearing balls / rollers): no kernel record, like THREE's own geometries.</summary>
public sealed class PrimitiveSolid : Solid
{
    public enum Kinds { Sphere, CylinderX }
    public Kinds Kind; public double R, R2, L;
}

/// <summary>The worm built from its parameters (exact helicoid in the kernel).</summary>
public sealed class WormSolid : Solid
{
    public double M, Q, Starts, Pa = 20, Back, Z0, Z1, Bore, Flat, Phase; public List<Loop> Holes = new();
}
