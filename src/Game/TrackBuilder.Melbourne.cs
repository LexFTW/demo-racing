using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain.Track;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Albert Park dressing: the pit building on the lake side of the start straight (white garages, a glazed
/// hospitality floor behind blue-grey fins, a canopy over the pit lane), Albert Park Lake filling the infield
/// (see <see cref="TrackLayout.HasLake"/>) with rowing boathouses on its shore, parkland of eucalyptus and
/// lawns, the Canary palms of Lakeside Drive, the Victorian terraces of Middle Park and Albert Park outside
/// the circuit, and the towers of the CBD and Southbank on the skyline to the north.
/// Models: tools/blender/make_melbourne.py (assets/props/melbourne).
/// </summary>
public static partial class TrackBuilder
{
    public const string MelbourneDir = PropsDir + "melbourne/";

    /// <summary>Real metres to world units for the Albert Park models.</summary>
    private const float MelbourneScale = 0.38f;

    private static readonly PitBuildingSpec MelbournePits = new(MelbourneDir, MelbourneScale, 12f, 9f, 9f,
        "melbourne_pits_bay.glb", "melbourne_pits_end_a.glb", "melbourne_pits_end_b.glb", 15f) { DoorM = 4.1f, LedgeM = 1.3f, EaveM = 14.8f, EaveHeightM = 11.35f };

    public static bool IsMelbourne(TrackDefinition def) => def.Id == "melbourne-circuit";

    private static bool MelbourneModels => ResourceLoader.Exists(MelbourneDir + "gum_tree.glb");

    private static void BuildMelbourne(Node3D root, TrackLayout l, List<Structure> structures)
    {
        // Albert Park Lake is shallow and grey-green, not the sea's blue.
        if (l.HasWater) AddWater(root, l, new Color(0.16f, 0.27f, 0.27f), new Color(0.33f, 0.43f, 0.40f));
        if (!MelbourneModels) { AddScenery(root, l, structures); return; }
        var rng = new SeededRandom(0x3e_1b0e);
        var reach = SurfaceReach(l);
        var outline = l.Center.Select(c => new Vector2(c.X, c.Z)).ToArray();
        bool Inside(Vector3 p) => PointInPolygon(outline, new Vector2(p.X, p.Z));
        float Clearance(Vector3 p) => Mathf.Sqrt(l.DistanceSqToLine(p, 2)) - reach(p);
        bool Wet(Vector3 p, float margin) => l.WaterDistance(p.X, p.Z) > -margin;
        _fp = new Footprints();
        foreach (var st in structures) _fp.Add(st);

        AddMelbourneSkyline(l, structures, rng);
        AddTerraces(l, structures, rng, Inside, Clearance);
        AddStKildaRoad(l, structures, rng, Inside, Clearance);
        AddBoathouses(l, structures);

        // Parkland: eucalyptus in loose groves on the lawns, on both sides of the road and round the lake;
        // the Canary palms in a line along Lakeside Drive.
        var gums = new List<Transform3D>();
        var palms = new List<Transform3D>();
        float span = Mathf.Max(l.Size.X, l.Size.Z);
        for (int k = 0; k < 2600 && gums.Count < 700; k++)
        {
            var p = l.Min + new Vector3((float)rng.Next() * l.Size.X, 0, (float)rng.Next() * l.Size.Z) * 1.25f - new Vector3(l.Size.X, 0, l.Size.Z) * 0.125f;
            float clear = Clearance(p);
            if (clear < 4.5f || Wet(p, 2.5f) || NearAny(structures, p, 2f) || _fp.Overlaps(p, Vector3.Right, 1.2f, 1.2f)) continue;
            // Groves: denser near the circuit, thinning out towards the houses.
            if (!Inside(p) && clear > 40f && rng.Next() < 0.75) continue;
            var b = Basis.Identity.Rotated(Vector3.Up, (float)rng.Next() * Mathf.Tau).Scaled(Vector3.One * (0.8f + (float)rng.Next() * 0.5f));
            gums.Add(new Transform3D(b, p with { Y = l.TerrainHeight(p.X, p.Z) - 0.1f }));
            // A few more around it: groves, not a scatter.
            for (int g = 0; g < 2; g++)
            {
                var q = p + new Vector3((float)(rng.Next() - 0.5) * 9f, 0, (float)(rng.Next() - 0.5) * 9f);
                if (Clearance(q) < 4.5f || Wet(q, 2.5f) || NearAny(structures, q, 2f) || _fp.Overlaps(q, Vector3.Right, 1.2f, 1.2f)) continue;
                var bq = Basis.Identity.Rotated(Vector3.Up, (float)rng.Next() * Mathf.Tau).Scaled(Vector3.One * (0.75f + (float)rng.Next() * 0.5f));
                gums.Add(new Transform3D(bq, q with { Y = l.TerrainHeight(q.X, q.Z) - 0.1f }));
            }
        }
        // The island: a clump of trees.
        if (l.Island is { } isle)
            for (int k = 0; k < 14; k++)
            {
                float ang = k * 2.4f, rad = 1.2f + (k % 5) * 1.1f;
                var q = isle + new Vector3(Mathf.Cos(ang) * rad, 0, Mathf.Sin(ang) * rad);
                if (Wet(q, 0.8f)) continue;
                var bq = Basis.Identity.Rotated(Vector3.Up, ang).Scaled(Vector3.One * (0.8f + (k % 3) * 0.15f));
                gums.Add(new Transform3D(bq, q with { Y = l.TerrainHeight(q.X, q.Z) - 0.1f }));
            }
        int a = l.IndexOf(MelbourneLandmarks.T8Exit), count = (int)(RaceMath.ForwardProgressDistance(MelbourneLandmarks.T8Exit, MelbourneLandmarks.T11) * l.N);
        float lastArc = -100;
        for (int k = 0; k < count; k++)
        {
            int i = (a + k) % l.N;
            if (l.ArcAt(i) - lastArc < 4.2f && l.ArcAt(i) > lastArc) continue;
            lastArc = l.ArcAt(i);
            foreach (float side in new[] { -1f, 1f })
            {
                var p = l.Center[i] + l.Side[i] * (side * (reach(l.Center[i]) + 3.0f));
                if (Clearance(p) < 2.2f || Wet(p, 1.5f) || NearAny(structures, p, 1.5f)) continue;
                var b = Basis.Identity.Rotated(Vector3.Up, (float)rng.Next() * Mathf.Tau).Scaled(Vector3.One * (0.9f + (float)rng.Next() * 0.2f));
                palms.Add(new Transform3D(b, p with { Y = l.TerrainHeight(p.X, p.Z) - 0.1f }));
            }
        }
        AddMultiChunked(root, MelbourneDir + "gum_tree.glb", MelbourneScale * 1.15f, gums, 300);
        AddMultiChunked(root, MelbourneDir + "canary_palm.glb", MelbourneScale, palms, 200);
        FlushSilverstone(root);
        AddScenery(root, l, structures, p => Wet(p, 1.5f));
    }

    private static bool NearAny(List<Structure> structures, Vector3 p, float r) =>
        structures.Any(o => new Vector2(o.Position.X - p.X, o.Position.Z - p.Z).Length() < o.Size * 0.6f + r);

    /// <summary>The CBD and Southbank towers to the north, beyond the end of the park (canvas y runs south).</summary>
    private static void AddMelbourneSkyline(TrackLayout l, List<Structure> structures, SeededRandom rng)
    {
        const float scale = MelbourneScale * 0.8f;
        string[] towers = { "cbd_tower_a.glb", "cbd_tower_b.glb", "cbd_tower_c.glb", "cbd_tower_d.glb" };
        var centre = new Vector3((l.Min.X + l.Max.X) / 2 + l.Size.X * 0.15f, 0, l.Min.Z - 150f);
        var placed = new List<Vector3>();
        for (int k = 0; k < 90 && placed.Count < 26; k++)
        {
            var p = centre + new Vector3((float)(rng.Next() - 0.5) * 170f, 0, (float)(rng.Next() - 0.5) * 70f);
            if (placed.Any(q => q.DistanceTo(p) < 13f)) continue;
            placed.Add(p);
            bool eureka = placed.Count == 1;
            string file = eureka ? "eureka_tower.glb" : towers[(int)(rng.Next() * towers.Length)];
            if (eureka) p = centre + new Vector3(-20f, 0, 34f);   // Southbank, the side nearest the park
            var basis = Basis.Identity.Rotated(Vector3.Up, (float)(rng.Next() - 0.5) * 0.4f).Scaled(Vector3.One * (eureka ? 1f : 0.7f + (float)rng.Next() * 0.5f));
            var at = p with { Y = l.TerrainHeight(p.X, p.Z) - 2f * scale };
            PropBatch(MelbourneDir + file, scale, new Transform3D(basis, at));
            structures.Add(new Structure(p, 0, 12f, 60f, false));
        }
    }

    /// <summary>
    /// The east side of the park (St Kilda Road and Queens Road): a wall of mid-rise apartment and office
    /// blocks beyond the trees, in white, grey and glass.
    /// </summary>
    private static void AddStKildaRoad(TrackLayout l, List<Structure> structures, SeededRandom rng, Func<Vector3, bool> inside, Func<Vector3, float> clearance)
    {
        const float scale = MelbourneScale * 0.45f;
        string[] blocks = { "cbd_tower_b.glb", "cbd_tower_d.glb", "cbd_tower_a.glb" };
        for (float z = l.Min.Z - 20f; z <= l.Max.Z + 10f; z += 13f)
        {
            // From the east edge of the circuit at this latitude, a little beyond the park's edge.
            float east = l.Center.Where(c => Mathf.Abs(c.Z - z) < 12f).Select(c => c.X).DefaultIfEmpty(l.Max.X).Max();
            for (int row = 0; row < 2; row++)
            {
                var pos = new Vector3(east + 46f + row * 15f + (float)(rng.Next() - 0.5) * 5f, 0, z + (float)(rng.Next() - 0.5) * 5f);
                if (inside(pos) || clearance(pos) < 30f || rng.Next() < 0.25) continue;
                if (structures.Any(o => new Vector2(o.Position.X - pos.X, o.Position.Z - pos.Z).Length() < o.Size * 0.6f + 6f)) continue;
                var basis = Basis.Identity.Rotated(Vector3.Up, (float)(rng.Next() - 0.5) * 0.2f).Scaled(new Vector3(1, 0.35f + (float)rng.Next() * 0.45f, 1));
                PropBatch(MelbourneDir + blocks[(int)(rng.Next() * blocks.Length)], scale, new Transform3D(basis, pos with { Y = l.TerrainHeight(pos.X, pos.Z) - 1f }));
                _fp.Add(pos, Vector3.Right, 8f, 8f);
                structures.Add(new Structure(pos, 0, 16f, 30f, false));
            }
        }
    }

    /// <summary>Middle Park and Albert Park: streets of Victorian terraces round the outside of the circuit, set back across the road from the park.</summary>
    private static void AddTerraces(TrackLayout l, List<Structure> structures, SeededRandom rng, Func<Vector3, bool> inside, Func<Vector3, float> clearance)
    {
        const float scale = MelbourneScale;
        float rowW = 24f * scale, rowD = 16f * scale;
        // A street grid aligned with the start straight (as the real one is with Albert Road).
        int s0 = l.IndexOf(0.98);
        var ax = (l.Center[(s0 + 4) % l.N] - l.Center[s0]).FlatY().Normalized();
        var az = new Vector3(-ax.Z, 0, ax.X);
        var mid = l.MidPoint with { Y = 0 };
        float extent = Mathf.Max(l.Size.X, l.Size.Z) * 0.85f;
        int column = 0;
        for (float u = -extent; u <= extent; u += rowW + 1.5f)
        {
            // A cross street every few rows.
            if (++column % 4 == 0) continue;
            for (float v = -extent; v <= extent; v += rowD * 2 + 9f)
            foreach (float flip in new[] { 1f, -1f })
            {
                var pos = mid + ax * u + az * (v + flip * (rowD / 2 + 3.5f));
                if (inside(pos)) continue;
                // Houses to the west and south (Middle Park, Albert Park); St Kilda Road's blocks to the east.
                if (pos.X > mid.X + l.Size.X * 0.15f) continue;
                float c = clearance(pos);
                if (c < 32f || c > 80f || rng.Next() < 0.2) continue;
                var basis = flip > 0 ? new Basis(ax, Vector3.Up, az) : new Basis(-ax, Vector3.Up, -az);
                float hw = rowW / 2, hd = rowD / 2 + 0.6f;
                if (!FitsAt(l, pos, basis, hw, hd, 20f)) continue;
                var p = pos with { Y = GroundUnder(l, pos, basis, hw, hd) - 0.05f - 2f * scale };
                PropBatch(MelbourneDir + "terrace_row.glb", scale, new Transform3D(basis, p));
                _fp.Add(pos, basis.X, hw, hd);
                structures.Add(new Structure(pos, 0, rowW, 8f * scale, false));
            }
        }
    }

    /// <summary>Two rowing clubs on the lake shore, their jetties out over the water.</summary>
    private static void AddBoathouses(TrackLayout l, List<Structure> structures)
    {
        if (!l.HasLake) return;
        const float scale = MelbourneScale;
        float hw = 8.5f * scale, hd = 5f * scale;
        int placed = 0;
        foreach (double at in new[] { MelbourneLandmarks.T5, MelbourneLandmarks.T12 })
        {
            int c = l.IndexOf(at);
            // Walk from the road towards the lake until the shore.
            var inward = InwardSide(l, c);
            for (float d = 12f; d < 90f && placed < 2; d += 1f)
            {
                var p = l.Center[c] + inward * d;
                if (l.WaterDistance(p.X, p.Z) < -3.5f) continue;
                var pos = l.Center[c] + inward * (d - 2.5f);
                var z = inward;                                    // the jetty (+Z in the model) towards the water
                var basis = new Basis(Vector3.Up.Cross(z).Normalized(), Vector3.Up, z);
                if (!FitsAt(l, pos, basis, hw, hd, 12f)) break;
                var y = GroundUnder(l, pos, basis, hw, hd) - 0.05f - 2f * scale;
                PropBatch(MelbourneDir + "boathouse.glb", scale, new Transform3D(basis, pos with { Y = y }));
                _fp.Add(pos, basis.X, hw, hd);
                structures.Add(new Structure(pos, 0, hw * 2, 8f * scale, false));
                placed++;
                break;
            }
        }
    }

    /// <summary>The side of the road towards the inside of the circuit at sample <paramref name="i"/>.</summary>
    private static Vector3 InwardSide(TrackLayout l, int i)
    {
        var outline = l.Center.Select(c => new Vector2(c.X, c.Z)).ToArray();
        var probe = l.Center[i] + l.Side[i] * 12f;
        return PointInPolygon(outline, new Vector2(probe.X, probe.Z)) ? l.Side[i] : -l.Side[i];
    }
}
