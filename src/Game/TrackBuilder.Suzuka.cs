using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain.Track;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Suzuka's dressing: the bridge that carries the back straight over the road from Degner to the hairpin (the circuit is a
/// figure of eight), the pit building, the big wheel of the amusement park behind the start straight, and woods of cedar
/// and broadleaf with the cherry trees in blossom. Models: tools/blender/make_suzuka.py (assets/props/suzuka).
/// </summary>
public static partial class TrackBuilder
{
    public const string SuzukaDir = PropsDir + "suzuka/";

    /// <summary>Real metres to world units for the Suzuka models.</summary>
    private const float SuzukaScale = 0.38f;

    private static readonly PitBuildingSpec SuzukaPits = new(SuzukaDir, SuzukaScale, 12f, 9f, 9f,
        "suzuka_pits_bay.glb", "suzuka_pits_end_a.glb", "suzuka_pits_end_b.glb", 14f) { LedgeM = 0.9f, EaveM = 12.4f, EaveHeightM = 12.3f };

    public static bool IsSuzuka(TrackDefinition def) => def.Id == "suzuka-circuit";

    private static void BuildSuzuka(Node3D root, TrackLayout l, List<Structure> structures)
    {
        var rng = new SeededRandom(0x1962_0920);
        var reach = SurfaceReach(l);
        float Clearance(Vector3 p) => Mathf.Sqrt(l.DistanceSqToLine(p, 2)) - reach(p);
        _fp = new Footprints();
        foreach (var st in structures) _fp.Add(st);

        AddFlyover(root, l);
        AddWheelStand(root, l, structures);

        // Cherry trees in rows and clumps round the start straight and the Esses; cedars and broadleaf woods to the west.
        string[] kinds = { "sakura.glb", "sugi.glb", "kusunoki.glb" };
        if (!ResourceLoader.Exists(SuzukaDir + kinds[0])) { AddScenery(root, l, structures); return; }
        var trees = kinds.Select(_ => new List<Transform3D>()).ToArray();
        float middle = (l.Min.X + l.Max.X) / 2, breadth = l.Size.X;
        int planted = 0;
        for (int k = 0; k < 9000 && planted < 1350; k++)
        {
            var p = l.Min + new Vector3((float)rng.Next() * l.Size.X, 0, (float)rng.Next() * l.Size.Z) * 1.5f - new Vector3(l.Size.X, 0, l.Size.Z) * 0.25f;
            float clear = Clearance(p);
            if (clear < 4.5f || clear < 12f && rng.Next() < 0.5) continue;
            if (Mathf.Sin(p.X * 0.067f + 0.4f) * Mathf.Cos(p.Z * 0.071f + 1.1f) > 0.55f) continue;            // clearings
            if (NearAny(structures, p, 2.4f) || _fp.Overlaps(p, Vector3.Right, 1.4f, 1.4f)) continue;
            double east = 0.5 + (p.X - middle) / breadth;
            double grove = 0.5 + 0.5 * Math.Sin(p.X * 0.05 - p.Z * 0.037) + (rng.Next() - 0.5) * 0.7;
            int kind = clear < 22 && grove < 0.12 + 0.55 * east ? 0 : grove > 0.55 ? 1 : 2;
            var b = Basis.Identity.Rotated(Vector3.Up, (float)rng.Next() * Mathf.Tau).Scaled(Vector3.One * (0.8f + (float)rng.Next() * 0.4f));
            trees[kind].Add(new Transform3D(b, p with { Y = l.TerrainHeight(p.X, p.Z) - 0.08f }));
            _fp.Add(p, Vector3.Right, 0.55f, 0.55f);
            planted++;
        }
        for (int k = 0; k < kinds.Length; k++) AddMultiChunked(root, SuzukaDir + kinds[k], SuzukaScale, trees[k], 160);
        FlushSilverstone(root);
        AddScenery(root, l, structures);
    }

    // ---------- The crossover ----------

