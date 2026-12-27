using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// The TV camera positions round the circuit: a platform with a camera on its tripod and its operator. Where they
/// stand comes from the kit cameras placed in Blender (Decorado / Camaras TV), which these replace. Each operator
/// picks a car, pans and tilts with it (stepping round the tripod) and swings back for the next one; with nothing
/// to film, turns back to the track and listens to the director on the headset. The camera filming the car on
/// screen has its red light on.
/// </summary>
public sealed partial class TvCrews : Node3D
{
    /// <summary>Name of the kit cameras in the baked circuits.</summary>
    public const string KitName = "camera_exclusive";
    private const string Props = "res://assets/props/";
    private const float Metre = 0.42f;                       // world units, as the rest of the people
    private const float Deck = 1.1f, Pivot = 1.30f;          // make_tv_camera.py
    private const float Behind = 0.88f;                      // from the tripod to the operator's feet (m)
    private const float Range = 42f;                         // how far away a car is worth filming (units)
    private const float MaxPan = 2.0f, MaxPanSpeed = 3.2f;   // radians each side of straight ahead, and per second
    private static readonly Transform3D Hidden = new(Basis.Identity.Scaled(Vector3.One * 1e-4f), new Vector3(0, -50, 0));

    private sealed class Crew
    {
        public Vector3 Ground;                               // under the tripod
        public float Ahead;                                  // yaw looking at the track
        public float Pan, PanSpeed, Tilt, Body;              // relative to Ahead; Body is where the operator stands
        public string? Car;
        public float LastBearing, Rest, Stride, Stepping, Phase, Size;
        public Vector3 Eye => Ground + Vector3.Up * ((Deck + Pivot + 0.25f) * Metre);
    }

    private readonly List<Crew> _crews = new();
    private readonly MultiMesh? _cameras, _film, _radio, _lights;
    private float _clock;

    public static bool Available => ResourceLoader.Exists(Props + "tv_platform.glb") && ResourceLoader.Exists(Props + "tv_camera.glb")
        && CrowdBuilder.PersonMesh("cameraman_film") != null && CrowdBuilder.PersonMesh("cameraman_radio") != null;

    /// <param name="spots">Under each camera, and the way it looks (its yaw: +Z forward).</param>
    public TvCrews(TrackLayout layout, IReadOnlyList<(Vector3 Ground, float Yaw)> spots)
    {
        Name = "TvCrews";
        if (spots.Count == 0) return;
        var rng = new Random(spots.Count * 7919 + layout.N);
        foreach (var (ground, yaw) in spots)
        {
            // On a slope, up to the highest ground under the platform: its legs go on down.
            var turn = Basis.Identity.Rotated(Vector3.Up, yaw);
            float y = ground.Y;
            foreach (float x in new[] { -1.35f, 1.35f })
                foreach (float z in new[] { 1.05f, -1.45f })
                {
                    var corner = ground + turn * new Vector3(x, 0, z) * Metre;
                    y = Mathf.Max(y, layout.TerrainHeight(corner.X, corner.Z));
                }
            _crews.Add(new Crew
            {
                Ground = ground with { Y = y }, Ahead = yaw, Phase = (float)rng.NextDouble() * 10f,
                Size = 0.96f + 0.08f * (float)rng.NextDouble(), Rest = (float)rng.NextDouble() * 6f,
            });
        }

        var platforms = Make("Platforms", PropMesh("tv_platform"), null, true);
        for (int k = 0; k < _crews.Count; k++)
            platforms.SetInstanceTransform(k, new Transform3D(Basis.Identity.Rotated(Vector3.Up, _crews[k].Ahead).Scaled(Vector3.One * Metre), _crews[k].Ground));
        _cameras = Make("Cameras", PropMesh("tv_camera"), null, true);
        _film = Make("Operators", CrowdBuilder.PersonMesh("cameraman_film")!, CrowdBuilder.RunnerMaterial(), false, true);
        _radio = Make("Operators_radio", CrowdBuilder.PersonMesh("cameraman_radio")!, CrowdBuilder.RunnerMaterial(), false, true);
        _lights = Make("OnAir", new BoxMesh { Size = new Vector3(0.09f, 0.07f, 0.09f) }, new StandardMaterial3D
        {
            AlbedoColor = new Color(1f, 0.05f, 0.03f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        }, false);
        var shirts = new[] { new Color("#17181c"), new Color("#1d4f9c"), new Color("#d8dadd"), new Color("#17181c"), new Color("#b3261e") };
        for (int k = 0; k < _crews.Count; k++)
        {
            var shirt = shirts[rng.Next(shirts.Length)].SrgbToLinear();
            var look = new Color(shirt.R, shirt.G, shirt.B, (rng.Next(4) + 4 * rng.Next(4) + 16 * rng.Next(4)) / 64f);
            _film.SetInstanceCustomData(k, look);
            _radio.SetInstanceCustomData(k, look);
            Pose(k, false);
        }
    }

    private static Mesh PropMesh(string name)
    {
        var node = GD.Load<PackedScene>(Props + name + ".glb").Instantiate();
        var mesh = node is MeshInstance3D root ? root.Mesh : node.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().First().Mesh;
        node.Free();
        return mesh;
    }

    private MultiMesh Make(string name, Mesh mesh, Material? material, bool shadow, bool person = false)
    {
        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = person, UseCustomData = person, Mesh = mesh, InstanceCount = _crews.Count };
        AddChild(new MultiMeshInstance3D
        {
            Name = "Tv_" + name, Multimesh = mm, MaterialOverride = material,
            CastShadow = shadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
        });
        return mm;
    }

