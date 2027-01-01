using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain.Track;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Qiddiya's dressing: the Blade (Turn 1 on a deck 70 m up, cantilevered over a square with malls round it, with its
/// terrace and its ribbon of light), the pit building, the glass-bottomed pool over the track, a rollercoaster running beside the back straight and
/// the Tuwaiq cliffs (TrackLayout.Escarpment). Models: tools/blender/make_qiddiya.py (assets/props/qiddiya).
/// </summary>
public static partial class TrackBuilder
{
    public const string QiddiyaDir = PropsDir + "qiddiya/";

    /// <summary>Real metres to world units for the Qiddiya models.</summary>
    private const float QiddiyaScale = 0.38f;

    private static readonly PitBuildingSpec QiddiyaPits = new(QiddiyaDir, QiddiyaScale, 12f, 9f, 9f,
        "qiddiya_pits_bay.glb", "qiddiya_pits_end_a.glb", "qiddiya_pits_end_b.glb", 12f) { LedgeM = 0.62f, EaveM = 12.5f, EaveHeightM = 10.9f };

    public static bool IsQiddiya(TrackDefinition def) => def.Id == "qiddiya-circuit";

    /// <summary>The strip beside the asphalt of a road piece: grass, or sand in the desert.</summary>
    private static bool IsVerge(Surface s) => s.Material?.ResourceName is "grass" or "sand";

    private static Material? _deckMaterial;
    private static Material DeckMaterial() => _deckMaterial ??= new StandardMaterial3D { ResourceName = "BladeDeck", AlbedoColor = new Color("#5d616b"), Roughness = 0.85f };

    private static void BuildQiddiya(Node3D root, TrackLayout l, List<Structure> structures)
    {
        _fp = new Footprints();
        foreach (var st in structures) _fp.Add(st);
        AddBlade(root, l, structures);
        AddBladePlaza(root, l, structures);
        AddSkyPool(l, structures);
        AddCoaster(root, l, structures);
        FlushSilverstone(root);
        AddScenery(root, l, structures);
    }

    // ---------- The Blade ----------

    /// <summary>
    /// A cross-section of the deck: its edges at road level, its middle, how far the ground is below and whether its
    /// inner edge runs into the other arm's.
    /// </summary>
    private sealed record BladeRib(Vector3 Left, Vector3 Right, Vector3 Centre, float Drop, bool Joined);

    /// <summary>
    /// The deck's cross-sections, station by station, a little into the ramps at both ends. Each side goes out to just
    /// beyond the barrier, but inside the hairpin only as far as the line half-way to the other arm: near the tip the two
    /// arms are one deck.
    /// </summary>
    private static List<BladeRib> BladeRibs(TrackLayout l)
    {
        int m = l.Stations, first = -1, count = 0;
        for (int k = 0; k < m; k++)
            if (l.Aloft(k / TrackLayout.Sub)) { if (first < 0) first = k; count = k - first + 1; }
        const int into = 3;
        float outer = BladeOutside(l);
        var stations = Enumerable.Range(first - into, count + 2 * into).ToList();
        var line = stations.Select(k => l.StationAt(k)).ToList();
        var walls = new[] { WallDistances(l, -1f), WallDistances(l, 1f) };
        (Vector3 At, bool Joined) Edge(int at, float side)
        {
            var (c, across) = line[at];
            // Round the top the outside goes on beyond the barrier: a terrace for spectators.
            float up = Mathf.SmoothStep(0, 1, Mathf.Clamp((c.Y - l.TerrainHeight(c.X, c.Z) - 6f) / 4.2f, 0, 1));
            float reach = walls[side < 0 ? 0 : 1][Mathf.PosMod(stations[at], m)] + 0.8f + (side == outer ? up * TerraceWidth : 0), full = reach;
            for (; reach > 0.3f; reach -= 0.1f)
            {
                var p = c + across * (side * reach);
                float own = (p - c).FlatY().LengthSquared();
                if (!line.Any(o => (o.Centre - p).FlatY().LengthSquared() < own - 0.05f)) break;
            }
            bool joined = reach < full - 0.01f;
            // Joined arms overlap a little, so no light shows between them.
            return (c + across * (side * (joined ? reach + 0.25f : reach)) + Vector3.Down * 0.13f, joined);
        }
        return stations.Select((_, at) => new BladeRib(Edge(at, -1).At, Edge(at, 1).At, line[at].Centre, line[at].Centre.Y - l.TerrainHeight(line[at].Centre.X, line[at].Centre.Z), Edge(at, -1).Joined || Edge(at, 1).Joined)).ToList();
    }