    /// <summary>
    /// The deck of the back straight over the lower road and its approaches: open from one barrier of the road below to the
    /// other (the abutments run along it, at the angle the two roads cross), and held by walls down to the ground beyond.
    /// </summary>
    private static void AddFlyover(Node3D root, TrackLayout l)
    {
        const float depth = 0.75f;                                                // of the deck, over the road
        int first = Enumerable.Range(0, l.N).First(l.Aloft), count = Enumerable.Range(0, l.N).Count(l.Aloft);
        int from = first * TrackLayout.Sub - 3, n = (count - 1) * TrackLayout.Sub + 6;
        var walls = new[] { WallDistances(l, -1f), WallDistances(l, 1f) };

        // The road below, and how far from its middle the abutments stand.
        int under = l.IndexOf(SuzukaLandmarks.Underpass), near = Mathf.CeilToInt(12f / (l.LapLength / l.N));
        var below = Enumerable.Range(under - near, 2 * near + 1).Select(i => l.Center[Mathf.PosMod(i, l.N)]).ToList();
        float clear = Enumerable.Range((under - near / 2) * TrackLayout.Sub, near * TrackLayout.Sub).Max(k => Mathf.Max(walls[0][Mathf.PosMod(k, l.Stations)], walls[1][Mathf.PosMod(k, l.Stations)])) + 0.55f;
        bool OverRoad(Vector3 p) => below.Any(q => (q - p).FlatY().LengthSquared() < clear * clear);

        var deck = new SurfaceTool(); deck.Begin(Mesh.PrimitiveType.Triangles);
        var wall = new SurfaceTool(); wall.Begin(Mesh.PrimitiveType.Triangles);
        var trim = new SurfaceTool(); trim.Begin(Mesh.PrimitiveType.Triangles);
        var band = new SurfaceTool(); band.Begin(Mesh.PrimitiveType.Triangles);
        void Quad(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 facing)
        {
            var nrm = (b - a).Cross(c - a).Normalized();
            bool turned = nrm.Dot(facing) > 0;                                    // clockwise seen from its front
            if (!turned) nrm = -nrm;
            foreach (var v in turned ? new[] { a, c, b, a, d, c } : new[] { a, b, c, a, c, d }) { st.SetNormal(nrm); st.AddVertex(v); }
        }
        float Ground(Vector3 p) => Mathf.Min(l.TerrainHeight(p.X, p.Z) - 0.6f, p.Y - 0.3f);

        var line = Enumerable.Range(0, n + 1).Select(k => l.StationAt(from + k)).ToArray();
        Vector3 Edge(int k, int s)
        {
            var (c, across) = line[k];
            return c + across * ((s == 0 ? -1 : 1) * (walls[s][Mathf.PosMod(from + k, l.Stations)] + 0.8f)) + Vector3.Down * 0.13f;
        }
        var edges = new[] { 0, 1 }.Select(s => Enumerable.Range(0, n + 1).Select(k => Edge(k, s)).ToArray()).ToArray();
        // Where each edge goes over the road below, from the first station to the last.
        var open = new[] { 0, 1 }.Select(s =>
        {
            var over = Enumerable.Range(0, n + 1).Where(k => OverRoad(edges[s][k])).ToList();
            return over.Count == 0 ? (From: n / 2, To: n / 2) : (From: Math.Max(over[0] - 1, 0), To: Math.Min(over[^1] + 1, n));
        }).ToArray();

        for (int k = 0; k < n; k++)
        {
            Quad(deck, edges[0][k], edges[1][k], edges[1][k + 1], edges[0][k + 1], Vector3.Up);
            for (int s = 0; s < 2; s++)
            {
                var (a, b) = (edges[s][k], edges[s][k + 1]);
                var away = line[k].Side * (s == 0 ? -1f : 1f);
                bool spans = k >= open[s].From && k < open[s].To;
                // The parapet: a low kerb on top, the edge beam outside with a band of colour along it.
                Vector3 up = Vector3.Up * 0.2f, lip = away * 0.14f, drop = Vector3.Down * 0.6f;
                Quad(trim, a + up, b + up, b + up + lip, a + up + lip, Vector3.Up);
                Quad(trim, a, b, b + up, a + up, -away);
                Quad(trim, a + up + lip, b + up + lip, b + lip + drop, a + lip + drop, away);
                Quad(trim, a + lip + drop, b + lip + drop, b + drop, a + drop, Vector3.Down);
                var thick = lip + away * 0.02f;
                Quad(band, a + thick + Vector3.Down * 0.06f, b + thick + Vector3.Down * 0.06f, b + thick + Vector3.Down * 0.24f, a + thick + Vector3.Down * 0.24f, away);
                if (spans)
                    Quad(wall, a + drop, b + drop, b + Vector3.Down * depth, a + Vector3.Down * depth, away);
                else
                    Quad(wall, a + drop, b + drop, b with { Y = Ground(b) }, a with { Y = Ground(a) }, away);
            }
        }
        // Underneath, and the beams along it.
        int lo = Mathf.Min(open[0].From, open[1].From), hi = Mathf.Max(open[0].To, open[1].To);
        for (int k = lo; k < hi; k++)
        {
            Vector3 At(int j, float u) => edges[0][j].Lerp(edges[1][j], u) + Vector3.Down * depth;
            Quad(wall, At(k, 0), At(k, 1), At(k + 1, 1), At(k + 1, 0), Vector3.Down);
            for (int q = 1; q < 6; q++)
            {
                float u = q / 6f, w = 0.022f;
                var rib = Vector3.Down * 0.22f;
                Quad(trim, At(k, u - w) + rib, At(k, u + w) + rib, At(k + 1, u + w) + rib, At(k + 1, u - w) + rib, Vector3.Down);
                Quad(trim, At(k, u - w), At(k + 1, u - w), At(k + 1, u - w) + rib, At(k, u - w) + rib, -line[k].Side);
                Quad(trim, At(k, u + w), At(k + 1, u + w), At(k + 1, u + w) + rib, At(k, u + w) + rib, line[k].Side);
            }
        }
        // The abutments, along the road below.
        var ahead = (line[n].Centre - line[0].Centre).FlatY().Normalized();
        foreach (var (k0, k1, facing) in new[] { (open[0].From, open[1].From, ahead), (open[0].To, open[1].To, -ahead) })
        {
            Vector3 a = edges[0][k0], b = edges[1][k1];
            const int parts = 8;
            for (int q = 0; q < parts; q++)
            {
                Vector3 c = a.Lerp(b, (float)q / parts), d = a.Lerp(b, (q + 1f) / parts);
                Quad(wall, c, d, d with { Y = Ground(d) }, c with { Y = Ground(c) }, facing);
            }
        }
        deck.SetMaterial(new StandardMaterial3D { ResourceName = "FlyoverDeck", AlbedoColor = new Color("#83858a"), Roughness = 0.9f });
        wall.SetMaterial(new StandardMaterial3D { ResourceName = "FlyoverWall", AlbedoColor = new Color("#a9a8a2"), Roughness = 0.95f });
        trim.SetMaterial(new StandardMaterial3D { ResourceName = "FlyoverTrim", AlbedoColor = new Color("#dcdcd6"), Roughness = 0.8f });
        band.SetMaterial(new StandardMaterial3D { ResourceName = "FlyoverBand", AlbedoColor = new Color("#c62a32"), Roughness = 0.6f });
        var mesh = deck.Commit();
        wall.Commit(mesh);
        trim.Commit(mesh);
        band.Commit(mesh);
        root.AddChild(new MeshInstance3D { Name = "PuenteSuzuka", Mesh = mesh });
    }

