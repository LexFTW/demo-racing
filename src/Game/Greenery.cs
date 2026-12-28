using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// The circuits' vegetation. The baked circuits carry the kit's plants; on loading, each is recognised by its shape
/// (faces and size) and drawn with the current model of the same name (tools/blender/make_greenery.py,
/// assets/props/greenery): same foot, height and width. Colours are in the vertices; one shader gives every plant its own tone and
/// lets the leaves move in the wind. Far away, a light version; small plants are not drawn at all.
/// </summary>
public static class Greenery
{
    public const string Dir = "res://assets/props/greenery/";

    /// <summary>How a kind of plant is drawn: the distance (world units) at which it turns light, and disappears (0: never).</summary>
    private sealed record Kind(string Name, float Near, float End, bool Leaf);
    public sealed record Look(Mesh Near, Mesh Far, float NearEnd, float End, Material Material);

    // Faces, then size in thousandths, of the baked meshes.
    private static readonly Dictionary<(int, int, int, int), Kind> Kinds = new()
    {
        [(78, 386, 1530, 392)] = Tree("tree_pineTallA"), [(78, 386, 1935, 392)] = Tree("tree_pineTallB"), [(98, 480, 1670, 555)] = Tree("tree_pineTallC"),
        [(230, 532, 1546, 532)] = Tree("tree_pineDefaultA"), [(246, 532, 1546, 532)] = Tree("tree_pineDefaultB"), [(164, 500, 967, 500)] = Tree("tree_pineSmallA"),
        [(204, 617, 1366, 712)] = Tree("tree_pineRoundA"), [(206, 480, 1253, 555)] = Tree("tree_pineRoundC"),
        [(114, 755, 1708, 654)] = Tree("tree_default"), [(196, 641, 1226, 740)] = Tree("tree_oak"), [(402, 847, 1332, 762)] = Tree("tree_detailed"),
        [(50, 755, 1150, 654)] = Tree("tree_fat"), [(72, 400, 1688, 461)] = Tree("tree_tall"),
        [(450, 9186, 12948, 10602)] = Tree("gum_tree"), [(124, 12820, 15200, 11062)] = Tree("park_oak"), [(84, 7197, 19660, 6875)] = Tree("park_lime"),
        [(64, 4334, 12920, 4269)] = Tree("park_hornbeam"), [(179, 5931, 8020, 5756)] = Tree("cedar_elm"), [(636, 18372, 7459, 18890)] = Tree("live_oak"),
        [(102, 9600, 9350, 9600)] = Tree("canary_palm", true), [(190, 1034, 1356, 1034)] = Tree("tree_palmTall", true), [(150, 1034, 194, 1034)] = Tree("palm_fronds", true),
        [(36, 237, 948, 231)] = Tree("palm_trunk_bend"), [(36, 170, 1248, 205)] = Tree("palm_trunk_tall"),
        [(60, 10000, 2140, 1325)] = Tree("hedge"),
        [(104, 603, 360, 603)] = Bush("plant_bushDetailed"), [(60, 374, 243, 336)] = Bush("plant_bushLarge"), [(32, 396, 244, 396)] = Bush("plant_bush"), [(16, 383, 207, 336)] = Bush("plant_bushSmall"),
        [(122, 396, 750, 339)] = Bush("cactus_tall"), [(116, 342, 533, 297)] = Bush("cactus_short"),
        [(224, 409, 254, 408)] = Small("grass_large"), [(36, 234, 142, 257)] = Small("grass_leafs"), [(44, 278, 235, 278)] = Small("plant_flatShort"),
        [(76, 159, 292, 181)] = Small("flower_redA"), [(154, 207, 159, 239)] = Small("flower_yellowB"), [(76, 159, 242, 181)] = Small("flower_purpleA"),
    };
    private static Kind Tree(string name, bool leaf = false) => new(name, 42, 0, leaf);
    private static Kind Bush(string name) => new(name, 34, 170, false);
    private static Kind Small(string name) => new(name, 26, 95, true);

