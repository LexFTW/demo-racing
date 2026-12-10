using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain.Track;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Yas Marina Circuit dressing: the pit building along the main straight, the hotel the circuit runs
/// under (two curved towers either side of the road, a glazed bridge over it and the LED gridshell canopy,
/// whose light show runs once the sun has set), the marina outside Turn 9 with its quay and yachts, and
/// a theme park's huge red roof beyond the North Hairpin. Models: tools/blender/make_yasmarina.py
/// (assets/props/yasmarina); the yachts are the Monaco ones.
/// </summary>
public static partial class TrackBuilder
{
    public const string YasDir = PropsDir + "yasmarina/";

    /// <summary>Real metres to world units for the Yas Marina models.</summary>
    private const float YasScale = 0.38f;

    private static readonly PitBuildingSpec YasPits = new(YasDir, YasScale, 12f, 9f, 9f,
        "yas_pits_bay.glb", "yas_pits_end_a.glb", "yas_pits_end_b.glb", 15f);

    public static bool IsYasMarina(TrackDefinition def) => def.Id == "yasmarina-circuit";

    private static bool YasModels => ResourceLoader.Exists(YasDir + "w_hotel.glb");

    private static void BuildYasMarina(Node3D root, TrackLayout l, List<Structure> structures)
    {
        if (!YasModels) { AddScenery(root, l, structures); return; }
        var rng = new SeededRandom(0x7a5_2021);
        var reach = SurfaceReach(l);
        _fp = new Footprints();
        foreach (var st in structures) _fp.Add(st);

        AddHotel(root, l, structures);
        if (l.HasWater) { AddWater(root, l); AddQuay(root, l); AddYachts(root, l, structures, rng); }
        AddParkRoof(root, l, structures, reach);
        FlushSilverstone(root);
        AddScenery(root, l, structures);
    }

    /// <summary>
    /// The hotel over the track: centred on the straightest bit of road in the hotel section, its towers
    /// either side and the bridge across. The road is a gap of 26 m between the towers.
    /// </summary>
    private static void AddHotel(Node3D root, TrackLayout l, List<Structure> structures)
    {
        // The towers are 58 m long either side of a 26 m gap: find where the road stays inside that gap the
        // whole length of the towers (the straightest stretch around the hotel section), measuring how far the
        // centre line strays from the hotel's axis.
        int n = l.N;
        double from = YasMarinaLandmarks.T10 - 0.01, to = YasMarinaLandmarks.T15;
        int a = l.IndexOf(from), count = (int)(RaceMath.ForwardProgressDistance(from, to) * n);
        float halfLen = 29f * YasScale;
        int best = a + count / 2;
        float bestStray = float.MaxValue;
        for (int k = 0; k <= count; k++)
        {
            int c0 = (a + k) % n;
            var f0 = new Vector3(-l.Side[c0].Z, 0, l.Side[c0].X);
            float stray = 0;
            for (int d = -40; d <= 40; d++)
            {
                var q = l.Center[((c0 + d) % n + n) % n] - l.Center[c0];
                float along = q.X * f0.X + q.Z * f0.Z;
                if (Mathf.Abs(along) > halfLen + 2f) continue;
                stray = Mathf.Max(stray, Mathf.Abs(q.X * l.Side[c0].X + q.Z * l.Side[c0].Z));
            }
            if (stray < bestStray) { bestStray = stray; best = a + k; }
        }
        int i = ((best % n) + n) % n;
        var c = l.Center[i];
        var fwd = new Vector3(-l.Side[i].Z, 0, l.Side[i].X);
        // Model +X along the track, +Y (Blender) = -Z here across it.
        var basis = new Basis(fwd, Vector3.Up, fwd.Cross(Vector3.Up)).Orthonormalized();
        var hotel = ModelLibrary.Scene(YasDir + "w_hotel.glb").Instantiate<Node3D>();
        hotel.Name = "Hotel";
        hotel.Transform = new Transform3D(basis.Scaled(Vector3.One * YasScale), c with { Y = c.Y - 0.05f });
        root.AddChild(hotel);
        // The canopy's lattice would print a chequerboard of shadow over the road under the floodlights.
        foreach (var g in hotel.FindChildren("*", "GeometryInstance3D", true, false))
            ((GeometryInstance3D)g).CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        var lights = new HotelLights();
        root.AddChild(lights);
        lights.Attach(hotel);
        // The towers keep everything else (and the TV cameras) out.
        float off = (13f + 11f) * YasScale;
        foreach (float side in new[] { -1f, 1f })
        {
            var p = c + l.Side[i] * 0f + basis.Z * (side * off);
            structures.Add(new Structure(p, 0, 58f * YasScale, 32f * YasScale, false));
            _fp.Add(p, fwd, 29f * YasScale, 11f * YasScale);
        }
    }

