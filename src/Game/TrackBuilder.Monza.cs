using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain.Track;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Monza's dressing: the pit building with the round podium out over the pit lane, the north curve of the 1955 high-speed
/// ring (the Sopraelevata), a bowl of old concrete that crosses over the track at the Serraglio, and the woods of the
/// Parco di Monza right up to the fences, with a few of the park's farmhouses. Models: tools/blender/make_monza.py
/// (assets/props/monza).
/// </summary>
public static partial class TrackBuilder
{
    public const string MonzaDir = PropsDir + "monza/";

    /// <summary>Real metres to world units for the Monza models.</summary>
    private const float MonzaScale = 0.38f;

    private static readonly PitBuildingSpec MonzaPits = new(MonzaDir, MonzaScale, 12f, 9f, 9f,
        "monza_pits_bay.glb", "monza_pits_end_a.glb", "monza_pits_end_b.glb", 11f) { LedgeM = 0.6f, EaveM = 12.1f, EaveHeightM = 10.55f };

    public static bool IsMonza(TrackDefinition def) => def.Id == "monza-circuit";

    private static void BuildMonza(Node3D root, TrackLayout l, List<Structure> structures)
    {
        if (!ResourceLoader.Exists(MonzaDir + "park_oak.glb")) { AddScenery(root, l, structures); return; }
        var rng = new SeededRandom(0x3027_1922);
        var reach = SurfaceReach(l);
        float Clearance(Vector3 p) => Mathf.Sqrt(l.DistanceSqToLine(p, 2)) - reach(p);
        _fp = new Footprints();
        foreach (var st in structures) _fp.Add(st);

        AddMonzaPodium(l);
        AddOldBanking(root, l, structures);
        AddFarmhouses(l, structures, rng, Clearance);

        // The park: woods everywhere but round the pits, denser away from the track, each kind in its own groves.
        string[] kinds = { "park_oak.glb", "park_lime.glb", "park_hornbeam.glb" };
        var trees = kinds.Select(_ => new List<Transform3D>()).ToArray();
        int planted = 0;
        for (int k = 0; k < 9000 && planted < 1500; k++)
        {
            var p = l.Min + new Vector3((float)rng.Next() * l.Size.X, 0, (float)rng.Next() * l.Size.Z) * 1.5f - new Vector3(l.Size.X, 0, l.Size.Z) * 0.25f;
            float clear = Clearance(p);
            if (clear < 5f || clear < 13f && rng.Next() < 0.45) continue;
            // A few clearings.
            if (Mathf.Sin(p.X * 0.071f + 1.3f) * Mathf.Cos(p.Z * 0.063f) > 0.62f) continue;
            if (NearAny(structures, p, 2.4f) || _fp.Overlaps(p, Vector3.Right, 1.5f, 1.5f)) continue;
            double grove = 0.5 + 0.5 * Math.Sin(p.X * 0.043 + p.Z * 0.031) + (rng.Next() - 0.5) * 0.9;
            int kind = grove > 0.72 ? 1 : grove > 0.2 ? 0 : 2;
            var b = Basis.Identity.Rotated(Vector3.Up, (float)rng.Next() * Mathf.Tau).Scaled(Vector3.One * (0.8f + (float)rng.Next() * 0.4f));
            trees[kind].Add(new Transform3D(b, p with { Y = l.TerrainHeight(p.X, p.Z) - 0.08f }));
            _fp.Add(p, Vector3.Right, 0.55f, 0.55f);
            planted++;
        }
        for (int k = 0; k < kinds.Length; k++) AddMultiChunked(root, MonzaDir + kinds[k], MonzaScale, trees[k], 160);
        FlushSilverstone(root);
        AddScenery(root, l, structures);
    }