    /// <summary>How far the terrace round the top of the Blade goes beyond the barrier's own strip.</summary>
    private const float TerraceWidth = 4.2f;

    /// <summary>How deep the ribbon round the edge is: a parapet at the foot of the ramps, a blade at the tip.</summary>
    private static float RibbonDepth(float drop) => Mathf.Lerp(0.5f, 2.6f, Mathf.SmoothStep(0, 1, Mathf.Clamp((drop - 1f) / 9f, 0, 1)));

    /// <summary>The arm's outer side: the one away from the inside of the hairpin.</summary>
    private static float BladeOutside(TrackLayout l) => l.OutsideSign(QiddiyaLandmarks.T1);

    private static void AddBlade(Node3D root, TrackLayout l, List<Structure> structures)
    {
        var ribs = BladeRibs(l);
        var concrete = new SurfaceTool(); concrete.Begin(Mesh.PrimitiveType.Triangles);
        var dark = new SurfaceTool(); dark.Begin(Mesh.PrimitiveType.Triangles);
        var pale = new SurfaceTool(); pale.Begin(Mesh.PrimitiveType.Triangles);
        void Tri(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 facing)
        {
            var nrm = (b - a).Cross(c - a);
            if (nrm.LengthSquared() < 1e-9f) return;
            nrm = nrm.Normalized();
            bool turned = nrm.Dot(facing) > 0;                                    // clockwise seen from its front
            if (!turned) nrm = -nrm;
            foreach (var v in turned ? new[] { a, c, b } : new[] { a, b, c }) { st.SetNormal(nrm); st.AddVertex(v); }
        }
        void Quad(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 facing) { Tri(st, a, b, c, facing); Tri(st, a, c, d, facing); }
        float outer = BladeOutside(l);
        for (int k = 0; k + 1 < ribs.Count; k++)
        {
            var (p, q) = (ribs[k], ribs[k + 1]);
            Vector3 PC = p.Centre + Vector3.Down * 0.13f, QC = q.Centre + Vector3.Down * 0.13f;
            foreach (var (pe, qe, side) in new[] { (p.Left, q.Left, -1f), (p.Right, q.Right, 1f) })
            {
                var away = (pe - p.Centre).FlatY().Normalized();
                Quad(concrete, PC, QC, qe, pe, Vector3.Up);
                // Under it a keel: from the edges in and down to the spine.
                float dp = Mathf.Min(1.3f, 0.4f + p.Drop * 0.12f), dq = Mathf.Min(1.3f, 0.4f + q.Drop * 0.12f);
                var (pk, qk) = (p.Centre + Vector3.Down * dp, q.Centre + Vector3.Down * dq);
                Quad(dark, pk, qk, qe + Vector3.Down * 0.3f, pe + Vector3.Down * 0.3f, Vector3.Down);
                if (side != outer)
                {
                    if (!p.Joined || !q.Joined) Quad(pale, pe, qe, qe + Vector3.Down * 0.3f, pe + Vector3.Down * 0.3f, away);
                    continue;
                }
                // The ribbon round the outside, flaring out as it hangs; its lights are drawn apart (BladeLights).
                float hp = RibbonDepth(p.Drop), hq = RibbonDepth(q.Drop);
                var awayQ = (qe - q.Centre).FlatY().Normalized();
                Vector3 Lip(Vector3 e, Vector3 a) => e + a * 0.12f + Vector3.Up * 0.16f;
                Vector3 Foot(Vector3 e, Vector3 a, float h) => e + a * (0.12f + 0.22f * h) + Vector3.Down * h;
                Quad(dark, Lip(pe, away), Lip(qe, awayQ), Foot(qe, awayQ, hq), Foot(pe, away, hp), away);
                Quad(pale, pe + Vector3.Up * 0.16f, qe + Vector3.Up * 0.16f, Lip(qe, awayQ), Lip(pe, away), Vector3.Up);
                Quad(pale, pe + Vector3.Up * 0.16f, qe + Vector3.Up * 0.16f, qe + Vector3.Down * 0.3f, pe + Vector3.Down * 0.3f, -away);
                Quad(dark, pe + Vector3.Down * 0.3f, qe + Vector3.Down * 0.3f, Foot(qe, awayQ, hq), Foot(pe, away, hp), -away + Vector3.Down * 0.2f);
            }
        }
        // The abutments: a wall across the end of each ramp, its wings down over the banks.
        foreach (var (end, inwards) in new[] { (3, 1), (ribs.Count - 4, -1) })
        {
            var r = ribs[end];
            var ahead = (ribs[end + inwards].Centre - r.Centre).FlatY().Normalized();
            Vector3 Down(Vector3 v) => v with { Y = l.TerrainHeight(v.X, v.Z) - 0.5f };
            var (a, b) = (r.Left, r.Right);
            var across = (b - a).FlatY().Normalized();
            Vector3 wingA = Down(a - across * 2.2f), wingB = Down(b + across * 2.2f);
            Quad(pale, a, b, Down(b), Down(a), ahead);
            Tri(pale, a, Down(a), wingA, ahead); Tri(pale, b, Down(b), wingB, ahead);
        }
        // Pillars in pairs leaning out to the edges of the deck, every few metres; none under the last stretch, which
        // hangs out over the venue.
        var tip = l.Center[l.IndexOf(QiddiyaLandmarks.T1)];
        float since = 6f;
        for (int k = 1; k < ribs.Count; k++)
        {
            since += (ribs[k].Centre - ribs[k - 1].Centre).FlatY().Length();
            var r = ribs[k];
            if (r.Drop < 1.6f || since < 7.5f || (r.Centre - tip).FlatY().Length() < 15f) continue;
            since = 0;
            var ahead = (ribs[Math.Min(k + 1, ribs.Count - 1)].Centre - ribs[k - 1].Centre).FlatY().Normalized();
            float thick = Mathf.Lerp(0.4f, 0.8f, Mathf.Clamp(r.Drop / 11f, 0, 1));
            var foot = r.Centre with { Y = l.TerrainHeight(r.Centre.X, r.Centre.Z) - 0.6f };
            foreach (var edge in new[] { r.Left, r.Right })
            {
                var head = r.Centre.Lerp(edge, 0.62f) + Vector3.Down * 0.45f;
                Strut(foot + (edge - r.Centre).FlatY().Normalized() * 0.35f, head, ahead, thick);
            }
            structures.Add(new Structure(foot with { Y = foot.Y + 0.6f }, 0, 2.6f, 1f, false));
            _fp.Add(foot, ahead, 1.2f, 1.2f);
        }
        // Two long struts from the venue's edge out to the tip.
        var back = (l.Center[l.IndexOf(QiddiyaLandmarks.T1 - 0.02)] + l.Center[l.IndexOf(QiddiyaLandmarks.T1 + 0.02)]) / 2 - tip;
        var inn = back.FlatY().Normalized();
        foreach (float s in new[] { -1f, 1f })
        {
            var side = inn.Cross(Vector3.Up) * s;
            var foot = tip + inn * 13f + side * 1.1f;
            Strut(foot with { Y = l.TerrainHeight(foot.X, foot.Z) - 0.6f }, tip + inn * 3.2f + side * 2.2f + Vector3.Down * 0.9f, side, 1.3f);
        }
        void Strut(Vector3 a, Vector3 b, Vector3 ahead, float w)
        {
            var axis = (b - a).Normalized();
            var x = ahead * (w / 2);
            var z = axis.Cross(ahead).Normalized() * (w / 2);
            var corners = new[] { x + z, x - z, -x - z, -x + z };
            for (int k = 0; k < 4; k++)
            {
                var (u, v) = (corners[k], corners[(k + 1) % 4]);
                Quad(pale, a + u, a + v, b + v * 0.8f, b + u * 0.8f, u + v);
            }
        }
        concrete.SetMaterial(DeckMaterial());
        dark.SetMaterial(new StandardMaterial3D { ResourceName = "BladeShell", AlbedoColor = new Color("#23252f"), Roughness = 0.5f, Metallic = 0.3f });
        pale.SetMaterial(new StandardMaterial3D { ResourceName = "BladeConcrete", AlbedoColor = new Color("#c9c3b8"), Roughness = 0.9f });
        var mesh = concrete.Commit();
        dark.Commit(mesh);
        pale.Commit(mesh);
        root.AddChild(new MeshInstance3D { Name = "TheBlade", Mesh = mesh });
    }

