using System;
using System.Collections.Generic;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

public enum FlagKind { None, Yellow, Red, Blue }

/// <summary>
/// The marshal posts around the circuit. A marshal stands still until there is a flag to show, then
/// switches to the flag pose (right arm raised, made in Blender: marshal_flag.glb) and waves the flag
/// (flag.glb, rippled and swung side to side by a shader):
/// yellow near an incident (everywhere under safety car / VSC), red everywhere under a red flag, and blue at
/// the post nearest a car that is about to be lapped.
/// </summary>
public partial class MarshalFlags : Node3D
{
    /// <summary>Where the flag pole sits in the marshal_flag pose (the raised right hand), in metres.</summary>
    public static readonly Vector3 Hand = new(0.392f, 1.98f, 0.02f);
    private static readonly Transform3D Hidden = new(Basis.Identity.Scaled(Vector3.One * 1e-4f), new Vector3(0, -50, 0));
    private const float YellowRadius = 70f, BlueRadius = 30f;

    private readonly List<Transform3D> _posts;
    private readonly MultiMesh _standing, _waving, _flags;
    private readonly FlagKind[] _shown;

    private static readonly Color Orange = new Color("#ff7a00").SrgbToLinear();
    private static readonly Dictionary<FlagKind, Color> FlagColour = new()
    {
        [FlagKind.Yellow] = new Color("#ffd400"),
        [FlagKind.Red] = new Color("#e10600"),
        [FlagKind.Blue] = new Color("#1e6bff"),
    };

    public MarshalFlags(List<Transform3D> posts, Mesh standing, Mesh waving, Mesh flag, Material crowd, Func<float> look)
    {
        Name = "MarshalFlags";
        _posts = posts;
        _shown = new FlagKind[posts.Count];
        _standing = Make("Marshals_standing", standing, crowd);
        _waving = Make("Marshals_waving", waving, crowd);
        _flags = Make("Marshals_flags", flag, FlagMaterial());
        for (int i = 0; i < posts.Count; i++)
        {
            var custom = new Color(Orange.R, Orange.G, Orange.B, look());
            _standing.SetInstanceCustomData(i, custom);
            _waving.SetInstanceCustomData(i, custom);
            Apply(i, FlagKind.None, force: true);
        }
    }

    private static ShaderMaterial? _cloth;
    public static Material FlagMaterial() => _cloth ??= new ShaderMaterial { Shader = new Shader { Code = FlagShader } };

    /// <summary>A marshal's instance colours for the people shader.</summary>
    public static Color Overalls(float look) => new(Orange.R, Orange.G, Orange.B, look);

    private MultiMesh Make(string name, Mesh mesh, Material material)
    {
        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = mesh, InstanceCount = _posts.Count };
        AddChild(new MultiMeshInstance3D
        {
            Name = name,
            Multimesh = mm,
            MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            VisibilityRangeEnd = 260,
        });
        return mm;
    }

    private void Apply(int i, FlagKind kind, bool force = false)
    {
        if (!force && _shown[i] == kind) return;
        _shown[i] = kind;
        var post = _posts[i];
        if (kind == FlagKind.None)
        {
            _standing.SetInstanceTransform(i, post);
            _waving.SetInstanceTransform(i, Hidden);
            _flags.SetInstanceTransform(i, Hidden);
            return;
        }
        _standing.SetInstanceTransform(i, Hidden);
        _waving.SetInstanceTransform(i, post);
        _flags.SetInstanceTransform(i, post * new Transform3D(Basis.Identity, Hand));
        var c = FlagColour[kind];
        _flags.SetInstanceCustomData(i, new Color(c.R, c.G, c.B, 1));
    }

    /// <param name="cars">Cars on track: position and whether they are being shown the blue flag.</param>
    /// <param name="incident">Where the last car stopped (local yellow), if known.</param>
    public void Update(RaceStatus status, IReadOnlyList<(Vector3 Position, bool Blue)> cars, Vector3? incident)
    {
        var want = new FlagKind[_posts.Count];
        if (status == RaceStatus.RedFlag)
            Array.Fill(want, FlagKind.Red);
        else if (status is RaceStatus.SafetyCar or RaceStatus.Vsc || (status == RaceStatus.Yellow && incident == null))
            Array.Fill(want, FlagKind.Yellow);
        else
        {
            if (status == RaceStatus.Yellow && incident is { } at)
                for (int i = 0; i < _posts.Count; i++)
                    if (_posts[i].Origin.DistanceTo(at) < YellowRadius) want[i] = FlagKind.Yellow;
            foreach (var (pos, blue) in cars)
            {
                if (!blue) continue;
                int best = -1;
                float bestD = BlueRadius;
                for (int i = 0; i < _posts.Count; i++)
                {
                    float d = _posts[i].Origin.DistanceTo(pos);
                    if (d < bestD) { bestD = d; best = i; }
                }
                if (best >= 0 && want[best] == FlagKind.None) want[best] = FlagKind.Blue;
            }
        }
        for (int i = 0; i < _posts.Count; i++) Apply(i, want[i]);
    }

    private const string FlagShader = @"
shader_type spatial;
render_mode cull_disabled, diffuse_lambert, specular_disabled;

// Cloth: UV.y = 0 after import (1 in Blender); UV.x = 0 at the pole .. 1 at the free edge; INSTANCE_CUSTOM.rgb = flag colour.
varying flat vec4 v_colour;
varying float v_cloth;

void vertex() {
    v_colour = INSTANCE_CUSTOM;
    v_cloth = 1.0 - UV.y;   // glTF flips V on import: the cloth (V = 1 in Blender) arrives as 0
    float u = UV.x * v_cloth;
    float phase = float(INSTANCE_ID) * 1.37;
    // Ripple along the cloth...
    VERTEX.z += sin(TIME * 9.0 + u * 7.0 + phase) * 0.12 * u;
    // ...and the whole flag swung side to side from the hand.
    float a = sin(TIME * 4.5 + phase) * 0.75;
    float c = cos(a), s = sin(a);
    VERTEX.xy = vec2(c * VERTEX.x - s * VERTEX.y, s * VERTEX.x + c * VERTEX.y);
}

void fragment() {
    ALBEDO = v_cloth > 0.5 ? v_colour.rgb : vec3(0.62);
    ROUGHNESS = 0.8;
}
";
}
