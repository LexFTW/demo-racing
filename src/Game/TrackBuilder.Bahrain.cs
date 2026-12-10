using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain.Track;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Bahrain International Circuit dressing: the pit building along the main straight in desert sand tones
/// (with a carved mashrabiya-like screen on the first floor), the Sakhir tower behind the infield paddock,
/// Bedouin-style hospitality tents near the main grandstand, and the Sakhir oil field around the circuit:
/// clusters of pumpjacks out on the dunes. Models: tools/blender/make_bahrain.py (assets/props/bahrain).
/// </summary>
public static partial class TrackBuilder
{
    public const string BahrainDir = PropsDir + "bahrain/";

    /// <summary>Real metres to world units for the Bahrain models.</summary>
    private const float BahrainScale = 0.4f;

    private static readonly PitBuildingSpec BahrainPits = new(BahrainDir, BahrainScale, 12f, 9f, 9f,
        "bhr_pits_bay.glb", "bhr_pits_end_a.glb", "bhr_pits_end_b.glb", 15f);

    public static bool IsBahrain(TrackDefinition def) => def.Id == "bahrain-circuit";

    private static bool BahrainModels => ResourceLoader.Exists(BahrainDir + "pumpjack.glb");

    private static void BuildBahrain(Node3D root, TrackLayout l, List<Structure> structures)
    {
        if (!BahrainModels) { AddScenery(root, l, structures); return; }
        var rng = new SeededRandom(0xb_a4e1);
        var reach = SurfaceReach(l);
        var outline = l.Center.Select(c => new Vector2(c.X, c.Z)).ToArray();
        bool Inside(Vector3 p) => PointInPolygon(outline, new Vector2(p.X, p.Z));
        float Clearance(Vector3 p) => Mathf.Sqrt(l.DistanceSqToLine(p, 2)) - reach(p);
        _fp = new Footprints();
        foreach (var st in structures) _fp.Add(st);

        // Hospitality tents in a row behind the main grandstand.
        AddMajlisRow(l, structures, rng, BahrainLandmarks.LastCornerExit + 0.03, BahrainLandmarks.T1 - 0.03, Clearance);

        // The oil field: clusters of pumpjacks out on the dunes, all around the circuit.
        var centre = (l.Min + l.Max) / 2;
        var half = (l.Max - l.Min) / 2;
        var sites = new[]
        {
            centre + new Vector3(half.X + 70, 0, -half.Z * 0.5f),
            centre + new Vector3(half.X + 60, 0, half.Z * 0.6f),
            centre + new Vector3(-half.X - 70, 0, half.Z * 0.2f),
            centre + new Vector3(-half.X * 0.3f, 0, -half.Z - 70),
            centre + new Vector3(half.X * 0.4f, 0, half.Z + 65),
        };
        foreach (var site in sites) AddPumpjacks(l, structures, rng, site, 40f, Inside, Clearance);
        FlushSilverstone(root);
        AddScenery(root, l, structures);
    }

    /// <summary>A few nodding donkeys scattered around an oil-field site, each turned its own way.</summary>
    private static void AddPumpjacks(TrackLayout l, List<Structure> structures, SeededRandom rng, Vector3 at, float radius,
        Func<Vector3, bool> inside, Func<Vector3, float> clearance)
    {
        float hw = 9.5f * BahrainScale / 2, hd = 3.5f * BahrainScale / 2;
        int placed = 0;
        for (int tries = 0; tries < 24 && placed < 6; tries++)
        {
            float a = (float)rng.Next() * Mathf.Tau, r = radius * Mathf.Sqrt((float)rng.Next());
            var pos = at + new Vector3(Mathf.Cos(a) * r, 0, Mathf.Sin(a) * r);
            if (inside(pos) || clearance(pos) < 25f) continue;
            if (structures.Any(o => new Vector2(o.Position.X - pos.X, o.Position.Z - pos.Z).Length() < o.Size * 0.6f + 6f)) continue;
            var basis = Basis.Identity.Rotated(Vector3.Up, (float)rng.Next() * Mathf.Tau);
            if (!FitsAt(l, pos, basis, hw, hd, 20f, land: false)) continue;
            var p = pos with { Y = GroundUnder(l, pos, basis, hw, hd) - 0.05f };
            PropBatch(BahrainDir + "pumpjack.glb", BahrainScale, new Transform3D(basis, p));
            _fp.Add(pos, basis.X, hw + 1f, hd + 1f);
            structures.Add(new Structure(pos, 0, hw * 2, 6f * BahrainScale, false));
            placed++;
        }
    }

