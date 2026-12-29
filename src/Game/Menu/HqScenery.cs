using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// What there is to see in the team's base (<see cref="HqCampus"/> is the camera and the touch): the buildings at
/// their level (assets/props/hq, from tools/blender/make_hq.py), the grounds with their lanes, car parks, entrance
/// and lawns, the woods and road outside, and what moves: staff on the pavements, cars on the road, the team's van
/// on the lanes, karts on the academy's track and the car on the test track. Plants, people and trucks are the
/// circuits'. In metres; whatever doesn't move and has a plain colour goes in one mesh.
/// </summary>
public sealed partial class HqScenery : Node3D
{
    public const float ColStep = 38, RowStep = 34, PlotW = 34, PlotD = 28;
    private const float HalfW = 62, Back = -58, Front = 79, Road = 96, EntryX = 19;
    private const string Dir = "res://assets/props/hq/";

    // The academy's and the test track's centre lines, as in make_hq.py (KART, TEST): x, and y towards the back.
    private static readonly Vector2[] KartSmall = { new(-9, -3), new(-2, -4.2f), new(6, -4), new(10, 0.5f), new(7, 5), new(0, 4.4f), new(-7, 6), new(-11, 2) };
    private static readonly Vector2[] KartLarge = { new(-12, -2.6f), new(-4, -3.6f), new(5, -3.6f), new(11.6f, -2.4f), new(13.4f, 2.6f), new(10, 6.8f), new(5.6f, 6.2f), new(1.6f, 3.4f), new(-2.6f, 4.6f), new(-6.6f, 8.4f), new(-11.4f, 7.8f), new(-13.6f, 2.6f) };
    private static readonly Vector2[] TestSmall = { new(-10, -5), new(0, -5.6f), new(9, -5), new(12.5f, 0), new(9, 5.4f), new(0, 5.8f), new(-9, 5.4f), new(-12.5f, 0) };
    private static readonly Vector2[] TestLarge = { new(-11, -6.6f), new(0, -7), new(10.2f, -6.6f), new(14.2f, -2.4f), new(13.6f, 4.2f), new(9.2f, 8.6f), new(4.4f, 7.6f), new(1.2f, 3.8f), new(-2.8f, 2.2f), new(-6, 4.8f), new(-8.6f, 9), new(-12.8f, 8.4f), new(-14.4f, 2) };

    private readonly Color _colour;
    private readonly Random _rng = new(11);
    private readonly SurfaceTool _flat = new(), _ground = new();
    private readonly Dictionary<string, List<Transform3D>> _plants = new();
    private readonly List<(Vector3 At, float Yaw, Color Shirt)> _people = new();
    private readonly List<(Vector3 A, Vector3 B, float Offset, float Pace, Color Shirt)> _walks = new();
    private readonly List<(Node3D Node, Lane Path, float Offset, float Speed)> _movers = new();
    private MultiMesh? _walkers;
    private float _time;

    public HqScenery(IReadOnlyDictionary<string, int> levels, string? works, Team? team, Color colour)
    {
        _colour = colour;
        _flat.Begin(Mesh.PrimitiveType.Triangles);
        _ground.Begin(Mesh.PrimitiveType.Triangles);
        Lights();
        Land();
        Lanes();
        Entrance(team);
        CarParks();
        foreach (var (f, p) in Plots()) Building(f, p, Level(levels, f), works == f.ToString(), team);
        Gardens();
        Woods();
        Outside();
        foreach (var (f, p) in Plots()) Staff(f, p, Level(levels, f));
        Finish();
        MeshFlattener.Forget();
    }

    private static int Level(IReadOnlyDictionary<string, int> levels, Facility f) => levels.TryGetValue(f.ToString(), out int l) ? Math.Clamp(l, 1, Eras.MaxLevel) : 1;

    public static IEnumerable<(Facility Facility, Vector3 At)> Plots()
    {
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++) yield return (HqCampus.Layout[r, c], new Vector3((c - 1) * ColStep, 0, (r - 1) * RowStep));
    }

    private float Roll(float from = 0, float to = 1) => from + (to - from) * (float)_rng.NextDouble();

    // ---------------------------------------------------------------- light

    private static readonly Vector3 SunAt = new(-46, -38, 0);

    /// <summary>
    /// The buildings' material: what <see cref="MeshFlattener"/> leaves (colour in the vertices, metal and roughness in the
    /// UV), lit plainly, with the sky and the sun reflected in the glass and the metal worked out here. It costs less than
    /// the engine's own reflections and looks the same everywhere (some mobile drivers drop the sun with those on).
    /// </summary>
    private const string Reflection = @"
uniform vec3 sun;
vec3 mirrored(vec3 normal, vec3 view, mat4 to_world, float gloss) {
    vec3 r = (to_world * vec4(reflect(-view, normal), 0.0)).xyz;
    vec3 sky = mix(vec3(0.62, 0.76, 0.90), vec3(0.14, 0.34, 0.68), sqrt(clamp(r.y, 0.0, 1.0)));
    sky = mix(sky, vec3(0.07, 0.09, 0.06), smoothstep(0.10, -0.12, r.y));
    return sky + vec3(1.0, 0.92, 0.75) * pow(max(dot(r, sun), 0.0), mix(12.0, 260.0, gloss * gloss)) * gloss * gloss * 2.2;
}
";
    private static ShaderMaterial? _building, _bothSides, _water;
    private static ShaderMaterial Made(string code)
    {
        var material = new ShaderMaterial { Shader = new Shader { Code = code } };
        material.SetShaderParameter("sun", Basis.FromEuler(SunAt * Mathf.Pi / 180) * Vector3.Back);
        return material;
    }

    private static ShaderMaterial BuildingMaterial(bool bothSides) => bothSides ? _bothSides ??= Made(BuildingCode.Replace("specular_disabled", "specular_disabled, cull_disabled")) : _building ??= Made(BuildingCode);
    private const string BuildingCode = @"
