using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// The soft shadow under a vehicle: what the sun's shadow map can't show at this size (a tyre's contact patch is a
/// couple of its pixels, and its bias starts the shadow a little away from the tyre). One quad on the ground with the
/// footprint worked out in the shader, no textures: a faint pool under the body and a tight dark one under each tyre.
///
/// Where the sun draws no shadow map (low quality, or beyond its range) the same quad also carries the vehicle's cast
/// shadow, on the side away from the light. Everything about it is visual: it reads where the car is, nothing more.
/// </summary>
public static class CarShadow
{
    /// <summary>A rectangle on the ground: its centre (x, z) and half sizes.</summary>
    public readonly record struct Patch(float X, float Z, float HalfX, float HalfZ)
    {
        public Vector4 Vector => new(X, Z, HalfX, HalfZ);
    }

    /// <summary>What a vehicle covers, in its own frame (wheels: the one at +x; the other is its mirror image).</summary>
    public sealed record Footprint(Patch Body, Patch Wing, Patch Front, Patch Rear, float Height, float TyreRadius);

    /// <summary>The F1 car (f1_hd.glb at its size in the game).</summary>
    public static readonly Footprint F1 = new(
        Body: new(0, -0.16f, 0.27f, 0.88f), Wing: new(0, 1.0f, 0.47f, 0.13f),
        Front: new(0.38f, 0.637f, 0.075f, 0.062f), Rear: new(0.376f, -0.753f, 0.088f, 0.062f), Height: 0.24f, TyreRadius: 0.175f);

    /// <summary>The safety car (safety_car.glb, already in game units).</summary>
    public static readonly Footprint SafetyCar = new(
        Body: new(0, 0, 0.42f, 0.93f), Wing: default,
        Front: new(0.335f, 0.589f, 0.06f, 0.055f), Rear: new(0.343f, -0.544f, 0.06f, 0.055f), Height: 0.36f, TyreRadius: 0.16f);

    /// <summary>How its nodes are called, so that what dresses every mesh (the floodlights' pools) leaves them alone.</summary>
    public const string NodeName = "GroundShadow";

