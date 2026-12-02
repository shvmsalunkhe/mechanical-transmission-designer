using System.Text.Json.Nodes;
using Mtd.Core.Geometry;
using Mtd.Core.Model;

namespace Mtd.Core.Kernel;

/// <summary>
/// Port of the page's kernel bridge (cadkernel.js partSpec / place / buildJob): a part's own design data →
/// the JSON the CAD kernel (step_service) builds the STEP from. Same field names, same rounding.
/// </summary>
public static class KernelSpec
{
    static JsonArray Pts(Loop L) => new(L.Select(p => (JsonNode)new JsonArray(Mx.Round5(p[0]), Mx.Round5(p[1]))).ToArray());

    public static JsonObject ToLoop(Loop L)
    {
        if (L.Gear is { } g)
            return new JsonObject { ["k"] = g.K, ["m"] = g.M, ["z"] = g.Z, ["pa"] = g.Pa, ["back"] = g.Back, ["pts"] = Pts(L) };
        return new JsonObject { ["k"] = "p", ["pts"] = Pts(L) };
    }
    static JsonArray Loops(IEnumerable<Loop> ls) => new(ls.Select(l => (JsonNode)ToLoop(l)).ToArray());

    static JsonObject Layer(double z0, double z1, Loop outer, IEnumerable<Loop> holes) =>
        new() { ["z0"] = z0, ["z1"] = z1, ["outer"] = ToLoop(outer), ["holes"] = Loops(holes) };

    /// <summary>layersOf(rec): the layer description the kernel extrudes, or null for non-layer bodies.</summary>
    public static List<JsonObject>? LayersOf(Solid s)
    {
        switch (s)
        {
            case PrismSolid p:
                {
                    var L = Layer(p.Z0, p.Z0 + p.H, p.Outer, p.Holes); L["twist"] = p.Twist; L["scaleTop"] = p.ScaleTop; return new() { L };
                }
            case LayersSolid ls:
                return ls.Layers.Select(l => { var L = Layer(l.Z0, l.Z1, l.Outer, l.Holes); L["twist"] = l.Twist; L["scaleTop"] = l.ScaleTop; L["holesFinal"] = l.HolesFinal; return L; }).ToList();
            case StackSolid st:
                return st.Layers.Select(l => Layer(l.Z0, l.Z1, l.Outer, st.Holes)).ToList();
            case LayeredSolid ly:
                return ly.Levels.Select(l => Layer(l.Z0, l.Z1, l.Outer.L, l.Holes.Select(h => h.L))).ToList();
            case SteppedSolid sp:
                {
                    var o = new List<JsonObject> { Layer(sp.Z0, sp.Z1, sp.BaseOuter, sp.BaseHoles) };
                    foreach (var I in sp.Islands)
                    {
                        bool top = I.Side > 0; double za = top ? sp.Z1 : sp.Z0 - I.H, zb = top ? sp.Z1 + I.H : sp.Z0;
                        var ih = new JsonArray(I.Holes.Select(h => { var j = ToLoop(h); j["z0"] = top ? sp.Z0 : za; j["z1"] = top ? zb : sp.Z1; return (JsonNode)j; }).ToArray());
                        o.Add(new JsonObject { ["z0"] = za, ["z1"] = zb, ["outer"] = ToLoop(I.Outer), ["holes"] = ih });
                    }
                    return o;
                }
        }
        return null;
    }

    static JsonArray LoopRZ(List<double[]> loop) => new(loop.Select(p => (JsonNode)new JsonArray(p[0], p[1])).ToArray());

    static JsonObject? RingEnvelope(IEnumerable<Item> items)
    {
        double r0 = double.PositiveInfinity, r1 = double.NegativeInfinity, z0 = double.PositiveInfinity, z1 = double.NegativeInfinity;
        foreach (var it in items)
        {
            if (it.Geo is not LatheSolid l || it.Inst != null) continue;
            foreach (var p in l.Loop) { r0 = Math.Min(r0, p[0]); r1 = Math.Max(r1, p[0]); z0 = Math.Min(z0, p[1]); z1 = Math.Max(z1, p[1]); }
        }
        if (!(r1 > r0 && z1 > z0)) return null;
        return new JsonObject { ["kind"] = "revolve", ["loop"] = new JsonArray(new JsonArray(r0, z0), new JsonArray(r1, z0), new JsonArray(r1, z1), new JsonArray(r0, z1)) };
    }

    public static JsonObject Xf(Mat4 m)
    {
        var e = m.E;
        return new JsonObject { ["R"] = new JsonArray(e[0], e[1], e[2], e[4], e[5], e[6], e[8], e[9], e[10]), ["T"] = new JsonArray(e[12], e[13], e[14]) };
    }