    private static readonly Dictionary<string, Mesh?> Meshes = new();

    /// <summary>What to draw instead of a baked mesh, if it is a plant.</summary>
    public static Look? For(Mesh baked)
    {
        var size = baked.GetAabb().Size;
        // (The size comes from the vertices: it can be a hair off after the round trips through Blender.)
        int faces = 0;
        Kind? kind = null;
        foreach (var (key, k) in Kinds)
        {
            if (Math.Abs(key.Item2 - size.X * 1000) > 2.5f + key.Item2 * 0.002f || Math.Abs(key.Item3 - size.Y * 1000) > 2.5f + key.Item3 * 0.002f || Math.Abs(key.Item4 - size.Z * 1000) > 2.5f + key.Item4 * 0.002f) continue;
            if (faces == 0) faces = Enumerable.Range(0, baked.GetSurfaceCount()).Sum(s => baked.SurfaceGetArrays(s)[(int)Mesh.ArrayType.Index].AsInt32Array().Length / 3);
            if (faces == key.Item1) { kind = k; break; }
        }
        if (kind == null || Load(kind.Name) is not { } near) return null;
        return new Look(near, Load(kind.Name + "_low") ?? near, kind.Near, kind.End, Material(kind.Leaf));
    }

    /// <summary>A plant of the wild layer (see <see cref="Wilds"/>) or one of the above by name.</summary>
    public static Look? Named(string name, bool leaf, float nearEnd, float end) =>
        Load(name) is { } near ? new Look(near, Load(name + "_low") ?? near, nearEnd, end, Material(leaf)) : null;

    private static Mesh? Load(string name)
    {
        if (Meshes.TryGetValue(name, out var cached)) return cached;
        Mesh? mesh = null;
        if (ResourceLoader.Exists(Dir + name + ".glb") && GD.Load<PackedScene>(Dir + name + ".glb")?.Instantiate() is { } node)
        {
            mesh = (node as MeshInstance3D ?? node.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().FirstOrDefault())?.Mesh;
            node.Free();
        }
        return Meshes[name] = mesh;
    }

    /// <summary>
    /// The open ground: patches of fresher, drier and longer grass (or of paler and redder sand), so it isn't one flat
    /// colour. The tones go into the vertices and the material stays the kit's (a shader of our own takes the light
    /// differently and stands out from the verges).
    /// </summary>
    public static void PaintGround(MeshInstance3D ground)
    {
        var painted = new ArrayMesh();
        for (int s = 0; s < ground.Mesh.GetSurfaceCount(); s++)
        {
            var material = ground.Mesh.SurfaceGetMaterial(s);
            var arrays = ground.Mesh.SurfaceGetArrays(s);
            bool grass = material?.ResourceName.StartsWith("grass") == true;
            if (material is StandardMaterial3D { AlbedoTexture: null } m && (grass || m.ResourceName.StartsWith("sand")))
            {
                var c = m.AlbedoColor;
                var (plain, deep, dry) = grass ? (c, new Color("#688c49"), new Color("#a8a55c")) : (c, new Color("#9a7149"), new Color("#c4a87c"));
                var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var colours = new Color[points.Length];
                for (int k = 0; k < points.Length; k++)
                {
                    float x = points[k].X, z = points[k].Z, fine = Noise(x / 7f + 40, z / 7f + 40);
                    var tone = plain.Lerp(deep, Mathf.SmoothStep(0.40f, 0.72f, Noise(x / 27f, z / 27f) * 0.65f + fine * 0.35f));
                    colours[k] = tone.Lerp(dry, 0.8f * Mathf.SmoothStep(0.54f, 0.78f, Noise(x / 19f + 90, z / 19f + 90) * 0.7f + fine * 0.3f));
                }
                arrays[(int)Mesh.ArrayType.Color] = colours;
                var own = (StandardMaterial3D)m.Duplicate();
                own.AlbedoColor = Colors.White;
                own.VertexColorUseAsAlbedo = own.VertexColorIsSrgb = true;
                material = own;
            }
            painted.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            painted.SurfaceSetMaterial(painted.GetSurfaceCount() - 1, material);
        }
        ground.Mesh = painted;
    }

