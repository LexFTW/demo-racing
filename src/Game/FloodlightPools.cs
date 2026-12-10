using System.Collections.Generic;
using System.Linq;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Real floodlighting that a phone can afford. The Mobile renderer lights a mesh with at most 8 lights,
/// and the circuit and the ground are single big meshes, so instead of light nodes every surface of the
/// world (track, ground, walls, grandstands, crowd, cars) gets one shared overlay pass that adds the pools
/// of the nearest floodlights: pools aimed along the track (centred on the road), lighting the road, the
/// kerbs and the cars on it, not the grandstands.
/// The pool scales what is already drawn (read back from the screen), so lit surfaces keep their colours.
/// </summary>
public partial class FloodlightPools : Node
{
    public const int MaxLights = 48;

    private const string ShaderCode = @"
shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_back, shadows_disabled, fog_disabled;

uniform vec4 lights[48];
uniform int count = 0;
uniform float strength = 0.0;
uniform vec3 tint : source_color = vec3(1.0, 0.96, 0.86);
// What is already drawn there: the pool brightens it (keeping its colour: a red kerb stays red under the
// lights) instead of washing a flat warm grey over everything.
uniform sampler2D screen : hint_screen_texture, filter_linear;

varying vec3 world_pos;
varying vec3 world_normal;

void vertex() {
    world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    world_normal = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

void fragment() {
    // Each light is a pool aimed at the track (its centre on the road): bright across the road and the
    // kerbs, fading towards the rim of the pool, and only near road level (grandstands, walls and buildings
    // above it are not lit), strongest on surfaces facing up (the asphalt).
    float sum = 0.0;
    for (int i = 0; i < count; i++) {
        vec3 d = world_pos - lights[i].xyz;
        float reach = lights[i].w;
        float across = dot(d.xz, d.xz);
        if (across < reach * reach) {
            float a = 1.0 - across / (reach * reach);
            float above = clamp(1.0 - max(d.y - 0.4, 0.0) / 2.0, 0.0, 1.0);
            sum += a * above;
        }
    }
    float up = 0.35 + 0.65 * max(world_normal.y, 0.0);
    vec3 below = texture(screen, SCREEN_UV).rgb;
    ALBEDO = (below * tint * 2.2 + tint * 0.04) * min(sum, 1.2) * up * strength;
}
";

    private readonly ShaderMaterial _material = new() { Shader = new Shader { Code = ShaderCode } };
    private readonly List<GeometryInstance3D> _targets = new();
    private readonly Vector4[] _uniform = new Vector4[MaxLights];
    private bool _applied;
    private double _sinceSort = 99;
    private float _strength;

    /// <summary>Gives every mesh under <paramref name="root"/> the overlay (when lit). Call for the track and the cars.</summary>
    public void Register(Node root)
    {
        foreach (var g in root.FindChildren("*", "GeometryInstance3D", true, false).OfType<GeometryInstance3D>())
        {
            if (g.Name == "HorizonPlane" || g is GpuParticles3D) continue;
            _targets.Add(g);
            if (_applied) g.MaterialOverlay = _material;
        }
    }

    public void Clear()
    {
        _targets.Clear();
        _applied = false;
    }

    /// <summary>
    /// <paramref name="lit"/>: how far the lights are up (0..1); <paramref name="strength"/>: how strong
    /// a pool reads against the ambient (strong at night, softer under a grey sky).
    /// </summary>
    public void UpdateLights(Camera3D? camera, float lit, float strength, double delta)
    {
        _strength = lit * strength;
        bool want = _strength > 0.01f && TrackBuilder.LightSources.Count > 0;
        if (want != _applied)
        {
            _applied = want;
            _targets.RemoveAll(t => !IsInstanceValid(t));
            foreach (var t in _targets) t.MaterialOverlay = want ? _material : null;
        }
        if (!want) return;
        _material.SetShaderParameter("strength", _strength);

        // The nearest lamps to where the camera looks (re-sorted a few times a second).
        _sinceSort += delta;
        if (_sinceSort < 0.25 || camera == null) return;
        _sinceSort = 0;
        var focus = camera.GlobalPosition - camera.GlobalBasis.Z * 30f;
        int cap = GraphicsSettings.Quality switch { GraphicsQuality.Low => 16, GraphicsQuality.Medium => 32, _ => MaxLights };
        var nearest = TrackBuilder.LightSources
            .OrderBy(l => new Vector3(l.X, l.Y, l.Z).DistanceSquaredTo(focus))
            .Take(cap).ToArray();
        for (int i = 0; i < MaxLights; i++) _uniform[i] = i < nearest.Length ? nearest[i] : Vector4.Zero;
        _material.SetShaderParameter("lights", _uniform);
        _material.SetShaderParameter("count", nearest.Length);
    }
}