    /// <summary>
    /// What lies under the tip of the Blade: a square with neon canopies and a stage, and round it the malls, long halls
    /// with golden walls and bronze roofs, their points towards the square. Palms and spectators up on the terrace.
    /// </summary>
    private static void AddBladePlaza(Node3D root, TrackLayout l, List<Structure> structures)
    {
        string square = QiddiyaDir + "blade_plaza.glb";
        if (!ResourceLoader.Exists(square)) return;
        const float radius = 38f * QiddiyaScale;
        var tip = l.Center[l.IndexOf(QiddiyaLandmarks.T1)];
        var outwards = (tip - (l.Center[l.IndexOf(QiddiyaLandmarks.T1 - 0.02)] + l.Center[l.IndexOf(QiddiyaLandmarks.T1 + 0.02)]) / 2).FlatY().Normalized();
        var at = tip + outwards * 5f;
        float ground = Enumerable.Range(0, 12).Select(k => at + new Vector3(Mathf.Cos(k * Mathf.Tau / 12), 0, Mathf.Sin(k * Mathf.Tau / 12)) * radius)
            .Append(at).Max(p => l.TerrainHeight(p.X, p.Z));
        PropBatch(square, QiddiyaScale, Anchored(square, Facing(outwards), at with { Y = ground - 0.02f }, QiddiyaScale));

        // The malls: three down each side of the square, the front left open.
        foreach (float side in new[] { -1f, 1f })
            foreach (var (angle, big, away) in new[] { (34f, true, 1.5f), (78f, false, 0.5f), (120f, true, 1.5f) })
            {
                string path = QiddiyaDir + (big ? "mall_a.glb" : "mall_b.glb");
                float hw = (big ? 15.5f : 17f) * QiddiyaScale, hd = (big ? 32f : 27f) * QiddiyaScale;
                var dir = outwards.Rotated(Vector3.Up, Mathf.DegToRad(side * angle));
                for (float d = radius + away; d < radius + 14f; d += 1f)
                {
                    var p = at + dir * (d + hd);
                    var basis = Facing(-dir);
                    if (!FitsAt(l, p, basis, hw, hd, 8f)) continue;
                    PropBatch(path, QiddiyaScale, Anchored(path, basis, p with { Y = GroundUnder(l, p, basis, hw, hd) + 0.1f }, QiddiyaScale));
                    _fp.Add(p, basis.X, hw, hd);
                    foreach (float u in new[] { -0.62f, 0f, 0.62f })
                        structures.Add(new Structure(p + dir * (u * hd), 0, hw * 1.9f, 14f * QiddiyaScale, false) { OwnBase = true });
                    break;
                }
            }
        structures.Add(new Structure(at with { Y = ground }, 0, radius * 2, 0, false));
        _fp.Add(at, Vector3.Right, radius, radius);

        // Palms round the square, between the malls.
        var palms = new List<Transform3D>();
        for (int k = 0; k < 26; k++)
        {
            var p = at + Vector3.Right.Rotated(Vector3.Up, k * Mathf.Tau / 26 + 0.1f) * (radius + 0.9f);
            if ((p - at).Normalized().Dot(outwards) > 0.8f) continue;                          // the view in from the front
            if (structures.Any(o => o.Height > 2 && (o.Position - p).FlatY().Length() < o.Size * 0.5f) || l.DistanceSqToLine(p, 1) < 6f * 6f) continue;
            palms.Add(new Transform3D(Basis.Identity.Rotated(Vector3.Up, k * 2.3f), p with { Y = l.TerrainHeight(p.X, p.Z) }));
        }
        AddMulti(root, NatureKit + "tree_palmDetailedTall.glb", 3.4f, palms);

        // Up on the terrace: palms and people along it, looking in at the hairpin.
        var ribs = BladeRibs(l);
        var walls = WallDistances(l, BladeOutside(l));
        var small = new List<Transform3D>();
        float since = 0;
        for (int k = 1; k < ribs.Count; k++)
        {
            since += (ribs[k].Centre - ribs[k - 1].Centre).FlatY().Length();
            var edge = BladeOutside(l) < 0 ? ribs[k].Left : ribs[k].Right;
            var out_ = (edge - ribs[k].Centre).FlatY();
            var way = out_.Normalized();
            float wall = walls[l.IndexOf(QiddiyaLandmarks.T1) * TrackLayout.Sub];
            if (out_.Length() < wall + 3.6f || since < (small.Count % 2 == 0 ? 0.9f : 1.1f)) continue;
            since = 0;
            Vector3 On(float d) => ribs[k].Centre + way * d + Vector3.Down * 0.13f;
            small.Add(new Transform3D(Basis.Identity.Rotated(Vector3.Up, k * 1.7f), On(out_.Length() - 0.9f)));
            string crowd = QiddiyaDir + "terrace_crowd.glb";
            PropBatch(crowd, QiddiyaScale, Anchored(crowd, Facing(-way), On(wall + 1.6f), QiddiyaScale));
        }
        AddMulti(root, NatureKit + "tree_palmDetailedShort.glb", 1.9f, small.Where((_, k) => k % 2 == 0).ToList());
        _pitLine = new();
    }