    private const string Code = @"
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled;

uniform vec4 body; uniform vec4 wing; uniform vec4 front; uniform vec4 rear;   // centre x, z; half sizes
uniform float height; uniform float tyre;
uniform vec3 light = vec3(0.0, -1.0, 0.0);   // where the light goes
uniform float cast = 0.0;                    // how dark the cast shadow is (the sun's share of the light)
uniform float map_range = 1000.0;            // up to here the shadow map draws it (0: there is none)
instance uniform float raised = 0.0;         // 1: on the jacks, or without wheels: nothing touches the ground

instance uniform float winged = 1.0;         // 0: the front wing came off

varying vec2 at;
varying flat vec2 slant;                     // sideways travel of the light per unit of height, in the car's frame
varying flat float strength;
varying flat float fade;

void vertex() {
    vec3 along = inverse(mat3(MODEL_MATRIX)) * light;
    slant = along.xz / max(-along.y, 0.5 * length(along));                      // a sun on the horizon: no endless shadows
    vec3 middle = (MODELVIEW_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).xyz;
    strength = cast * (map_range <= 0.0 ? 1.0 : smoothstep(map_range * 0.8, map_range, -middle.z));
    fade = 1.0 - smoothstep(110.0, 150.0, -middle.z);
    if (strength > 0.0) VERTEX.xz += max(slant * sign(VERTEX.xz) * height, vec2(0.0)) * sign(VERTEX.xz);
    at = VERTEX.xz;
    // Drawn over the road's small unevenness: nearer along the line of sight, so it doesn't move on screen and the
    // car still hides what is behind it.
    vec3 seen = (MODELVIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
    vec3 up = normalize((MODELVIEW_MATRIX * vec4(0.0, 1.0, 0.0, 0.0)).xyz);
    bool flat_view = PROJECTION_MATRIX[3][3] > 0.5;
    vec3 ray = flat_view ? vec3(0.0, 0.0, -1.0) : normalize(seen);
    seen -= ray * min(0.03 / max(abs(dot(ray, up)), 0.06), 0.3 * length(seen));
    POSITION = PROJECTION_MATRIX * vec4(seen, 1.0);
}

// 1 inside a rectangle, fading out softly over `soft` each side of its edge.
float patch_at(vec2 p, vec4 r, float soft) {
    vec2 d = smoothstep(vec2(soft), vec2(-soft), abs(p - r.xy) - r.zw);
    return d.x * d.y;
}

void fragment() {
    vec2 p = at, m = vec2(abs(at.x), at.y);
    // Light kept: what the sky can't reach under the body, and hardly any right where the tyres touch.
    float keep = 1.0 - 0.34 * patch_at(p, body, tyre * 0.95);
    keep *= 1.0 - 0.20 * winged * patch_at(p, wing, tyre * 0.55);
    vec4 near_f = vec4(front.xy, front.zw + tyre * vec2(0.1, 0.45)), near_r = vec4(rear.xy, rear.zw + tyre * vec2(0.1, 0.45));
    float around = max(patch_at(m, near_f, tyre * 0.55), patch_at(m, near_r, tyre * 0.55));
    float touch = max(patch_at(m, front, tyre * 0.24), patch_at(m, rear, tyre * 0.24));
    keep *= 1.0 - 0.34 * around * (1.0 - 0.6 * raised);
    keep *= 1.0 - 0.52 * touch * (1.0 - raised);
    if (strength > 0.0) {
        vec2 q = p - slant * height * 0.5;
        float soft = tyre * 0.5;
        float sun = max(patch_at(q, body + vec4(0.0, 0.0, abs(slant) * height * 0.3), soft), winged * patch_at(p - slant * tyre * 0.6, wing, soft));
        // The wheels: each side its own, the light comes from one of them.
        vec2 w = p - slant * tyre;
        vec4 long_f = vec4(front.xy, front.zw + vec2(0.0, tyre * 0.75)), long_r = vec4(rear.xy, rear.zw + vec2(0.0, tyre * 0.75));
        w.x = abs(w.x);
        sun = max(sun, max(patch_at(w, long_f, soft), patch_at(w, long_r, soft)));
        keep *= 1.0 - strength * sun;
    }
    ALBEDO = vec3(0.0);
    ALPHA = min(1.0 - keep, 0.74) * fade;
}";

    private static readonly Shader Shader = new() { Code = Code };
    private static readonly StringName Raised = "raised", Winged = "winged", Light = "light", Cast = "cast", MapRange = "map_range";
    private static readonly Dictionary<(Footprint, bool), Mesh> Made = new();
    private static readonly List<ShaderMaterial> Lit = new();
    private static (Vector3 Light, float Cast, float Range) _now = (Vector3.Down, 0, 1000);

    /// <summary>The quad, with its material: the same for every vehicle alike. <paramref name="lit"/>: on the track, following <see cref="SetLight"/>.</summary>
    public static Mesh MeshFor(Footprint f, bool lit)
    {
        if (Made.TryGetValue((f, lit), out var mesh)) return mesh;
        var material = new ShaderMaterial { Shader = Shader };
        material.SetShaderParameter("body", f.Body.Vector);
        material.SetShaderParameter("wing", f.Wing.Vector);
        material.SetShaderParameter("front", f.Front.Vector);
        material.SetShaderParameter("rear", f.Rear.Vector);
        material.SetShaderParameter("height", f.Height);
        material.SetShaderParameter("tyre", f.TyreRadius);
        if (lit) { Lit.Add(material); Send(material); }
        var parts = new[] { f.Body, f.Wing, f.Front, f.Rear };
        float margin = f.TyreRadius, side = parts.Max(r => r.X + r.HalfX) + margin;
        float back = parts.Min(r => r.Z - r.HalfZ) - margin, ahead = parts.Max(r => r.Z + r.HalfZ) + margin;
        // (Centred on the vehicle: the shader widens it towards the side its shadow falls.)
        float reach = Mathf.Max(-back, ahead);
        return Made[(f, lit)] = new PlaneMesh { Size = new Vector2(side, reach) * 2, Material = material };
    }

    /// <summary>A vehicle's shadow, to stand where its wheels do.</summary>
    public static MeshInstance3D Create(Footprint f, bool lit = false)
    {
        var shadow = new MeshInstance3D { Name = NodeName, Mesh = MeshFor(f, lit), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        if (lit)
        {
            shadow.ExtraCullMargin = f.Height * 2;
            shadow.VisibilityRangeEnd = 155;
        }
        return shadow;
    }

    /// <summary>1 while the car is up on the jacks or has no wheels on: the tyres don't touch the ground.</summary>
    public static void SetRaised(MeshInstance3D shadow, float raised) => shadow.SetInstanceShaderParameter(Raised, raised);

    /// <summary>Whether the car still has its front wing.</summary>
    public static void SetWinged(MeshInstance3D shadow, bool winged) => shadow.SetInstanceShaderParameter(Winged, winged ? 1f : 0f);

    /// <summary>The race's light, every frame (it moves at sunset and dims in the rain).</summary>
    public static void SetLight(DirectionalLight3D sun, Godot.Environment environment)
    {
        var towards = -sun.GlobalBasis.Z.Normalized();
        float direct = sun.LightEnergy * Mathf.Max(-towards.Y, 0), ambient = Mathf.Max(environment.AmbientLightEnergy, 0.05f);
        var next = (towards, 0.75f * direct / (direct + ambient), sun.ShadowEnabled ? sun.DirectionalShadowMaxDistance : 0);
        if (next.Item1.IsEqualApprox(_now.Light) && Mathf.Abs(next.Item2 - _now.Cast) < 0.002f && next.Item3 == _now.Range) return;
        _now = next;
        foreach (var material in Lit) Send(material);
    }

    private static void Send(ShaderMaterial material)
    {
        material.SetShaderParameter(Light, _now.Light);
        material.SetShaderParameter(Cast, _now.Cast);
        material.SetShaderParameter(MapRange, _now.Range);
    }

    private static readonly Dictionary<string, Footprint> Measured = new();

    /// <summary>
    /// The footprint of any other vehicle, from its model: the body is its box, the wheels what touches the ground in
    /// each corner (an articulated lorry's axles go together). <paramref name="key"/>: the model, measured once.
    /// </summary>
    public static Footprint Measure(string key, IEnumerable<(Mesh Mesh, Transform3D At)> model)
    {
        if (Measured.TryGetValue(key, out var known)) return known;
        var points = model.SelectMany(part => part.Mesh.GetFaces().Select(v => part.At * v)).ToArray();
        if (points.Length == 0) points = new[] { Vector3.Zero, Vector3.One };
        Vector3 low = points.Aggregate((a, b) => a.Min(b)), high = points.Aggregate((a, b) => a.Max(b)), size = high - low;
        float middle = (low.Z + high.Z) / 2;
        Patch Corner(bool front)
        {
            var feet = points.Where(v => v.Y < low.Y + size.Y * 0.04f && Mathf.Abs(v.X) > size.X * 0.12f && v.Z > middle == front).ToArray();
            if (feet.Length == 0) return default;
            float x0 = feet.Min(v => Mathf.Abs(v.X)), x1 = feet.Max(v => Mathf.Abs(v.X)), z0 = feet.Min(v => v.Z), z1 = feet.Max(v => v.Z);
            return new Patch((x0 + x1) / 2, (z0 + z1) / 2, (x1 - x0) / 2, (z1 - z0) / 2);
        }
        float tyre = Mathf.Min(size.X * 0.2f, size.Y * 0.28f);
        return Measured[key] = new Footprint(new((low.X + high.X) / 2, middle, size.X * 0.47f, size.Z * 0.48f), default, Corner(true), Corner(false), size.Y * 0.7f, tyre);
    }

    /// <summary>The shadow of a model as it is in the scene, in <paramref name="vehicle"/>'s frame (add it to it).</summary>
    public static MeshInstance3D Under(Node3D vehicle, string key)
    {
        if (!Measured.ContainsKey(key))
        {
            var parts = new List<(Mesh, Transform3D)>();
            void Walk(Node n, Transform3D at)
            {
                if (n is MeshInstance3D { Mesh: { } mesh }) parts.Add((mesh, at));
                foreach (var c in n.GetChildren()) Walk(c, c is Node3D s ? at * s.Transform : at);
            }
            Walk(vehicle, Transform3D.Identity);
            Measure(key, parts);
        }
        return Create(Measured[key]);
    }
}