shader_type spatial;
render_mode diffuse_lambert, specular_disabled;
" + Reflection + @"
varying flat vec2 finish;
void vertex() {
    COLOR.rgb = mix(pow((COLOR.rgb + 0.055) / 1.055, vec3(2.4)), COLOR.rgb / 12.92, lessThan(COLOR.rgb, vec3(0.04045)));
    finish = clamp((UV * 16.0 - 0.5) / 15.0, 0.0, 1.0);
}
void fragment() {
    float metal = finish.x, gloss = 1.0 - finish.y;
    float edge = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 5.0);
    ALBEDO = COLOR.rgb * (1.0 - 0.85 * min(1.0, metal * 1.4));
    EMISSION = mirrored(NORMAL, VIEW, INV_VIEW_MATRIX, gloss) * mix(vec3(0.05 + 0.6 * edge) * gloss, COLOR.rgb * (0.45 + 0.75 * gloss) + 0.16 * step(0.85, gloss), min(1.0, metal * 1.4));
}";

    private static ShaderMaterial WaterMaterial() => _water ??= Made(@"
shader_type spatial;
render_mode diffuse_lambert, specular_disabled;
" + Reflection + @"
varying vec3 at;
void vertex() { at = VERTEX; }
void fragment() {
    vec2 p = at.xz;
    vec2 slope = vec2(cos(p.x * 0.9 + p.y * 0.5 + TIME * 0.9) + 0.6 * cos(p.x * 2.1 - p.y * 1.3 - TIME * 1.4), cos(p.y * 1.1 - p.x * 0.4 + TIME * 0.8) + 0.6 * cos(p.y * 2.3 + p.x * 1.7 + TIME * 1.2));
    vec3 n = normalize((VIEW_MATRIX * vec4(normalize(vec3(slope.x * 0.045, 1.0, slope.y * 0.045)), 0.0)).xyz);
    ALBEDO = vec3(0.020, 0.105, 0.125);
    EMISSION = mirrored(n, VIEW, INV_VIEW_MATRIX, 0.85) * (0.10 + 0.8 * pow(1.0 - clamp(dot(n, VIEW), 0.0, 1.0), 4.0)) + vec3(0.0, 0.010, 0.014) * (slope.x + slope.y);
}");

    /// <summary>The materials of a model, after merging, for the ones above; what has a texture, without its shine.</summary>
    private static readonly Dictionary<ulong, StandardMaterial3D> Matt = new();
    private static void Dress(MeshInstance3D mi)
    {
        for (int s = 0; mi.Mesh != null && s < mi.Mesh.GetSurfaceCount(); s++)
        {
            if (mi.GetActiveMaterial(s) is not StandardMaterial3D m) continue;
            if (m.ResourceName == "Flat") { mi.SetSurfaceOverrideMaterial(s, BuildingMaterial(m.CullMode == BaseMaterial3D.CullModeEnum.Disabled)); continue; }
            if (m.AlbedoTexture == null || m.Transparency != BaseMaterial3D.TransparencyEnum.Disabled) continue;
            if (!Matt.TryGetValue(m.GetInstanceId(), out var matt)) { matt = Matt[m.GetInstanceId()] = (StandardMaterial3D)m.Duplicate(); matt.SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled; }
            mi.SetSurfaceOverrideMaterial(s, matt);
        }
    }

    /// <summary>One of the kit's road cars.</summary>
    private Node3D RoadCar(string path, float scale, Node3D? among = null)
    {
        var car = ModelLibrary.Instance(path, scale);
        foreach (var mi in car.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>()) Dress(mi);
        (among ?? this).AddChild(car);
        return car;
    }

    private void Lights()
    {
        AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color("#4d7038"),
                AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color("#dde4ec"), AmbientLightEnergy = 0.62f,
                TonemapMode = Godot.Environment.ToneMapper.Filmic, TonemapWhite = 1.6f,
            },
        });
        AddChild(new DirectionalLight3D
        {
            RotationDegrees = SunAt, LightColor = new Color("#fff0d6"), LightEnergy = 1.55f, ShadowEnabled = true, ShadowBias = 0.06f,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel2Splits, DirectionalShadowSplit1 = 0.5f, DirectionalShadowMaxDistance = 300, DirectionalShadowFadeStart = 0.9f,
        });
    }

    // ---------------------------------------------------------------- the ground

    private static readonly Color Lawn = new("#50793a"), Asphalt = new("#4a4d53"), RoadGrey = new("#3f4146"), Paving = new("#b7ae9f"), Kerb = new("#cfcbc2"), White = new("#efefea"), Soil = new("#4a5a2e");

    /// <summary>Colour, with what kind of ground it is in its alpha: rough grass, mown lawn (striped) or hard ground.</summary>
    private const float Rough = 1, Mown = 0.8f, Hard = 0.4f;

    private void Quad(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color colour)
    {
        st.SetNormal((c - a).Cross(b - a).Normalized());
        foreach (var p in new[] { a, b, c, a, c, d }) { st.SetColor(colour); st.AddVertex(p); }
    }

    /// <summary>Flat ground between two corners, a little above what is under it.</summary>
    private void Slab(float x0, float x1, float z0, float z1, float y, Color colour, float kind = Hard) =>
        Quad(_ground, new Vector3(x0, y, z0), new Vector3(x1, y, z0), new Vector3(x1, y, z1), new Vector3(x0, y, z1), new Color(colour.SrgbToLinear(), kind));

    private void Disc(Vector3 c, float r, Color colour, float kind = Hard, int n = 36)
    {
        for (int k = 0; k < n; k++)
        {
            float a = Mathf.Tau * k / n, b = Mathf.Tau * (k + 1) / n;
            var p = c + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * r; var q = c + new Vector3(Mathf.Cos(b), 0, Mathf.Sin(b)) * r;
            _ground.SetNormal(Vector3.Up);
            foreach (var v in new[] { c, p, q }) { _ground.SetColor(new Color(colour.SrgbToLinear(), kind)); _ground.AddVertex(v); }
        }
    }

    private void Box(Vector3 centre, Vector3 size, Color colour)
    {
        var h = size / 2;
        Vector3 P(int x, int y, int z) => centre + new Vector3(x * h.X, y * h.Y, z * h.Z);
        Quad(_flat, P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1), colour);
        Quad(_flat, P(-1, 1, 1), P(1, 1, 1), P(1, -1, 1), P(-1, -1, 1), colour);
        Quad(_flat, P(1, 1, -1), P(-1, 1, -1), P(-1, -1, -1), P(1, -1, -1), colour);
        Quad(_flat, P(1, 1, 1), P(1, 1, -1), P(1, -1, -1), P(1, -1, 1), colour);
        Quad(_flat, P(-1, 1, -1), P(-1, 1, 1), P(-1, -1, 1), P(-1, -1, -1), colour);
    }

    /// <summary>A strip of tarmac with its kerbs.</summary>
    private void Lane2(float x0, float x1, float z0, float z1, bool alongX)
    {
        Slab(x0, x1, z0, z1, 0.02f, Asphalt);
        if (alongX) { Slab(x0, x1, z0 - 0.3f, z0, 0.05f, Kerb); Slab(x0, x1, z1, z1 + 0.3f, 0.05f, Kerb); }
        else { Slab(x0 - 0.3f, x0, z0, z1, 0.05f, Kerb); Slab(x1, x1 + 0.3f, z0, z1, 0.05f, Kerb); }
    }

    private static float Height(float x, float z)
    {
        float dx = Mathf.Max(0, Mathf.Abs(x) - HalfW - 8), dz = Mathf.Max(0, Mathf.Max(Back - 8 - z, z - Road - 16));
        float edge = Mathf.SmoothStep(0, 1, Mathf.Clamp(Mathf.Sqrt(dx * dx + dz * dz) / 60, 0, 1));
        if (Mathf.Abs(z - Road) < 40) edge *= Mathf.SmoothStep(0, 1, Mathf.Clamp((Mathf.Abs(z - Road) - 12) / 28, 0, 1));
        edge *= Mathf.SmoothStep(0, 1, Mathf.Clamp((Pond(x, z) - 1.1f) / 0.8f, 0, 1));
        return (6 * Mathf.Sin(x * 0.022f + 1.3f) * Mathf.Cos(z * 0.028f + 0.4f) + 3 * Mathf.Sin(x * 0.05f - z * 0.04f) + 6) * edge - 0.05f;
    }

    /// <summary>The lake: below 1 inside.</summary>
    private static float Pond(float x, float z)
    {
        float u = (x - 98) / 17, v = (z + 12) / 27;
        return Mathf.Sqrt(u * u + v * v) + 0.10f * Mathf.Sin(3 * Mathf.Atan2(v, u) + 1) + 0.05f * Mathf.Sin(5 * Mathf.Atan2(v, u));
    }

    private void Land()
    {
        const float step = 9, half = 342;
        int n = (int)(2 * half / step);
        var st = _ground;
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
            {
                float x = -half + i * step, z = -half + j * step;
                foreach (var (dx, dz) in new[] { (0, 0), (1, 0), (1, 1), (0, 0), (1, 1), (0, 1) })
                {
                    float px = x + dx * step, pz = z + dz * step;
                    st.SetNormal(new Vector3(Height(px - 2, pz) - Height(px + 2, pz), 4, Height(px, pz - 2) - Height(px, pz + 2)).Normalized());
                    // Meadow, darker under the woods.
                    st.SetColor(new Color(new Color("#5a7a3c").Lerp(new Color("#42632f"), Mathf.Clamp(Grove(px, pz) * 1.2f, 0, 1)).SrgbToLinear(), Rough));
                    st.AddVertex(new Vector3(px, Height(px, pz), pz));
                }
            }

        Slab(-HalfW, HalfW, Back, Front, 0, Lawn, Mown);
        // The lake, with its shore.
        foreach (var (reach, y, colour) in new[] { (1.13f, 0.02f, new Color("#a08d63")), (1.05f, 0.03f, new Color("#7d7348")) })
            for (int k = 0; k < 64; k++) Shore(k, reach, y, new Color(colour.SrgbToLinear(), Hard), _ground);
        var water = new SurfaceTool();
        water.Begin(Mesh.PrimitiveType.Triangles);
        for (int k = 0; k < 64; k++) Shore(k, 1, 0.05f, Colors.White, water);
        AddChild(new MeshInstance3D
        {
            Name = "Lake", Mesh = water.Commit(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = WaterMaterial(),
        });
    }

    private static Vector3 ShorePoint(int k, float reach, float y)
    {
        float a = Mathf.Tau * k / 64, r = (reach - 0.10f * Mathf.Sin(3 * a + 1) - 0.05f * Mathf.Sin(5 * a));
        return new Vector3(98 + 17 * r * Mathf.Cos(a), y, -12 + 27 * r * Mathf.Sin(a));
    }

    private static void Shore(int k, float reach, float y, Color colour, SurfaceTool st)
    {
        st.SetNormal(Vector3.Up);
        foreach (var p in new[] { new Vector3(98, y, -12), ShorePoint(k, reach, y), ShorePoint(k + 1, reach, y) }) { st.SetColor(colour); st.AddVertex(p); }
    }

    private static ShaderMaterial? _groundMaterial;
    private static ShaderMaterial GroundMaterial() => _groundMaterial ??= new ShaderMaterial { Shader = new Shader { Code = @"
shader_type spatial;
render_mode diffuse_lambert, specular_disabled;
varying vec3 at;
float h(vec2 p) { return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453); }
float n(vec2 p) { vec2 i = floor(p), f = fract(p); f = f * f * (3.0 - 2.0 * f); return mix(mix(h(i), h(i + vec2(1, 0)), f.x), mix(h(i + vec2(0, 1)), h(i + vec2(1, 1)), f.x), f.y); }
void vertex() { at = VERTEX; }
void fragment() {
    vec2 p = at.xz;
    float wide = n(p * 0.045), mid = n(p * 0.21 + 7.0), fine = n(p * 1.7);
    vec3 c = COLOR.rgb;
    if (COLOR.a > 0.6) {
        c *= 0.74 + 0.30 * wide + 0.16 * mid + 0.12 * fine;
        c = mix(c, c * vec3(1.30, 1.08, 0.70), smoothstep(0.55, 0.95, mid) * (COLOR.a > 0.9 ? 0.55 : 0.25));
        if (COLOR.a < 0.9) c *= 1.0 + 0.07 * smoothstep(-0.25, 0.25, sin((p.x + p.y) * 1.25)) - 0.035;      // the mower's stripes
    } else c *= 0.90 + 0.12 * mid + 0.09 * fine;
    ALBEDO = c;
    ROUGHNESS = 0.95;
}" } };

    // ---------------------------------------------------------------- lanes, entrance and car parks

    private void Lanes()
    {
        Lane2(-HalfW + 2, HalfW - 2, -54.2f, -49.2f, true);
        foreach (float z in new[] { -RowStep / 2, RowStep / 2 })
        {
            Lane2(-HalfW + 7, HalfW - 7, z - 2.3f, z + 2.3f, true);
            for (float x = -HalfW + 9; x < HalfW - 8; x += 5) Slab(x, x + 2.4f, z - 0.09f, z + 0.09f, 0.04f, White);
        }
        Lane2(-HalfW + 2, HalfW - 2, 48.6f, 54.2f, true);
        for (float x = -HalfW + 4; x < HalfW - 4; x += 5) Slab(x, x + 2.4f, 51.3f, 51.5f, 0.04f, White);
        foreach (float s in new[] { -1f, 1f }) { float a = s * (HalfW - 7), b = s * (HalfW - 2); Lane2(Mathf.Min(a, b), Mathf.Max(a, b), -54.2f, 54.2f, false); }
        // Where they meet, no kerbs.
        foreach (var (z0, z1) in new[] { (-54.2f, -49.2f), (-RowStep / 2 - 2.3f, -RowStep / 2 + 2.3f), (RowStep / 2 - 2.3f, RowStep / 2 + 2.3f), (48.6f, 54.2f) })
        {
            Slab(-HalfW + 2, -HalfW + 7.35f, z0, z1, 0.07f, Asphalt); Slab(HalfW - 7.35f, HalfW - 2, z0, z1, 0.07f, Asphalt);
        }
        foreach (float s in new[] { -1f, 1f }) foreach (float z in new[] { -49.35f, 48.45f }) Slab(s * (HalfW - 4.5f) - 2.5f, s * (HalfW - 4.5f) + 2.5f, z - 0.2f, z + 0.2f, 0.07f, Asphalt);
        // Pavements along the front of the plots, and the zebra crossings to them.
        for (int r = 0; r < 3; r++)
        {
            float z = (r - 1) * RowStep + PlotD / 2;
            Slab(-HalfW + 7.3f, HalfW - 7.3f, z - 0.8f, z + 0.4f, 0.08f, Paving);
            if (r < 2)
                foreach (float x in new[] { -ColStep / 2, ColStep / 2 })
                    for (int k = 0; k < 7; k++) Slab(x - 1.5f, x + 1.5f, z + 0.95f + k * 0.62f, z + 1.27f + k * 0.62f, 0.045f, White);
        }
    }

    private void Entrance(Team? team)
    {
        // From the road, under the gatehouse, to the avenue.
        Slab(EntryX - 5.4f, EntryX + 5.4f, 54, Road - 7, 0.03f, Asphalt);
        foreach (float s in new[] { -1f, 1f }) { float x = EntryX + s * 5.55f; Slab(x - 0.15f, x + 0.15f, 54.4f, Road - 7, 0.06f, Kerb); float w = EntryX + s * 7; Slab(w - 1.3f, w + 1.3f, 54.4f, Road - 7, 0.05f, Paving); }
        Slab(EntryX - 5.4f, EntryX + 5.4f, 53.9f, 54.7f, 0.07f, Asphalt);
        for (float z = 56; z < 70; z += 4) Slab(EntryX - 0.1f, EntryX + 0.1f, z, z + 2, 0.045f, White);
        Slab(EntryX - 1.2f, EntryX + 1.2f, 72, 84, 0.07f, Kerb);
        Prop("hq_gate", new Vector3(EntryX, 0.02f, 77.5f), 0);
        // The sign by the gate, and the car on show in front of the main building with the team's flags round it.
        var stone = Prop("hq_stone", new Vector3(EntryX - 15, 0, Front + 3), 0);
        if (stone != null && team != null && Teams.All.ToList().IndexOf(team) is >= 0 and var row) Sign(new Vector3(EntryX - 14.1f, 1.75f, Front + 3.3f), 6.4f, row);
        Disc(new Vector3(0, 0.05f, 62), 8.6f, Paving);
        Slab(-2.5f, 2.5f, 54.4f, 60, 0.055f, Paving);
        Prop("hq_plinth", new Vector3(0, 0.05f, 62), 0);
        if (team != null && Car(team) is { } car) { car.Position = new Vector3(0, 0.69f, 62); car.RotationDegrees = new Vector3(0, 62, 0); AddChild(car); }
        for (int k = 0; k < 6; k++) { float a = Mathf.Pi * (0.08f + 0.168f * k); Flag(new Vector3(7.4f * Mathf.Cos(a), 0, 62 + 7.4f * Mathf.Sin(a)), k % 2 == 0 ? _colour : White); }
        foreach (float s in new[] { -1f, 1f }) Prop("hq_bench", new Vector3(s * 6.6f, 0.05f, 60), -s * 90);
    }

    /// <summary>The team's car, 5.5 m long.</summary>
    private static Node3D? Car(Team team)
    {
        var car = CarView.Showroom(team, Drivers.All.FirstOrDefault(d => d.TeamId == team.Id) ?? Drivers.All[0]);
        // (Without its projected stickers: too small to see here, and a large mesh they touch loses the sun in the mobile renderer.)
        foreach (var sticker in car.FindChildren("*", nameof(Decal), true, false)) { sticker.GetParent().RemoveChild(sticker); sticker.Free(); }
        foreach (var mi in car.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>()) MeshFlattener.Flatten(mi);
        var holder = new Node3D { Name = "Car", Scale = Vector3.One * (5.5f / 2.3f) };
        holder.AddChild(car);
        return holder;
    }

    private void CarParks()
    {
        var models = new[] { "sedan", "suv", "van", "suv-luxury", "hatchback-sports", "sedan-sports" }.Select(n => ModelLibrary.CarKit + n + ".glb").Where(p => ResourceLoader.Exists(p)).ToArray();
        var parked = new Node3D { Name = "Parked" };
        AddChild(parked);
        foreach (var (x0, x1) in new[] { (-55f, -12f), (43f, 55f) })
        {
            Slab(x0, x1, 54.4f, 71, 0.03f, Asphalt);
            for (float x = x0 + 0.2f; x < x1; x += 3)
                foreach (float z in new[] { 57f, 68.4f })
                {
                    Slab(x - 0.07f, x + 0.07f, z - 2.5f, z + 2.5f, 0.045f, White);
                    if (models.Length == 0 || x + 3 > x1 || Roll() > 0.62f) continue;
                    var car = RoadCar(models[_rng.Next(models.Length)], 1.62f, parked);
                    car.Position = new Vector3(x + 1.5f, 0.03f, z + Roll(-0.25f, 0.25f)); car.RotationDegrees = new Vector3(0, Roll() < 0.5f ? 0 : 180, 0);
                }
        }
        foreach (float x in new[] { -49f, -18f, 36f, 49f }) Slab(x - 3, x + 3, 53.9f, 54.7f, 0.07f, Asphalt);       // ways in
        // The race trucks, ready to leave.
        Slab(27.5f, 42.6f, 54.4f, 71, 0.03f, Asphalt);
        for (int k = 0; k < 3; k++)
        {
            float x = 30 + k * 5;
            Slab(x + 2.42f, x + 2.56f, 55.5f, 70, 0.045f, White);
            var truck = Model("res://assets/props/paddock/truck.glb");
            if (truck == null) continue;
            truck.Position = new Vector3(x, 0.03f, 63); parked.AddChild(truck);
        }
        MeshFlattener.Batch(parked);
    }

    // ---------------------------------------------------------------- buildings

    /// <summary>A model as it comes (its origin is where it stands), in the team's colour and with its plain materials merged.</summary>
    private Node3D? Model(string path, string? only = null)
    {
        if (!ResourceLoader.Exists(path)) return null;
        var node = ModelLibrary.Scene(path).Instantiate<Node3D>();
        if (only != null)
            foreach (var other in node.FindChildren("L?", "", true, false))
                if (other.Name != only) { other.GetParent().RemoveChild(other); other.Free(); }
        foreach (var mi in new[] { node }.Concat(node.FindChildren("*", nameof(MeshInstance3D), true, false)).OfType<MeshInstance3D>())
        {
            for (int s = 0; mi.Mesh != null && s < mi.Mesh.GetSurfaceCount(); s++)
                if (mi.GetActiveMaterial(s) is StandardMaterial3D { ResourceName: "Team" } plain) mi.SetSurfaceOverrideMaterial(s, Paint(plain));
            MeshFlattener.Flatten(mi);
            Dress(mi);
        }
        return node;
    }

    private StandardMaterial3D? _paint;
    private StandardMaterial3D Paint(StandardMaterial3D plain)
    {
        if (_paint != null) return _paint;
        _paint = (StandardMaterial3D)plain.Duplicate();
        _paint.AlbedoColor = _colour;
        return _paint;
    }

    private Node3D? Prop(string model, Vector3 at, float yaw, float scale = 1)
    {
        if (Model(Dir + model + ".glb") is not { } node) return null;
        var holder = new Node3D { Name = model, Position = at, RotationDegrees = new Vector3(0, yaw, 0), Scale = Vector3.One * scale };
        holder.AddChild(node);
        AddChild(holder);
        return holder;
    }

    private void Building(Facility f, Vector3 p, int level, bool works, Team? team)
    {
        if (Model($"{Dir}{HqCampus.Model(f)}.glb", $"L{level}") is { } node) { node.Position = p; AddChild(node); }
        // From the lane to its yard.
        float half = f is Facility.Factory or Facility.EngineCentre or Facility.WindTunnel or Facility.ChassisWorkshop ? 15 : f == Facility.Offices ? 6 : 0;
        if (half > 6) { Slab(p.X - half, p.X - half + 10, p.Z + 12.5f, p.Z + 14.8f, 0.10f, Asphalt); Slab(p.X + half - 10, p.X + half, p.Z + 12.5f, p.Z + 14.8f, 0.10f, Asphalt); }
        else if (half > 0) Slab(p.X - half, p.X + half, p.Z + 12.5f, p.Z + 14.5f, 0.13f, Paving);
        if (f == Facility.Factory && ResourceLoader.Exists(ModelLibrary.CarKit + "delivery.glb"))
            for (int k = 0; k < 1 + level / 2; k++)                        // lorries at the docks
            {
                var van = RoadCar(ModelLibrary.CarKit + "delivery.glb", 2.0f);
                van.Position = p + new Vector3(-13.6f + k * 4, 0.06f, 10.7f);
            }
        if (f == Facility.YouthAcademy)
        {
            var path = new Lane(Spline(level < 3 ? KartSmall : KartLarge, p), true);
            for (int k = 0; k < 1 + (level + 1) / 2; k++) if (Prop("hq_kart", p, 0, 1.25f) is { } kart) _movers.Add((kart, path, k * path.Length / 3.7f, 7.5f + 0.35f * k));
        }
        if (f == Facility.TestTrack && team != null && Car(team) is { } car)
        {
            AddChild(car);
            var path = new Lane(Spline(level < 3 ? TestSmall : TestLarge, p), true);
            _movers.Add((car, path, 0, 11.5f));
        }
        if (!works) return;
        Prop("hq_crane", p + new Vector3(PlotW / 2 - 4, 0, -PlotD / 2 + 4), 215);
        Prop("hq_works", p + new Vector3(PlotW / 2 - 6.2f, 0.10f, PlotD / 2 - 4.2f), 0, 0.74f);
    }

    // ---------------------------------------------------------------- gardens, woods and the road

    private void Plant(string kind, Vector3 at, float scale, float? yaw = null, Vector3? stretch = null)
    {
        if (!_plants.TryGetValue(kind, out var list)) _plants[kind] = list = new();
        var size = (stretch ?? Vector3.One) * scale;
        list.Add(new Transform3D(new Basis(Vector3.Up, yaw ?? Roll(0, Mathf.Tau)) * Basis.FromScale(size), at));
    }

    private void Bed(float x0, float x1, float z0, float z1)
    {
        Slab(x0, x1, z0, z1, 0.07f, Soil);
        var kinds = new[] { "wild_daisies", "wild_poppies", "wild_lupins" };
        for (float x = x0 + 0.6f; x < x1 - 0.3f; x += 1.15f)
            for (float z = z0 + 0.6f; z < z1 - 0.3f; z += 1.15f) Plant(kinds[_rng.Next(3)], new Vector3(x, 0.05f, z), 0.95f);
    }

    private void Gardens()
    {
        for (int r = 0; r < 3; r++)
            foreach (float x in new[] { -ColStep / 2, ColStep / 2 })            // between the plots: hedge, hornbeams, flowers
            {
                float z = (r - 1) * RowStep;
                for (int k = -1; k <= 1; k++) Plant("hedge", new Vector3(x, 0, z + k * 7f - 0.8f), 0.7f, Mathf.Pi / 2);
                foreach (float dz in new[] { -8.5f, -1f, 6.5f }) Plant("park_hornbeam", new Vector3(x + 0.1f, 0, z + dz), Roll(0.52f, 0.66f));
                Bed(x - 1.6f, x + 1.6f, z + 10.4f, z + 12.9f);
            }
        for (float x = -HalfW + 4; x < HalfW - 2; x += 7.4f) if (Mathf.Abs(x) < HalfW - 3) Plant("park_lime", new Vector3(x + Roll(-0.6f, 0.6f), 0, Back + 1.9f), Roll(0.40f, 0.52f));
        // The band by the fence: limes in a row, hedge and beds either side of the gate.
        for (float x = -HalfW + 5; x < HalfW - 3; x += 8.2f)
            if (Mathf.Abs(x - EntryX) > 11) { Plant("park_lime", new Vector3(x, 0, 74.4f), Roll(0.42f, 0.52f)); }
        for (float x = -HalfW + 5.5f; x < HalfW - 4; x += 9.2f) if (Mathf.Abs(x - EntryX) > 14) Plant("hedge", new Vector3(x, 0, Front - 1.1f), 0.92f, 0, new Vector3(1, 0.62f, 1));
        Bed(EntryX - 13.2f, EntryX - 9, 73, 77); Bed(EntryX + 9, EntryX + 13.2f, 73, 77);
        foreach (float x in new[] { -10.4f, 10.2f }) for (float z = 57; z < 72; z += 6.5f) Plant("park_oak", new Vector3(x, 0, z), Roll(0.40f, 0.48f));
        foreach (float s in new[] { -1f, 1f })
            for (float z = -46; z < 48; z += 11.4f) Plant("park_hornbeam", new Vector3(s * (HalfW - 0.9f), 0, z), Roll(0.5f, 0.62f));
        // In the plots: bushes and a tree in the corners at the back.
        foreach (var (f, p) in Plots())
        {
            if (f is Facility.TestTrack or Facility.YouthAcademy) continue;
            for (int k = 0; k < 7; k++) Plant("plant_bushDetailed", p + new Vector3(Roll(-16, 16), 0, -13.3f + Roll(-0.4f, 0.4f)), Roll(2.0f, 3.2f));
        }
    }

    /// <summary>How thick the woods are (0: a clearing).</summary>
    private static float Grove(float x, float z) => 0.55f + 0.5f * Mathf.Sin(x * 0.031f + 2) * Mathf.Cos(z * 0.036f - 1) + 0.15f + 0.25f * Mathf.Sin(x * 0.07f - z * 0.05f);

    private void Woods()
    {
        var rng = new Random(5);
        float R(float a, float b) => a + (b - a) * (float)rng.NextDouble();
        var broad = new (string Kind, float Scale)[] { ("park_oak", 0.72f), ("tree_oak", 9.5f), ("tree_detailed", 9.5f), ("tree_default", 7.2f), ("wild_birch", 1.35f) };
        var pine = new (string Kind, float Scale)[] { ("tree_pineTallA", 8.5f), ("tree_pineTallB", 7.5f), ("tree_pineRoundA", 8.5f), ("tree_pineDefaultA", 8.5f) };
        int trees = 0;
        for (int i = 0; i < 14000 && trees < 1700; i++)
        {
            float x = R(-265, 265), z = R(-235, 225);
            if (Mathf.Abs(x) < HalfW + 6 && z > Back - 6 && z < Road + 14 || Mathf.Abs(z - Road) < 17 || Pond(x, z) < 1.25f || rng.NextDouble() > Grove(x, z) * 1.15f) continue;
            var kinds = Mathf.Sin(x * 0.02f + 1) + Mathf.Cos(z * 0.025f) + R(-0.7f, 0.7f) > 0.5f ? pine : broad;
            var (kind, scale) = kinds[rng.Next(kinds.Length)];
            Plant(kind, new Vector3(x, Height(x, z) - 0.1f, z), scale * R(0.75f, 1.2f));
            trees++;
        }
        for (int i = 0; i < 260; i++)                                          // undergrowth and flowers at the edges
        {
            float x = R(-150, 150), z = R(-120, 150);
            if (Mathf.Abs(x) < HalfW + 2 && z > Back - 2 && z < Road + 10 || Mathf.Abs(z - Road) < 12 || Pond(x, z) < 1.2f) continue;
            string kind = new[] { "plant_bushDetailed", "wild_meadow", "wild_poppies", "wild_daisies", "wild_boulder" }[rng.Next(5)];
            Plant(kind, new Vector3(x, Height(x, z), z), kind == "plant_bushDetailed" ? R(3, 4.6f) : R(1, 1.8f));
        }
        for (int k = 0; k < 64; k++)
            if (rng.NextDouble() < 0.6) { var p = ShorePoint(k, R(1.0f, 1.12f), 0); Plant(rng.NextDouble() < 0.75 ? "wild_reeds" : "wild_boulder", p, R(0.8f, 1.3f)); }
    }

    private void Outside()
    {
        Slab(-342, 342, Road - 7.4f, Road + 7.4f, 0.02f, Kerb); Slab(-342, 342, Road - 7, Road + 7, 0.035f, RoadGrey);
        foreach (float dz in new[] { -6.5f, -0.22f, 0.22f, 6.5f }) Slab(-342, 342, Road + dz - 0.09f, Road + dz + 0.09f, 0.05f, White);
        for (float x = -340; x < 340; x += 9) foreach (float dz in new[] { -3.4f, 3.4f }) Slab(x, x + 3.6f, Road + dz - 0.09f, Road + dz + 0.09f, 0.05f, White);
        for (float x = -250; x < 250; x += 13) { if (Mathf.Abs(x - EntryX) > 18) Plant("park_lime", new Vector3(x, 0, Road - 12.6f), Roll(0.5f, 0.62f)); Plant("park_lime", new Vector3(x + 6, 0, Road + 12.5f), Roll(0.5f, 0.66f)); }
        // The fence: posts and two rails, open at the gate.
        var post = new Color("#3a3f46");
        void Fence(float x0, float x1, float z0, float z1)
        {
            float l = Mathf.Max(x1 - x0, z1 - z0); int n = Mathf.RoundToInt(l / 4); bool alongX = x1 - x0 > z1 - z0;
            for (int k = 0; k <= n; k++) Box(new Vector3(Mathf.Lerp(x0, x1, (float)k / n), 0.85f, Mathf.Lerp(z0, z1, (float)k / n)), new Vector3(0.14f, 1.7f, 0.14f), post);
            foreach (float y in new[] { 0.5f, 1.05f, 1.6f }) Box(new Vector3((x0 + x1) / 2, y, (z0 + z1) / 2), alongX ? new Vector3(l, 0.07f, 0.05f) : new Vector3(0.05f, 0.07f, l), post);
        }
        Fence(-HalfW, HalfW, Back, Back); Fence(-HalfW, -HalfW, Back, Front); Fence(HalfW, HalfW, Back, Front);
        Fence(-HalfW, EntryX - 9.4f, Front, Front); Fence(EntryX + 9.4f, HalfW, Front, Front);
        // Lamps along the lanes.
        var lamps = new Node3D { Name = "Lamps" };
        void Lamp(float x, float z, float yaw) { if (Model(Dir + "hq_lamp.glb") is { } l) { l.Position = new Vector3(x, 0, z); l.RotationDegrees = new Vector3(0, yaw, 0); lamps.AddChild(l); } }
        foreach (float z in new[] { -RowStep / 2 - 2.75f, RowStep / 2 - 2.75f, 48.1f }) for (float x = -ColStep * 1.5f + 8; x < ColStep * 1.5f; x += ColStep / 2) if (Mathf.Abs(Mathf.Abs(x) - ColStep / 2) > 2) Lamp(x, z, 180);
        for (float x = -165; x < 170; x += 30) Lamp(x, Road + 8.2f, 0);
        foreach (float z in new[] { 58f, 68f }) { Lamp(EntryX - 6.2f, z, -90); Lamp(EntryX + 6.2f, z, 90); }
        AddChild(lamps);
        MeshFlattener.Batch(lamps);

        // Traffic: both ways on the road, and the team's van round the lanes.
        var cars = new[] { "sedan", "suv", "van", "hatchback-sports", "truck", "sedan-sports", "suv-luxury", "delivery" };
        for (int k = 0; k < cars.Length; k++)
        {
            string path = ModelLibrary.CarKit + cars[k] + ".glb";
            if (!ResourceLoader.Exists(path)) continue;
            var car = RoadCar(path, 1.7f);
            float side = k % 2 == 0 ? 1 : -1, z = Road + side * (k % 4 < 2 ? 1.8f : 5);
            _movers.Add((car, new Lane(new[] { new Vector3(-side * 260, 0.04f, z), new Vector3(side * 260, 0.04f, z) }, false), k * 61 + 30, k % 4 < 2 ? 17 : 13));
        }
        if (ResourceLoader.Exists(ModelLibrary.CarKit + "van.glb"))
        {
            var van = RoadCar(ModelLibrary.CarKit + "van.glb", 1.7f);
            float x = HalfW - 4.5f, b = -51.7f, f = 51.4f;
            _movers.Add((van, new Lane(Rounded(new Vector3[] { new(-x, 0, b), new(x, 0, b), new(x, 0, f), new(-x, 0, f) }, 4), true), 40, 6.5f));
        }
    }

    private static Vector3[] Rounded(Vector3[] corners, float r)
    {
        var points = new List<Vector3>();
        for (int i = 0; i < corners.Length; i++)
        {
            var c = corners[i]; var a = c + (corners[(i + corners.Length - 1) % corners.Length] - c).Normalized() * r; var b = c + (corners[(i + 1) % corners.Length] - c).Normalized() * r;
            for (int k = 0; k <= 6; k++) { float t = k / 6f; points.Add(a.Lerp(c, t).Lerp(c.Lerp(b, t), t)); }
        }
        return points.ToArray();
    }

    // ---------------------------------------------------------------- people

    private Color Shirt() => Roll() < 0.6f ? _colour : Roll() < 0.6f ? White : new Color("#2b3340");

    private void Staff(Facility f, Vector3 p, int level)
    {
        float z = p.Z + PlotD / 2;
        for (int k = 0; k < 1 + (level + 1) / 2; k++)                          // on the pavement, one way or the other
        {
            float a = p.X + Roll(-16, 0), b = p.X + Roll(4, 17);
            _walks.Add((new Vector3(a, 0.08f, z + Roll(-0.25f, 0.25f)), new Vector3(b, 0.08f, z + Roll(-0.25f, 0.25f)), Roll(0, 60), Roll(1.1f, 1.6f), Shirt()));
        }
        var spot = f switch
        {
            Facility.Offices => new Vector3(4.2f, 0.1f, 7), Facility.TestTrack => new Vector3(-8.5f, 0, 0.6f), Facility.YouthAcademy => new Vector3(9, 0.1f, 6.3f),
            Facility.Simulator => new Vector3(-5, 0.1f, 9), Facility.DataCentre => new Vector3(-1, 0.1f, 7), Facility.WindTunnel => new Vector3(9, 0.06f, 11.6f), _ => new Vector3(8, 0.06f, 11),
        };
        for (int k = 0; k < 2 + level / 2; k++)                                // and talking by the door
        {
            float t = Mathf.Tau * k / (2 + level / 2) + p.X; var at = p + spot + new Vector3(Mathf.Cos(t), 0, Mathf.Sin(t)) * 0.8f;
            _people.Add((at, Mathf.Atan2(-Mathf.Cos(t), -Mathf.Sin(t)), Shirt()));
        }
    }

    private Color Look(Color shirt) { var c = shirt.SrgbToLinear(); return new Color(c.R, c.G, c.B, (_rng.Next(4) + 4 * _rng.Next(4) + 16 * _rng.Next(4)) / 64f); }

    // ---------------------------------------------------------------- what comes last

    private void Sign(Vector3 centre, float width, int row)
    {
        const int rows = 17;                                                    // team_signs.png, as in Paddock
        var mesh = new QuadMesh { Size = new Vector2(width, width * 176 / 1024) };
        AddChild(new MeshInstance3D
        {
            Name = "Sign", Mesh = mesh, Position = centre, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D { AlbedoTexture = GD.Load<Texture2D>("res://assets/props/paddock/team_signs.png"), SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled, Uv1Scale = new Vector3(1, 0.976f / rows, 1), Uv1Offset = new Vector3(0, (row + 0.012f) / rows, 0) },
        });
    }

    private static Shader? _cloth;
    private void Flag(Vector3 at, Color colour)
    {
        Box(at + new Vector3(0, 4.6f, 0), new Vector3(0.12f, 9.2f, 0.12f), new Color("#c9ced4"));
        _cloth ??= new Shader { Code = @"
shader_type spatial;
render_mode cull_disabled, specular_disabled;
uniform vec4 colour : source_color;
void vertex() {
    float x = UV.x, t = TIME * 3.4 + MODEL_MATRIX[3].x * 0.7;
    VERTEX.z += x * (0.34 * sin(x * 6.0 - t) + 0.10 * sin(x * 13.0 - t * 1.7));
    VERTEX.y -= x * x * 0.22;
    NORMAL = normalize(vec3(-0.55 * x * cos(x * 6.0 - t), 0.0, 1.0));
}
void fragment() { ALBEDO = mix(colour.rgb, vec3(0.9), step(0.72, UV.y)); ROUGHNESS = 0.8; if (!FRONT_FACING) NORMAL = -NORMAL; }" };
        var material = new ShaderMaterial { Shader = _cloth };
        material.SetShaderParameter("colour", colour);
        AddChild(new MeshInstance3D { Name = "Flag", Mesh = new QuadMesh { Size = new Vector2(3, 1.8f), CenterOffset = new Vector3(1.5f, 0, 0) }.Subdivided(12), MaterialOverride = material, Position = at + new Vector3(0.06f, 8.1f, 0), RotationDegrees = new Vector3(0, 24, 0) });
    }

    private void Finish()
    {
        AddChild(new MeshInstance3D { Name = "Ground", Mesh = _ground.Commit(), MaterialOverride = GroundMaterial(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        AddChild(new MeshInstance3D { Name = "Flat", Mesh = _flat.Commit(), MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled } });
        foreach (var (kind, all) in _plants)
        {
            if (Greenery.Named(kind, false, 0, 0) is not { } look) { GD.PushWarning("No plant " + kind); continue; }
            // Close to the base in full and with their shadow; the woods further off, light and without.
            foreach (var group in all.GroupBy(t => Mathf.Abs(t.Origin.X) < 100 && t.Origin.Z > -95 && t.Origin.Z < 125))
            {
                var list = group.ToList();
                var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = group.Key ? look.Near : look.Far, InstanceCount = list.Count };
                for (int i = 0; i < list.Count; i++) mm.SetInstanceTransform(i, list[i]);
                AddChild(new MultiMeshInstance3D { Name = kind + (group.Key ? "" : "_far"), Multimesh = mm, MaterialOverride = look.Material, CastShadow = group.Key && !kind.StartsWith("wild_") ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off });
            }
        }
        if (CrowdBuilder.PersonMesh("fan_standing") is not { } person) return;
        var still = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = CrowdBuilder.PersonMesh("fan_standing_low") ?? person, InstanceCount = _people.Count };
        for (int i = 0; i < _people.Count; i++) { still.SetInstanceTransform(i, new Transform3D(new Basis(Vector3.Up, _people[i].Yaw), _people[i].At)); still.SetInstanceCustomData(i, Look(_people[i].Shirt)); }
        AddChild(new MultiMeshInstance3D { Name = "People", Multimesh = still, MaterialOverride = CrowdBuilder.PeopleMaterial() });
        _walkers = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true, Mesh = person, InstanceCount = _walks.Count };
        for (int i = 0; i < _walks.Count; i++) _walkers.SetInstanceCustomData(i, Look(_walks[i].Shirt));
        AddChild(new MultiMeshInstance3D { Name = "Walkers", Multimesh = _walkers, MaterialOverride = CrowdBuilder.RunnerMaterial(), CustomAabb = new Aabb(new Vector3(-HalfW, 0, Back), new Vector3(2 * HalfW, 3, Front - Back)) });
        Move();
    }

    // ---------------------------------------------------------------- life

    public override void _Process(double delta) { _time += (float)Math.Min(delta, 0.1); Move(); }

    private void Move()
    {
        foreach (var (node, path, offset, speed) in _movers)
        {
            var (at, ahead) = path.At(offset + speed * _time);
            node.Position = at;
            node.Rotation = new Vector3(0, Mathf.Atan2(ahead.X, ahead.Z), 0);
        }
        for (int i = 0; _walkers != null && i < _walks.Count; i++)
        {
            // There and back, turning round at each end.
            var (a, b, offset, pace, _) = _walks[i];
            float length = a.DistanceTo(b), s = (offset + pace * _time) % (2 * length), u = s < length ? s : 2 * length - s;
            float yaw = Mathf.Atan2(b.X - a.X, b.Z - a.Z) + (s < length ? 0 : Mathf.Pi);
            _walkers.SetInstanceTransform(i, new Transform3D(new Basis(Vector3.Up, yaw), a.Lerp(b, u / length)));
            _walkers.SetInstanceColor(i, CrowdBuilder.Stride(s * 4.2f, 0.55f, swingArms: true));
        }
    }

    /// <summary>A closed smooth line through the points of a plot's track (Catmull-Rom, as in make_hq.py).</summary>
    private static Vector3[] Spline(Vector2[] points, Vector3 plot)
    {
        int n = points.Length;
        var line = new Vector3[n * 8];
        for (int i = 0; i < n; i++)
        {
            Vector2 p0 = points[(i + n - 1) % n], p1 = points[i], p2 = points[(i + 1) % n], p3 = points[(i + 2) % n];
            for (int k = 0; k < 8; k++)
            {
                float t = k / 8f;
                var p = 0.5f * (2 * p1 + (p2 - p0) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t * t + (3 * p1 - p0 - 3 * p2 + p3) * t * t * t);
                line[i * 8 + k] = plot + new Vector3(p.X, 0.07f, -p.Y);
            }
        }
        return line;
    }

    /// <summary>A way to follow at a steady pace, over and over.</summary>
    private sealed class Lane
    {
        private readonly Vector3[] _points;
        private readonly float[] _from;
        public float Length { get; }

        public Lane(Vector3[] points, bool closed)
        {
            _points = closed ? points.Append(points[0]).ToArray() : points;
            _from = new float[_points.Length];
            for (int i = 1; i < _points.Length; i++) _from[i] = _from[i - 1] + _points[i].DistanceTo(_points[i - 1]);
            Length = _from[^1];
        }

        private Vector3 Point(float s)
        {
            s = Mathf.PosMod(s, Length);
            int i = Array.BinarySearch(_from, s);
            if (i < 0) i = ~i - 1;
            i = Math.Clamp(i, 0, _points.Length - 2);
            return _points[i].Lerp(_points[i + 1], (s - _from[i]) / Mathf.Max(1e-4f, _from[i + 1] - _from[i]));
        }

        public (Vector3 At, Vector3 Ahead) At(float s)
        {
            s = Mathf.PosMod(s, Length);
            var at = Point(s);
            var ahead = Point(Mathf.Min(s + 0.8f, _points[0] == _points[^1] ? s + 0.8f : Length)) - Point(s < 0.8f && _points[0] != _points[^1] ? s : s - 0.8f);
            return (at, ahead.LengthSquared() > 1e-6f ? ahead : Vector3.Back);
        }
    }
}

internal static class HqMeshes
{
    public static QuadMesh Subdivided(this QuadMesh quad, int across) { quad.SubdivideWidth = across; return quad; }
}
