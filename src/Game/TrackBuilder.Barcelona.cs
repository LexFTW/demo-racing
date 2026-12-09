using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain.Track;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Circuit de Barcelona-Catalunya dressing: its pit building with the scoreboard tower by the pit exit,
/// and the Vallès around it: dry fields and olive groves with Catalan farmhouses (masies), the fans'
/// campsites, Montmeló's houses with terracotta roofs, an industrial estate, Mediterranean pines, and the
/// hills of the valley behind (see <see cref="TrackLayout"/>). Models: tools/blender/make_barcelona.py
/// (assets/props/barcelona); the town reuses the Mediterranean blocks made for Monaco.
/// </summary>
public static partial class TrackBuilder
{
    public const string BarcelonaDir = PropsDir + "barcelona/";

    /// <summary>Real metres to world units for the Barcelona models.</summary>
    private const float BarcelonaScale = 0.38f;

    private static readonly PitBuildingSpec BarcelonaPits = new(BarcelonaDir, BarcelonaScale, 12f, 9f, 9f,
        "bcn_pits_bay.glb", "bcn_pits_end_a.glb", "bcn_pits_end_b.glb", 15f);

    public static bool IsBarcelona(TrackDefinition def) => def.Id == "barcelona-circuit";

    private static bool BarcelonaModels => ResourceLoader.Exists(BarcelonaDir + "bcn_tower.glb");

    /// <summary>The scoreboard tower, in the infield just past the end of the pit building, by the pit exit.</summary>
    private static void AddBarcelonaLandmarks(Node3D root, TrackLayout l, List<Structure> structures)
    {
        if (!BarcelonaModels) return;
        _fp = new Footprints();
        foreach (var st in structures) _fp.Add(st);
        var reach = SurfaceReach(l);
        float size = 9.6f * BarcelonaScale;
        foreach (double shift in new[] { 0.0, -0.004, 0.004, -0.008, 0.008, -0.012 })
        {
            int i = l.IndexOf(l.Def.PitLane.ExitProgress - 0.012 + shift);
            for (float extra = 0; extra < 14f; extra += 0.5f)
            {
                var pos = l.Center[i] + l.Side[i] * (l.PitSign * (reach(l.Center[i] + l.Side[i] * l.PitSign * 4f) + 1.2f + extra + size / 2));
                var basis = FacingRoad(pos, l.Center[i]);
                if (!FitsAt(l, pos, basis, size / 2, size / 2, reach(pos) + 0.8f, land: false)) continue;
                pos.Y = l.TerrainHeight(pos.X, pos.Z) - 0.05f - 2f * BarcelonaScale;
                PropBatch(BarcelonaDir + "bcn_tower.glb", BarcelonaScale, new Transform3D(basis, pos));
                _fp.Add(pos, basis.X, size / 2, size / 2);
                structures.Add(new Structure(pos, 0, size, 31f * BarcelonaScale, false));
                FlushSilverstone(root);
                return;
            }
        }
    }

    // Late May in the Vallès: stubble and ripe barley, dry grass, ploughed earth, a few green crops.
    private static FieldStyle MediterraneanFields(List<Transform3D> olives, List<(Vector3 Pos, Basis Basis)> houses) => new(new[]
    {
        new Color("#c9a95f"), new Color("#d8bd73"), new Color("#b99a58"),   // barley, stubble
        new Color("#a9a26a"), new Color("#9c8a5c"),                         // dry grass
        new Color("#8e6a4a"), new Color("#a47b55"),                         // ploughed
        new Color("#7f9150"),                                               // green crop
    }, 0.12, 0.30, false, (corner, ax, az, cell, rng) =>
    {
        double roll = rng.Next();
        if (roll < 0.18)
        {
            // A masia at one side of the plot, facing into it.
            var pos = corner + ax * (cell * (0.25f + (float)rng.Next() * 0.5f)) + az * (cell * 0.22f);
            houses.Add((pos, new Basis(ax, Vector3.Up, az)));
        }
        else if (roll < 0.5)
        {
            // Olive grove: trees in rows across the plot.
            for (float u = 0.12f; u < 0.9f; u += 0.105f)
            for (float v = 0.12f; v < 0.9f; v += 0.13f)
            {
                var p = corner + ax * (cell * (u + (float)(rng.Next() - 0.5) * 0.02f)) + az * (cell * v);
                var b = Basis.Identity.Rotated(Vector3.Up, (float)rng.Next() * Mathf.Tau).Scaled(Vector3.One * (0.8f + (float)rng.Next() * 0.35f));
                olives.Add(new Transform3D(b, p));
            }
        }
    });