    // ---------- The pool over the track ----------

    /// <summary>The glass-bottomed pool: over the straightest bit of road between Turns 10 and 11.</summary>
    private static void AddSkyPool(TrackLayout l, List<Structure> structures)
    {
        string path = QiddiyaDir + "sky_pool.glb";
        if (!ResourceLoader.Exists(path)) return;
        int from = l.IndexOf(QiddiyaLandmarks.T10 + 0.012), to = l.IndexOf(QiddiyaLandmarks.T11 - 0.014);
        float Bend(int i) { float worst = 0; for (int d = -7; d <= 7; d++) worst = Mathf.Max(worst, Mathf.Abs(l.CurvatureAt(i + d))); return worst; }
        int at = Enumerable.Range(from, to - from).OrderBy(i => Bend(i) + Math.Abs(i - (from + to) / 2) * 1e-4f).First();
        var c = l.Center[at];
        var basis = Facing(new Vector3(-l.Side[at].Z, 0, l.Side[at].X));                       // its X across the track
        PropBatch(path, QiddiyaScale, Anchored(path, basis, c with { Y = c.Y - 0.05f }, QiddiyaScale));
        foreach (float side in new[] { -1f, 1f })
        {
            var pier = c + basis.X * (side * 21f * QiddiyaScale);
            structures.Add(new Structure(pier, 0, 11f * QiddiyaScale, 1f, false));
            _fp.Add(pier, basis.X, 5f * QiddiyaScale, 8f * QiddiyaScale);
        }
    }

