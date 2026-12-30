using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// People at the circuit: fans in the grandstands and marshals by the track (the pit crews are in <see cref="PitCrews"/>).
/// The models are low-poly people made in Blender (assets/people, see tools/blender/make_people.py): one
/// mesh per pose whose UV.x marks the body part. A single shader colours shirt, skin, trousers and hair per
/// instance, so a few MultiMeshes give thousands of different-looking people at almost no cost.
/// </summary>
public sealed class CrowdBuilder
{
    public const string PeopleDir = "res://assets/people/";
    /// <summary>World units per metre: the cars are 2.3 units long (a real F1 is ~5.6 m).</summary>
    private const float PersonScale = 0.42f;

    /// <summary>Beyond this distance (world units) the crowd is drawn with its light models.</summary>
    // How far (from the middle of a cell) people are drawn in full, and in the light version; beyond, a handful of faces.
    private const float NearRange = 14f, MidRange = 32f, FarRange = 260f;
    private const float Cell = 20f;

    // Kenney grandstand seating (model units, after ModelLibrary centres it): front row lowest at +Z.
    private static readonly float[] RowHeight = { 0.245f, 0.283f, 0.341f, 0.400f, 0.458f, 0.516f, 0.574f };
    private static readonly float[] RowDepth = { 0.43f, 0.36f, 0.30f, 0.23f, 0.17f, 0.105f, 0.04f };
    private const float SeatHalfWidth = 0.44f;

    /// <summary>A grandstand to fill: rows (tread height, depth) in the model's own units, seat width and spacing.</summary>
    private sealed record Stand(Transform3D Transform, float[] Heights, float[] Depths, float HalfWidth, float Spacing, Func<Vector3, Vector3>? Map = null);

    // Blender grandstand module (tools/blender/make_circuit_props.py, metres): 12 rows.
    private static readonly float[] ModuleHeight = Enumerable.Range(0, 12).Select(r => 2.3f + r * 0.42f).ToArray();
    private static readonly float[] ModuleDepth = Enumerable.Range(0, 12).Select(r => 4.6f - r * 0.8f).ToArray();
    private readonly List<Stand> _stands = new();
    private readonly List<Transform3D> _marshals = new();
    private readonly Random _rng;

    public CrowdBuilder(string seedKey)
    {
        int h = 17;
        foreach (char c in seedKey) h = h * 31 + c;
        _rng = new Random(h);
    }

    public void AddStand(Node3D stand, float size) => _stands.Add(new Stand(stand.Transform, RowHeight, RowDepth, SeatHalfWidth, 0.31f / size));
    /// <summary>A module of the Blender grandstand (8 m wide, 12 rows); its scale is in the transform.</summary>
    public void AddModuleStand(Node3D stand) => _stands.Add(new Stand(stand.Transform, ModuleHeight, ModuleDepth, 3.75f, 0.78f));
    /// <summary>A Blender grandstand module bent onto the track: <paramref name="map"/> takes model metres to world.</summary>
    public void AddBentModuleStand(Func<Vector3, Vector3> map) => _stands.Add(new Stand(Transform3D.Identity, ModuleHeight, ModuleDepth, 3.75f, 0.78f, map));
    /// <summary>A Kenney grandstand by its world transform (a circuit built by hand in Blender).</summary>
    public void AddStand(Transform3D stand, float size) => _stands.Add(new Stand(stand, RowHeight, RowDepth, SeatHalfWidth, 0.31f / size));
    public void AddMarshal(Vector3 position, float yaw) => _marshals.Add(new Transform3D(Basis.Identity.Rotated(Vector3.Up, yaw), position));

    /// <summary>Stands the marshals on the ground (<paramref name="gap"/>: how far below a point it is).</summary>
    public void GroundMarshals(Func<Vector3, float> gap)
    {
        for (int i = 0; i < _marshals.Count; i++) _marshals[i] = _marshals[i] with { Origin = _marshals[i].Origin + Vector3.Down * gap(_marshals[i].Origin) };
    }

    // ---------------------------------------------------------------- building

    private sealed class Batch
    {
        public readonly List<Transform3D> Transforms = new();
        public readonly List<Color> Custom = new();
    }

