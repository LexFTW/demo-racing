using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain.Track;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Circuit de Spa-Francorchamps dressing: the 2007 pit building on the infield of the start straight, and
/// the Ardennes around it: steep wooded slopes (see <see cref="TrackLayout"/>), dark spruce plantations in
/// rows, green pastures with stone farm buildings, the fans' campsites, and the villages of Francorchamps
/// (by La Source) and Stavelot (beyond the corner named after it), with whitewashed houses under slate
/// roofs. Models: tools/blender/make_spa.py (assets/props/spa).
/// </summary>
public static partial class TrackBuilder
{
    public const string SpaDir = PropsDir + "spa/";

    /// <summary>Real metres to world units for the Spa models.</summary>
    private const float SpaScale = 0.38f;

    private static readonly PitBuildingSpec SpaPits = new(SpaDir, SpaScale, 12f, 9f, 9f,
        "spa_pits_bay.glb", "spa_pits_end_a.glb", "spa_pits_end_b.glb", 15f);

    public static bool IsSpa(TrackDefinition def) => def.Id == "spa-circuit";

    private static bool SpaModels => ResourceLoader.Exists(SpaDir + "ardennes_house.glb");

    // Ardennes pasture in summer, a hay meadow, the odd ploughed plot.
    private static FieldStyle ArdennesFields(List<Transform3D> spruces, List<(Vector3 Pos, Basis Basis, bool Barn)> farms) => new(new[]
    {
        new Color("#5f8f45"), new Color("#6c9a4e"), new Color("#557f3d"), new Color("#7aa457"),
        new Color("#9aa85c"), new Color("#7d6a4c"),
    }, 0.16, 0.40, true, (corner, ax, az, cell, rng) =>
    {
        double roll = rng.Next();
        if (roll < 0.14)
        {
            // A farm at one side of the plot: a house, sometimes a barn.
            var pos = corner + ax * (cell * (0.25f + (float)rng.Next() * 0.5f)) + az * (cell * 0.22f);
            farms.Add((pos, new Basis(ax, Vector3.Up, az), rng.Next() < 0.45));
        }
        else if (roll < 0.42)
        {
            // Spruce plantation: dense rows of conifers, typical of the Ardennes.
            for (float u = 0.08f; u < 0.94f; u += 0.085f)
            for (float v = 0.08f; v < 0.94f; v += 0.085f)
            {
                var p = corner + ax * (cell * (u + (float)(rng.Next() - 0.5) * 0.02f)) + az * (cell * (v + (float)(rng.Next() - 0.5) * 0.02f));
                var b = Basis.Identity.Rotated(Vector3.Up, (float)rng.Next() * Mathf.Tau).Scaled(Vector3.One * (0.8f + (float)rng.Next() * 0.4f));
                spruces.Add(new Transform3D(b, p));
            }
        }
    });