    /// <param name="cars">Cars moving on the track (not in the pits), by id.</param>
    /// <param name="followed">The car on screen: the nearest camera filming it is the one on air.</param>
    public void Update(IReadOnlyDictionary<string, Vector3> cars, string? followed, float delta)
    {
        if (_crews.Count == 0 || delta <= 0) return;
        delta = Mathf.Min(delta, 0.1f);
        _clock += delta;
        foreach (var crew in _crews) Film(crew, cars, delta);
        int live = -1;
        for (int k = 0; k < _crews.Count; k++)
            if (followed != null && _crews[k].Car == followed && (live < 0 || Distance(_crews[k], cars[followed]) < Distance(_crews[live], cars[followed]))) live = k;
        for (int k = 0; k < _crews.Count; k++) Pose(k, k == live);
    }

    private static float Distance(Crew crew, Vector3 at) => new Vector2(at.X - crew.Ground.X, at.Z - crew.Ground.Z).Length();

    private static float Bearing(Crew crew, Vector3 at) => Mathf.Wrap(Mathf.Atan2(at.X - crew.Ground.X, at.Z - crew.Ground.Z) - crew.Ahead, -Mathf.Pi, Mathf.Pi);

    private static void Film(Crew crew, IReadOnlyDictionary<string, Vector3> cars, float delta)
    {
        bool InShot(Vector3 at) => Distance(crew, at) < Range && Mathf.Abs(Bearing(crew, at)) < MaxPan;
        // Stay with the same car until it is leaving or another one is much closer; then the closest.
        string? best = crew.Car != null && cars.TryGetValue(crew.Car, out var current) && InShot(current) ? crew.Car : null;
        float reach = best == null ? Range : Distance(crew, cars[best]) * 0.45f;
        foreach (var (id, at) in cars)
            if (Distance(crew, at) < reach && InShot(at)) { best = id; reach = Distance(crew, at); }

        float wantPan = 0, wantTilt = 0, lead = 0;
        if (best != null)
        {
            var at = cars[best];
            wantPan = Bearing(crew, at);
            wantTilt = Mathf.Clamp(Mathf.Atan2(crew.Eye.Y - at.Y - 0.2f, Distance(crew, at)), -0.35f, 0.6f);
            // The same car: swing along with it, not after it.
            if (best == crew.Car) lead = Mathf.Clamp((wantPan - crew.LastBearing) / delta, -MaxPanSpeed, MaxPanSpeed);
            crew.LastBearing = wantPan;
            crew.Rest = 0;
        }
        else
        {
            crew.Rest += delta;
            if (crew.Rest < 1.2f) { wantPan = crew.Pan; wantTilt = crew.Tilt; }                       // the last car goes out of shot
            else wantPan = 0.25f * Mathf.Sin(crew.Rest * 0.35f + crew.Phase);                         // looks round for the next
        }
        crew.Car = best;

        float speed = Mathf.Clamp((wantPan - crew.Pan) * 5f + lead, -MaxPanSpeed, MaxPanSpeed);
        if (best == null) speed = Mathf.Clamp(speed, -0.7f, 0.7f);
        crew.PanSpeed = Mathf.Lerp(crew.PanSpeed, speed, 1 - Mathf.Exp(-10 * delta));
        crew.Pan = Mathf.Clamp(crew.Pan + crew.PanSpeed * delta, -MaxPan, MaxPan);
        crew.Tilt = Mathf.Lerp(crew.Tilt, wantTilt, 1 - Mathf.Exp(-5 * delta));

        // The operator walks round behind it, a touch late: the arms give a little.
        float before = crew.Body;
        crew.Body = Mathf.Clamp(Mathf.Lerp(crew.Body, crew.Pan, 1 - Mathf.Exp(-9 * delta)), crew.Pan - 0.14f, crew.Pan + 0.14f);
        float walked = Mathf.Abs(crew.Body - before) * Behind;                                         // metres
        crew.Stride += walked * 5.5f;
        crew.Stepping = Mathf.Lerp(crew.Stepping, Mathf.Clamp(walked / delta / 0.9f, 0, 0.75f), 1 - Mathf.Exp(-8 * delta));
    }