    // ---------- The rollercoaster ----------

    /// <summary>
    /// The rollercoaster's rail beside the back straight: (along it, out from it, height over the ground), a closed loop
    /// that runs right next to the road before its big hill.
    /// </summary>
    private static readonly Vector3[] CoasterPlan =
    {
        new(2, 15, 1.6f), new(10, 13, 2.2f), new(20, 12.5f, 8), new(28, 13, 13), new(36, 13.5f, 8), new(44, 13, 2.2f), new(51, 13, 6), new(57, 14, 8.5f),
        new(64, 16, 4.5f), new(70, 21, 2.6f), new(70, 28, 6), new(63, 32, 14), new(55, 33, 20), new(48, 33, 22), new(41, 32.5f, 15), new(34, 31, 4),
        new(27, 29, 3), new(20, 28, 9), new(13, 28, 11), new(5, 27, 6.5f), new(-2, 24, 2.6f), new(-3, 18.5f, 1.8f),
    };

    /// <summary>The rail in the world: evenly spaced points, closed.</summary>
    private static List<Vector3> CoasterLine(TrackLayout l)
    {
        int a = l.IndexOf(QiddiyaLandmarks.T8Exit + 0.006), b = l.IndexOf(QiddiyaLandmarks.BackStraightEnd - 0.006);
        var along = (l.Center[b] - l.Center[a]).FlatY().Normalized();
        var outwards = l.Side[(a + b) / 2] * l.OutsideSign(QiddiyaLandmarks.T9);
        var knots = CoasterPlan.Select(q =>
        {
            var p = l.Center[a] + along * q.X + outwards * q.Y;
            return p with { Y = l.TerrainHeight(p.X, p.Z) + q.Z };
        }).ToArray();
        int n = knots.Length;
        var fine = new List<Vector3>();
        for (int k = 0; k < n; k++)
            for (int s = 0; s < 24; s++)
                fine.Add(knots[k].CubicInterpolate(knots[(k + 1) % n], knots[(k + n - 1) % n], knots[(k + 2) % n], s / 24f));
        // Never into the ground (it isn't flat between two knots).
        for (int k = 0; k < fine.Count; k++) fine[k] = fine[k] with { Y = Mathf.Max(fine[k].Y, l.TerrainHeight(fine[k].X, fine[k].Z) + 0.9f) };
        float total = 0;
        for (int k = 0; k < fine.Count; k++) total += fine[k].DistanceTo(fine[(k + 1) % fine.Count]);
        int count = Mathf.RoundToInt(total / 0.8f);
        var even = new List<Vector3>();
        float walked = 0;
        int at = 0;
        for (int k = 0; k < count; k++)
        {
            float want = total * k / count;
            while (walked + fine[at].DistanceTo(fine[(at + 1) % fine.Count]) < want) { walked += fine[at].DistanceTo(fine[(at + 1) % fine.Count]); at++; }
            float seg = fine[at].DistanceTo(fine[(at + 1) % fine.Count]);
            even.Add(fine[at].Lerp(fine[(at + 1) % fine.Count], seg > 1e-5f ? (want - walked) / seg : 0));
        }
        return even;
    }