    /// <summary>A theme park's huge red roof out beyond the North Hairpin.</summary>
    private static void AddParkRoof(Node3D root, TrackLayout l, List<Structure> structures, Func<Vector3, float> reach)
    {
        float radius = 110f * YasScale;
        for (float d = 90f; d < 260f; d += 10f)
        {
            var pos = OutsideOf(l, YasMarinaLandmarks.T5, d);
            if (Mathf.Sqrt(l.DistanceSqToLine(pos, 2)) - reach(pos) < radius + 8f) continue;
            if (structures.Any(o => new Vector2(o.Position.X - pos.X, o.Position.Z - pos.Z).Length() < o.Size * 0.5f + radius)) continue;
            pos.Y = l.TerrainHeight(pos.X, pos.Z) - 0.1f;
            var roof = ModelLibrary.Instance(YasDir + "park_roof.glb", YasScale);
            roof.Name = "ParkRoof";
            roof.Position = pos with { Y = pos.Y - 2f * YasScale };
            roof.Rotation = new Vector3(0, 0.4f, 0);
            root.AddChild(roof);
            structures.Add(new Structure(pos, 0, radius * 2, 31f * YasScale, false));
            return;
        }
    }
}

/// <summary>
/// The hotel canopy's LED light show: its diamond panels (material "HotelLed") glow softly white in daylight
/// and, once the sun has set, slowly cycle through colours, brighter as the night deepens.
/// </summary>
public partial class HotelLights : Node
{
    private readonly List<StandardMaterial3D> _leds = new();
    private double _time;

    public void Attach(Node model)
    {
        foreach (var mi in Meshes(model))
            for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
                if (mi.Mesh.SurfaceGetMaterial(s) is StandardMaterial3D m && m.ResourceName.StartsWith("HotelLed"))
                {
                    var copy = (StandardMaterial3D)m.Duplicate();
                    copy.EmissionEnabled = true;
                    mi.SetSurfaceOverrideMaterial(s, copy);
                    _leds.Add(copy);
                }
    }

    private static IEnumerable<MeshInstance3D> Meshes(Node n)
    {
        if (n is MeshInstance3D mi && mi.Mesh != null) yield return mi;
        foreach (var c in n.GetChildren())
            foreach (var m in Meshes(c)) yield return m;
    }

    public override void _Process(double delta)
    {
        if (_leds.Count == 0) return;
        _time += delta;
        // How dark it is: from the sky's own brightness (works for every time of day and the weather).
        var env = GetViewport()?.World3D?.Environment;
        float dark = 0.3f;
        if (env?.Sky?.SkyMaterial is ProceduralSkyMaterial sky)
            dark = Mathf.Clamp(1f - sky.SkyTopColor.V * 2.2f, 0, 1);
        var colour = Color.FromHsv((float)(_time * 0.035 % 1.0), 0.75f * dark, 1f);
        foreach (var m in _leds)
        {
            m.Emission = colour;
            m.EmissionEnergyMultiplier = 0.4f + 2.2f * dark;
        }
    }
}
