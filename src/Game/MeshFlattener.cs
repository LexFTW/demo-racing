using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// One draw call instead of many. The models are painted with plain materials (rubber, steel, belt, glass...), and each
/// material is a draw of its own, again for every shadow cascade. Here the plain ones of a mesh become a single
/// surface with their colours in the vertices; what has a texture, glows or lets light through stays apart. The
/// simplified versions for the distance (LOD) are worked out again for the result.
/// </summary>
public static class MeshFlattener
{
    // (For the length of a load; the materials are kept with the result so their ids stay theirs.)
    private static readonly Dictionary<string, (Mesh Result, Mesh Source, Material?[] Materials)> Done = new();
    public static void Forget() => Done.Clear();

    private static bool Plain(Material? m) => m is StandardMaterial3D
    {
        AlbedoTexture: null, NormalTexture: null, RoughnessTexture: null, MetallicTexture: null, EmissionEnabled: false,
        Transparency: BaseMaterial3D.TransparencyEnum.Disabled, VertexColorUseAsAlbedo: false, NextPass: null, ClearcoatEnabled: false, RimEnabled: false,
        ShadingMode: BaseMaterial3D.ShadingModeEnum.PerPixel,
    } && !m.ResourceName.StartsWith("HotelLed");

    public static Mesh Flatten(Mesh mesh) => Flatten(mesh, Enumerable.Range(0, mesh.GetSurfaceCount()).Select(mesh.SurfaceGetMaterial).ToArray());

    /// <summary>The same for a node painted with its own materials: they go into the mesh it gets.</summary>
    public static void Flatten(MeshInstance3D mi)
    {
        if (mi.Mesh == null || mi.MaterialOverride != null) return;
        var materials = Enumerable.Range(0, mi.Mesh.GetSurfaceCount()).Select(mi.GetActiveMaterial).ToArray();
        var flat = Flatten(mi.Mesh, materials);
        if (flat == mi.Mesh) return;
        for (int s = 0; s < mi.GetSurfaceOverrideMaterialCount(); s++) mi.SetSurfaceOverrideMaterial(s, null);
        mi.Mesh = flat;
    }

    private static Mesh Flatten(Mesh mesh, Material?[] materials)
    {
        if (materials.Count(Plain) < 2) return mesh;
        string key = mesh.GetInstanceId() + "|" + string.Join("|", materials.Select(m => m?.GetInstanceId() ?? 0));
        if (Done.TryGetValue(key, out var known)) return known.Result;
        var made = Make(mesh, materials);
        Done[key] = (made, mesh, materials);
        return made;
    }

    private static Mesh Make(Mesh mesh, Material?[] materials)
    {
        int count = materials.Length;
        // (Both-sided ones apart: another pipeline.)
        var groups = Enumerable.Range(0, count).GroupBy(k => Plain(materials[k]) && materials[k] is StandardMaterial3D m
            ? (m.CullMode == BaseMaterial3D.CullModeEnum.Disabled ? 1 : 0) : 10 + k).ToList();
        if (groups.Count == count) return mesh;
        var result = new ImporterMesh();
        int faces = 0;
        foreach (var group in groups)
        {
            var surfaces = group.ToList();
            if (group.Key >= 10)
            {
                var kept = mesh.SurfaceGetArrays(surfaces[0]);
                result.AddSurface(Mesh.PrimitiveType.Triangles, kept, null, null, materials[surfaces[0]]);
                continue;
            }
            var points = new List<Vector3>(); var normals = new List<Vector3>(); var colours = new List<Color>(); var looks = new List<Vector2>(); var indices = new List<int>();
            foreach (int s in surfaces)
            {
                var m = (StandardMaterial3D)materials[s]!;
                var arrays = mesh.SurfaceGetArrays(s);
                var p = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var n = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
                var i = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
                int from = points.Count;
                points.AddRange(p);
                normals.AddRange(n.Length == p.Length ? n : Enumerable.Repeat(Vector3.Up, p.Length));
                colours.AddRange(Enumerable.Repeat(m.AlbedoColor, p.Length));
                if (i.Length > 0) foreach (int k in i) indices.Add(from + k);
                else for (int k = 0; k < p.Length; k++) indices.Add(from + k);
                // How metallic and how rough: a square of the finishes' chart.
                looks.AddRange(Enumerable.Repeat(new Vector2((Mathf.Round(m.Metallic * 15) + 0.5f) / 16, (Mathf.Round(m.Roughness * 15) + 0.5f) / 16), p.Length));
            }
            var made = new Godot.Collections.Array();
            made.Resize((int)Mesh.ArrayType.Max);
            made[(int)Mesh.ArrayType.Vertex] = points.ToArray();
            made[(int)Mesh.ArrayType.Normal] = normals.ToArray();
            made[(int)Mesh.ArrayType.Color] = colours.ToArray();
            made[(int)Mesh.ArrayType.TexUV] = looks.ToArray();
            made[(int)Mesh.ArrayType.Index] = indices.ToArray();
            faces += indices.Count / 3;
            result.AddSurface(Mesh.PrimitiveType.Triangles, made, null, null, Shared(group.Key == 1));
        }
        if (faces > 200) result.GenerateLods(60, 25, new Godot.Collections.Array());
        var flat = result.GetMesh();
        flat.ResourceName = mesh.ResourceName;
        return flat;
    }