    /// <summary>Smooth noise, 0..1, one unit between its peaks.</summary>
    private static float Noise(float x, float z)
    {
        static float Hash(int i, int k)
        {
            uint h = unchecked((uint)i * 374761393u + (uint)k * 668265263u);
            h = unchecked((h ^ (h >> 13)) * 1274126177u);
            return ((h ^ (h >> 16)) & 0xffff) / 65535f;
        }
        int a = Mathf.FloorToInt(x), b = Mathf.FloorToInt(z);
        float u = Mathf.SmoothStep(0, 1, x - a), v = Mathf.SmoothStep(0, 1, z - b);
        return Mathf.Lerp(Mathf.Lerp(Hash(a, b), Hash(a + 1, b), u), Mathf.Lerp(Hash(a, b + 1), Hash(a + 1, b + 1), u), v);
    }

    /// <summary>The kits' turquoise grass (on rocks and clods) and grey-green ground, in the plants' greens.</summary>
    public static void Recolour(Mesh mesh, bool desert)
    {
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
            if (mesh.SurfaceGetMaterial(s) is StandardMaterial3D { AlbedoTexture: null } m)
            {
                if (Is(m.AlbedoColor, 0.452f, 0.930f, 0.866f)) m.AlbedoColor = new Color(desert ? "#a98459" : "#7f9a4a");
                else if (m.ResourceName.StartsWith("sand")) m.AlbedoColor = new Color(desert ? "#b08e64" : "#bfae88");   // (the kits' is almost white in the sun)
                else if (Is(m.AlbedoColor, 0.586f, 0.774f, 0.688f)) m.AlbedoColor = new Color("#789a57");
            }
    }

    private static bool Is(Color c, float r, float g, float b) => Math.Abs(c.R - r) < 0.02f && Math.Abs(c.G - g) < 0.02f && Math.Abs(c.B - b) < 0.02f;

    private static ShaderMaterial? _solid, _leaf;

    private static ShaderMaterial Material(bool leaf) => leaf
        ? _leaf ??= new ShaderMaterial { Shader = new Shader { Code = ShaderCode.Replace("cull_back", "cull_disabled") } }
        : _solid ??= new ShaderMaterial { Shader = new Shader { Code = ShaderCode } };

    private const string ShaderCode = @"
shader_type spatial;
render_mode diffuse_lambert_wrap, specular_disabled, cull_back;

varying flat vec3 v_tone;

void vertex() {
    vec2 at = MODEL_MATRIX[3].xz;
    float a = fract(sin(dot(at, vec2(12.9898, 78.233))) * 43758.5453), b = fract(a * 57.31);
    // Each plant its own green: lighter or darker, warmer or cooler.
    v_tone = vec3(1.0 + (b - 0.5) * 0.22, 1.0, 1.0 - (b - 0.5) * 0.24) * (0.84 + 0.30 * a);
    // The wind: a slow sway of the whole crown and a quicker flutter, by how loose each point is (COLOR.a).
    float gust = sin(TIME * 0.9 + at.x * 0.05 + at.y * 0.03) * 0.5 + 0.5;
    float reach = length(MODEL_MATRIX[1].xyz) > 1.0 ? 1.0 / length(MODEL_MATRIX[1].xyz) : 1.0;
    float sway = COLOR.a * (0.018 + 0.030 * gust) * min(VERTEX.y, 1.2 * reach + 0.012 * VERTEX.y);
    VERTEX.x += sway * sin(TIME * 1.7 + a * 6.28 + VERTEX.y * reach);
    VERTEX.z += sway * 0.7 * cos(TIME * 1.3 + b * 6.28 + VERTEX.x * reach);
}

void fragment() {
    ALBEDO = COLOR.rgb * mix(vec3(1.0), v_tone, step(0.02, COLOR.a));
    ROUGHNESS = 0.75;
}
";
}
