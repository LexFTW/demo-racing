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
    public const float PlotW = 34, PlotD = 28;

    // The plan, seen from above (x to the right, z towards the camera), the same on both sides: a rectangular loop road
    // with the main building between two pools; a building joined to each of its short sides; four in a row behind it,
    // along its back street, which goes on past the corners; and a track on each side of the avenue, which comes
    // straight up from the road to a small roundabout. Each plot: where its middle is and how much it turns (degrees).
    private static readonly (Facility Facility, float X, float Z, float Turn)[] Plan =
    {
        (Facility.WindTunnel, -56.5f, -43, 0), (Facility.DataCentre, -18.5f, -43, 0), (Facility.EngineCentre, 18.5f, -43, 0), (Facility.ChassisWorkshop, 56.5f, -43, 0),
        (Facility.Factory, -62, 4.5f, 90), (Facility.Simulator, 62, 4.5f, -90), (Facility.Offices, 0, 0, 0), (Facility.TestTrack, -31, 42, 0), (Facility.YouthAcademy, 31, 42, 0),
    };
    private static readonly Vector3[] Loop = Rounded(41, -19.5f, 20.5f, 5, 10);
    // (The back street beyond the loop's corners, up to the last way in.)
    private static readonly Vector3[] BackEast = Curve(false, new(38, -19.5f), new(54, -19.5f), new(70, -19.5f));
    private static readonly Vector3[] BackWest = BackEast.Select(p => new Vector3(-p.X, 0, p.Z)).ToArray();
    private static readonly Vector3[] Avenue = Curve(false, new(0, 93), new(0, 82), new(0, 66), new(0, 49));
    private static readonly Vector3[] Link = Curve(false, new(0, 35), new(0, 28), new(0, 20.5f));
    private static readonly Vector3[] East = Curve(false, new(0, 64.5f), new(20, 64.5f), new(42, 64.5f), new(60, 62.8f), new(75, 53));
    private static readonly Vector3[] West = East.Select(p => new Vector3(-p.X, 0, p.Z)).ToArray();
    private static readonly Vector3[] Road = Curve(false, new(-360, 56), new(-240, 79), new(-120, 94), new(0, 99), new(120, 94), new(240, 79), new(360, 56));
    private static readonly Vector3[] Edge = Curve(true, new(-93, 8), new(-92, -26), new(-84, -56), new(-52, -67), new(0, -69), new(52, -67), new(84, -56), new(92, -26), new(93, 8), new(92, 42), new(85, 73), new(56, 86), new(0, 87), new(-56, 86), new(-85, 73), new(-92, 42));
    private static readonly Vector3 Circus = new(0, 0, 42), Lake = new(27.3f, 0, 0.5f);          // (one each side)

    /// <summary>A rectangle with round corners, from its left side and clockwise, ending where it starts.</summary>
    private static Vector3[] Rounded(float half, float z0, float z1, float back, float front)
    {
        var line = new List<Vector3> { new(-half, 0, (z0 + z1) / 2) };
        foreach (var (x, z, r, from) in new[] { (-half + back, z0 + back, back, 180), (half - back, z0 + back, back, 270), (half - front, z1 - front, front, 0), (-half + front, z1 - front, front, 90) })
            for (int k = 0; k <= 10; k++) { float a = Mathf.DegToRad(from + 9 * k); line.Add(new Vector3(x + r * Mathf.Cos(a), 0, z + r * Mathf.Sin(a))); }
        line.Add(line[0]);
        return line.ToArray();
    }
    private const float Half = 2.7f, AvenueHalf = 4.4f;       // half the roads' width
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
    private readonly List<(Lane Path, float Offset, float Pace, Color Shirt)> _walks = new();
    /// <summary>Where what is being laid out stands: a plot, a stretch of road.</summary>
    private Transform3D _at = Transform3D.Identity;
    private readonly List<(Node3D Node, Lane Path, float Offset, float Speed)> _movers = new();
    private MultiMesh? _walkers;
    /// <summary>A single building, with no roads to reach.</summary>
    private readonly bool _alone;
    private float _time;

    public HqScenery(IReadOnlyDictionary<string, int> levels, string? works, Team? team, Color colour)
    {
        _colour = colour;
        _flat.Begin(Mesh.PrimitiveType.Triangles);
        _ground.Begin(Mesh.PrimitiveType.Triangles);
        Lights();
        Land();
        Roads();
        Entrance(team);
        CarParks();
        foreach (var (f, plot) in Plots()) { _at = plot; Building(f, Level(levels, f), works == f.ToString(), team); }
        _at = Transform3D.Identity;
        Gardens();
        Woods();
        Outside();
        foreach (var (f, plot) in Plots()) { _at = plot; Staff(f, Level(levels, f)); }
        _at = Transform3D.Identity;
        Strollers();
        Finish();
        MeshFlattener.Forget();
    }

    /// <summary>One building on its own, on its lawn (the messages about it).</summary>
    public HqScenery(Facility facility, int level, Team? team, Color colour)
    {
        _colour = colour;
        _flat.Begin(Mesh.PrimitiveType.Triangles);
        _ground.Begin(Mesh.PrimitiveType.Triangles);
        Lights();
        _alone = true;
        Slab(-170, 170, -170, 170, 0, Lawn, Mown);
        Building(facility, Math.Clamp(level, 1, Eras.MaxLevel), false, team);
        Staff(facility, Math.Clamp(level, 1, Eras.MaxLevel));
        Finish();
        MeshFlattener.Forget();
    }

    private static int Level(IReadOnlyDictionary<string, int> levels, Facility f) => levels.TryGetValue(f.ToString(), out int l) ? Math.Clamp(l, 1, Eras.MaxLevel) : 1;

    public static IEnumerable<(Facility Facility, Transform3D At)> Plots() =>
        Plan.Select(p => (p.Facility, new Transform3D(new Basis(Vector3.Up, Mathf.DegToRad(p.Turn)), new Vector3(p.X, 0, p.Z))));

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
    vec2 slope = vec2(0.0);
    for (int k = 0; k < 4; k++) {                 // four trains of waves, each its own way
        float a = 0.7 + 1.9 * float(k), f = 0.8 + 0.63 * float(k);
        vec2 way = vec2(cos(a), sin(a));
        slope += way * cos(dot(p, way) * f + TIME * (0.7 + 0.25 * float(k)) + 1.3 * sin(dot(p, way.yx) * 0.23)) * 0.7;
    }
    vec3 n = normalize((VIEW_MATRIX * vec4(normalize(vec3(slope.x * 0.05, 1.0, slope.y * 0.05)), 0.0)).xyz);
    ALBEDO = vec3(0.020, 0.105, 0.125);
    EMISSION = mirrored(n, VIEW, INV_VIEW_MATRIX, 0.85) * (0.10 + 0.8 * pow(1.0 - clamp(dot(n, VIEW), 0.0, 1.0), 4.0)) + vec3(0.0, 0.010, 0.014) * (slope.x + slope.y) * 0.7;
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
        car.AddChild(CarShadow.Under(car, path));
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
        (a, b, c, d) = (_at * a, _at * b, _at * c, _at * d);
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
            foreach (var v in new[] { c, p, q }) { _ground.SetColor(new Color(colour.SrgbToLinear(), kind)); _ground.AddVertex(_at * v); }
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

    // ---------------------------------------------------------------- curves

    /// <summary>A smooth line through the points (Catmull-Rom).</summary>
    private static Vector3[] Curve(bool closed, params Vector2[] p)
    {
        int n = p.Length;
        var line = new List<Vector3>();
        for (int i = 0; i < (closed ? n : n - 1); i++)
        {
            Vector2 P(int k) => closed ? p[(k + n) % n] : p[Math.Clamp(k, 0, n - 1)];
            Vector2 a = P(i - 1), b = P(i), c = P(i + 1), d = P(i + 2);
            for (int k = 0; k < 8; k++)
            {
                float t = k / 8f;
                var q = 0.5f * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t * t * t);
                line.Add(new Vector3(q.X, 0, q.Y));
            }
        }
        line.Add(closed ? line[0] : new Vector3(p[^1].X, 0, p[^1].Y));                      // (a closed one ends where it starts)
        return line.ToArray();
    }

    /// <summary>The line so far to its right.</summary>
    private static Vector3[] Beside(Vector3[] line, float off, float y = 0)
    {
        int n = line.Length;
        bool closed = line[0] == line[^1];
        var side = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            var t = (line[i < n - 1 ? i + 1 : closed ? 1 : i] - line[i > 0 ? i - 1 : closed ? n - 2 : 0]).Normalized();
            side[i] = line[i] + new Vector3(-t.Z, 0, t.X) * off + Vector3.Up * y;
        }
        return side;
    }

    private void Ribbon(Vector3[] line, float from, float to, float y, Color colour, float kind = Hard)
    {
        var (a, b) = (Beside(line, from, y), Beside(line, to, y));
        var c = new Color(colour.SrgbToLinear(), kind);
        for (int i = 0; i + 1 < line.Length; i++) Quad(_ground, a[i], a[i + 1], b[i + 1], b[i], c);
    }

    /// <summary>Lays something out at a point of a line: x to its right, z back along it.</summary>
    private void At(Lane lane, float s, Action what)
    {
        var (at, ahead) = lane.At(s);
        _at = new Transform3D(new Basis(Vector3.Up, Mathf.Atan2(ahead.X, ahead.Z) + Mathf.Pi), at);
        what();
        _at = Transform3D.Identity;
    }

    private static float Distance(Vector3[] line, float x, float z)
    {
        float best = float.MaxValue;
        for (int i = 0; i + 1 < line.Length; i++)
        {
            float ax = line[i].X, az = line[i].Z, dx = line[i + 1].X - ax, dz = line[i + 1].Z - az;
            float t = Mathf.Clamp(((x - ax) * dx + (z - az) * dz) / (dx * dx + dz * dz + 1e-6f), 0, 1);
            float ex = x - ax - dx * t, ez = z - az - dz * t, d = ex * ex + ez * ez;
            if (d < best) best = d;
        }
        return Mathf.Sqrt(best);
    }

    /// <summary>How far outside the grounds (inside, below 0).</summary>
    private static float Outer(float x, float z)
    {
        bool inside = false;
        for (int i = 0; i + 1 < Edge.Length; i++)
        {
            var (a, b) = (Edge[i], Edge[i + 1]);
            if (a.Z > z != b.Z > z && x < (b.X - a.X) * (z - a.Z) / (b.Z - a.Z) + a.X) inside = !inside;
        }
        return Distance(Edge, x, z) * (inside ? -1 : 1);
    }

    /// <summary>Whether something this wide fits here, clear of the plots, the roads and the lake.</summary>
    private static bool Free(float x, float z, float r)
    {
        if (Outer(x, z) > -r - 1 || Pond(x, z) < 1.34f + r * 0.06f || new Vector2(x - Circus.X, z - Circus.Z).Length() < 10.5f + r) return false;
        foreach (var p in Plan)
        {
            var local = new Vector2(x - p.X, z - p.Z).Rotated(Mathf.DegToRad(p.Turn));
            if (Mathf.Abs(local.X) < PlotW / 2 + r * 0.7f && Mathf.Abs(local.Y) < PlotD / 2 + r * 0.7f) return false;
            // (and of the way in)
            if (Mathf.Abs(local.X) < (p.Facility == Facility.Offices ? 7 : 15) && local.Y > 0 && local.Y < 25) return false;
        }
        return Distance(Loop, x, z) > Half + 1.8f + r && Distance(BackEast, x, z) > Half + 1.8f + r && Distance(BackWest, x, z) > Half + 1.8f + r && Distance(Link, x, z) > Half + 1.8f + r && Distance(Avenue, x, z) > AvenueHalf + 2 + r
            && Distance(West, x, z) > 10 + r && Distance(East, x, z) > (x > 31 && z > 60 ? 19 : 10) + r;
    }

    private static float Height(float x, float z)
    {
        float edge = Mathf.SmoothStep(0, 1, Mathf.Clamp((Outer(x, z) - 9) / 60, 0, 1)) * Mathf.SmoothStep(0, 1, Mathf.Clamp((Distance(Road, x, z) - 13) / 34, 0, 1));
        return (6 * Mathf.Sin(x * 0.022f + 1.3f) * Mathf.Cos(z * 0.028f + 0.4f) + 3 * Mathf.Sin(x * 0.05f - z * 0.04f) + 6) * edge - 0.05f;
    }

    /// <summary>The ponds: below 1 inside.</summary>
    private static float Pond(float x, float z)
    {
        float u = (Mathf.Abs(x) - Lake.X) / 6.2f, v = (z - Lake.Z) / 11;
        return Mathf.Pow(u * u * u * u + v * v * v * v, 0.25f);
    }

    private void Land()
    {
        const float step = 9, half = 342;
        const int n = (int)(2 * half / step);
        var height = new float[n + 1, n + 1];
        for (int i = 0; i <= n; i++) for (int j = 0; j <= n; j++) height[i, j] = Height(-half + i * step, -half + j * step);
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
                foreach (var (dx, dz) in new[] { (0, 0), (1, 0), (1, 1), (0, 0), (1, 1), (0, 1) })
                {
                    int u = i + dx, v = j + dz;
                    float x = -half + u * step, z = -half + v * step;
                    _ground.SetNormal(new Vector3(height[Math.Max(u - 1, 0), v] - height[Math.Min(u + 1, n), v], 2 * step, height[u, Math.Max(v - 1, 0)] - height[u, Math.Min(v + 1, n)]).Normalized());
                    // Meadow, darker under the woods.
                    _ground.SetColor(new Color(new Color("#5a7a3c").Lerp(new Color("#42632f"), Mathf.Clamp(Grove(x, z) * 1.2f, 0, 1)).SrgbToLinear(), Rough));
                    _ground.AddVertex(new Vector3(x, height[u, v], z));
                }
        // The grounds, mown.
        _ground.SetNormal(Vector3.Up);
        for (int i = 0; i + 1 < Edge.Length; i++)
            foreach (var v in new[] { Vector3.Zero, Edge[i], Edge[i + 1] }) { _ground.SetColor(new Color(Lawn.SrgbToLinear(), Mown)); _ground.AddVertex(v); }

        // The ponds: a path round each, a rim of stone and a jetty.
        var water = new SurfaceTool();
        water.Begin(Mesh.PrimitiveType.Triangles);
        var (timber, dark) = (new Color("#9a7650"), new Color("#5b4632"));
        foreach (int side in new[] { -1, 1 })
        {
            Ribbon(Enumerable.Range(0, 65).Select(k => ShorePoint(side, k, 1.19f, 0)).ToArray(), -0.8f, 0.8f, 0.03f, Paving);
            for (int k = 0; k < 64; k++)
            {
                Shore(side, k, 1.07f, 0.035f, new Color(Kerb.SrgbToLinear(), Hard), _ground);
                Shore(side, k, 1.02f, 0.045f, new Color(new Color("#6f6a55").SrgbToLinear(), Hard), _ground);
                Shore(side, k, 1, 0.06f, Colors.White, water);
            }
            _at = new Transform3D(Basis.Identity, ShorePoint(side, 16, 1.14f, 0));
            Box(new Vector3(0, 0.42f, -3.1f), new Vector3(1.8f, 0.16f, 6.4f), timber); Box(new Vector3(0, 0.42f, -7.9f), new Vector3(4.4f, 0.16f, 3.2f), timber);
            foreach (float x in new[] { -2.1f, 2.1f }) foreach (float z in new[] { -9.3f, -6.5f }) Box(new Vector3(x, 0.55f, z), new Vector3(0.2f, 1.1f, 0.2f), dark);
            _at = Transform3D.Identity;
        }
        AddChild(new MeshInstance3D { Name = "Ponds", Mesh = water.Commit(), MaterialOverride = WaterMaterial(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
    }

    private static Vector3 ShorePoint(int side, int k, float reach, float y)
    {
        // (Nearly a rectangle; what goes round it, at an even distance.)
        float a = Mathf.Tau * k / 64, c = Mathf.Cos(a), s = Mathf.Sin(a), margin = (reach - 1) * 9.6f;
        return new Vector3(side * Lake.X + (6.2f + margin) * Mathf.Sign(c) * Mathf.Sqrt(Mathf.Abs(c)), y, Lake.Z + (11 + margin) * Mathf.Sign(s) * Mathf.Sqrt(Mathf.Abs(s)));
    }

    private static void Shore(int side, int k, float reach, float y, Color colour, SurfaceTool st)
    {
        st.SetNormal(Vector3.Up);
        foreach (var p in new[] { new Vector3(side * Lake.X, y, Lake.Z), ShorePoint(side, k, reach, y), ShorePoint(side, k + 1, reach, y) }) { st.SetColor(colour); st.AddVertex(p); }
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

    // Heights, so that where two roads meet the tarmac covers the kerbs and these the pavements.
    private const float PaveY = 0.03f, KerbY = 0.045f, TarY = 0.06f, LineY = 0.078f;

    private void Street(Vector3[] line, float half)
    {
        Ribbon(line, -half - 1.8f, half + 1.8f, PaveY, Paving);
        Ribbon(line, -half - 0.3f, half + 0.3f, KerbY, Kerb);
        Ribbon(line, -half, half, TarY, Asphalt);
    }

    private void Dashes(Vector3[] line, float from, float to)
    {
        var lane = new Lane(line, false);
        for (float s = from; s < lane.Length - to; s += 5)
            if (lane.At(s).At is var p && new Vector2(Mathf.Abs(p.X) - 41, p.Z + 19.5f).Length() > 6)          // (not where the back street crosses)
                At(lane, s, () => Slab(-0.09f, 0.09f, -1.2f, 1.2f, LineY, White));
    }

    private void Roads()
    {
        Street(BackEast, Half); Street(BackWest, Half); Street(Loop, Half); Street(Link, Half); Street(West, Half); Street(East, Half); Street(Avenue, AvenueHalf);
        Dashes(Loop, 2, 2); Dashes(BackEast, 8, 9); Dashes(BackWest, 8, 9); Dashes(Link, 4, 5); Dashes(West, 10, 3); Dashes(East, 10, 3);
        foreach (var end in new[] { West[^1], East[^1] })                       // to turn round in
        {
            Disc(end + Vector3.Up * PaveY, 8.8f, Paving); Disc(end + Vector3.Up * KerbY, 7.3f, Kerb); Disc(end + Vector3.Up * TarY, 7, Asphalt);
            Disc(end + Vector3.Up * 0.075f, 2.6f, Kerb); Disc(end + Vector3.Up * 0.09f, 2.3f, Lawn, Mown); Plant("park_oak", end, 0.45f);
        }
        // Zebra crossings on the loop.
        var loop = new Lane(Loop, true);
        foreach (var (x, z) in new[] { (-17f, -19.5f), (17, -19.5f), (-27, 20.5f), (27, 20.5f) })
        {
            float s = Enumerable.Range(0, (int)(loop.Length * 2)).Select(k => k / 2f).MinBy(d => loop.At(d).At.DistanceSquaredTo(new Vector3(x, 0, z)));
            At(loop, s, () => { Slab(-Half, Half, -1.6f, 1.6f, 0.072f, Asphalt); for (int k = 0; k < 7; k++) Slab(-2.4f + k * 0.72f, -2.05f + k * 0.72f, -1.4f, 1.4f, 0.085f, White); });
        }
    }

    /// <summary>Where the avenue goes through the fence.</summary>
    private static readonly Transform3D Gate = GateAt();
    private static Transform3D GateAt()
    {
        int i = Array.FindIndex(Avenue, p => Outer(p.X, p.Z) < 1);
        var d = Avenue[i - 1] - Avenue[i];
        return new Transform3D(new Basis(Vector3.Up, Mathf.Atan2(d.X, d.Z)), Avenue[i]);
    }

    private void Entrance(Team? team)
    {
        _at = Gate;
        Slab(-1.2f, 1.2f, -5.5f, 3.6f, 0.09f, Kerb);
        Prop("hq_gate", Vector3.Zero, 0);
        var stone = Prop("hq_stone", new Vector3(-16, 0, 2.5f), 0);
        if (stone != null && team != null && Teams.All.ToList().IndexOf(team) is >= 0 and var row) Sign(new Vector3(-15.1f, 1.75f, 2.8f), 6.4f, row);
        // The roundabout, with the car on show and the team's flags.
        _at = new Transform3D(Basis.Identity, Circus);
        Disc(Vector3.Up * PaveY, 10.2f, Paving); Disc(Vector3.Up * KerbY, 8.8f, Kerb); Disc(Vector3.Up * TarY, 8.5f, Asphalt);
        Disc(Vector3.Up * 0.075f, 5.5f, Kerb); Disc(Vector3.Up * 0.09f, 5.25f, Lawn, Mown);
        Prop("hq_plinth", new Vector3(0, 0.08f, 0), 0);
        if (team != null && Car(team) is { } car) { Place(car, new Vector3(0, 0.72f, 0), 62); AddChild(car); }
        for (int k = 0; k < 5; k++) { float a = Mathf.Pi * (1.08f + 0.21f * k); Flag(new Vector3(4.85f * Mathf.Cos(a), 0, 4.85f * Mathf.Sin(a)), k % 2 == 0 ? _colour : White); }
        for (int k = 0; k < 26; k++) { float a = Mathf.Tau * k / 26; Plant(k % 2 == 0 ? "wild_daisies" : "wild_poppies", new Vector3(4.85f * Mathf.Cos(a), 0.05f, 4.85f * Mathf.Sin(a)), 0.45f); }
        _at = Transform3D.Identity;
    }

    private void Place(Node3D node, Vector3 at, float yaw)
    {
        node.Position = _at * at;
        node.Rotation = new Vector3(0, _at.Basis.GetEuler().Y + Mathf.DegToRad(yaw), 0);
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
        holder.AddChild(CarShadow.Create(CarShadow.F1));
        return holder;
    }

    private void CarParks()
    {
        var models = new[] { "sedan", "suv", "van", "suv-luxury", "hatchback-sports", "sedan-sports" }.Select(n => ModelLibrary.CarKit + n + ".glb").Where(p => ResourceLoader.Exists(p)).ToArray();
        var parked = new Node3D { Name = "Parked" };
        AddChild(parked);
        // Bays along the parkways, square to the bend.
        void Bays(Vector3[] line, int side, float from, float to, float share)
        {
            var lane = new Lane(line, false);
            var stretch = Enumerable.Range(0, (int)((to - from) / 2) + 1).Select(k => lane.At(from + 2 * k).At).ToArray();
            var (a, b) = side > 0 ? (Half - 0.1f, Half + 5.5f) : (-Half - 5.5f, -Half + 0.1f);
            Ribbon(stretch, a - (side > 0 ? 0 : 1.6f), b + (side > 0 ? 1.6f : 0), PaveY + 0.006f, Paving);
            Ribbon(stretch, a - (side > 0 ? 0 : 0.3f), b + (side > 0 ? 0.3f : 0), KerbY + 0.006f, Kerb);
            Ribbon(stretch, a, b, TarY - 0.004f, Asphalt);
            for (float s = from + 1; s < to - 1; s += 2.95f)
                At(lane, s, () =>
                {
                    float x = side * (Half + 2.8f);
                    Slab(x - 2.5f, x + 2.5f, -0.07f, 0.07f, LineY, White);
                    if (models.Length == 0 || s + 2.95f > to - 1 || Roll() > share) return;
                    Place(RoadCar(models[_rng.Next(models.Length)], 1.62f, parked), new Vector3(x + Roll(-0.25f, 0.25f), TarY, -1.47f), Roll() < 0.5f ? 90 : -90);
                });
        }
        Bays(West, -1, 11, 72, 0.72f);
        Bays(West, 1, 52, 70, 0.6f);
        Bays(East, 1, 11, 33, 0.6f);
        Bays(East, -1, 52, 70, 0.6f);
        // The race trucks, ready to leave.
        var east = new Lane(East, false);
        var pad = Enumerable.Range(0, 11).Select(k => east.At(36.5f + 2.2f * k).At).ToArray();
        Ribbon(pad, Half, Half + 14.7f, KerbY + 0.004f, Kerb); Ribbon(pad, Half - 0.2f, Half + 14.4f, TarY - 0.004f, Asphalt);
        for (int k = 0; k < 3; k++)
            At(east, 40 + k * 7.2f, () =>
            {
                foreach (float z in new[] { -2.7f, 2.7f }) Slab(Half + 1, Half + 13.5f, z - 0.07f, z + 0.07f, LineY, White);
                if (Model("res://assets/props/paddock/truck.glb") is not { } truck) return;
                truck.AddChild(CarShadow.Under(truck, "truck"));
                Place(truck, new Vector3(Half + 7.4f, TarY, 0), -90); parked.AddChild(truck);
            });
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
        var holder = new Node3D { Name = model, Scale = Vector3.One * scale };
        Place(holder, at, yaw);
        holder.AddChild(node);
        AddChild(holder);
        return holder;
    }

    /// <summary>A way in to the plot from its front: straight on to the nearest road.</summary>
    private void WayIn(float x, float width, float from, Color colour)
    {
        float z = PlotD / 2;
        if (_alone) z += 9;
        else while (z < 40)
        {
            var p = _at * new Vector3(x, 0, z);
            if (Mathf.Min(Mathf.Min(Distance(Loop, p.X, p.Z), Mathf.Min(Distance(BackEast, p.X, p.Z), Distance(BackWest, p.X, p.Z))), Mathf.Min(Distance(West, p.X, p.Z), Distance(East, p.X, p.Z))) < 1.4f) break;
            z += 0.5f;
        }
        if (z >= 40) return;
        Slab(x - width / 2 - 0.3f, x + width / 2 + 0.3f, from, z, KerbY + 0.004f, Kerb);
        Slab(x - width / 2, x + width / 2, from, z, TarY - 0.005f, colour);
    }

    private void Building(Facility f, int level, bool works, Team? team)
    {
        if (Model($"{Dir}{HqCampus.Model(f)}.glb", $"L{level}") is { } node) { node.Transform = _at; AddChild(node); }
        switch (f)
        {
            case Facility.Factory: WayIn(0, 13, 13, Asphalt); break;
            case Facility.EngineCentre or Facility.WindTunnel or Facility.ChassisWorkshop: WayIn(-9, 9, 13, Asphalt); WayIn(9, 9, 13, Asphalt); break;
            case Facility.TestTrack: WayIn(0, 17, 12, Asphalt); break;
            case Facility.Offices: WayIn(0, 7, 13, Paving); break;
            case Facility.DataCentre: WayIn(-4, 4, level < 3 ? 8 : 13, Paving); if (level < 3) break; WayIn(10, 4, 8, Paving); break;
            case Facility.Simulator: WayIn(level >= 2 ? -4.5f : 0, 6, 12, Paving); break;
            default: WayIn(-4.5f, 6, 12.6f, Paving); WayIn(9, 5, 10.5f, Paving); break;
        }
        if (f == Facility.Factory && ResourceLoader.Exists(ModelLibrary.CarKit + "delivery.glb"))
            for (int k = 0; k < 1 + level / 2; k++) Place(RoadCar(ModelLibrary.CarKit + "delivery.glb", 2.0f), new Vector3(-13.6f + k * 4, 0.06f, 10.7f), 0);      // lorries at the docks
        if (f == Facility.YouthAcademy)
        {
            var path = new Lane(Spline(level < 3 ? KartSmall : KartLarge, _at), true);
            for (int k = 0; k < 1 + (level + 1) / 2; k++) if (Prop("hq_kart", Vector3.Zero, 0, 1.25f) is { } kart) { kart.AddChild(CarShadow.Under(kart, "hq_kart")); _movers.Add((kart, path, k * path.Length / 3.7f, 7.5f + 0.35f * k)); }
        }
        if (f == Facility.TestTrack && team != null && Car(team) is { } car)
        {
            AddChild(car);
            _movers.Add((car, new Lane(Spline(level < 3 ? TestSmall : TestLarge, _at), true), 0, 11.5f));
        }
        if (!works) return;
        Prop("hq_crane", new Vector3(PlotW / 2 - 4, 0, -PlotD / 2 + 4), 215);
        Prop("hq_works", new Vector3(PlotW / 2 - 6.2f, 0.10f, PlotD / 2 - 4.2f), 0, 0.74f);
    }

    // ---------------------------------------------------------------- gardens, woods and the road

    private void Plant(string kind, Vector3 at, float scale, float? yaw = null, Vector3? stretch = null)
    {
        if (!_plants.TryGetValue(kind, out var list)) _plants[kind] = list = new();
        var size = (stretch ?? Vector3.One) * scale;
        list.Add(_at * new Transform3D(new Basis(Vector3.Up, yaw ?? Roll(0, Mathf.Tau)) * Basis.FromScale(size), at));
    }

    /// <summary>The same on the other side of the avenue.</summary>
    private void Both(string kind, float x, float z, float scale, float r)
    {
        foreach (int side in new[] { -1, 1 }) if (Free(side * x, z, r)) Plant(kind, new Vector3(side * x, 0, z), scale);
    }

    private void Gardens()
    {
        // Limes in rows along the roads, evenly spaced.
        foreach (var (line, off, step) in new[] { (Loop, -6.4f, 9f), (Loop, 6.4f, 9f), (East, -6.4f, 9f), (East, 11.6f, 8f), (Avenue, 9.2f, 6.5f) })
        {
            var lane = new Lane(Beside(line, off), false);
            for (float s = line == Loop ? 0 : 4; s < lane.Length - 1; s += line == Loop ? lane.Length / Mathf.Round(lane.Length / step) : step)
            {
                var p = lane.At(s).At;
                if (Clear(p.X, p.Z, 1)) Plant("park_lime", p, Roll(0.40f, 0.44f));
                if (line != Loop && Clear(-p.X, p.Z, 1)) Plant("park_lime", new Vector3(-p.X, 0, p.Z), Roll(0.40f, 0.44f));
            }
        }
        // Hornbeams and round beds between one building and the next.
        foreach (var (x, z) in new[] { (0f, -53f), (0, -46), (0, -39), (78, -51), (78, -43), (78, -35), (80, 18), (80, 10), (80, 2), (80, -6) })
            foreach (int side in x == 0 ? new[] { 1 } : new[] { -1, 1 })
                if (FreePlots(side * x, z, 0.7f) && Outer(side * x, z) < -5) Plant("park_hornbeam", new Vector3(side * x, 0, z), x == 0 ? 0.4f : 0.55f);
        foreach (var (x, z) in new[] { (37.5f, -26.6f), (54, 26), (13, 28.5f), (12.5f, 57) })
            foreach (int side in new[] { -1, 1 })
            {
                Disc(new Vector3(side * x, 0.05f, z), 1.7f, Soil, Hard, 20);
                for (int i = 0; i < 9; i++) { float a = Mathf.Tau * i / 8, d = i == 8 ? 0 : 1.05f; Plant(i % 2 == 0 ? "wild_poppies" : "wild_daisies", new Vector3(side * x + d * Mathf.Cos(a), 0.03f, z + d * Mathf.Sin(a)), 0.7f); }
            }
        // Oaks in a row inside the hedge, all round but by the car parks.
        var rim = new Lane(Beside(Edge, 7), false);
        for (float s = 0; s < rim.Length - 4; s += rim.Length / Mathf.Round(rim.Length / 8.5f))
            if (rim.At(s).At is var p && p.Z < 40 && FreePlots(p.X, p.Z, 1.5f)) Plant("park_oak", p, Roll(0.38f, 0.44f));
        // Small groves on the open lawns, the same on both sides.
        foreach (var (x, z) in new[] { (57f, 34f), (69, 30), (79, 35), (62, 44), (73, 43) })
            foreach (var (dx, dz, kind, scale) in new[] { (0f, 0f, "park_oak", 0.44f), (3.6f, 2.2f, "park_hornbeam", 0.5f), (-3.2f, 2.8f, "wild_birch", 1.0f), (0.6f, 4.6f, "plant_bushDetailed", 3f), (4.4f, -1.4f, "plant_bushDetailed", 2.6f) })
                Both(kind, x + dx, z + dz, scale, kind == "plant_bushDetailed" ? 0.5f : 1.2f);
        // Round the ponds: a few reeds, the same on both.
        foreach (int side in new[] { -1, 1 })
            foreach (int k in new[] { 2, 4, 28, 30, 36, 40, 44, 52, 56, 60 }) Plant("wild_reeds", ShorePoint(side, side > 0 ? k : 32 - k, 0.97f, 0), 0.8f);
        // Beds by the main building.
        foreach (int side in new[] { -1, 1 })
            for (int i = 0; i < 6; i++) Plant(i % 2 == 0 ? "wild_lupins" : "wild_daisies", new Vector3(side * (6.4f + i * 1.7f), 0, 16.3f), 0.8f);
        // A hedge just inside the fence.
        var ring = new Lane(Beside(Edge, 2.4f), false);
        for (float s = 3; s < ring.Length; s += 7)
        {
            var (p, ahead) = ring.At(s);
            if (p.DistanceTo(Gate.Origin) > 15) Plant("hedge", p, 0.74f, Mathf.Atan2(-ahead.Z, ahead.X), new Vector3(1, 0.75f, 1));
        }
    }

    private static bool FreePlots(float x, float z, float r) => Plan.All(p =>
    {
        var local = new Vector2(x - p.X, z - p.Z).Rotated(Mathf.DegToRad(p.Turn));
        return Mathf.Abs(local.X) > PlotW / 2 + r || Mathf.Abs(local.Y) > PlotD / 2 + r;
    });

    /// <summary>Like <see cref="Free"/>, for the trees that go along a road.</summary>
    private static bool Clear(float x, float z, float r)
    {
        if (Mathf.Abs(x) is > 44 and < 78 && z > 45 && Distance(x > 0 ? East : West, x, z) < 9.5f) return false;       // the bays
        if (Outer(x, z) > -3 || Pond(x, z) < 1.4f || new Vector2(x - Circus.X, z - Circus.Z).Length() < 11 + r) return false;
        foreach (var p in Plan)
        {
            var local = new Vector2(x - p.X, z - p.Z).Rotated(Mathf.DegToRad(p.Turn));
            if (Mathf.Abs(local.X) < PlotW / 2 + r && local.Y > -PlotD / 2 - r && local.Y < (p.Facility is Facility.TestTrack or Facility.YouthAcademy ? 24 : PlotD / 2 + 12)) return false;
        }
        return Distance(Loop, x, z) > Half + 1.8f + r && Distance(BackEast, x, z) > Half + 1.8f + r && Distance(BackWest, x, z) > Half + 1.8f + r && Distance(Link, x, z) > Half + 1.8f + r && Distance(Avenue, x, z) > AvenueHalf + 1.8f + r
            && Distance(West, x, z) > Half + 1.8f + r && Distance(East, x, z) > (x > 31 && z > 60 ? 19 : Half + 1.8f) + r;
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
            if (rng.NextDouble() > Grove(x, z) * 1.15f || Outer(x, z) < 6 || Distance(Road, x, z) < 14) continue;
            var kinds = Mathf.Sin(x * 0.02f + 1) + Mathf.Cos(z * 0.025f) + R(-0.7f, 0.7f) > 0.5f ? pine : broad;
            var (kind, scale) = kinds[rng.Next(kinds.Length)];
            Plant(kind, new Vector3(x, Height(x, z) - 0.1f, z), scale * R(0.75f, 1.2f));
            trees++;
        }
        for (int i = 0; i < 260; i++)                                          // undergrowth and flowers at the edges
        {
            float x = R(-170, 170), z = R(-130, 150);
            if (Outer(x, z) < 2 || Distance(Road, x, z) < 10) continue;
            string kind = new[] { "plant_bushDetailed", "wild_meadow", "wild_poppies", "wild_daisies", "wild_boulder" }[rng.Next(5)];
            Plant(kind, new Vector3(x, Height(x, z), z), kind == "plant_bushDetailed" ? R(3, 4.6f) : R(1, 1.8f));
        }
    }

    private void Outside()
    {
        Ribbon(Road, -7.4f, 7.4f, 0.02f, Kerb); Ribbon(Road, -7, 7, 0.036f, RoadGrey);
        foreach (float d in new[] { -6.5f, -0.22f, 0.22f, 6.5f }) Ribbon(Road, d - 0.09f, d + 0.09f, 0.052f, White);
        var road = new Lane(Road, false);
        for (float s = 100; s < road.Length - 100; s += 9) At(road, s, () => { foreach (float d in new[] { -3.4f, 3.4f }) Slab(d - 0.09f, d + 0.09f, -1.8f, 1.8f, 0.052f, White); });
        // (The avenue's mouth, over the road's edge.)
        Ribbon(Avenue.Take(6).ToArray(), -AvenueHalf, AvenueHalf, 0.066f, Asphalt);
        foreach (float off in new[] { -12.5f, 12.5f })
        {
            var lane = new Lane(Beside(Road, off), false);
            for (float s = 110; s < lane.Length - 110; s += 13)
            {
                var p = lane.At(s).At;
                if (Distance(Avenue, p.X, p.Z) > 12 && Outer(p.X, p.Z) > 2 && p.DistanceTo(Gate * new Vector3(-16, 0, 2.5f)) > 9) Plant("park_lime", p, Roll(0.5f, 0.64f));
            }
        }
        // The fence follows the edge of the grounds: posts and three rails, open at the gate.
        var post = new Color("#3a3f46");
        var ring = new Lane(Edge, false);
        for (float s = 0; s < ring.Length - 1; s += 4)
        {
            var (a, b) = (ring.At(s).At, ring.At(Mathf.Min(s + 4, ring.Length - 0.01f)).At);
            if (a.DistanceTo(Gate.Origin) < 9.6f || b.DistanceTo(Gate.Origin) < 9.6f) continue;
            _at = new Transform3D(new Basis(Vector3.Up, Mathf.Atan2(b.X - a.X, b.Z - a.Z)), (a + b) / 2);
            float l = a.DistanceTo(b);
            Box(new Vector3(0, 0.85f, -l / 2), new Vector3(0.14f, 1.7f, 0.14f), post);
            foreach (float y in new[] { 0.5f, 1.05f, 1.6f }) Box(new Vector3(0, y, 0), new Vector3(0.05f, 0.07f, l), post);
        }
        _at = Transform3D.Identity;
        // Lamps along the roads, on one side and the other.
        var lamps = new Node3D { Name = "Lamps" };
        void Lamps(Vector3[] line, float half, float from, float step, bool both = true)
        {
            var lane = new Lane(line, false);
            int k = 0;
            for (float s = from; s < lane.Length - 4; s += step)
                At(lane, s, () =>
                {
                    float side = both && k++ % 2 == 0 ? -1 : 1;
                    if (Model(Dir + "hq_lamp.glb") is not { } lamp) return;
                    Place(lamp, new Vector3(side * (half + 1.5f), 0, 0), side * -90); lamps.AddChild(lamp);
                });
        }
        Lamps(Loop, Half, 8, 17); Lamps(BackEast, Half, 10, 18, false); Lamps(Enumerable.Reverse(BackWest).ToArray(), Half, 4, 18, false); Lamps(West, Half, 14, 19, false); Lamps(Avenue, AvenueHalf, 9, 10); Lamps(Road, 6.9f, 215, 30, false);
        AddChild(lamps);
        MeshFlattener.Batch(lamps);

        // Traffic: both ways on the road, and the team's van round the lanes.
        var cars = new[] { "sedan", "suv", "van", "hatchback-sports", "truck", "sedan-sports", "suv-luxury", "delivery" };
        for (int k = 0; k < cars.Length; k++)
        {
            string path = ModelLibrary.CarKit + cars[k] + ".glb";
            if (!ResourceLoader.Exists(path)) continue;
            var car = RoadCar(path, 1.7f);
            var way = Beside(Road, k % 4 < 2 ? 1.8f : 5, 0.04f);
            if (k % 2 == 1) way = Beside(Enumerable.Reverse(Road).ToArray(), k % 4 < 2 ? 1.8f : 5, 0.04f);
            _movers.Add((car, new Lane(way, false), k * 91 + 200, k % 4 < 2 ? 17 : 13));
        }
        if (ResourceLoader.Exists(ModelLibrary.CarKit + "van.glb"))
        {
            var van = RoadCar(ModelLibrary.CarKit + "van.glb", 1.7f);
            _movers.Add((van, new Lane(Beside(Loop, 1.35f, TarY), true), 40, 6.5f));
        }
    }

    // ---------------------------------------------------------------- people

    private Color Shirt() => Roll() < 0.6f ? _colour : Roll() < 0.6f ? White : new Color("#2b3340");

    private void Staff(Facility f, int level)
    {
        // Talking by the door.
        var spot = f switch
        {
            Facility.Offices => new Vector3(4.2f, 0.1f, 7), Facility.TestTrack => new Vector3(-8.5f, 0, 0.6f), Facility.YouthAcademy => new Vector3(9, 0.1f, 6.3f),
            Facility.Simulator => new Vector3(-5, 0.1f, 9), Facility.DataCentre => new Vector3(-1, 0.1f, 7), Facility.WindTunnel => new Vector3(9, 0.06f, 11.6f), _ => new Vector3(8, 0.06f, 11),
        };
        int n = 2 + level / 2;
        for (int k = 0; k < n; k++)
        {
            float t = Mathf.Tau * k / n + (int)f;
            _people.Add((_at * (spot + new Vector3(Mathf.Cos(t), 0, Mathf.Sin(t)) * 0.8f), _at.Basis.GetEuler().Y + Mathf.Atan2(-Mathf.Cos(t), -Mathf.Sin(t)), Shirt()));
        }
        // And one going to and from the road.
        for (int k = 0; k < 1 + level / 3; k++)
        {
            float x = (k == 0 ? -4 : 6) + Roll(-1.5f, 1.5f);
            _walks.Add((new Lane(new[] { _at * new Vector3(x, 0.08f, 11.5f), _at * new Vector3(x + 2, 0.08f, 19) , _at * new Vector3(x, 0.08f, 11.5f) }, true), Roll(0, 30), Roll(1.1f, 1.5f), Shirt()));
        }
    }

    /// <summary>People out for a walk on the pavements and round the lake, one way and the other.</summary>
    private void Strollers()
    {
        Vector3[] Round(int side) => Enumerable.Range(0, 65).Select(k => ShorePoint(side, k, 1.19f, 0.04f)).ToArray();
        foreach (var (line, off, count) in new[] { (Loop, Half + 1.05f, 13), (Loop, -Half - 1.05f, 9), (Round(-1), 0f, 4), (Round(1), 0f, 4) })
            for (int k = 0; k < count; k++)
            {
                var way = Beside(line, off + Roll(-0.3f, 0.3f), off == 0 ? 0 : 0.05f);
                if (Roll() < 0.5f) way = Enumerable.Reverse(way).ToArray();
                var lane = new Lane(way, true);
                float at = (k + Roll(0, 0.7f)) * lane.Length / count, pace = Roll(1.1f, 1.6f);
                _walks.Add((lane, at, pace, Shirt()));
                if (Roll() < 0.35f) _walks.Add((lane, at + 0.9f, pace, Shirt()));      // with company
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
            Name = "Sign", Mesh = mesh, Transform = _at * new Transform3D(Basis.Identity, centre), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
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
        AddChild(new MeshInstance3D { Name = "Flag", Mesh = new QuadMesh { Size = new Vector2(3, 1.8f), CenterOffset = new Vector3(1.5f, 0, 0) }.Subdivided(12), MaterialOverride = material, Position = _at * (at + new Vector3(0.06f, 8.1f, 0)), RotationDegrees = new Vector3(0, 8, 0) });
    }

    private void Finish()
    {
        AddChild(new MeshInstance3D { Name = "Ground", Mesh = _ground.Commit(), MaterialOverride = GroundMaterial(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        AddChild(new MeshInstance3D { Name = "Flat", Mesh = _flat.Commit(), MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled } });
        foreach (var (kind, all) in _plants)
        {
            if (Greenery.Named(kind, false, 0, 0) is not { } look) { GD.PushWarning("No plant " + kind); continue; }
            // Close to the base in full and with their shadow; the woods further off, light and without.
            foreach (var group in all.GroupBy(t => Mathf.Abs(t.Origin.X) < 125 && t.Origin.Z > -105 && t.Origin.Z < 130))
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
        AddChild(new MultiMeshInstance3D { Name = "Walkers", Multimesh = _walkers, MaterialOverride = CrowdBuilder.RunnerMaterial(), CustomAabb = new Aabb(new Vector3(-110, 0, -80), new Vector3(220, 3, 175)) });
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
            var (path, offset, pace, _) = _walks[i];
            float s = offset + pace * _time;
            var (at, ahead) = path.At(s);
            _walkers.SetInstanceTransform(i, new Transform3D(new Basis(Vector3.Up, Mathf.Atan2(ahead.X, ahead.Z)), at));
            _walkers.SetInstanceColor(i, CrowdBuilder.Stride(s * 4.2f, 0.55f, swingArms: true));
        }
    }

    /// <summary>A closed smooth line through the points of a plot's track (Catmull-Rom, as in make_hq.py).</summary>
    private static Vector3[] Spline(Vector2[] points, Transform3D plot)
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
                line[i * 8 + k] = plot * new Vector3(p.X, 0.07f, -p.Y);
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
            _points = closed && points[0] != points[^1] ? points.Append(points[0]).ToArray() : points;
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
