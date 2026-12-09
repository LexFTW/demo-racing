using System.Collections.Generic;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Loads Kenney GLB models, recentres them (the kits ship with odd pivots), scales them and
/// optionally repaints the livery. Also extracts single meshes for MultiMesh scattering.
/// </summary>
public static class ModelLibrary
{
    public const string RacingKit = "res://assets/kenney/racing/Models/GLTF format/";
    public const string CarKit = "res://assets/kenney/car/Models/GLB format/";

    private static readonly Dictionary<string, PackedScene> Scenes = new();

    private static PackedScene Scene(string path)
    {
        if (!Scenes.TryGetValue(path, out var scene))
        {
            scene = GD.Load<PackedScene>(path);
            Scenes[path] = scene;
        }
        return scene;
    }

    /// <summary>
    /// Instantiates <paramref name="path"/> wrapped in a holder node, centred on X/Z with its base on Y=0,
    /// facing +Z and uniformly scaled by <paramref name="scale"/>.
    /// </summary>
    public static Node3D Instance(string path, float scale)
    {
        var model = Scene(path).Instantiate<Node3D>();
        var holder = new Node3D { Name = System.IO.Path.GetFileNameWithoutExtension(path) };
        holder.AddChild(model);

        if (ComputeAabb(model, model.Transform) is { } aabb)
        {
            var center = aabb.GetCenter();
            model.Position += new Vector3(-center.X, -aabb.Position.Y, -center.Z);
        }

        holder.Scale = Vector3.One * scale;
        return holder;
    }

    private static readonly Dictionary<string, StandardMaterial3D> EmissiveCache = new();

    /// <summary>
    /// Makes every surface whose material is named <paramref name="materialName"/> glow (lamp heads,
    /// floodlights). The glowing copy is shared by all instances.
    /// </summary>
    public static void MakeEmissive(Node node, string materialName, Color glow, float energy)
    {
        foreach (var child in node.GetChildren()) MakeEmissive(child, materialName, glow, energy);
        if (node is not MeshInstance3D mi || mi.Mesh == null) return;
        for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
        {
            if (mi.GetActiveMaterial(s) is not BaseMaterial3D original || original.ResourceName != materialName) continue;
            string key = $"{materialName}|{glow.ToHtml()}|{energy}";
            if (!EmissiveCache.TryGetValue(key, out var mat))
            {
                mat = (StandardMaterial3D)original.Duplicate();
                mat.AlbedoColor = glow;
                mat.EmissionEnabled = true;
                mat.Emission = glow;
                mat.EmissionEnergyMultiplier = energy;
                EmissiveCache[key] = mat;
            }
            mi.SetSurfaceOverrideMaterial(s, mat);
        }
    }

    /// <summary>The shared glowing copy made by <see cref="MakeEmissive"/> for these arguments, if any.</summary>
    public static StandardMaterial3D? EmissiveMaterial(string materialName, Color glow, float energy) =>
        EmissiveCache.TryGetValue($"{materialName}|{glow.ToHtml()}|{energy}", out var m) ? m : null;

    /// <summary>Bounding box of every mesh under <paramref name="node"/>, expressed in the space <paramref name="xf"/> maps into.</summary>
    public static Aabb? ComputeAabb(Node node, Transform3D xf)
    {
        Aabb? result = null;
        if (node is MeshInstance3D mi && mi.Mesh != null)
        {
            var box = xf * mi.GetAabb();
            result = box;
        }
        foreach (var child in node.GetChildren())
        {
            var childXf = child is Node3D n3 ? xf * n3.Transform : xf;
            if (ComputeAabb(child, childXf) is { } childBox)
                result = result is { } r ? r.Merge(childBox) : childBox;
        }
        return result;
    }

    /// <summary>Repaints surfaces whose material is the kit's red body paint with <paramref name="color"/>.</summary>
    public static void Repaint(Node root, Color color, string materialName = "red")
    {
        foreach (var child in root.GetChildren()) Repaint(child, color, materialName);
        if (root is not MeshInstance3D mi || mi.Mesh == null) return;

        for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
        {
            if (mi.GetActiveMaterial(s) is not BaseMaterial3D mat) continue;
            bool isBodyPaint = mat.ResourceName == materialName
                               || (mat.AlbedoTexture == null && mat.AlbedoColor.R > 0.55f && mat.AlbedoColor.G < 0.35f && mat.AlbedoColor.B < 0.35f);
            if (!isBodyPaint) continue;
            var paint = (BaseMaterial3D)mat.Duplicate();
            paint.AlbedoColor = color;
            mi.SetSurfaceOverrideMaterial(s, paint);
        }
    }

    /// <summary>Raw surface arrays (in the model's own mesh space) and their materials, for deforming a kit piece.</summary>
    public static List<(Godot.Collections.Array Arrays, Material? Material)> RawSurfaces(string path)
    {
        var model = Scene(path).Instantiate<Node3D>();
        var result = new List<(Godot.Collections.Array, Material?)>();
        var mi = FindMesh(model);
        if (mi?.Mesh is { } mesh)
        {
            for (int s = 0; s < mesh.GetSurfaceCount(); s++)
                result.Add((mesh.SurfaceGetArrays(s), mi.GetActiveMaterial(s)));
        }
        model.Free();
        return result;
    }

    private static MeshInstance3D? FindMesh(Node node)
    {
        if (node is MeshInstance3D mi && mi.Mesh != null) return mi;
        foreach (var child in node.GetChildren())
            if (FindMesh(child) is { } found) return found;
        return null;
    }

    /// <summary>All meshes of a model with their transforms relative to the recentred, scaled model root.</summary>
    private static readonly Dictionary<string, Vector3> _modelAnchors = new();

    /// <summary>
    /// Point of the model (its own units) that <see cref="ExtractMeshes"/> puts at the origin: the centre of its
    /// bounding box across, its lowest point vertically. Models authored around their own origin can be placed
    /// exactly by shifting their instance transform by this anchor (times the scale).
    /// </summary>
    public static Vector3 ExtractAnchor(string path)
    {
        if (_modelAnchors.TryGetValue(path, out var cached)) return cached;
        var model = Scene(path).Instantiate<Node3D>();
        var anchor = Vector3.Zero;
        if (ComputeAabb(model, model.Transform) is { } aabb)
        {
            var c = aabb.GetCenter();
            anchor = new Vector3(c.X, aabb.Position.Y, c.Z);
        }
        model.Free();
        return _modelAnchors[path] = anchor;
    }

    public static List<(Mesh Mesh, Transform3D Transform)> ExtractMeshes(string path, float scale)
    {
        var model = Scene(path).Instantiate<Node3D>();
        var list = new List<(Mesh, Transform3D)>();
        var offset = Vector3.Zero;
        if (ComputeAabb(model, model.Transform) is { } aabb)
        {
            var c = aabb.GetCenter();
            offset = new Vector3(-c.X, -aabb.Position.Y, -c.Z);
        }
        var root = new Transform3D(Basis.Identity.Scaled(Vector3.One * scale), Vector3.Zero) * new Transform3D(Basis.Identity, offset);
        Collect(model, root * model.Transform, list);
        model.Free();
        return list;
    }

    private static void Collect(Node node, Transform3D xf, List<(Mesh, Transform3D)> list)
    {
        if (node is MeshInstance3D mi && mi.Mesh != null) list.Add((mi.Mesh, xf));
        foreach (var child in node.GetChildren())
            Collect(child, child is Node3D n3 ? xf * n3.Transform : xf, list);
    }
}
