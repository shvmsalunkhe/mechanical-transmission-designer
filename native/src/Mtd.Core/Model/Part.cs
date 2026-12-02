using Mtd.Core.Geometry;

namespace Mtd.Core.Model;

/// <summary>One drawn piece of a part: a body, optionally repeated by instance matrices (balls, screws).</summary>
public sealed class Item
{
    public required Solid Geo;
    public string? Role;
    public List<Mat4>? Inst;
    public Mat4? Matrix;
}

/// <summary>A part of an assembly, in the builder frame (X right, Y up, Z = rotation axes). Mirrors the page's P(...) objects.</summary>
public sealed class Part
{
    public required string Name;
    public required string Role;
    public Solid? Geo;
    public List<Item>? Items;
    public double[]? Pos, Rot;
    public double[] Explode = { 0, 0, 0 };
    public string? Kind, Cat, Group, Std, Spin, PlanKey, PrintNote;
    public bool Printable, Bought, Toothed, NoPrint, NoBom, ShaftPart, SpinAxis, Placeholder;
    public int? PrintIdx;
    public double? D, Len, Dia;
    /// <summary>Everything else the page attaches (info, mfg, features, fits …) for the info card / BOM.</summary>
    public Dictionary<string, object?> Extra = new();
    /// <summary>Rotation about the part's own Z at the current animation angle (the page's dyn.rotation.z).</summary>
    public double DynRotZ;
    /// <summary>Extra placement applied after pos/rot (groupXform's matrix for side plates is already folded into Pos/Rot).</summary>
    public WormSolid? WormJob;

    public IEnumerable<Item> DrawItems => (IEnumerable<Item>?)Items ?? (Geo != null ? new[] { new Item { Geo = Geo, Role = Role } } : Array.Empty<Item>());
}

public sealed class Assembly
{
    public List<Part> Parts = new();
    public double Span;
    public List<(string Level, string Text)> Notes = new();
    public string Mech = "";
    /// <summary>Sets every part's animation angle for input angle θ (the page's update(θ)).</summary>
    public Action<double>? Update;
}