    // ---------- The big wheel ----------

    /// <summary>Radius of the wheel and height of its hub above the ground.</summary>
    internal const float WheelRadius = 7.2f, WheelHub = 8.6f;

    /// <summary>Where the wheel stands: behind the main grandstand, towards the last corner, its axle across the straight.</summary>
    private static Transform3D? WheelSite(TrackLayout l)
    {
        int i = l.IndexOf(0.968);
        var side = l.Side[i] * -l.PitSign;
        for (float d = 24; d < 50; d += 1)
        {
            var p = l.Center[i] + side * d;
            if (l.DistanceSqToLine(p, 1) < 22 * 22) continue;
            return new Transform3D(Facing(-side), p with { Y = l.TerrainHeight(p.X, p.Z) });
        }
        return null;
    }

    private static void AddWheelStand(Node3D root, TrackLayout l, List<Structure> structures)
    {
        if (WheelSite(l) is not { } site) return;
        var white = new SurfaceTool(); white.Begin(Mesh.PrimitiveType.Triangles);
        var grey = new SurfaceTool(); grey.Begin(Mesh.PrimitiveType.Triangles);
        Vector3 W(float x, float y, float z) => site * new Vector3(x, y, z);
        float low = GroundUnder(l, site.Origin, site.Basis, 4.6f, 2.4f) - site.Origin.Y - 0.3f;
        // The platform, with its steps, and a pair of legs each side of the wheel.
        void Box(SurfaceTool st, Vector3 min, Vector3 max)
        {
            var size = (max - min) / 2;
            var c = (max + min) / 2;
            Bar(st, W(c.X - size.X, c.Y, c.Z), W(c.X + size.X, c.Y, c.Z), site.Basis.Y * size.Y, site.Basis.Z * size.Z);
        }
        Box(grey, new Vector3(-4.6f, low, -2.4f), new Vector3(4.6f, 0.45f, 2.4f));
        Box(white, new Vector3(-1.6f, 0.45f, 1.7f), new Vector3(1.6f, 1.5f, 2.3f));
        foreach (float z in new[] { -1f, 1f })
        {
            foreach (float x in new[] { -1f, 1f }) Bar(white, W(x * 3.9f, 0.3f, z * 1.9f), W(x * 0.15f, WheelHub, z * 0.85f), site.Basis.X * 0.2f, site.Basis.Z * 0.16f);
            Bar(white, W(-2.1f, 4.1f, z * 1.43f), W(2.1f, 4.1f, z * 1.43f), site.Basis.Y * 0.1f, site.Basis.Z * 0.1f);
        }
        Bar(grey, W(0, WheelHub, -1.05f), W(0, WheelHub, 1.05f), site.Basis.X * 0.3f, site.Basis.Y * 0.3f);
        white.SetMaterial(new StandardMaterial3D { ResourceName = "WheelSteel", AlbedoColor = new Color("#eef0f0"), Roughness = 0.5f });
        grey.SetMaterial(new StandardMaterial3D { ResourceName = "WheelBase", AlbedoColor = new Color("#9aa0a4"), Roughness = 0.8f });
        var mesh = white.Commit();
        grey.Commit(mesh);
        root.AddChild(new MeshInstance3D { Name = "NoriaBase", Mesh = mesh });
        structures.Add(new Structure(site.Origin, 0, 11f, WheelHub + WheelRadius, false));
        _fp.Add(site.Origin, site.Basis.X, WheelRadius + 0.8f, 3.2f);
    }
}

