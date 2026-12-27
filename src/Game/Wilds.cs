using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// The nature that grows by itself on what a baked circuit leaves free: long grass and wild flowers behind the fences,
/// more trees among those the circuit already has (of the same kinds), and ferns, bushes, saplings, logs and boulders
/// under them; in the desert, acacias, palms, agaves, dry grass and rocks. A map of one-unit squares says what is
/// taken (road, buildings, paths, paddock, water), so nothing grows through anything. Always the same for a circuit.
/// </summary>
public static class Wilds
{
    private const float Margin = 80f;                                          // how far from the lap things grow
    private const float Cell = 30f;                                            // a multimesh's square

    /// <summary>What a square metre of the map holds.</summary>
    private sealed class Map
    {
        public readonly int W, H;
        public readonly float X0, Z0;
        public readonly bool[] Taken;
        public readonly float[] Height, Road;

        public Map(TrackLayout l)
        {
            X0 = l.Min.X - Margin; Z0 = l.Min.Z - Margin;
            W = Mathf.CeilToInt(l.Size.X + 2 * Margin); H = Mathf.CeilToInt(l.Size.Z + 2 * Margin);
            Taken = new bool[W * H]; Height = new float[W * H]; Road = new float[W * H];
            Array.Fill(Height, float.NaN); Array.Fill(Road, 1e6f);
        }

        public int At(float x, float z)
        {
            int i = (int)(x - X0), k = (int)(z - Z0);
            return x < X0 || z < Z0 || i >= W || k >= H ? -1 : k * W + i;
        }

        /// <summary>Nothing within <paramref name="r"/> squares, and ground all round.</summary>
        public bool Free(float x, float z, int r)
        {
            int c = At(x, z);
            if (c < 0) return false;
            int i = c % W, k = c / W;
            if (i < r || k < r || i >= W - r || k >= H - r) return false;
            for (int b = k - r; b <= k + r; b++)
            for (int a = i - r; a <= i + r; a++)
                if (Taken[b * W + a] || float.IsNaN(Height[b * W + a])) return false;
            return true;
        }

        /// <summary>Visits the squares a triangle covers, seen from above, with its height there.</summary>
        public void Triangle(Vector3 a, Vector3 b, Vector3 c, bool ground)
        {
            float minX = Mathf.Min(a.X, Mathf.Min(b.X, c.X)) - X0, maxX = Mathf.Max(a.X, Mathf.Max(b.X, c.X)) - X0;
            float minZ = Mathf.Min(a.Z, Mathf.Min(b.Z, c.Z)) - Z0, maxZ = Mathf.Max(a.Z, Mathf.Max(b.Z, c.Z)) - Z0;
            int i0 = Math.Max(0, (int)minX), i1 = Math.Min(W - 1, (int)maxX), k0 = Math.Max(0, (int)minZ), k1 = Math.Min(H - 1, (int)maxZ);
            if (i1 < i0 || k1 < k0) return;
            float low = Mathf.Min(a.Y, Mathf.Min(b.Y, c.Y));
            float high = Mathf.Max(a.Y, Mathf.Max(b.Y, c.Y));
            if (!ground && i1 - i0 < 2 && k1 - k0 < 2)
            {
                for (int k = k0; k <= k1; k++) for (int i = i0; i <= i1; i++) Take(k * W + i, low, high);
                return;
            }
            float det = (b.Z - c.Z) * (a.X - c.X) + (c.X - b.X) * (a.Z - c.Z);
            if (Mathf.Abs(det) < 1e-6f) return;
            // (Half a square of slack: a square counts as soon as the triangle enters it.)
            float slack = ground ? 0.02f : 0.75f * (Mathf.Abs(b.Z - c.Z) + Mathf.Abs(c.X - b.X)) / Mathf.Abs(det);
            float slackB = ground ? 0.02f : 0.75f * (Mathf.Abs(c.Z - a.Z) + Mathf.Abs(a.X - c.X)) / Mathf.Abs(det);
            float slackC = ground ? 0.02f : 0.75f * (Mathf.Abs(a.Z - b.Z) + Mathf.Abs(b.X - a.X)) / Mathf.Abs(det);
            for (int k = k0; k <= k1; k++)
            for (int i = i0; i <= i1; i++)
            {
                float x = X0 + i + 0.5f, z = Z0 + k + 0.5f;
                float u = ((b.Z - c.Z) * (x - c.X) + (c.X - b.X) * (z - c.Z)) / det, v = ((c.Z - a.Z) * (x - c.X) + (a.X - c.X) * (z - c.Z)) / det, w = 1 - u - v;
                if (u < -slack || v < -slackB || w < -slackC) continue;
                int at = k * W + i;
                if (ground) { float y = u * a.Y + v * b.Y + w * c.Y; if (float.IsNaN(Height[at]) || y > Height[at]) Height[at] = y; }
                else Take(at, low, high);
            }
        }