    public void Build(Node3D root)
    {
        var fanModels = new[] { "fan_standing", "fan_cheering", "fan_standing_wide" };
        if (!ResourceLoader.Exists(PeopleDir + "fan_standing.glb")) return; // people not installed

        // Fans: one MultiMesh per pose and square of the map (see Flush).
        var batches = new Dictionary<string, Batch>();
        int grouped = 0;
        var soundCentre = Vector3.Zero;
        int soundCount = 0;
        foreach (var stand in _stands)
        {
            // One crowd sound per group of stands, at their middle.
            var standCentre = stand.Map is { } m0 ? m0(new Vector3(0, 4, 0)) : stand.Transform.Origin;
            soundCentre += standCentre;
            if (++soundCount == 6) { GameAudio.AddCrowd(root, soundCentre / soundCount, grouped); soundCentre = Vector3.Zero; soundCount = 0; }
            float spacing = stand.Spacing;                            // ~0.75 m between people
            for (int r = 0; r < stand.Heights.Length; r++)
                for (float x = -stand.HalfWidth; x <= stand.HalfWidth; x += spacing)
                {
                    if (_rng.NextDouble() > 0.78) continue;           // empty seat
                    var local = new Vector3(x + (float)(_rng.NextDouble() - 0.5) * spacing * 0.3f, stand.Heights[r], stand.Depths[r]);
                    Vector3 world;
                    float yaw;
                    if (stand.Map is { } map)
                    {
                        // Bent stand: face the way the seat's row faces (towards the track).
                        world = map(local);
                        var facing = map(local + Vector3.Back) - world;
                        yaw = Mathf.Atan2(facing.X, facing.Z);
                    }
                    else
                    {
                        world = stand.Transform * local;
                        yaw = stand.Transform.Basis.GetEuler().Y;
                    }
                    yaw += (float)(_rng.NextDouble() - 0.5) * 0.5f;
                    string model = fanModels[_rng.NextDouble() < 0.22 ? 1 : _rng.NextDouble() < 0.25 ? 2 : 0];
                    Add(batches, model, world, yaw, FanShirt(), Look());
                }
            grouped++;
        }
        Flush(root, batches, "Crowd");
        if (soundCount > 0) GameAudio.AddCrowd(root, soundCentre / soundCount, grouped + 1);

        // Marshals: posts that can switch to waving a flag.
        if (_marshals.Count > 0 && MeshOf("marshal_standing") is { } standing && MeshOf("marshal_flag") is { } waving && MeshOf("flag") is { } flag)
        {
            var posts = new List<Transform3D>();
            foreach (var m in _marshals)
            {
                float s = PersonScale * (0.94f + (float)_rng.NextDouble() * 0.12f);
                posts.Add(new Transform3D(m.Basis.Scaled(Vector3.One * s), m.Origin));
            }
            root.AddChild(new MarshalFlags(posts, standing, waving, flag, Material(false), Look));
        }
    }

    private void Add(Dictionary<string, Batch> batches, string model, Vector3 position, float yaw, Color shirt, float look)
    {
        if (!batches.TryGetValue(model, out var b)) batches[model] = b = new Batch();
        float s = PersonScale * (0.94f + (float)_rng.NextDouble() * 0.12f);
        b.Transforms.Add(new Transform3D(Basis.Identity.Rotated(Vector3.Up, yaw).Scaled(Vector3.One * s), position));
        shirt = shirt.SrgbToLinear();                              // the shader works in linear colour
        b.Custom.Add(new Color(shirt.R, shirt.G, shirt.B, look));
    }

    /// <summary>
    /// People by squares of the map, so only those in sight are drawn and each square at the detail its distance
    /// asks for: in full, light, or (all the poses together) a figure of thirty faces.
    /// </summary>
    private static void Flush(Node3D root, Dictionary<string, Batch> batches, string name)
    {
        var far = new Dictionary<(int, int), Batch>();
        var distant = MeshOf("fan_far");
        foreach (var (model, all) in batches)
        {
            if (all.Transforms.Count == 0 || MeshOf(model) is not { } mesh) continue;
            var light = MeshOf(model + "_low") ?? (model.StartsWith("staff") ? MeshOf("fan_standing_low") : null);
            var cells = new Dictionary<(int, int), Batch>();
            for (int i = 0; i < all.Transforms.Count; i++)
            {
                var at = all.Transforms[i].Origin;
                var key = (Mathf.FloorToInt(at.X / Cell), Mathf.FloorToInt(at.Z / Cell));
                if (!cells.TryGetValue(key, out var cell)) cells[key] = cell = new Batch();
                cell.Transforms.Add(all.Transforms[i]); cell.Custom.Add(all.Custom[i]);
                if (light == null || distant == null) continue;
                if (!far.TryGetValue(key, out var crowd)) far[key] = crowd = new Batch();
                crowd.Transforms.Add(all.Transforms[i]); crowd.Custom.Add(all.Custom[i]);
            }
            foreach (var cell in cells.Values)
            {
                Draw(root, $"{name}_{model}", cell, mesh, model == "fan_cheering", 0, light != null ? NearRange : FarRange);
                if (light != null) Draw(root, $"{name}_{model}_low", cell, light, model == "fan_cheering", NearRange, distant != null ? MidRange : FarRange);
            }
        }
        if (distant != null) foreach (var crowd in far.Values) Draw(root, $"{name}_far", crowd, distant, false, MidRange, FarRange);
    }

