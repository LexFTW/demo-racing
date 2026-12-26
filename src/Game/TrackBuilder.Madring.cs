using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain.Track;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Madring dressing: the pit garages in the IFEMA exhibition halls along the main straight (curved metal
/// roofs), more IFEMA pavilions around the southern street section, Spain's giant flag at the end of the
/// pit lane, the residential blocks of Hortaleza and Valdebebas along the west and north, and the trees of
/// Valdebebas park; La Monumental's bowl of grandstands is in the stand table. Models:
/// tools/blender/make_madring.py (assets/props/madring).
/// </summary>
public static partial class TrackBuilder
{
    public const string MadringDir = PropsDir + "madring/";

    /// <summary>Real metres to world units for the Madring models.</summary>
    private const float MadringScale = 0.38f;

    private static readonly PitBuildingSpec MadringPits = new(MadringDir, MadringScale, 12f, 9f, 9f,
        "mad_pits_bay.glb", "mad_pits_end_a.glb", "mad_pits_end_b.glb", 15f);

    public static bool IsMadring(TrackDefinition def) => def.Id == "madring-circuit";

    private static bool MadringModels => ResourceLoader.Exists(MadringDir + "ifema_hall.glb");

    private static void BuildMadring(Node3D root, TrackLayout l, List<Structure> structures)
    {
        if (!MadringModels) { AddScenery(root, l, structures); return; }
        var rng = new SeededRandom(0x3_ad41);
        var reach = SurfaceReach(l);
        var outline = l.Center.Select(c => new Vector2(c.X, c.Z)).ToArray();
        bool Inside(Vector3 p) => PointInPolygon(outline, new Vector2(p.X, p.Z));
        float Clearance(Vector3 p) => Mathf.Sqrt(l.DistanceSqToLine(p, 2)) - reach(p);
        _fp = new Footprints();
        foreach (var st in structures) _fp.Add(st);

        AddSpainFlag(root, l, structures, Clearance);

        // IFEMA: pavilions beyond the main straight and around the first corners (the southern street section).
        AddBlocks(l, structures, rng, OutsideOf(l, (MadringLandmarks.PitEntry + 1 + MadringLandmarks.PitExit) / 2 % 1, 70f), 70f,
            "ifema_hall.glb", 60f, 36f, 18f, 0.15, Inside, Clearance, 14f);
        AddBlocks(l, structures, rng, OutsideOf(l, MadringLandmarks.T21, 75f), 55f,
            "ifema_hall.glb", 60f, 36f, 18f, 0.2, Inside, Clearance, 14f);
        // ...and inside the loop of the street section, behind the pit garages (the garages are IFEMA halls).
        AddBlocks(l, structures, rng, InsideOf(l, MadringLandmarks.T20, 70f), 45f,
            "ifema_hall.glb", 60f, 36f, 18f, 0.15, p => false, Clearance, 12f);
        // Hortaleza beyond the long Hortaleza bend, Valdebebas past La Monumental and the park.
        AddBlocks(l, structures, rng, OutsideOf(l, MadringLandmarks.T4, 85f), 55f,
            "madrid_block.glb", 30f, 14f, 24f, 0.25, Inside, Clearance, 10f);
        AddBlocks(l, structures, rng, OutsideOf(l, MadringLandmarks.T12, 95f), 60f,
            "madrid_block.glb", 30f, 14f, 24f, 0.25, Inside, Clearance, 10f);
        AddBlocks(l, structures, rng, OutsideOf(l, MadringLandmarks.T18, 85f), 55f,
            "madrid_block.glb", 30f, 14f, 24f, 0.3, Inside, Clearance, 10f);
        FlushSilverstone(root);
        AddScenery(root, l, structures);
    }

    /// <summary>A point <paramref name="distance"/> units in from the inside of the bend at <paramref name="progress"/>.</summary>
    private static Vector3 InsideOf(TrackLayout l, double progress, float distance)
    {
        var outside = OutsideOf(l, progress, distance);
        var c = l.Center[l.IndexOf(progress)];
        return c * 2 - outside;
    }

    /// <summary>The giant Spanish flag at the end of the pit lane, behind the garages.</summary>
    private static void AddSpainFlag(Node3D root, TrackLayout l, List<Structure> structures, Func<Vector3, float> clearance)
    {
        var pit = l.Def.PitLane;
        double span = RaceMath.ForwardProgressDistance(pit.EntryProgress, pit.ExitProgress);
        foreach (double u in new[] { 0.88, 0.84, 0.92, 0.80, 0.95 })
        {
            int i = l.IndexOf(RaceMath.WrapProgress(pit.EntryProgress + span * u));
            for (float d = 14f; d < 50f; d += 2f)
            {
                var pos = l.Center[i] + l.Side[i] * (l.PitSign * d);
                if (clearance(pos) < 3f) continue;
                if (structures.Any(o => new Vector2(o.Position.X - pos.X, o.Position.Z - pos.Z).Length() < o.Size * 0.55f + (o.Height > 0 ? 1.5f : 4f))) continue;     // (height 0: the paddock's ground)
                pos.Y = l.TerrainHeight(pos.X, pos.Z) - 0.05f;
                var model = ModelLibrary.Instance(MadringDir + "spain_flag.glb", MadringScale);
                model.Name = "SpainFlag";
                model.Position = pos;
                model.Rotation = new Vector3(0, TrackLayout.YawOf(l.Def.Headings[i]) + Mathf.Pi / 2, 0);
                root.AddChild(model);
                structures.Add(new Structure(pos, 0, 3f, 60f * MadringScale, false));
                return;
            }
        }
    }

    /// <summary>Buildings of one model on a turned grid around <paramref name="at"/>, clear of the circuit.</summary>
    private static void AddBlocks(TrackLayout l, List<Structure> structures, SeededRandom rng, Vector3 at, float radius,
        string file, float widthM, float depthM, float heightM, double gapChance,
        Func<Vector3, bool> inside, Func<Vector3, float> clearance, float minClear)
    {
        float angle = (float)rng.Next() * Mathf.Pi;
        var ax = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
        var az = new Vector3(-ax.Z, 0, ax.X);
        float hw = widthM * MadringScale / 2, hd = depthM * MadringScale / 2;
        for (float u = -radius; u <= radius; u += hw * 2 + 5f)
        for (float v = -radius; v <= radius; v += hd * 2 + 6f)
        {
            if (u * u + v * v > radius * radius || rng.Next() < gapChance) continue;
            var pos = at + ax * u + az * v;
            if (inside(pos) || clearance(pos) < minClear + hw) continue;
            var basis = rng.Next() < 0.5 ? new Basis(ax, Vector3.Up, az) : new Basis(-ax, Vector3.Up, -az);
            if (!FitsAt(l, pos, basis, hw, hd, minClear, land: false)) continue;
            var p = pos with { Y = GroundUnder(l, pos, basis, hw, hd) - 0.05f - 2f * MadringScale };
            PropBatch(MadringDir + file, MadringScale, new Transform3D(basis, p));
            _fp.Add(pos, basis.X, hw, hd);
            structures.Add(new Structure(pos, 0, Mathf.Max(hw, hd) * 2, heightM * MadringScale, false));
        }
    }
}