    /// <summary>The podium: by the start line, between two garage doors, its walkway from the terrace above them.</summary>
    private static void AddMonzaPodium(TrackLayout l)
    {
        if (PitDoors.Count < 4) return;
        int k = Enumerable.Range(0, PitDoors.Count - 1).OrderBy(i => PitDoors[i].Foot.DistanceTo(l.Center[0])).First();
        var (a, b) = (PitDoors[k], PitDoors[k + 1]);
        var foot = (a.Foot + b.Foot) / 2 + a.Facing * (0.75f * MonzaScale);
        PropBatch(MonzaDir + "monza_podium.glb", MonzaScale, Anchored(MonzaDir + "monza_podium.glb", Facing(a.Facing), foot, MonzaScale));
    }

    /// <summary>
    /// The north curve of the old ring: a half circle of 320 m radius where it really is, laid as a strip of concrete that
    /// climbs steeper towards its outer edge. It stands on solid ground except where it goes over the track, on a bridge.
    /// </summary>
    private static void AddOldBanking(Node3D root, TrackLayout l, List<Structure> structures)
    {
        // From the survey's metres (tools/monza: x east, z south, about the circuit's centre) to the world.
        const float metre = 0.13f, radius = 320 * metre, half = 2.3f, rise = 3.3f, over = 4.7f, lip = 0.3f;
        var lesmo = l.Center[l.IndexOf(MonzaLandmarks.T6)];
        var centre = new Vector3(lesmo.X + (-20f - 751f) * metre, 0, lesmo.Z + (-100f + 864f) * metre);
        const float from = 214, to = 366, step = 1.5f;
        int n = Mathf.CeilToInt((to - from) / step);
        Vector3 At(int k, float r)
        {
            float t = Mathf.DegToRad(from + (to - from) * k / n);
            return centre + new Vector3(Mathf.Cos(t), 0, Mathf.Sin(t)) * r;
        }
        // Where it crosses the track, and how high it has to be there.
        int cross = Enumerable.Range(0, n + 1).Where(k => At(k, radius).X > centre.X).OrderBy(k => l.DistanceSqToLine(At(k, radius), 1)).First();
        float road = l.Center[Enumerable.Range(0, l.N).OrderBy(i => (l.Center[i] - At(cross, radius)).FlatY().LengthSquared()).First()].Y;
        float span = Mathf.DegToRad((to - from) / n) * radius;
        var floor = new float[n + 1];
        for (int k = 0; k <= n; k++)
        {
            var p = At(k, radius);
            float ground = Mathf.Max(l.TerrainHeight(p.X, p.Z), Mathf.Max(l.TerrainHeight(At(k, radius - half).X, At(k, radius - half).Z), l.TerrainHeight(At(k, radius + half).X, At(k, radius + half).Z)));
            float away = Mathf.Abs(k - cross) * span;
            floor[k] = Mathf.Max(ground, Mathf.Lerp(ground, road + over, Mathf.SmoothStep(0, 1, Mathf.Clamp(1 - (away - 9f) / 24f, 0, 1))));
        }
        const int across = 6;
        Vector3 Deck(int k, float u) => At(k, radius - half + 2 * half * u) with { Y = floor[k] + 0.12f + rise * Mathf.Pow(u, 1.8f) };
        float clear = RoadUnit(l) * 0.5f + 1.9f;
        bool OverRoad(Vector3 p) => l.DistanceSqToLine(p, 1) < clear * clear;

        var surface = new SurfaceTool(); surface.Begin(Mesh.PrimitiveType.Triangles);
        var walls = new SurfaceTool(); walls.Begin(Mesh.PrimitiveType.Triangles);
        var trim = new SurfaceTool(); trim.Begin(Mesh.PrimitiveType.Triangles);
        void Quad(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 facing)
        {
            var nrm = (b - a).Cross(c - a).Normalized();
            if (nrm.Dot(facing) < 0) nrm = -nrm;
            bool turned = (b - a).Cross(c - a).Dot(facing) > 0;                   // clockwise seen from its front
            foreach (var v in turned ? new[] { a, c, b, a, d, c } : new[] { a, b, c, a, c, d }) { st.SetNormal(nrm); st.AddVertex(v); }
        }
        void Block(Vector3 mid, Vector3 along, float hl, float hw, float y0, float y1)
        {
            var side = along.Cross(Vector3.Up).Normalized();
            Vector3 P(float a, float b, float y) => (mid + along * (a * hl) + side * (b * hw)) with { Y = y };
            Quad(trim, P(-1, -1, y0), P(1, -1, y0), P(1, -1, y1), P(-1, -1, y1), -side);
            Quad(trim, P(-1, 1, y0), P(1, 1, y0), P(1, 1, y1), P(-1, 1, y1), side);
            Quad(trim, P(-1, -1, y0), P(-1, 1, y0), P(-1, 1, y1), P(-1, -1, y1), -along);
            Quad(trim, P(1, -1, y0), P(1, 1, y0), P(1, 1, y1), P(1, -1, y1), along);
        }
        Vector3 Out(int k) => (At(k, radius) - centre).FlatY().Normalized();
        Vector3 Coping(int k) => Deck(k, 1) + Out(k) * 0.18f + Vector3.Up * lip;
        float Ground(Vector3 p) => l.TerrainHeight(p.X, p.Z) - 0.6f;
        // Open wherever any of the width is over the road, one step more on each side.
        var spans = Enumerable.Range(0, n + 1).Select(k => Enumerable.Range(0, 5).Any(q => OverRoad(Deck(k, q / 4f)))).ToArray();
        bool Open(int k) => k >= 0 && k < n && (spans[k] || spans[k + 1]);
        for (int k = 0; k < n; k++)
        {
            var outwards = Out(k);
            for (int q = 0; q < across; q++)
                Quad(surface, Deck(k, (float)q / across), Deck(k, (q + 1f) / across), Deck(k + 1, (q + 1f) / across), Deck(k + 1, (float)q / across), Vector3.Up);
            // The parapet along the top.
            var (ta, tb) = (Deck(k, 1), Deck(k + 1, 1));
            var up = Vector3.Up * lip;
            Quad(walls, ta, tb, tb + up, ta + up, -outwards);
            Quad(trim, Coping(k), Coping(k + 1), tb + up, ta + up, Vector3.Up);
            // Each side: down to the ground, or over the road only as deep as the bridge.
            bool open = Open(k);
            foreach (float side in new[] { -1f, 1f })
            {
                var (a, b) = side < 0 ? (Deck(k, 0), Deck(k + 1, 0)) : (Coping(k), Coping(k + 1));
                Quad(walls, a, b, b with { Y = open ? floor[k + 1] - 0.5f : Ground(b) }, a with { Y = open ? floor[k] - 0.5f : Ground(a) }, outwards * side);
                // A pale beam along the edge of the deck, and along the bottom of the bridge.
                var off = outwards * (side * 0.05f);
                Quad(trim, a + off, b + off, b + off + Vector3.Down * 0.45f, a + off + Vector3.Down * 0.45f, outwards * side);
                if (open && side > 0) Quad(trim, (a + off) with { Y = floor[k] - 0.05f }, (b + off) with { Y = floor[k + 1] - 0.05f }, (b + off) with { Y = floor[k + 1] - 0.5f }, (a + off) with { Y = floor[k] - 0.5f }, outwards);
            }
            var along = (At(k + 1, radius) - At(k, radius)).FlatY().Normalized();
            if (open)
                Quad(walls, Deck(k, 0) with { Y = floor[k] - 0.5f }, Deck(k + 1, 0) with { Y = floor[k + 1] - 0.5f }, Coping(k + 1) with { Y = floor[k + 1] - 0.5f }, Coping(k) with { Y = floor[k] - 0.5f }, Vector3.Down);
            // The abutments, facing the road.
            foreach (int e in new[] { k, k + 1 })
                if (!open && Open(e == k ? k - 1 : k + 1))
                {
                    var (a, b) = (Deck(e, 0), Coping(e));
                    Quad(walls, a with { Y = floor[e] - 0.5f }, b with { Y = floor[e] - 0.5f }, b with { Y = Ground(b) }, a with { Y = Ground(a) }, e == k ? -along : along);
                }
            // Concrete buttresses up the back and pilasters on the inside where it stands tall.
            if (open || k % 3 != 1) continue;
            var back = At(k, radius + half + 0.45f);
            Block(back, along, 0.28f, 0.34f, Ground(back), Deck(k, 1).Y + 0.1f);
            var front = At(k, radius - half - 0.1f);
            if (floor[k] - Ground(front) > 1.2f) Block(front, along, 0.28f, 0.16f, Ground(front), Deck(k, 0).Y - 0.25f);
        }
        // Closed at both ends.
        foreach (int k in new[] { 0, n })
            for (int q = 0; q < across; q++)
            {
                var (a, b) = (Deck(k, (float)q / across), Deck(k, (q + 1f) / across));
                Quad(walls, a, b, b with { Y = Ground(b) }, a with { Y = Ground(a) }, (k == 0 ? -1 : 1) * (At(1, radius) - At(0, radius)).Rotated(Vector3.Up, k == 0 ? 0 : -Mathf.DegToRad(to - from)));
            }
        surface.SetMaterial(new StandardMaterial3D { ResourceName = "OldConcrete", AlbedoColor = new Color("#c2bdb0"), Roughness = 0.95f });
        walls.SetMaterial(new StandardMaterial3D { ResourceName = "OldConcreteWall", AlbedoColor = new Color("#938d80"), Roughness = 0.95f });
        trim.SetMaterial(new StandardMaterial3D { ResourceName = "OldConcreteTrim", AlbedoColor = new Color("#ded9cc"), Roughness = 0.95f });
        var mesh = surface.Commit();
        walls.Commit(mesh);
        trim.Commit(mesh);
        root.AddChild(new MeshInstance3D { Name = "Sopraelevata", Mesh = mesh });
        for (int k = 0; k <= n; k += 2)
        {
            var p = At(k, radius);
            bool near = l.DistanceSqToLine(p, 1) < 11f * 11f;
            // Over the road it is a roof, not a wall: it doesn't keep the cameras away.
            structures.Add(new Structure(p with { Y = floor[k] }, 0, 6.2f, near ? 1f : rise + 1f, false));
        }
    }