    private static void Draw(Node3D root, string name, Batch b, Mesh mesh, bool cheering, float from, float to)
    {
        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = mesh, InstanceCount = b.Transforms.Count };
        // One square of the map for every version of it, so all of them change over at the same distance.
        var middle = Vector3.Zero;
        for (int i = 0; i < b.Transforms.Count; i++)
        {
            mm.SetInstanceTransform(i, b.Transforms[i]);
            mm.SetInstanceCustomData(i, b.Custom[i]);
            middle += b.Transforms[i].Origin;
        }
        middle /= b.Transforms.Count;
        var square = new Vector3(Mathf.FloorToInt(middle.X / Cell) * Cell, 0, Mathf.FloorToInt(middle.Z / Cell) * Cell);
        var tall = mm.GetAabb();
        root.AddChild(new MultiMeshInstance3D
        {
            Name = name, Multimesh = mm, MaterialOverride = Material(cheering), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(new Vector3(square.X - 0.4f, tall.Position.Y, square.Z - 0.4f), new Vector3(Cell + 0.8f, tall.Size.Y, Cell + 0.8f)),
            VisibilityRangeBegin = from, VisibilityRangeEnd = to,
        });
    }

    // ---------------------------------------------------------------- looks

    private static readonly Color[] FanShirts =
    {
        new("#e10600"), new("#e10600"), new("#ff8000"), new("#27f4d2"), new("#3671c6"), new("#229971"),
        new("#f2f2f2"), new("#f2f2f2"), new("#1b1b1f"), new("#ffd400"), new("#ff87bc"), new("#6692ff"),
        new("#7a7a80"), new("#0b2a5b"),
    };

    private Color FanShirt() => FanShirts[_rng.Next(FanShirts.Length)];

    /// <summary>Skin, trousers and hair indices (0-3 each) packed into one float for the shader.</summary>
    private float Look() => (_rng.Next(4) + 4 * _rng.Next(4) + 16 * _rng.Next(4)) / 64f;

    private static readonly Dictionary<string, Mesh?> Meshes = new();

    /// <summary>
    /// A small group of people (e.g. marshals at an accident), coloured like the crowd. Each entry: position,
    /// facing, model name and shirt colour.
    /// </summary>
    public static Node3D CreateGroup(string name, IEnumerable<(Vector3 Position, float Yaw, string Model, Color Shirt)> people, int seed)
    {
        var builder = new CrowdBuilder(name + seed);
        var batches = new Dictionary<string, Batch>();
        foreach (var (pos, yaw, model, shirt) in people) builder.Add(batches, model, pos, yaw, shirt, builder.Look());
        var holder = new Node3D { Name = name };
        Flush(holder, batches, name);
        return holder;
    }

    /// <summary>A person's mesh by pose, and the shader that paints it, for people that move (see <see cref="PitCrews"/>).</summary>
    public static Mesh? PersonMesh(string pose) => MeshOf(pose);
    public static Material PeopleMaterial() => Material(false);

    /// <summary>For people who run: like the crowd's, with legs and arms that swing (needs <see cref="Stride"/> as instance colour).</summary>
    public static Material RunnerMaterial() => _runner ??= new ShaderMaterial { Shader = new Shader { Code = ShaderCode.Replace("//RUN", RunCode).Replace(", specular_disabled", "").Replace("ROUGHNESS = 0.9;", "ROUGHNESS = v_part > 4.5 && v_part < 6.5 ? 0.35 : 0.85; SPECULAR = 0.35;") } };

    /// <summary>The instance colour that moves the legs: how far into the stride, how fast (0 still, 1 running).</summary>
    public static Color Stride(float phase, float amount, bool swingArms) => new(0.5f + 0.5f * Mathf.Sin(phase) * amount, swingArms ? 1 : 0, 0, 1);

    private static Mesh? MeshOf(string model)
    {
        if (Meshes.TryGetValue(model, out var cached)) return cached;
        Mesh? mesh = null;
        if (ResourceLoader.Exists(PeopleDir + model + ".glb") && GD.Load<PackedScene>(PeopleDir + model + ".glb")?.Instantiate() is Node node)
        {
            mesh = Find(node)?.Mesh;
            node.Free();
        }
        return Meshes[model] = mesh;

        static MeshInstance3D? Find(Node n)
        {
            if (n is MeshInstance3D mi) return mi;
            foreach (var c in n.GetChildren()) if (Find(c) is { } f) return f;
            return null;
        }
    }

    private static ShaderMaterial? _still, _cheer, _runner;

    // The legs swing from the hip, the arms from the shoulder, each side against the other (UV.y says which is which).
    private const string RunCode = @"
    float swing = (COLOR.r - 0.5) * 2.0;
    float hinge = -1.0, turn = 0.0;
    if (UV.y < 0.3) { hinge = 0.88; turn = swing * sign(VERTEX.x) * 0.62; }
    else if (COLOR.g > 0.5 && UV.y > 0.7) { hinge = 1.41; turn = -swing * sign(VERTEX.x) * 0.7; }
    if (hinge > 0.0) {
        float c = cos(turn), s = sin(turn), y = VERTEX.y - hinge, z = VERTEX.z;
        VERTEX.y = hinge + c * y - s * z;
        VERTEX.z = s * y + c * z;
        NORMAL.yz = vec2(c * NORMAL.y - s * NORMAL.z, s * NORMAL.y + c * NORMAL.z);
    }