        /// <summary>Things well overhead (cables, the arm of a mast) or buried (the sheet of water under the land) leave the ground free.</summary>
        private void Take(int at, float low, float high) { if (!(low > Height[at] + 9f) && !(high < Height[at] - 0.15f)) Taken[at] = true; }

        public void Box(Aabb box, Transform3D t)
        {
            var p = box.Position; var s = box.Size;
            Vector3 a = t * p, b = t * (p + new Vector3(s.X, 0, 0)), c = t * (p + new Vector3(s.X, 0, s.Z)), d = t * (p + new Vector3(0, 0, s.Z));
            Triangle(a, b, c, false); Triangle(a, c, d, false);
        }
    }

    private sealed class Sown
    {
        public required Greenery.Look Look;
        public required bool Shadow;
        public readonly Dictionary<(int, int), List<Transform3D>> Cells = new();
    }

    public static Node3D Build(Node3D root, TrackLayout l, Node3D baked, IReadOnlyList<(Vector3 Position, float Size)> structures)
    {
        ulong started = Time.GetTicksMsec();
        var map = new Map(l);
        var trees = new List<(Greenery.Look Look, Transform3D At)>();
        Survey(map, l, root, baked, trees);
        foreach (var o in structures)
            map.Box(new Aabb(-o.Size * 0.55f, 0, -o.Size * 0.55f, o.Size * 1.1f, 1, o.Size * 1.1f), new Transform3D(Basis.Identity, o.Position));
        KeepOffTheTrack(map, l);

        uint seed = 0x317d;
        foreach (char ch in l.Def.Id) seed = seed * 31 + ch;
        var rng = new SeededRandom(seed);
        float R() => (float)rng.Next();
        float phase = R() * 100;
        // Patches: 0..1, smooth, some twenty units across.
        float Patch(float x, float z, float size, float shift) =>
            0.5f + 0.25f * (Mathf.Sin(x / size + phase + shift) * Mathf.Cos(z / size * 1.13f + shift * 2) + Mathf.Sin((x + z) / size * 0.71f + shift * 3 + phase));

        var sown = new Dictionary<string, Sown?>();
        void Sow(string name, float x, float z, float scale, bool leaf, float near, float end, bool shadow = false, float sink = 0.04f)
        {
            if (!sown.TryGetValue(name, out var kind)) sown[name] = kind = Greenery.Named(name, leaf, near, end) is { } look ? new Sown { Look = look, Shadow = shadow } : null;
            if (kind != null) Put(kind, new Transform3D(Basis.Identity.Rotated(Vector3.Up, R() * Mathf.Tau).Scaled(Vector3.One * scale), new Vector3(x, map.Height[map.At(x, z)] - sink, z)));
        }
        static void Put(Sown kind, Transform3D t)
        {
            var key = (Mathf.FloorToInt(t.Origin.X / Cell), Mathf.FloorToInt(t.Origin.Z / Cell));
            if (!kind.Cells.TryGetValue(key, out var list)) kind.Cells[key] = list = new List<Transform3D>();
            list.Add(t);
        }
        float Slope(int c) => c % map.W < map.W - 1 && c + map.W < map.Height.Length
            ? Mathf.Max(Mathf.Abs(map.Height[c + 1] - map.Height[c]), Mathf.Abs(map.Height[c + map.W] - map.Height[c])) : 9;
        // A poor phone gets less undergrowth, the same trees.
        float lush = GraphicsSettings.Quality switch { GraphicsQuality.Low => 0.4f, GraphicsQuality.Medium => 0.7f, _ => 1f };
        bool desert = l.Def.Biome == TrackBiome.Desert;
        string id = l.Def.Id;
        bool alpine = id is "spa-circuit" or "austria-circuit", dry = id is "austin-circuit" or "barcelona-circuit" or "madring-circuit" or "melbourne-circuit";
        bool lake = l.HasWater;

        // ---- Trees: among the ones there are, of their kinds and sizes.
        var feet = trees.Select(t => t.At.Origin).ToList();
        var stands = new HashSet<(int, int)>(feet.Select(p => (Mathf.FloorToInt(p.X / 3.2f), Mathf.FloorToInt(p.Z / 3.2f))));
        bool Crowded(float x, float z)
        {
            int a = Mathf.FloorToInt(x / 3.2f), b = Mathf.FloorToInt(z / 3.2f);
            for (int i = a - 1; i <= a + 1; i++) for (int k = b - 1; k <= b + 1; k++) if (stands.Contains((i, k))) return true;
            return false;
        }
        var grown = new Dictionary<Greenery.Look, Sown>();
        const float step = 5.2f;
        for (float gz = map.Z0; gz < map.Z0 + map.H; gz += step)
        for (float gx = map.X0; gx < map.X0 + map.W; gx += step)
        {
            float x = gx + R() * step, z = gz + R() * step, roll = R(), size = R(), pick = R();
            int c = map.At(x, z);
            if (c < 0 || map.Road[c] is < 13f or > 74f || !map.Free(x, z, 1) || Crowded(x, z)) continue;
            float wood = Patch(x, z, 17f, 0.7f);
            if (desert)
            {
                if (Slope(c) > 0.35f || wood < 0.45f || roll > 0.25f + 0.55f * Mathf.SmoothStep(0.45f, 0.75f, wood)) continue;
                if (pick < 0.50f) Sow("desert_acacia", x, z, 0.75f + 0.55f * size, false, 42, 0, true);
                else
                {
                    Sow("palm_trunk_tall", x, z, 5.0f, false, 42, 0, true);
                    var last = sown["palm_trunk_tall"]!.Cells[(Mathf.FloorToInt(x / Cell), Mathf.FloorToInt(z / Cell))][^1];
                    Sow("palm_fronds", x, z, 5.0f, true, 42, 0, true);
                    var fronds = sown["palm_fronds"]!.Cells[(Mathf.FloorToInt(x / Cell), Mathf.FloorToInt(z / Cell))];
                    fronds[^1] = last.TranslatedLocal(new Vector3(0, 1.13f, 0));
                }
            }
            else
            {
                if (Slope(c) > 1.1f || trees.Count == 0 || roll > Mathf.SmoothStep(0.44f, 0.78f, wood) * 0.85f) continue;
                if (pick < (alpine ? 0.10f : dry ? 0.0f : 0.13f)) Sow("wild_birch", x, z, 0.8f + 0.5f * size, false, 42, 0, true);
                else
                {
                    var like = trees[(int)(R() * trees.Count) % trees.Count];
                    if (!grown.TryGetValue(like.Look, out var kind)) grown[like.Look] = kind = new Sown { Look = like.Look, Shadow = true };
                    float scale = like.At.Basis.Y.Length() * (0.72f + 0.45f * size);
                    Put(kind, new Transform3D(Basis.Identity.Rotated(Vector3.Up, R() * Mathf.Tau).Scaled(Vector3.One * scale), new Vector3(x, map.Height[c] - 0.05f, z)));
                }
            }
            feet.Add(new Vector3(x, map.Height[c], z));
            stands.Add((Mathf.FloorToInt(x / 3.2f), Mathf.FloorToInt(z / 3.2f)));
        }

        // ---- Under them: ferns, bushes, saplings, now and then a log or a boulder.
        foreach (var foot in feet)
        {
            int n = R() < lush ? 1 + (int)(R() * 3) : 0;
            for (int k = 0; k < n; k++)
            {
                float a = R() * Mathf.Tau, d = 0.9f + R() * 3.2f, x = foot.X + Mathf.Cos(a) * d, z = foot.Z + Mathf.Sin(a) * d, roll = R(), s = 0.8f + 0.5f * R();
                int c = map.At(x, z);
                if (c < 0 || map.Road[c] > 62f || !map.Free(x, z, 0) || Slope(c) > 1.1f) continue;
                if (desert)
                {
                    if (roll < 0.40f) Sow("desert_grass", x, z, s * 1.1f, true, 26, 80);
                    else if (roll < 0.70f) Sow("desert_scrub", x, z, s * 0.9f, false, 30, 120);
                    else Sow("desert_agave", x, z, s, true, 26, 80);
                }
                else if (roll < 0.40f && !dry) Sow("wild_fern", x, z, s, true, 22, 75);
                else if (roll < 0.62f) Sow("plant_bushDetailed", x, z, s * 2.7f, false, 30, 130);
                else if (roll < 0.76f) Sow("plant_bushLarge", x, z, s * 3.2f, false, 30, 130);
                else if (roll < 0.88f) Sow(alpine ? "tree_pineSmallA" : dry ? "wild_hay" : "wild_meadow", x, z, alpine ? s * 1.7f : s, true, 26, 90);
                else if (roll < 0.94f) Sow("wild_log", x, z, s, false, 26, 90);
                else Sow("wild_boulder", x, z, s * 0.9f, false, 26, 120);
            }
        }

        // ---- The open ground: long grass in drifts, thickest along the foot of the fences, with flowers in patches.
        const float tuft = 1.55f;
        for (float gz = map.Z0; gz < map.Z0 + map.H; gz += tuft)
        for (float gx = map.X0; gx < map.X0 + map.W; gx += tuft)
        {
            float x = gx + R() * tuft, z = gz + R() * tuft, roll = R(), s = 0.75f + 0.5f * R(), other = R();
            int c = map.At(x, z);
            if (c < 0 || map.Road[c] > 46f || !map.Free(x, z, 0) || Slope(c) > (desert ? 0.5f : 1.2f)) continue;
            float near = 1 - Mathf.SmoothStep(14f, 46f, map.Road[c]);
            float drift = Mathf.SmoothStep(0.42f, 0.70f, Patch(x, z, 6.5f, 2.2f));
            bool edge = !map.Free(x, z, 1);                                      // against something: grass the mower missed
            if (desert)
            {
                if (roll > lush * (0.035f + 0.26f * drift + (edge ? 0.10f : 0)) * (0.4f + 0.6f * near)) continue;
                // Watered gardens by the track: bougainvilleas in clumps.
                if (map.Road[c] < 24f && Patch(x, z, 8f, 6.4f) > 0.70f && other < 0.45f) Sow("desert_bougainvillea", x, z, s * 0.85f, false, 28, 120);
                else if (other < 0.68f) Sow("desert_grass", x, z, s, true, 24, 80);
                else if (other < 0.83f) Sow("desert_scrub", x, z, s * 0.7f, false, 28, 120);
                else if (other < 0.93f) Sow("desert_agave", x, z, s * 0.9f, true, 24, 80);
                else if (map.Free(x, z, 1)) Sow("desert_rock", x, z, s * (0.5f + 1.1f * R()), false, 30, 0);
                continue;
            }
            if (roll > lush * (0.03f + 0.62f * drift + (edge ? 0.22f : 0)) * (0.25f + 0.75f * near)) continue;
            float bloom = Patch(x, z, 9f, 5.1f), which = Patch(x, z, 31f, 8.3f);
            if (bloom > 0.70f && other < 0.55f) Sow(which < 0.42f ? "wild_poppies" : which < 0.60f || dry ? "wild_daisies" : "wild_lupins", x, z, s, true, 24, 70);
            else if (lake && other < 0.8f && l.WaterDistance(x, z) > -5f) Sow("wild_reeds", x, z, s, true, 26, 90);
            else if (Patch(x, z, 19f, 3.9f) > (dry ? 0.45f : 0.70f)) Sow("wild_hay", x, z, s, true, 24, 70);
            else if (other > 0.985f) Sow("plant_bushDetailed", x, z, s * 2.4f, false, 30, 130);
            else if (other < 0.006f && map.Free(x, z, 1)) Sow("wild_boulder", x, z, s, false, 26, 120);
            else Sow("wild_meadow", x, z, s, true, 24, 70);
        }

        var result = new Node3D { Name = "Wilds" };
        int count = 0;
        foreach (var kind in sown.Values.Where(k => k != null).Concat(grown.Values))
        foreach (var list in kind!.Cells.Values)
        {
            count += list.Count;
            var near = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = kind.Look.Near, InstanceCount = list.Count };
            for (int k = 0; k < list.Count; k++) near.SetInstanceTransform(k, list[k]);
            var far = (MultiMesh)near.Duplicate();
            far.Mesh = kind.Look.Far;
            var shadow = kind.Shadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
            result.AddChild(new MultiMeshInstance3D { Multimesh = near, CastShadow = shadow, MaterialOverride = kind.Look.Material, VisibilityRangeEnd = kind.Look.NearEnd });
            result.AddChild(new MultiMeshInstance3D { Multimesh = far, CastShadow = shadow, MaterialOverride = kind.Look.Material, VisibilityRangeBegin = kind.Look.NearEnd, VisibilityRangeEnd = kind.Look.End });
        }
        GD.Print($"[wilds] {id}: {count} plants among {trees.Count} trees in {Time.GetTicksMsec() - started} ms");
        return result;
    }

    /// <summary>Reads the ground's height and everything that stands on it; the circuit's trees are noted apart.</summary>
    private static void Survey(Map map, TrackLayout l, Node3D root, Node3D baked, List<(Greenery.Look, Transform3D)> trees)
    {
        var things = new List<(Mesh Mesh, Transform3D At)>();
        var shapes = new Dictionary<Mesh, Vector3[]>();
        var looks = new Dictionary<Mesh, Greenery.Look?>();
        Vector3[] Faces(Mesh mesh) => shapes.TryGetValue(mesh, out var f) ? f : shapes[mesh] = mesh.GetFaces();
        void Cover(Mesh mesh, Transform3D t, bool ground)
        {
            var f = Faces(mesh);
            for (int k = 0; k + 2 < f.Length; k += 3) map.Triangle(t * f[k], t * f[k + 1], t * f[k + 2], ground);
        }
        void Walk(Node n, Transform3D parent)
        {
            var t = n is Node3D n3 ? parent * n3.Transform : parent;
            if (n is MeshInstance3D { Mesh: { } mesh })
            {
                string name = n.Name;
                if (name.StartsWith("Ground") || name.StartsWith("Embankments")) Cover(mesh, t, true);
                else
                {
                    if (!looks.TryGetValue(mesh, out var look)) looks[mesh] = look = Greenery.For(mesh);
                    if (look == null) things.Add((mesh, t));
                    else if (look.End == 0 && mesh.GetAabb().Size is var s && s.Y > s.X * 0.6f && s.X * t.Basis.X.Length() < 25f) trees.Add((look, t));
                }
            }
            else if (n is MultiMeshInstance3D { Multimesh: { Mesh: { } each } many })
                for (int k = 0; k < many.InstanceCount; k++) things.Add((each, t * many.GetInstanceTransform(k)));
            foreach (var c in n.GetChildren()) Walk(c, t);
        }
        Walk(baked, Transform3D.Identity);
        foreach (var child in root.GetChildren()) Walk(child, Transform3D.Identity);
        foreach (var (mesh, t) in things)
        {
            var box = mesh.GetAabb();
            // Small things by their box, large ones by their faces.
            if (Mathf.Max(box.Size.X * t.Basis.X.Length(), box.Size.Z * t.Basis.Z.Length()) < 9f) map.Box(box, t);
            else Cover(mesh, t, false);
        }
        if (l.HasWater)
            for (int c = 0; c < map.Taken.Length; c++)
                if (!map.Taken[c] && l.WaterDistance(map.X0 + c % map.W + 0.5f, map.Z0 + c / map.W + 0.5f) > -0.8f) map.Taken[c] = true;
    }

    /// <summary>Nothing grows between the barriers; and how far each square is from the lap.</summary>
    private static void KeepOffTheTrack(Map map, TrackLayout l)
    {
        var walls = new[] { new float[l.N], new float[l.N] };
        foreach (var side in walls) Array.Fill(side, TrackBuilder.RoadUnit(l) * 0.5f + 1f);
        foreach (var bay in TrackBuilder.WallBays)
        {
            var w = walls[bay.Side < 0 ? 0 : 1];
            int at = l.IndexOf(bay.Arc / l.LapLength);
            for (int k = -4; k <= 4; k++) { int i = ((at + k) % l.N + l.N) % l.N; w[i] = Mathf.Max(w[i], bay.Distance + 0.5f); }
        }
        for (int i = 0; i < l.N; i++)
            for (int s = 0; s < 2; s++)
                for (float d = 0; d <= walls[s][i]; d += 0.45f)
                {
                    var p = l.Center[i] + l.Side[i] * (s == 0 ? -d : d);
                    int c = map.At(p.X, p.Z);
                    if (c < 0) continue;
                    if (!l.Aloft(i)) map.Taken[c] = true;
                    if (d == 0) map.Road[c] = 0;
                }
        // Two sweeps over the map spread the distance to the lap.
        int w0 = map.W, h0 = map.H;
        var r = map.Road;
        void Near(int c, int o, float d) { if (r[o] + d < r[c]) r[c] = r[o] + d; }
        for (int k = 1; k < h0; k++) for (int i = 1; i < w0 - 1; i++) { int c = k * w0 + i; Near(c, c - 1, 1); Near(c, c - w0, 1); Near(c, c - w0 - 1, 1.414f); Near(c, c - w0 + 1, 1.414f); }
        for (int k = h0 - 2; k >= 0; k--) for (int i = w0 - 2; i > 0; i--) { int c = k * w0 + i; Near(c, c + 1, 1); Near(c, c + w0, 1); Near(c, c + w0 + 1, 1.414f); Near(c, c + w0 - 1, 1.414f); }
    }
}