    /// <summary>Which way is up for the train at a point of the rail: it banks into the bends.</summary>
    public static Basis CoasterFrameAt(List<Vector3> line, int k)
    {
        int n = line.Count;
        Vector3 P(int i) => line[((i % n) + n) % n];
        var ahead = (P(k + 1) - P(k - 1)).Normalized();
        var turn = ((P(k + 4) - P(k)).Normalized() - (P(k) - P(k - 4)).Normalized()).FlatY() * 1.6f;
        var up = (Vector3.Up + turn).Normalized();
        var right = ahead.Cross(up).Normalized();
        return new Basis(right, right.Cross(ahead).Normalized(), -ahead);
    }

    private static void AddCoaster(Node3D root, TrackLayout l, List<Structure> structures)
    {
        var line = CoasterLine(l);
        int n = line.Count;
        var frames = Enumerable.Range(0, n).Select(k => CoasterFrameAt(line, k)).ToArray();
        var rails = new SurfaceTool(); rails.Begin(Mesh.PrimitiveType.Triangles);
        var frame = new SurfaceTool(); frame.Begin(Mesh.PrimitiveType.Triangles);
        const float gauge = 0.26f, thin = 0.055f;
        for (int k = 0; k < n; k++)
        {
            int j = (k + 1) % n;
            var (f, g) = (frames[k], frames[j]);
            foreach (float s in new[] { -gauge, gauge })
                Bar(rails, line[k] + f.X * s, line[j] + g.X * s, f.X * thin, f.Y * thin, g.X * thin, g.Y * thin);
            Bar(rails, line[k] - f.Y * 0.3f, line[j] - g.Y * 0.3f, f.X * 0.1f, f.Y * 0.1f, g.X * 0.1f, g.Y * 0.1f);
            if (k % 2 == 0) Bar(rails, line[k] - f.X * gauge, line[k] + f.X * gauge, f.Y * 0.04f, f.Z * 0.05f);
        }
        // Columns every few metres; tall ones lean in pairs.
        for (int k = 0; k < n; k += 7)
        {
            var top = line[k] - frames[k].Y * 0.4f;
            float ground = l.TerrainHeight(top.X, top.Z);
            float tall = top.Y - ground;
            var side = frames[k].X.FlatY().Normalized();
            var ahead = side.Cross(Vector3.Up);
            float w = tall > 7 ? 0.13f : 0.1f;
            foreach (float s in tall > 7 ? new[] { -1f, 1f } : new[] { 0f })
            {
                var foot = top + side * (s * tall * 0.16f);
                foot.Y = l.TerrainHeight(foot.X, foot.Z) - 0.5f;
                Bar(frame, foot, top, side * w, ahead * w);
            }
            if (tall > 7) Bar(frame, top.Lerp(top + side * (tall * 0.16f) + Vector3.Down * tall, 0.5f), top.Lerp(top - side * (tall * 0.16f) + Vector3.Down * tall, 0.5f), Vector3.Up * 0.08f, ahead * 0.08f);
            structures.Add(new Structure(top with { Y = ground }, 0, 3.4f, 1f, false));
        }
        rails.SetMaterial(new StandardMaterial3D { ResourceName = "CoasterRail", AlbedoColor = new Color("#e8421f"), Roughness = 0.4f, Metallic = 0.2f });
        frame.SetMaterial(new StandardMaterial3D { ResourceName = "CoasterFrame", AlbedoColor = new Color("#e9e6df"), Roughness = 0.6f });
        var mesh = rails.Commit();
        frame.Commit(mesh);
        root.AddChild(new MeshInstance3D { Name = "MontanaRusa", Mesh = mesh });
    }

