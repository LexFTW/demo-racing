using System.Collections.Generic;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// The five red-light pods hanging from the start gantry (assets/props/start_lights.glb, made in Blender:
/// tools/blender/make_circuit_props.py). Each pod's lamps are a node named Lamp_1..Lamp_5, switched on one
/// by one with the race start sequence and all off at lights out.
/// </summary>
public partial class StartLightsGantry : Node3D
{
    public const string ModelPath = "res://assets/props/start_lights.glb";
    /// <summary>Full F1-style gantry with the lights built in (tools/blender/make_start_gantry.py).</summary>
    public const string GantryPath = "res://assets/props/start_gantry.glb";
    /// <summary>Pylon centres in the gantry model (metres).</summary>
    public const float GantrySpan = 18f;
    private readonly List<MeshInstance3D> _lamps = new();
    private int _lit = -1;

    private static readonly StandardMaterial3D Off = new() { AlbedoColor = new Color(0.22f, 0.03f, 0.03f), Roughness = 0.4f };
    private static readonly StandardMaterial3D On = new()
    {
        AlbedoColor = new Color(1f, 0.08f, 0.04f),
        EmissionEnabled = true,
        Emission = new Color(1f, 0.06f, 0.02f),
        EmissionEnergyMultiplier = 6f,
    };

    public static bool Available => ResourceLoader.Exists(ModelPath) || FullGantry;
    public static bool FullGantry => ResourceLoader.Exists(GantryPath);

    public StartLightsGantry()
    {
        Name = "StartLights";
        if (!Available) return;
        var model = GD.Load<PackedScene>(FullGantry ? GantryPath : ModelPath).Instantiate<Node3D>();
        AddChild(model);
        for (int k = 1; k <= 5; k++)
            if (model.FindChild($"Lamp_{k}", true, false) is MeshInstance3D lamp) _lamps.Add(lamp);
        SetLit(0);
    }

    /// <summary>Lights the first <paramref name="count"/> pods (0-5); anything else switches them all off.</summary>
    public void SetLit(int count)
    {
        if (count < 0) count = 0;
        if (count == _lit) return;
        _lit = count;
        for (int i = 0; i < _lamps.Count; i++) _lamps[i].MaterialOverride = i < count ? On : Off;
    }
}