/// <summary>The turning part of Suzuka's big wheel: the rim and its cabins, which stay upright.</summary>
public partial class FerrisWheel : Node3D
{
    private const int Cabins = 20;
    private const float Speed = 0.045f;                                            // rad/s: a turn every couple of minutes
    private readonly MultiMesh? _cabins;
    private readonly Node3D? _rim;
    private float _turn;

    public FerrisWheel() { }

    public FerrisWheel(Transform3D site)
    {
        Name = "FerrisWheel";
        Transform = site;
        const float r = TrackBuilder.WheelRadius;
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        Vector3 On(float turn, float radius, float z) => new(Mathf.Cos(turn) * radius, Mathf.Sin(turn) * radius, z);
        for (int k = 0; k < Cabins * 2; k++)
        {
            float a = Mathf.Tau * k / (Cabins * 2), b = Mathf.Tau * (k + 1) / (Cabins * 2);
            foreach (float z in new[] { -0.55f, 0.55f })
            {
                TrackBuilder.Bar(st, On(a, r, z), On(b, r, z), On(a, 0.09f, 0), Vector3.Back * 0.07f);
                TrackBuilder.Bar(st, On(a, r * 0.86f, z), On(b, r * 0.86f, z), On(a, 0.05f, 0), Vector3.Back * 0.05f);
                if (k % 2 == 0) TrackBuilder.Bar(st, On(a, 0.3f, z * 1.2f), On(a, r, z), On(a + Mathf.Pi / 2, 0.045f, 0), Vector3.Back * 0.045f);
            }
            if (k % 2 == 0) TrackBuilder.Bar(st, On(a, r, -0.55f), On(a, r, 0.55f), On(a, 0.06f, 0), On(a + Mathf.Pi / 2, 0.06f, 0));
        }
        st.SetMaterial(new StandardMaterial3D { AlbedoColor = new Color("#f4f5f3"), Roughness = 0.5f });
        _rim = new Node3D { Position = Vector3.Up * TrackBuilder.WheelHub };
        _rim.AddChild(new MeshInstance3D { Mesh = st.Commit() });
        AddChild(_rim);

        var mesh = new ArrayMesh();
        void Part(Vector3 size, Vector3 at, Color colour, bool tinted)
        {
            var box = new SurfaceTool();
            box.CreateFrom(new BoxMesh { Size = size }, 0);
            var moved = new SurfaceTool();
            moved.AppendFrom(box.Commit(), 0, new Transform3D(Basis.Identity, at));
            moved.SetMaterial(new StandardMaterial3D { AlbedoColor = colour, Roughness = 0.45f, VertexColorUseAsAlbedo = tinted });
            moved.Commit(mesh);
        }
        Part(new Vector3(0.8f, 0.4f, 0.8f), new Vector3(0, -0.75f, 0), Colors.White, true);
        Part(new Vector3(0.74f, 0.36f, 0.74f), new Vector3(0, -0.38f, 0), new Color("#22303a"), false);
        Part(new Vector3(0.86f, 0.14f, 0.86f), new Vector3(0, -0.14f, 0), Colors.White, true);
        _cabins = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = mesh, InstanceCount = Cabins };
        string[] colours = { "#d9363e", "#f2b632", "#2f9e6e", "#2c7fc4", "#e9e7e1" };
        for (int k = 0; k < Cabins; k++) _cabins.SetInstanceColor(k, new Color(colours[k % colours.Length]));
        AddChild(new MultiMeshInstance3D { Multimesh = _cabins, Position = Vector3.Up * TrackBuilder.WheelHub });
        Place();
    }

    private void Place()
    {
        if (_cabins == null || _rim == null) return;
        _rim.Rotation = new Vector3(0, 0, _turn);
        for (int k = 0; k < Cabins; k++)
        {
            float a = _turn + Mathf.Tau * k / Cabins;
            _cabins.SetInstanceTransform(k, new Transform3D(Basis.Identity, new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0) * TrackBuilder.WheelRadius));
        }
    }

    public override void _Process(double delta)
    {
        _turn = Mathf.PosMod(_turn + Speed * (float)delta, Mathf.Tau);
        Place();
    }
}