    /// <summary>Farmhouses in the clearings of the park.</summary>
    private static void AddFarmhouses(TrackLayout l, List<Structure> structures, SeededRandom rng, Func<Vector3, float> clearance)
    {
        float hw = 16.5f * MonzaScale, hd = 6f * MonzaScale;
        int placed = 0;
        for (int k = 0; k < 600 && placed < 5; k++)
        {
            var p = l.Min + new Vector3((float)rng.Next() * l.Size.X, 0, (float)rng.Next() * l.Size.Z) * 1.3f - new Vector3(l.Size.X, 0, l.Size.Z) * 0.15f;
            float c = clearance(p);
            if (c < 14f || c > 45f || NearAny(structures, p, 12f) || structures.Any(o => o.Height > 8f && o.Position.DistanceTo(p) < 50f)) continue;
            var basis = Facing(l.Center[Enumerable.Range(0, l.N / 4).Select(i => i * 4).OrderBy(i => l.Center[i].DistanceSquaredTo(p)).First()] - p);
            if (!FitsAt(l, p, basis, hw, hd, 9f)) continue;
            float y = GroundUnder(l, p, basis, hw, hd) - 0.05f - 2f * MonzaScale;
            PropBatch(MonzaDir + "cascina.glb", MonzaScale, new Transform3D(basis, p with { Y = y }));
            _fp.Add(p, basis.X, hw, hd + 1);
            structures.Add(new Structure(p, 0, hw * 2, 9f * MonzaScale, false));
            placed++;
        }
    }
}