    static JsonObject? BaseSpec(Solid s)
    {
        if (s is LatheSolid l) return new JsonObject { ["kind"] = "revolve", ["loop"] = LoopRZ(l.Loop) };
        var L = LayersOf(s);
        if (L != null && L.Count > 0 && L.All(x => x["outer"] != null))
            return new JsonObject { ["kind"] = "disc", ["layers"] = new JsonArray(L.ToArray<JsonNode>()), ["z0"] = L.Min(x => (double)x["z0"]!), ["z1"] = L.Max(x => (double)x["z1"]!) };
        return null;
    }

    /// <summary>partSpec(part): the part in its own frame.</summary>
    public static JsonObject? PartSpec(Part part)
    {
        string name = part.Name ?? "part";
        if (part.WormJob is { M: > 0 } j)
            return new JsonObject
            {
                ["kind"] = "worm", ["name"] = name, ["m"] = j.M, ["q"] = j.Q, ["starts"] = j.Starts, ["pa"] = j.Pa != 0 ? j.Pa : 20, ["back"] = j.Back,
                ["z0"] = j.Z0, ["z1"] = j.Z1, ["bore"] = j.Bore, ["flat"] = j.Flat, ["phase"] = j.Phase, ["holes"] = Loops(j.Holes),
            };
        if (part.Geo != null)
        {
            if (part.Geo is LatheSolid lt) return new JsonObject { ["kind"] = "revolve", ["name"] = name, ["loop"] = LoopRZ(lt.Loop) };
            var layers = LayersOf(part.Geo);
            if (layers != null && layers.Count > 0 && layers.All(L => L["outer"] != null))
                return new JsonObject
                {
                    ["kind"] = part.Kind ?? "disc", ["name"] = name,
                    ["z0"] = layers.Min(L => (double)L["z0"]!), ["z1"] = layers.Max(L => (double)L["z1"]!),
                    ["layers"] = new JsonArray(layers.ToArray<JsonNode>()),
                };
        }
        var items = (part.Items ?? new()).Where(it => it.Geo != null).ToList();
        if (items.Count > 0)
        {
            if (part.Cat == "bearing" || part.Role == "bearing")
            {
                var env = RingEnvelope(items);
                if (env != null) { env["name"] = name; return env; }
            }
            var subs = new JsonArray();
            foreach (var it in items)
            {
                var b = BaseSpec(it.Geo); if (b == null) continue;
                var inst = it.Inst != null ? it.Inst.Take(Math.Min(64, it.Inst.Count)).Select(m => (Mat4?)m).ToList() : new List<Mat4?> { null };
                foreach (var mi in inst)
                {
                    var T = it.Matrix?.Clone() ?? new Mat4();
                    if (mi != null) T.Multiply(mi);
                    var s = (JsonObject)b.DeepClone(); s["xf"] = Xf(T); subs.Add(s);
                }
            }
            if (subs.Count > 0) return new JsonObject { ["kind"] = "multi", ["name"] = name, ["parts"] = subs };
        }
        return null;
    }

    /// <summary>A placed copy: the solid in its own frame, then moved there (flip = the viewer's Y-up → Z-up turn).</summary>
    public static JsonObject? Place(Part part, Mat4 basis, bool flip)
    {
        var spec = PartSpec(part); if (spec == null) return null;
        var m = basis.Clone(); if (flip) m.Premultiply(Mat4.RotX(Math.PI / 2));
        spec["xf"] = Xf(m); return spec;
    }

    /// <summary>The world placement of a part as the viewer draws it (pos/rot, then the animation turn about its own Z).</summary>
    public static Mat4 Placement(Part p, bool withDyn)
    {
        var b = (p.Pos != null || p.Rot != null) ? Mat4.Compose(p.Pos, p.Rot) : new Mat4();
        if (withDyn && p.DynRotZ != 0) b.Multiply(Mat4.RotZ(p.DynRotZ));
        return b;
    }

    /// <summary>buildJob('assembly' | 'part').</summary>
    public static JsonObject? Job(Assembly? asm, Part? part, bool withDyn = true)
    {
        var parts = new JsonArray(); var skipped = new JsonArray();
        if (part != null)
        {
            var s = Place(part, new Mat4(), false); if (s == null) return null; parts.Add(s);
            return new JsonObject { ["what"] = "part", ["name"] = part.Name ?? "part", ["parts"] = parts, ["skipped"] = skipped, ["source"] = "app", ["reply"] = "path" };
        }
        if (asm == null) return null;
        foreach (var p in asm.Parts)
        {
            var s = Place(p, Placement(p, withDyn), true);
            if (s != null) parts.Add(s); else skipped.Add(p.Name ?? "?");
        }
        if (parts.Count == 0) return null;
        return new JsonObject { ["what"] = "assembly", ["name"] = "assembly", ["parts"] = parts, ["skipped"] = skipped, ["source"] = "app", ["reply"] = "path" };
    }
}
