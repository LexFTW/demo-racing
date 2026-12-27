using System.Collections.Generic;
using DemoRacing.Domain;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// The car's development you can see (as in Motorsport Manager): each of the six parts has three looks,
/// from its generation (<see cref="CarDevelopment.VisualTier"/>: Mk1-2 the car as it comes, Mk3-4 tier 2,
/// Mk5+ tier 3). Tier 2 and 3 are kits made in Blender on the car itself (tools/blender/make_car_hd.py):
/// the wings replace the car's own, the rest bolt on (cooling gills and a shark fin, diffuser strakes and
/// floor fins, suspension fairings, brake ducts). Their paint follows the team livery like the bodywork.
/// </summary>
public static class CarKits
{
    public const string Dir = "res://assets/others/car/kits_hd/";

    /// <summary>The car's own meshes a kit takes the place of.</summary>
    private static readonly Dictionary<CarPartType, string> Replaces = new()
    {
        [CarPartType.FrontWing] = "Front Wing Base",
        [CarPartType.RearWing] = "Rear Wing",
    };

    /// <summary>
    /// Fits the kits for <paramref name="generations"/> (part type → generation of the part fitted) to the car:
    /// <paramref name="holder"/> is the car scene's root and <paramref name="model"/> its model node (the
    /// livery's frame).
    /// </summary>
    public static void Apply(Node3D holder, Node3D model, IReadOnlyDictionary<CarPartType, int>? generations, CarLivery livery)
    {
        if (generations == null) return;
        foreach (var (type, generation) in generations)
        {
            int tier = CarDevelopment.VisualTier(generation);
            if (tier <= 1) continue;
            string path = $"{Dir}{type}_{tier}.glb";
            if (!ResourceLoader.Exists(path) || GD.Load<PackedScene>(path)?.Instantiate<Node3D>() is not { } kit) continue;
            kit.Name = $"Kit{type}";
            model.AddChild(kit);            // in the model's own frame, which is off the holder's (centred on the ground)
            if (Replaces.TryGetValue(type, out var name) && Find(model, name) is Node3D own) own.Visible = false;
            // The livery's centre stripe would run through the rear wing's sponsor.
            Paint(kit, holder, model, type == CarPartType.RearWing ? livery with { StripeWidth = 0 } : livery);
        }
    }

    private static void Paint(Node node, Node3D holder, Node3D model, CarLivery livery)
    {
        foreach (var child in node.GetChildren()) Paint(child, holder, model, livery);
        if (node is not MeshInstance3D mi || mi.Mesh == null) return;
        // The livery is painted in the model's frame: this mesh's transform to the holder, then into the model.
        var toHolder = Transform3D.Identity;
        for (Node? n = mi; n != null && n != holder; n = n.GetParent())
            if (n is Node3D n3) toHolder = n3.Transform * toHolder;
        var toCar = model.Transform.AffineInverse() * toHolder;
        ShaderMaterial? mat = null;
        for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
        {
            if (mi.GetActiveMaterial(s) is not BaseMaterial3D original || original.ResourceName != "BaseColor") continue;
            mat ??= livery.Material(toCar);
            mi.SetSurfaceOverrideMaterial(s, mat);
        }
    }

    private static Node? Find(Node node, string prefix)
    {
        if (node.Name.ToString().StartsWith(prefix)) return node;
        foreach (var c in node.GetChildren()) if (Find(c, prefix) is { } f) return f;
        return null;
    }

    /// <summary>A league car's fitted parts as generations by type (for <see cref="Apply"/>).</summary>
    public static Dictionary<CarPartType, int> Generations(IEnumerable<Online.CarPartResponse> fitted)
    {
        var map = new Dictionary<CarPartType, int>();
        foreach (var p in fitted)
            if (System.Enum.TryParse<CarPartType>(p.Type, out var t)) map[t] = System.Math.Max(map.GetValueOrDefault(t), p.Generation);
        return map;
    }
}