    /// <summary>Striped hospitality tents in a row behind the main grandstand, facing the track.</summary>
    private static void AddMajlisRow(TrackLayout l, List<Structure> structures, SeededRandom rng, double from, double to,
        Func<Vector3, float> clearance)
    {
        float hw = 12.5f * BahrainScale / 2, hd = 7.5f * BahrainScale / 2;
        int n = l.N;
        int i0 = l.IndexOf(from), count = (int)(RaceMath.ForwardProgressDistance(from, to) * n);
        float side = -l.PitSign;
        for (int k = 0; k < count; k += 4)
        {
            int i = (i0 + k) % n;
            if (rng.Next() < 0.25) continue;
            for (float out_ = 30f; out_ < 50f; out_ += 4f)
            {
                var pos = l.Center[i] + l.Side[i] * (side * out_);
                if (clearance(pos) < 14f) continue;
                var basis = FacingRoad(pos, l.Center[i]);
                if (!FitsAt(l, pos, basis, hw, hd, 10f, land: false)) continue;
                var p = pos with { Y = GroundUnder(l, pos, basis, hw, hd) - 0.05f };
                PropBatch(BahrainDir + "majlis_tent.glb", BahrainScale, new Transform3D(basis, p));
                _fp.Add(pos, basis.X, hw + 0.5f, hd + 0.5f);
                structures.Add(new Structure(pos, 0, hw * 2, 3.4f * BahrainScale, false));
                break;
            }
        }
    }

    /// <summary>
    /// The Sakhir Tower (BIC Tower), the VIP tower overlooking Turn 1: on the inside of the corner, between Turn 1
    /// and Turn 2, turned to face the apex. Model: sakhir_tower.glb (~70 m with the mast).
    /// </summary>
    private static bool AddSakhirTower(Node3D root, TrackLayout l, List<Structure> structures)
    {
        const string path = BahrainDir + "sakhir_tower.glb";
        if (!ResourceLoader.Exists(path)) return false;
        var reach = SurfaceReach(l);
        float radius = 13f * BahrainScale;                   // stone plinth (the canopy above it is 15 m)
        int n = l.N;
        double apex = BahrainLandmarks.T1;
        // Which side is the inside of Turn 1.
        double curv = 0;
        int c = l.IndexOf(apex);
        for (int d = -8; d <= 8; d++) curv += l.Def.Curvature[((c + d) % n + n) % n];
        float side = curv > 0 ? 1f : -1f;
        // Inside the circuit (not over the main straight), as close as it fits to the corner between T1 and T2.
        var outline = l.Center.Select(c0 => new Vector2(c0.X, c0.Z)).ToArray();
        var aim = l.Center[l.IndexOf(apex + (BahrainLandmarks.T2 - apex) * 0.6)];
        Vector3? best = null;
        float bestScore = float.MaxValue;
        for (double shift = -0.006; shift <= 0.04; shift += 0.002)
        {
            int i = l.IndexOf(apex + shift);
            for (float d = 10f; d < 60f; d += 1.5f)
            {
                var pos = l.Center[i] + l.Side[i] * (side * d);
                if (!PointInPolygon(outline, new Vector2(pos.X, pos.Z))) break;
                float clear = Mathf.Sqrt(l.DistanceSqToLine(pos, 2)) - reach(pos);
                if (clear < radius + 1.2f) continue;   // leaves room for the barriers in front
                if (structures.Any(o => new Vector2(o.Position.X - pos.X, o.Position.Z - pos.Z).Length() < o.Size * 0.5f + radius)) continue;
                float score = new Vector2(pos.X - aim.X, pos.Z - aim.Z).Length();
                if (score < bestScore) { bestScore = score; best = pos; }
            }
        }
        if (best is not { } at) return false;
        at.Y = l.TerrainHeight(at.X, at.Z) - 0.1f;
        // Front (-Y in Blender = +Z here) towards the apex.
        var target = l.Center[l.IndexOf(apex)];
        var model = ModelLibrary.Instance(path, BahrainScale);
        model.Name = "SakhirTower";
        model.Position = at;
        model.Rotation = new Vector3(0, Mathf.Atan2(target.X - at.X, target.Z - at.Z), 0);
        root.AddChild(model);
        structures.Add(new Structure(at, 0, radius * 2, 70f * BahrainScale, false));
        return true;
    }
}