    private void Pose(int k, bool live)
    {
        var crew = _crews[k];
        var head = Basis.Identity.Rotated(Vector3.Right, crew.Tilt).Rotated(Vector3.Up, crew.Ahead + crew.Pan);
        var pivot = crew.Ground + Vector3.Up * ((Deck + Pivot) * Metre);
        _cameras!.SetInstanceTransform(k, new Transform3D(head.Scaled(Vector3.One * Metre), pivot));
        _lights!.SetInstanceTransform(k, live ? new Transform3D(head.Scaled(Vector3.One * Metre), pivot + head * new Vector3(0, 0.45f, 0.42f) * Metre) : Hidden);

        // Breathing, weight from one foot to the other, and a lean into the pan.
        float still = 1 - crew.Stepping, t = _clock + crew.Phase;
        float roll = 0.022f * Mathf.Sin(t * 0.8f) * still - 0.05f * Mathf.Clamp(crew.PanSpeed, -1.5f, 1.5f);
        float nod = 0.02f * Mathf.Sin(t * 1.7f) + 0.10f * crew.Tilt;
        var turn = Basis.Identity.Rotated(Vector3.Up, crew.Ahead + crew.Body);
        var size = new Vector3(1, 1 + 0.008f * Mathf.Sin(t * 1.7f), 1) * (Metre * crew.Size);
        var body = turn * Basis.Identity.Rotated(Vector3.Back, roll).Rotated(Vector3.Right, nod) * Basis.Identity.Scaled(size);
        float hop = 0.02f * Mathf.Abs(Mathf.Sin(crew.Stride)) * crew.Stepping;
        var at = new Transform3D(body, crew.Ground + turn * new Vector3(0, 0, -Behind) * Metre + Vector3.Up * ((Deck + hop) * Metre));
        // Nothing to film for a while: a hand to the headset, now and then.
        bool radio = crew.Car == null && crew.Rest > 2.5f && Mathf.Sin((crew.Rest - 2.5f) * 0.55f) > -0.2f;
        _film!.SetInstanceTransform(k, radio ? Hidden : at);
        _radio!.SetInstanceTransform(k, radio ? at : Hidden);
        var legs = CrowdBuilder.Stride(crew.Stride, crew.Stepping, false);
        _film.SetInstanceColor(k, legs);
        _radio.SetInstanceColor(k, legs);
    }
}