    private static void BuildBarcelona(Node3D root, TrackLayout l, List<Structure> structures)
    {
        if (!BarcelonaModels) { AddScenery(root, l, structures); return; }
        var rng = new SeededRandom(0xb_c401);
        var reach = SurfaceReach(l);
        var outline = l.Center.Select(c => new Vector2(c.X, c.Z)).ToArray();
        bool Inside(Vector3 p) => PointInPolygon(outline, new Vector2(p.X, p.Z));
        float Clearance(Vector3 p) => Mathf.Sqrt(l.DistanceSqToLine(p, 2)) - reach(p);
        bool NearStructure(Vector3 p, float r) => structures.Any(o => new Vector2(o.Position.X - p.X, o.Position.Z - p.Z).Length() < o.Size * 0.75f + r);
        _fp = new Footprints();
        foreach (var st in structures) _fp.Add(st);

        // Montmeló to one side, an industrial estate to another, out beyond the grandstands.
        var centre = (l.Min + l.Max) / 2;
        var half = (l.Max - l.Min) / 2;
        AddTown(l, structures, rng, centre + new Vector3(half.X + 115, 0, half.Z * 0.3f), 42f, Inside, Clearance);
        AddIndustry(l, structures, rng, centre + new Vector3(-half.X - 100, 0, -half.Z * 0.4f), 34f, Inside, Clearance);
        AddTown(l, structures, rng, centre + new Vector3(-half.X * 0.35f, 0, half.Z + 105), 30f, Inside, Clearance);

        var olives = new List<Transform3D>();
        var houses = new List<(Vector3 Pos, Basis Basis)>();
        var blocked = AddFields(root, l, rng, Inside, Clearance, NearStructure, MediterraneanFields(olives, houses));
        for (int k = 0; k < olives.Count; k++)
        {
            var o = olives[k];
            o.Origin.Y = l.TerrainHeight(o.Origin.X, o.Origin.Z) - 0.05f;
            olives[k] = o;
        }
        AddMultiChunked(root, NatureKit + "tree_default.glb", 2.3f, olives, 200);
        float mHalfW = 16f * BarcelonaScale / 2, mHalfD = 11f * BarcelonaScale / 2;
        foreach (var (pos, basis) in houses)
        {
            if (!FitsAt(l, pos, basis, mHalfW + 1.5f, mHalfD, 8f, land: false)) continue;
            var p = pos with { Y = GroundUnder(l, pos, basis, mHalfW, mHalfD) - 0.05f - 2f * BarcelonaScale };
            PropBatch(BarcelonaDir + "masia.glb", BarcelonaScale, new Transform3D(basis, p));
            _fp.Add(pos, basis.X, mHalfW + 1.5f, mHalfD);
            structures.Add(new Structure(pos, 0, 16f * BarcelonaScale, 4f, false));
        }
        FlushSilverstone(root);
        AddScenery(root, l, structures, blocked);
    }

    /// <summary>A small Catalan town: blocks with terracotta roofs on a street grid (Monaco's Mediterranean models).</summary>
    private static void AddTown(TrackLayout l, List<Structure> structures, SeededRandom rng, Vector3 at, float radius,
        Func<Vector3, bool> inside, Func<Vector3, float> clearance)
    {
        if (!ResourceLoader.Exists(MonacoDir + "building_cream.glb")) return;
        float angle = (float)rng.Next() * 0.6f - 0.3f;
        var ax = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
        var az = new Vector3(-ax.Z, 0, ax.X);
        const float block = 7.5f;
        for (float u = -radius; u <= radius; u += block)
        for (float v = -radius; v <= radius; v += block)
        {
            if (u * u + v * v > radius * radius * (0.55f + 0.45f * (float)rng.Next())) continue;
            if (rng.Next() < 0.3) continue;           // squares, gardens and streets
            var pos = at + ax * u + az * v;
            if (inside(pos) || clearance(pos) < 30f) continue;
            var model = Classic[(int)(rng.Next() * Classic.Length)];
            float hw = model.Width * MonacoScale / 2, hd = model.Depth * MonacoScale / 2;
            var basis = rng.Next() < 0.5 ? new Basis(ax, Vector3.Up, az) : new Basis(-az, Vector3.Up, ax);
            if (!FitsAt(l, pos, basis, hw, hd, 26f, land: false)) continue;
            var p = pos with { Y = GroundUnder(l, pos, basis, hw, hd) - 0.05f };
            PropBatch(MonacoDir + model.File, MonacoScale, new Transform3D(basis, p));
            _fp.Add(pos, basis.X, hw, hd);
            structures.Add(new Structure(pos, 0, Mathf.Max(hw, hd) * 2, model.Height * MonacoScale, false));
        }
    }

    /// <summary>An industrial estate: rows of warehouses.</summary>
    private static void AddIndustry(TrackLayout l, List<Structure> structures, SeededRandom rng, Vector3 at, float radius,
        Func<Vector3, bool> inside, Func<Vector3, float> clearance)
    {
        float hw = 48f * BarcelonaScale / 2, hd = 30f * BarcelonaScale / 2;
        float angle = (float)rng.Next() * 0.5f;
        var basis = Basis.Identity.Rotated(Vector3.Up, angle);
        for (float u = -radius; u <= radius; u += hw * 2 + 4f)
        for (float v = -radius; v <= radius; v += hd * 2 + 5f)
        {
            if (u * u + v * v > radius * radius || rng.Next() < 0.2) continue;
            var pos = at + basis.X * u + basis.Z * v;
            if (inside(pos) || clearance(pos) < 30f) continue;
            if (!FitsAt(l, pos, basis, hw, hd, 26f, land: false)) continue;
            var p = pos with { Y = GroundUnder(l, pos, basis, hw, hd) - 0.05f - 2f * BarcelonaScale };
            PropBatch(BarcelonaDir + "nave.glb", BarcelonaScale, new Transform3D(basis, p));
            _fp.Add(pos, basis.X, hw, hd);
            structures.Add(new Structure(pos, 0, hw * 2, 11.5f * BarcelonaScale, false));
        }
    }
}