";

    private static ShaderMaterial Material(bool cheering)
    {
        if (cheering && _cheer != null) return _cheer;
        if (!cheering && _still != null) return _still;
        var m = new ShaderMaterial { Shader = new Shader { Code = ShaderCode } };
        m.SetShaderParameter("bob", cheering ? 0.07f : 0f);
        return cheering ? (_cheer = m) : (_still = m);
    }

    private const string ShaderCode = @"
shader_type spatial;
render_mode diffuse_lambert, specular_disabled;

// Per-instance: custom.rgb = shirt / overalls colour, custom.a = skin + 4*trousers + 16*hair (/64).
uniform float bob = 0.0;
varying flat vec4 v_custom;
varying flat float v_part;

// Linear colours (the pit wall's engineers are the first skin tone).
const vec3 SKIN[4] = vec3[](vec3(0.80, 0.62, 0.50), vec3(0.64, 0.42, 0.29), vec3(0.34, 0.18, 0.10), vec3(0.13, 0.07, 0.04));
const vec3 PANTS[4] = vec3[](vec3(0.02, 0.03, 0.09), vec3(0.02, 0.02, 0.025), vec3(0.19, 0.14, 0.08), vec3(0.08, 0.12, 0.25));
const vec3 HAIR[4] = vec3[](vec3(0.015, 0.010, 0.007), vec3(0.09, 0.035, 0.012), vec3(0.52, 0.34, 0.12), vec3(0.005, 0.005, 0.006));

void vertex() {
    v_custom = INSTANCE_CUSTOM;
    v_part = floor(UV.x * 8.0);
    //RUN
    // Cheering fans jump on the spot, each to its own rhythm.
    VERTEX.y += bob * max(0.0, sin(TIME * 7.0 + float(INSTANCE_ID) * 2.39));
}

void fragment() {
    int code = int(v_custom.a * 64.0 + 0.5);
    vec3 c = v_custom.rgb;                       // 0 shirt / overalls, 5 cap
    if (v_part > 0.5 && v_part < 1.5) c = SKIN[code & 3];
    else if (v_part > 1.5 && v_part < 2.5) c = PANTS[(code >> 2) & 3];
    else if (v_part > 2.5 && v_part < 3.5) c = HAIR[(code >> 4) & 3];
    else if (v_part > 3.5 && v_part < 4.5) c = vec3(0.06);
    else if (v_part > 6.5) c = vec3(0.80, 0.82, 0.78);      // reflective bands
    else if (v_part > 5.5) c = vec3(0.045, 0.045, 0.052);   // the pit crew's dark trousers and headset
    ALBEDO = c;
    ROUGHNESS = 0.9;
}
";
}