    /// <summary>A square bar between two points: its half sizes across, at each end.</summary>
    internal static void Bar(SurfaceTool st, Vector3 a, Vector3 b, Vector3 x, Vector3 y, Vector3? x2 = null, Vector3? y2 = null)
    {
        var (u, v) = (x2 ?? x, y2 ?? y);
        var from = new[] { a + x + y, a - x + y, a - x - y, a + x - y };
        var to = new[] { b + u + v, b - u + v, b - u - v, b + u - v };
        var face = new[] { y, -x, -y, x };
        for (int k = 0; k < 4; k++)
        {
            int j = (k + 1) % 4;
            var nrm = face[k].Normalized();
            bool turned = (from[j] - from[k]).Cross(to[j] - from[k]).Dot(nrm) > 0;
            foreach (var p in turned ? new[] { from[k], to[j], from[j], from[k], to[k], to[j] } : new[] { from[k], from[j], to[j], from[k], to[j], to[k] }) { st.SetNormal(nrm); st.AddVertex(p); }
        }
    }

    // ---------- What moves and lights up (never baked) ----------

    private static void AddQiddiyaLights(Node3D root, TrackLayout l)
    {
        root.AddChild(new BladeLights(BladeStrip(l)));
        root.AddChild(new CoasterTrain(CoasterLine(l)));
    }

    /// <summary>The bands of light along the Blade's ribbon and the line under its inner edge.</summary>
    private static ArrayMesh BladeStrip(TrackLayout l)
    {
        var ribs = BladeRibs(l);
        float outer = BladeOutside(l), run = 0;
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float u0, float u1, float v0, float v1)
        {
            foreach (var (p, uv) in new[] { (a, new Vector2(u0, v0)), (b, new Vector2(u1, v0)), (c, new Vector2(u1, v1)), (a, new Vector2(u0, v0)), (c, new Vector2(u1, v1)), (d, new Vector2(u0, v1)) })
            {
                st.SetUV(uv);
                st.AddVertex(p);
            }
        }
        for (int k = 3; k + 4 < ribs.Count; k++)
        {
            var (p, q) = (ribs[k], ribs[k + 1]);
            float next = run + (q.Centre - p.Centre).FlatY().Length();
            foreach (var (pe, qe, side) in new[] { (p.Left, q.Left, -1f), (p.Right, q.Right, 1f) })
            {
                Vector3 a = (pe - p.Centre).FlatY().Normalized(), b = (qe - q.Centre).FlatY().Normalized();
                if (side != outer)
                {
                    Vector3 e = pe + a * 0.03f, f = qe + b * 0.03f;
                    if (!p.Joined || !q.Joined) Quad(e + Vector3.Down * 0.1f, f + Vector3.Down * 0.1f, f + Vector3.Down * 0.2f, e + Vector3.Down * 0.2f, run, next, 0, 0.1f);
                    continue;
                }
                float hp = RibbonDepth(p.Drop), hq = RibbonDepth(q.Drop);
                Vector3 On(Vector3 edge, Vector3 away, float h, float t) => edge + away * (0.15f + 0.22f * h * t) + Vector3.Up * Mathf.Lerp(0.14f, -h, t);
                foreach (var (from, to) in new[] { (0.04f, 0.16f), (0.26f, 0.72f), (0.86f, 0.97f) })
                    Quad(On(pe, a, hp, from), On(qe, b, hq, from), On(qe, b, hq, to), On(pe, a, hp, to), run, next, from, to);
            }
            run = next;
        }
        return st.Commit();
    }
}