    private static void BuildSpa(Node3D root, TrackLayout l, List<Structure> structures)
    {
        if (!SpaModels) { AddScenery(root, l, structures); return; }
        var rng = new SeededRandom(0x5_9a01);
        var reach = SurfaceReach(l);
        var outline = l.Center.Select(c => new Vector2(c.X, c.Z)).ToArray();
        bool Inside(Vector3 p) => PointInPolygon(outline, new Vector2(p.X, p.Z));
        float Clearance(Vector3 p) => Mathf.Sqrt(l.DistanceSqToLine(p, 2)) - reach(p);
        bool NearStructure(Vector3 p, float r) => structures.Any(o => new Vector2(o.Position.X - p.X, o.Position.Z - p.Z).Length() < o.Size * 0.75f + r);
        _fp = new Footprints();
        foreach (var st in structures) _fp.Add(st);

        // Francorchamps beyond La Source, Stavelot beyond the Stavelot corner (both outside the circuit).
        AddVillage(l, structures, rng, OutsideOf(l, SpaLandmarks.LaSource, 120f), 40f, Inside, Clearance);
        AddVillage(l, structures, rng, OutsideOf(l, SpaLandmarks.Stavelot, 120f), 34f, Inside, Clearance);

        var spruces = new List<Transform3D>();
        var farms = new List<(Vector3 Pos, Basis Basis, bool Barn)>();
        var blocked = AddFields(root, l, rng, Inside, Clearance, NearStructure, ArdennesFields(spruces, farms));
        for (int k = 0; k < spruces.Count; k++)
        {
            var o = spruces[k];
            o.Origin.Y = l.TerrainHeight(o.Origin.X, o.Origin.Z) - 0.05f;
            spruces[k] = o;
        }
        AddMultiChunked(root, NatureKit + "tree_pineTallA.glb", 4.2f, spruces, 300);
        foreach (var (pos, basis, barn) in farms)
        {
            string file = barn ? "ardennes_barn.glb" : "ardennes_house.glb";
            float hw = (barn ? 18f : 10f) * SpaScale / 2 + 0.4f, hd = (barn ? 9f : 8f) * SpaScale / 2 + 0.3f;
            if (!FitsAt(l, pos, basis, hw, hd, 10f, land: false)) continue;
            var p = pos with { Y = GroundUnder(l, pos, basis, hw, hd) - 0.05f - 2f * SpaScale };
            PropBatch(SpaDir + file, SpaScale, new Transform3D(basis, p));
            _fp.Add(pos, basis.X, hw, hd);
            structures.Add(new Structure(pos, 0, hw * 2, 7f * SpaScale, false));
        }
        FlushSilverstone(root);
        AddScenery(root, l, structures, blocked);
    }

    /// <summary>A point <paramref name="distance"/> units out from the outside of the bend at <paramref name="progress"/>.</summary>
    private static Vector3 OutsideOf(TrackLayout l, double progress, float distance)
    {
        int n = l.N, c = l.IndexOf(progress);
        double curv = 0;
        for (int d = -8; d <= 8; d++) curv += l.Def.Curvature[((c + d) % n + n) % n];
        float side = curv > 0 ? -1f : 1f;
        return l.Center[c] + l.Side[c] * (side * distance);
    }

    /// <summary>An Ardennes village: whitewashed houses with slate roofs along a few streets, a barn or two.</summary>
    private static void AddVillage(TrackLayout l, List<Structure> structures, SeededRandom rng, Vector3 at, float radius,
        Func<Vector3, bool> inside, Func<Vector3, float> clearance)
    {
        float angle = (float)rng.Next() * Mathf.Pi;
        var ax = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
        var az = new Vector3(-ax.Z, 0, ax.X);
        const float block = 7.5f;
        for (float u = -radius; u <= radius; u += block)
        for (float v = -radius; v <= radius; v += block * 1.2f)
        {
            if (u * u + v * v > radius * radius * (0.55f + 0.45f * (float)rng.Next())) continue;
            if (rng.Next() < 0.35) continue;          // gardens, streets, the church square
            var pos = at + ax * (u + (float)(rng.Next() - 0.5) * 1.5f) + az * v;
            if (inside(pos) || clearance(pos) < 26f) continue;
            bool barn = rng.Next() < 0.15;
            var basis = rng.Next() < 0.5 ? new Basis(ax, Vector3.Up, az) : new Basis(-ax, Vector3.Up, -az);
            float hw = (barn ? 18f : 10f) * SpaScale / 2, hd = (barn ? 9f : 8f) * SpaScale / 2;
            if (!FitsAt(l, pos, basis, hw, hd, 20f, land: false)) continue;
            var p = pos with { Y = GroundUnder(l, pos, basis, hw, hd) - 0.05f - 2f * SpaScale };
            PropBatch(SpaDir + (barn ? "ardennes_barn.glb" : "ardennes_house.glb"), SpaScale, new Transform3D(basis, p));
            _fp.Add(pos, basis.X, hw, hd);
            structures.Add(new Structure(pos, 0, Mathf.Max(hw, hd) * 2, 7f * SpaScale, false));
        }
    }
}
