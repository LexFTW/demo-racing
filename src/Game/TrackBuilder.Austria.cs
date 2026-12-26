using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain.Track;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Red Bull Ring dressing: the pit building on the infield of the main straight (navy garages, leaning dark
/// glass, a white canopy over the pit lane), the steel bull sculpture on the hillside inside the climb to
/// Remus, and the Murtal around it: steep wooded slopes (see <see cref="TrackLayout"/>) of spruce and larch,
/// Alpine meadows dotted with little timber hay huts, Styrian farms with balconies of geraniums, and the
/// town of Spielberg below the main straight. Models: tools/blender/make_austria.py (assets/props/austria).
/// </summary>
public static partial class TrackBuilder
{
    public const string AustriaDir = PropsDir + "austria/";

    /// <summary>Real metres to world units for the Red Bull Ring models.</summary>
    private const float AustriaScale = 0.38f;

    private static readonly PitBuildingSpec AustriaPits = new(AustriaDir, AustriaScale, 12f, 9f, 10f,
        "austria_pits_bay.glb", "austria_pits_end_a.glb", "austria_pits_end_b.glb", 16f) { LedgeM = 0.75f, EaveM = 15.8f, EaveHeightM = 15.25f };

    public static bool IsAustria(TrackDefinition def) => def.Id == "austria-circuit";

    private static bool AustriaModels => ResourceLoader.Exists(AustriaDir + "styrian_house.glb");

    // Styrian summer: lush meadows, a cut hay field, maize, the odd ploughed plot.
    private static FieldStyle StyrianFields(List<Transform3D> spruces, List<(Vector3 Pos, Basis Basis, int Kind)> farms) => new(new[]
    {
        new Color("#5d9443"), new Color("#6aa04c"), new Color("#4f8638"), new Color("#7cab55"),
        new Color("#a8b061"), new Color("#7f9a43"), new Color("#7a6648"),
    }, 0.10, 0.46, false, (corner, ax, az, cell, rng) =>
    {
        double roll = rng.Next();
        if (roll < 0.12)
        {
            // A farm at one side of the plot: the house, often a barn beside it.
            var pos = corner + ax * (cell * (0.25f + (float)rng.Next() * 0.5f)) + az * (cell * 0.22f);
            farms.Add((pos, new Basis(ax, Vector3.Up, az), 0));
            if (rng.Next() < 0.6) farms.Add((pos + ax * (cell * 0.32f), new Basis(ax, Vector3.Up, az), 1));
        }
        else if (roll < 0.40)
        {
            // A meadow with one or two hay huts.
            int huts = 1 + (rng.Next() < 0.4 ? 1 : 0);
            for (int h = 0; h < huts; h++)
            {
                var pos = corner + ax * (cell * (0.2f + (float)rng.Next() * 0.6f)) + az * (cell * (0.2f + (float)rng.Next() * 0.6f));
                var b = Basis.Identity.Rotated(Vector3.Up, (float)rng.Next() * Mathf.Tau);
                farms.Add((pos, b, 2));
            }
        }
        else if (roll < 0.62)
        {
            // Spruce and larch planted in rows on the slopes.
            for (float u = 0.08f; u < 0.94f; u += 0.09f)
            for (float v = 0.08f; v < 0.94f; v += 0.09f)
            {
                var p = corner + ax * (cell * (u + (float)(rng.Next() - 0.5) * 0.03f)) + az * (cell * (v + (float)(rng.Next() - 0.5) * 0.03f));
                var b = Basis.Identity.Rotated(Vector3.Up, (float)rng.Next() * Mathf.Tau).Scaled(Vector3.One * (0.8f + (float)rng.Next() * 0.45f));
                spruces.Add(new Transform3D(b, p));
            }
        }
    });

    private static readonly (string File, float W, float D, float H)[] StyrianKinds =
    {
        ("styrian_house.glb", 12f, 9f, 8f),
        ("styrian_barn.glb", 18f, 10f, 10f),
        ("hay_hut.glb", 5f, 4f, 4f),
    };

    private static void BuildAustria(Node3D root, TrackLayout l, List<Structure> structures)
    {
        if (!AustriaModels) { AddScenery(root, l, structures); return; }
        var rng = new SeededRandom(0xa_0717);
        var reach = SurfaceReach(l);
        var outline = l.Center.Select(c => new Vector2(c.X, c.Z)).ToArray();
        bool Inside(Vector3 p) => PointInPolygon(outline, new Vector2(p.X, p.Z));
        float Clearance(Vector3 p) => Mathf.Sqrt(l.DistanceSqToLine(p, 2)) - reach(p);
        bool NearStructure(Vector3 p, float r) => structures.Any(o => new Vector2(o.Position.X - p.X, o.Position.Z - p.Z).Length() < o.Size * 0.75f + r);
        _fp = new Footprints();
        foreach (var st in structures) _fp.Add(st);

        // The steel bull on the hillside inside the climb from Turn 1 to Remus, facing the track.
        AddBull(l, structures, Clearance);

        // Spielberg below the main straight (outside Turn 1), a hamlet beyond Schlossgold.
        AddStyrianVillage(l, structures, rng, OutsideOf(l, AustriaLandmarks.T1, 125f), 42f, Inside, Clearance);
        AddStyrianVillage(l, structures, rng, OutsideOf(l, AustriaLandmarks.T4, 115f), 26f, Inside, Clearance);

        var spruces = new List<Transform3D>();
        var farms = new List<(Vector3 Pos, Basis Basis, int Kind)>();
        var blocked = AddFields(root, l, rng, Inside, Clearance, NearStructure, StyrianFields(spruces, farms));
        for (int k = 0; k < spruces.Count; k++)
        {
            var o = spruces[k];
            o.Origin.Y = l.TerrainHeight(o.Origin.X, o.Origin.Z) - 0.05f;
            spruces[k] = o;
        }
        var larches = spruces.Where((_, i) => i % 3 == 0).ToList();
        AddMultiChunked(root, NatureKit + "tree_pineTallA.glb", 4.2f, spruces.Where((_, i) => i % 3 != 0).ToList(), 300);
        AddMultiChunked(root, NatureKit + "tree_pineDefaultB.glb", 4.0f, larches, 300);
        foreach (var (pos, basis, kind) in farms)
            PlaceStyrian(l, structures, pos, basis, kind, 10f);
        FlushSilverstone(root);
        AddScenery(root, l, structures, blocked);
    }

    private static bool PlaceStyrian(TrackLayout l, List<Structure> structures, Vector3 pos, Basis basis, int kind, float clear)
    {
        var (file, w, d, h) = StyrianKinds[kind];
        float hw = w * AustriaScale / 2 + 0.4f, hd = d * AustriaScale / 2 + 0.3f;
        if (!FitsAt(l, pos, basis, hw, hd, clear, land: false)) return false;
        var p = pos with { Y = GroundUnder(l, pos, basis, hw, hd) - 0.05f - 2f * AustriaScale };
        PropBatch(AustriaDir + file, AustriaScale, new Transform3D(basis, p));
        _fp.Add(pos, basis.X, hw, hd);
        structures.Add(new Structure(pos, 0, Mathf.Max(hw, hd) * 2, h * AustriaScale, false));
        return true;
    }

    /// <summary>The bull: on the inside of the long climb to Remus, set back on the slope and turned to the track.</summary>
    private static void AddBull(TrackLayout l, List<Structure> structures, Func<Vector3, float> clearance)
    {
        // Inside of the climb: the opposite side to the outside of Turn 1, a little up the straight.
        double at = AustriaLandmarks.T1 + (AustriaLandmarks.T3 - AustriaLandmarks.T1) * 0.35;
        int c = l.IndexOf(at);
        var outside = OutsideOf(l, at, 1f) - l.Center[c];
        for (float dist = 50f; dist <= 140f; dist += 10f)
        {
            var pos = l.Center[c] - outside.Normalized() * dist;
            if (clearance(pos) < 30f) continue;
            var face = (l.Center[c] - pos) with { Y = 0 };
            face = face.Normalized();
            // The model charges along -X: turn it to face across the track.
            var x = -face;
            var basis = new Basis(x, Vector3.Up, x.Cross(Vector3.Up)).Orthonormalized();
            const float scale = AustriaScale * 2.8f;
            float hw = 9f * scale, hd = 4f * scale;
            if (!FitsAt(l, pos, basis, hw, hd, 20f, land: false)) continue;
            var p = pos with { Y = GroundUnder(l, pos, basis, hw, hd) - 0.05f - 1.5f * scale };
            PropBatch(AustriaDir + "steel_bull.glb", scale, new Transform3D(basis, p));
            _fp.Add(pos, basis.X, hw, hd);
            structures.Add(new Structure(pos, 0, hw * 2, 10f * scale, false));
            return;
        }
    }

    /// <summary>A Styrian village: farmhouses along a few lanes, barns at the edge, gardens between.</summary>
    private static void AddStyrianVillage(TrackLayout l, List<Structure> structures, SeededRandom rng, Vector3 at, float radius,
        Func<Vector3, bool> inside, Func<Vector3, float> clearance)
    {
        float angle = (float)rng.Next() * Mathf.Pi;
        var ax = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
        var az = new Vector3(-ax.Z, 0, ax.X);
        const float block = 8.5f;
        for (float u = -radius; u <= radius; u += block)
        for (float v = -radius; v <= radius; v += block * 1.2f)
        {
            if (u * u + v * v > radius * radius * (0.55f + 0.45f * (float)rng.Next())) continue;
            if (rng.Next() < 0.35) continue;          // gardens, lanes, the square
            var pos = at + ax * (u + (float)(rng.Next() - 0.5) * 1.5f) + az * v;
            if (inside(pos) || clearance(pos) < 26f) continue;
            int kind = rng.Next() < 0.18 ? 1 : 0;
            var basis = rng.Next() < 0.5 ? new Basis(ax, Vector3.Up, az) : new Basis(-ax, Vector3.Up, -az);
            PlaceStyrian(l, structures, pos, basis, kind, 20f);
        }
    }
}