/// <summary>The Blade's ribbon of light: blue and violet bands that run round the hairpin.</summary>
public partial class BladeLights : MeshInstance3D
{
    private const string Code = @"shader_type spatial;
render_mode unshaded, cull_disabled, shadows_disabled;
void fragment() {
    float flow = UV.x * 0.09 - TIME * 0.45;
    float wave = 0.5 + 0.5 * sin(flow * 6.2831);
    vec3 blue = vec3(0.02, 0.42, 1.0), violet = vec3(0.45, 0.08, 1.0), ice = vec3(0.45, 0.92, 1.0);
    vec3 c = mix(blue, violet, wave);
    float pulse = smoothstep(0.90, 1.0, fract(-flow * 0.5));
    float cells = 0.78 + 0.22 * step(0.12, fract(UV.x * 1.25));
    ALBEDO = mix(c, ice, pulse) * cells * (UV.y > 0.2 && UV.y < 0.8 ? 1.0 : 1.35);
}";

    public BladeLights() { }

    public BladeLights(ArrayMesh strip)
    {
        Name = "BladeLights";
        Mesh = strip;
        CastShadow = ShadowCastingSetting.Off;
        MaterialOverride = new ShaderMaterial { Shader = new Shader { Code = Code } };
    }
}

/// <summary>The rollercoaster's train: it goes round and round, slow over the hills and fast through the dips.</summary>
public partial class CoasterTrain : MultiMeshInstance3D
{
    private const int Cars = 7;
    private const float Pitch = 1.05f, Gravity = 9f, Slowest = 3.2f;
    private readonly List<Vector3> _line = new();
    private readonly List<Basis> _frames = new();
    private float _spacing, _at, _top;

    public CoasterTrain() { }

    public CoasterTrain(List<Vector3> line)
    {
        Name = "CoasterTrain";
        _line = line;
        _frames = Enumerable.Range(0, line.Count).Select(k => TrackBuilder.CoasterFrameAt(line, k)).ToList();
        for (int k = 0; k < line.Count; k++) _spacing += line[k].DistanceTo(line[(k + 1) % line.Count]);
        _spacing /= line.Count;
        _top = line.Max(p => p.Y);
        Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = Car(), InstanceCount = Cars };
        CastShadow = ShadowCastingSetting.Off;
        CustomAabb = line.Aggregate(new Aabb(line[0], Vector3.Zero), (box, p) => box.Expand(p)).Grow(2);
        Place();
    }

    private static ArrayMesh Car()
    {
        var mesh = new ArrayMesh();
        void Box(Vector3 size, Vector3 at, Color colour, float glow = 0)
        {
            var st = new SurfaceTool();
            st.CreateFrom(new BoxMesh { Size = size }, 0);
            var moved = new SurfaceTool();
            moved.AppendFrom(st.Commit(), 0, new Transform3D(Basis.Identity, at));
            moved.SetMaterial(new StandardMaterial3D { AlbedoColor = colour, Roughness = 0.4f, EmissionEnabled = glow > 0, Emission = colour, EmissionEnergyMultiplier = glow });
            moved.Commit(mesh);
        }
        Box(new Vector3(0.62f, 0.26f, 0.92f), new Vector3(0, 0.2f, 0), new Color("#1c1f2b"));
        Box(new Vector3(0.66f, 0.07f, 0.94f), new Vector3(0, 0.3f, 0), new Color("#ffb21a"), 1.6f);
        Box(new Vector3(0.5f, 0.3f, 0.2f), new Vector3(0, 0.45f, 0.1f), new Color("#d9d4cc"));
        return mesh;
    }

    private void Place()
    {
        int n = _line.Count;
        for (int c = 0; c < Cars; c++)
        {
            float s = Mathf.PosMod(_at - c * Pitch, _spacing * n) / _spacing;
            int k = (int)s % n, j = (k + 1) % n;
            float t = s - (int)s;
            Multimesh.SetInstanceTransform(c, new Transform3D(_frames[k].Slerp(_frames[j], t), _line[k].Lerp(_line[j], t)));
        }
    }

    public override void _Process(double delta)
    {
        if (_line.Count == 0) return;
        int middle = (int)(Mathf.PosMod(_at - Cars * Pitch / 2, _spacing * _line.Count) / _spacing) % _line.Count;
        float speed = Mathf.Sqrt(Slowest * Slowest + 2 * Gravity * Mathf.Max(0, _top - _line[middle].Y));
        _at = Mathf.PosMod(_at + speed * (float)Mathf.Min(delta, 0.1), _spacing * _line.Count);
        Place();
    }
}