    private static readonly StandardMaterial3D?[] Materials = new StandardMaterial3D?[2];

    /// <summary>One material for everything: the colour in the vertices, the finish in a chart of metal (across) by roughness (down).</summary>
    private static StandardMaterial3D Shared(bool bothSides)
    {
        if (Materials[bothSides ? 1 : 0] is { } known) return known;
        var chart = Image.CreateEmpty(16, 16, false, Image.Format.Rgb8);
        for (int x = 0; x < 16; x++)
            for (int y = 0; y < 16; y++) chart.SetPixel(x, y, new Color(x / 15f, y / 15f, 0));
        var finishes = ImageTexture.CreateFromImage(chart);
        return Materials[bothSides ? 1 : 0] = new StandardMaterial3D
        {
            ResourceName = "Flat", VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest,
            Metallic = 1, MetallicTexture = finishes, MetallicTextureChannel = BaseMaterial3D.TextureChannel.Red,
            Roughness = 1, RoughnessTexture = finishes, RoughnessTextureChannel = BaseMaterial3D.TextureChannel.Green,
            CullMode = bothSides ? BaseMaterial3D.CullModeEnum.Disabled : BaseMaterial3D.CullModeEnum.Back,
        };
    }

    /// <summary>
    /// Many copies of a few models under <paramref name="holder"/> (lamps, posts) drawn all together: the nodes go, and
    /// a MultiMesh per model comes in their place.
    /// </summary>
    public static void Batch(Node3D holder)
    {
        var groups = new Dictionary<string, (MeshInstance3D First, List<Transform3D> At)>();
        void Walk(Node n, Transform3D parent)
        {
            var t = n is Node3D n3 && n != holder ? parent * n3.Transform : parent;
            if (n is MeshInstance3D { Mesh: not null } mi)
            {
                Flatten(mi);
                string key = mi.Mesh.GetInstanceId() + "|" + string.Join("|", Enumerable.Range(0, mi.Mesh.GetSurfaceCount()).Select(k => mi.GetActiveMaterial(k)?.GetInstanceId() ?? 0));
                if (!groups.TryGetValue(key, out var group)) groups[key] = group = (mi, new List<Transform3D>());
                group.At.Add(t);
            }
            foreach (var c in n.GetChildren()) Walk(c, t);
        }
        Walk(holder, Transform3D.Identity);
        var made = new List<MultiMeshInstance3D>();
        foreach (var (first, at) in groups.Values)
        {
            var mesh = first.Mesh;
            if (Enumerable.Range(0, first.GetSurfaceOverrideMaterialCount()).Any(k => first.GetSurfaceOverrideMaterial(k) != null))
            {
                mesh = (Mesh)mesh.Duplicate();
                for (int k = 0; k < mesh.GetSurfaceCount(); k++) mesh.SurfaceSetMaterial(k, first.GetActiveMaterial(k));
            }
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh, InstanceCount = at.Count };
            for (int k = 0; k < at.Count; k++) mm.SetInstanceTransform(k, at[k]);
            made.Add(new MultiMeshInstance3D { Name = first.Name, Multimesh = mm, CastShadow = first.CastShadow });
        }
        foreach (var c in holder.GetChildren()) { holder.RemoveChild(c); c.QueueFree(); }
        foreach (var mm in made) holder.AddChild(mm);
    }
}
