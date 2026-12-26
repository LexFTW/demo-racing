using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// The paddock behind the pit building, laid out like a European Grand Prix: from the garages outwards, each
/// team's trucks and tyres behind its own garage, the walkway, the row of motorhomes (same order as the
/// garages, in the team's colour and with its badge), and then the media centre, the television compound, the
/// medical centre and the helipad, all inside a fence with turnstiles at the end of the walkway.
///
/// It is built at runtime, not baked: the order, colours and signs come from <see cref="Teams"/> and
/// <see cref="PitBoxes"/>. Models: tools/blender/make_paddock.py; signs: tools/paddock/make_signs.py.
///
/// Everything is placed in the pit building's own axes: <c>a</c> along it in driving direction, from its first
/// garage door, and <c>d</c> away from the track, from the line of the doors.
/// </summary>
public sealed partial class Paddock : Node3D
{
    private const string Dir = "res://assets/props/paddock/";
    private const float S = 0.38f;                 // world units per metre, as the pit buildings
    private const float Clear = 5.4f;              // nothing closer than this to another road's centre line

    // Rows, as distances (d) from the garage doors: the building is 18 m deep.
    private const float BackWall = 6.85f, TruckRow = 9.75f, WalkFrom = 12.1f, WalkTo = 15.0f, HomeRow = 16.95f, HomeBack = 18.85f;
    private const float HomePitch = 3.85f;
    private const float MaxLength = 48.1f;          // room for eleven motorhomes
    // Rows of team_signs.png: the teams, then these.
    private const int SignPaddock = 11, SignMedia = 12, SignMedical = 13, SignInterviews = 14, SignRows = 15;

    /// <summary>Circuits that have it (Barcelona is the first one).</summary>
    public static bool Has(TrackDefinition def) => def.Id == "barcelona-circuit" && ResourceLoader.Exists(Dir + "motorhome_a.glb");

    /// <summary>What the rest of the scenery, the marshals and the cameras keep clear of: centre, size and height.</summary>
    public readonly List<(Vector3 Position, float Size, float Height)> Occupied = new();

    private readonly TrackLayout _layout;
    private readonly Vector3 _origin, _along, _away;
    private readonly float _length, _end;             // the pit building, and as much of it as the paddock runs along
    private readonly Random _rng = new(29);
    private readonly Dictionary<string, List<(Transform3D At, Color Tint)>> _models = new();
    private readonly SurfaceTool _signs = new();
    private readonly List<(Vector3 Position, float Yaw, string Model, Color Shirt)> _people = new();

    public static Paddock? Create(TrackLayout layout) =>
        Has(layout.Def) && TrackBuilder.PitDoors.Count >= 12 ? new Paddock(layout) : null;

    private Paddock(TrackLayout layout)
    {
        Name = "PaddockF1";
        _layout = layout;
        var doors = TrackBuilder.PitDoors;
        _origin = doors[0].Foot;
        var axis = (doors[^1].Foot - _origin) with { Y = 0 };
        _length = axis.Length();
        _end = Mathf.Min(_length, MaxLength);
        _along = axis / _length;
        _away = new Vector3(-_along.Z, 0, _along.X);
        if (_away.Dot(doors[0].Facing) > 0) _away = -_away;
        _signs.Begin(Mesh.PrimitiveType.Triangles);

        var outline = Outline();
        AddPavement(outline);
        AddFence(outline);
        AddTeams();
        AddPress();
        AddServices();
        AddGate();
        AddWalkers();
        Flush();
        for (float a = 1; a < _end + 3; a += 3.5f)
            for (float d = BackWall + 2; d < 36; d += 3.5f)
                if (Geometry2D.IsPointInPolygon(new Vector2(a, d), outline)) Occupied.Add((At(a, d), 3.5f, 0));
    }

    // ---------------------------------------------------------------- placing

    /// <summary>The ground, with the bank that carries the pit building where it stands above the terrain (see TrackBuilder.BuildFoundations).</summary>
    private float Height(Vector3 p)
    {
        float terrain = _layout.TerrainHeight(p.X, p.Z);
        float outside = (p - _origin).Dot(_away) - BackWall;
        return Mathf.Max(terrain, Mathf.Lerp(_origin.Y, terrain, Mathf.SmoothStep(0, 4.4f, outside)));
    }

    private Vector3 At(float a, float d)
    {
        var p = _origin + _along * a + _away * d;
        p.Y = Height(p) + 0.06f;
        return p;
    }

    /// <summary>True if the rectangle (half sizes in a and d) keeps off every road.</summary>
    private bool Free(float a, float d, float ha, float hd)
    {
        foreach (float u in new[] { -1f, 0f, 1f })
            foreach (float v in new[] { -1f, 0f, 1f })
                if (_layout.DistanceSqToLine(At(a + u * ha, d + v * hd), 1) < Clear * Clear) return false;
        return true;
    }

    /// <summary>The frame of a building: upright, its front (+Z) towards <paramref name="front"/>, its floor level with the ground there.</summary>
    private Transform3D Upright(float a, float d, Vector3 front, float frontM)
    {
        var p = At(a, d);
        var threshold = p + front * (frontM * S);
        p.Y = Height(threshold) + 0.04f;
        return new Transform3D(new Basis(Vector3.Up.Cross(front).Normalized(), Vector3.Up, front).Scaled(Vector3.One * S), p);
    }

    /// <summary>The frame of something standing on its wheels or legs: it follows the slope.</summary>
    private Transform3D Lying(Vector3 p, Vector3 front)
    {
        var side = Vector3.Up.Cross(front).Normalized();
        var z = (front * 2 + Vector3.Up * (Height(p + front) - Height(p - front))).Normalized();
        var x = (side * 2 + Vector3.Up * (Height(p + side) - Height(p - side))).Normalized();
        var y = z.Cross(x).Normalized();
        return new Transform3D(new Basis(y.Cross(z).Normalized(), y, z).Scaled(Vector3.One * S), p with { Y = Height(p) + 0.06f });
    }

    private void Put(string model, Transform3D at, Color? tint = null)
    {
        if (!_models.TryGetValue(model, out var list)) _models[model] = list = new();
        list.Add((at, tint ?? Colors.White));
    }

    /// <summary>
    /// A sign (a row of team_signs.png) on a model: centre, right and up in the model's metres. With
    /// <paramref name="badge"/>, only the badge panel at its left.
    /// </summary>
    private void Sign(Transform3D on, int row, Vector3 centre, Vector3 right, Vector3 up, float width, bool badge = false)
    {
        float aspect = badge ? 288f / 176f : 1024f / 176f;
        var r = right * (width / 2);
        var u = up * (width / aspect / 2);
        float v0 = (row + 0.012f) / SignRows, v1 = (row + 0.988f) / SignRows, u1 = badge ? 288f / 1024f : 1;
        var normal = (on.Basis * right.Cross(up)).Normalized();
        var tl = on * (centre - r + u); var tr = on * (centre + r + u); var br = on * (centre + r - u); var bl = on * (centre - r - u);
        foreach (var (p, uv) in new[] { (tl, new Vector2(0, v0)), (tr, new Vector2(u1, v0)), (br, new Vector2(u1, v1)), (tl, new Vector2(0, v0)), (br, new Vector2(u1, v1)), (bl, new Vector2(0, v1)) })
        {
            _signs.SetNormal(normal);
            _signs.SetUV(uv);
            _signs.AddVertex(p);
        }
    }

    private static float YawTo(Vector3 facing) => Mathf.Atan2(facing.X, facing.Z);

    private void Person(Vector3 at, Vector3 facing, string model, Color shirt, float turn = 0.5f) =>
        _people.Add((at, YawTo(facing) + ((float)_rng.NextDouble() - 0.5f) * turn * 2, model, shirt));

    private static readonly Color[] GuestShirts =
    {
        new("#f2f2f2"), new("#f2f2f2"), new("#1b1b1f"), new("#0b2a5b"), new("#8fb4d8"), new("#d9c7a0"), new("#7a7a80"), new("#b23a3a"), new("#4b6b4f"),
    };

    private Color Guest() => GuestShirts[_rng.Next(GuestShirts.Length)];

    // ---------------------------------------------------------------- the ground

    /// <summary>The fence line in (a, d), from the corner of the building at its start round to the other one.</summary>
    private Vector2[] Outline() => new Vector2[]
    {
        new(-0.8f, BackWall), new(-0.4f, 13.0f), new(1.0f, 15.9f), new(7.3f, 19.35f), new(12f, 21.4f), new(20f, 25.6f), new(30f, 30.5f),
        new(36f, 33.6f), new(42f, 33.6f), new(45.5f, 28f), new(47.8f, 23.5f), new(_end + 2.7f, 19.2f), new(_end + 3.3f, WalkTo + 0.45f),
        new(_end + 3.3f, WalkFrom - 0.45f), new(_end + 2.9f, BackWall),
    };

    private void AddPavement(Vector2[] outline)
    {
        // Strips across the paddock: dense enough to follow the ground, their ends on the fence line.
        float Far(float a)
        {
            float d = BackWall;
            for (int k = 0; k + 1 < outline.Length; k++)
            {
                var (p, q) = (outline[k], outline[k + 1]);
                if (a < Mathf.Min(p.X, q.X) || a > Mathf.Max(p.X, q.X) || Mathf.IsEqualApprox(p.X, q.X)) continue;
                d = Mathf.Max(d, Mathf.Lerp(p.Y, q.Y, (a - p.X) / (q.X - p.X)));
            }
            return d;
        }
        var asphalt = new Color("#66686b");
        var walk = new Color("#a3a4a3");
        var line = new Color("#d8d8d4");
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        float a0 = -0.7f, a1 = _end + 3.25f;
        int na = Mathf.CeilToInt((a1 - a0) / 0.8f);
        void Quad(float aa, float ab, float d0a, float d1a, float d0b, float d1b, Color c, float lift)
        {
            var up = Vector3.Up * lift;
            var p = new[] { At(aa, d0a) + up, At(ab, d0b) + up, At(ab, d1b) + up, At(aa, d1a) + up };
            var n = (p[1] - p[0]).Cross(p[2] - p[0]).Normalized();
            bool flip = n.Y < 0;
            foreach (int k in flip ? new[] { 0, 1, 2, 0, 2, 3 } : new[] { 0, 2, 1, 0, 3, 2 })
            {
                st.SetNormal(flip ? -n : n);
                st.SetColor(c);
                st.AddVertex(p[k]);
            }
        }
        for (int k = 0; k < na; k++)
        {
            float aa = Mathf.Lerp(a0, a1, (float)k / na), ab = Mathf.Lerp(a0, a1, (float)(k + 1) / na);
            float fa = Far(aa), fb = Far(ab);
            int nd = Mathf.CeilToInt((Mathf.Max(fa, fb) - BackWall) / 0.8f);
            for (int j = 0; j < nd; j++)
                Quad(aa, ab, Mathf.Lerp(BackWall, fa, (float)j / nd), Mathf.Lerp(BackWall, fa, (float)(j + 1) / nd),
                    Mathf.Lerp(BackWall, fb, (float)j / nd), Mathf.Lerp(BackWall, fb, (float)(j + 1) / nd), asphalt, 0);
            // The walkway, paler, between two painted lines.
            for (float d = WalkFrom; d < WalkTo - 0.1f && Mathf.Min(fa, fb) > WalkTo; d += (WalkTo - WalkFrom) / 4)
                Quad(aa, ab, d, d + (WalkTo - WalkFrom) / 4, d, d + (WalkTo - WalkFrom) / 4, walk, 0.02f);
            if (Mathf.Min(fa, fb) > WalkTo)
                foreach (float d in new[] { WalkFrom, WalkTo - 0.07f }) Quad(aa, ab, d, d + 0.07f, d, d + 0.07f, line, 0.03f);
        }
        AddChild(new MeshInstance3D
        {
            Name = "Pavement", Mesh = st.Commit(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.95f },
        });
    }

    private void AddFence(Vector2[] outline)
    {
        for (int k = 0; k + 1 < outline.Length; k++)
        {
            if (k == outline.Length - 3) continue;                       // the turnstiles
            var (p, q) = (outline[k], outline[k + 1]);
            int panels = Mathf.Max(1, Mathf.RoundToInt(p.DistanceTo(q) / (4 * S)));
            for (int j = 0; j < panels; j++)
            {
                var u = p.Lerp(q, (float)j / panels); var v = p.Lerp(q, (j + 1f) / panels);
                var from = At(u.X, u.Y); var to = At(v.X, v.Y);
                var x = (to - from) / (4 * S);                           // stretched to close the gap
                var z = x.Cross(Vector3.Up).Normalized();
                Put("fence", new Transform3D(new Basis(x * S, Vector3.Up * S, z * S), (from + to) / 2));
            }
        }
    }

    // ---------------------------------------------------------------- the teams

    private void AddTeams()
    {
        var boxes = PitBoxes.Layout(_layout.Def, Teams.All.Select(t => t.Id));
        var toTrack = -_away;
        string[] designs = { "motorhome_a", "motorhome_b", "motorhome_c" };
        float firstHome = _end + 0.5f - HomePitch * (Teams.All.Count - 1);
        for (int k = 0; k < Teams.All.Count; k++)
        {
            var team = Teams.All[k];
            var tint = new Color(team.Color);
            // Trucks and tyres behind the team's own garage.
            var box = _layout.Pose(boxes[team.Id], 0).Item1;
            float a = Mathf.Clamp((box - _origin).Dot(_along), 1.3f, _end - 0.4f);
            foreach (float side in new[] { -1f, 1f })
            {
                float ta = a + side * 1.45f;
                if (!Free(ta, TruckRow, 0.5f, 2.4f)) continue;
                var truck = Lying(At(ta, TruckRow), _away);
                Put("truck", truck, tint);
                Sign(truck, k, new Vector3(0, 4.07f, -1.9f), Vector3.Forward * side, Vector3.Left * side, 9.2f);
                foreach (float s in new[] { -1f, 1f }) Sign(truck, k, new Vector3(s * 1.295f, 2.75f, -1.9f), Vector3.Forward * s, Vector3.Up, 8.6f);
            }
            foreach (float d in new[] { TruckRow - 1.9f, TruckRow - 0.6f })
                Put("tyre_rack", Lying(At(a + ((float)_rng.NextDouble() - 0.5f) * 0.2f, d), _away));
            for (int m = 0; m < 2; m++)
                Person(At(a + (m - 0.5f) * 0.7f, TruckRow + 0.5f + (float)_rng.NextDouble() * 1.2f), m == 0 ? toTrack : _away, m == 0 ? "crew_work" : "crew_stand", tint, 1.2f);

            // Its motorhome across the walkway.
            float h = firstHome + k * HomePitch;
            if (!Free(h, HomeRow, HomePitch / 2 - 0.1f, 1.8f)) { GD.Print($"[paddock] no room for {team.Id}"); continue; }
            string design = designs[k % 3];
            var home = Upright(h, HomeRow, toTrack, 5.2f);
            Put(design, home, tint);
            Occupied.Add((home.Origin, 3.7f, 10.5f * S));
            Sign(home, k, new Vector3(0, design == "motorhome_b" ? 4.05f : 3.98f, design switch { "motorhome_a" => 4.26f, "motorhome_b" => 4.22f, _ => 4.56f }), Vector3.Right, Vector3.Up, 8.6f);
            Sign(home, k, new Vector3(0, 6.4f, design == "motorhome_a" ? -4.79f : -4.83f), Vector3.Left, Vector3.Up, 8.8f);
            if (design == "motorhome_b") Sign(home, k, new Vector3(0, 10.40f, 0), Vector3.Right, Vector3.Forward, 7.6f, badge: true);
            if (design == "motorhome_a") Sign(home, k, new Vector3(0, 10.05f, 0.2f), Vector3.Right, Vector3.Forward, 8.8f);

            // On its deck and terrace: guests, and somebody from the team.
            Person(home * new Vector3(-2.6f, 0.15f, 4.4f), toTrack, "crew_stand", tint);
            Person(home * new Vector3(2.9f, 0.15f, 4.4f), toTrack, "fan_standing", Guest(), 1.5f);
            float terrace = design switch { "motorhome_a" => 10.05f, "motorhome_b" => 7.9f, _ => 9.0f };
            for (int g = 0; g < 3; g++)
                Person(home * new Vector3(design == "motorhome_c" ? (g - 1) * 3.4f + (g == 1 ? 2.6f : 0) : (g - 1) * 2.6f + 1.2f, terrace, 3.3f), toTrack, "fan_standing", g == 0 ? tint : Guest(), 1.2f);
            if (k + 1 < Teams.All.Count) Put("planter", Lying(At(h + HomePitch / 2, WalkTo + 0.1f), toTrack));
        }
        // Tables with the teams' parasols on the edge of the walkway, between every other pair of trucks.
        for (int k = 0; k < Teams.All.Count; k += 2)
        {
            float a = (_layout.Pose(boxes[Teams.All[k].Id], 0).Item1 - _origin).Dot(_along);
            Put("table_set", Lying(At(Mathf.Clamp(a, 1.3f, _end - 0.4f), WalkFrom + 0.25f), toTrack), new Color(Teams.All[k].Color));
        }
    }

    // ---------------------------------------------------------------- press and television

    private void AddPress()
    {
        var toTrack = -_away;
        // The interview pen, at the quiet end of the walkway: a driver in each stall, the press in front.
        const float penA = 3.0f, penD = 14.35f;
        var pen = Upright(penA, penD, toTrack, 0);
        Put("interview_pen", pen);
        for (int k = 0; k < 2; k++) Sign(pen, SignInterviews, new Vector3(k == 0 ? -2.3f : 2.3f, 1.75f, -2.35f), Vector3.Right, Vector3.Up, 4.4f);
        var stars = new[] { 2, 4, 1 };
        for (int k = 0; k < 3; k++)
        {
            float x = (k - 1) * 3.2f;
            Person(pen * new Vector3(x, 0.06f, -1.5f), toTrack, "crew_stand", new Color(Teams.All[stars[k]].Color), 0.2f);
            foreach (float dx in new[] { -0.9f, 0.7f }) Person(pen * new Vector3(x + dx, 0.06f, 0.15f), _away, "fan_standing", Guest(), 0.3f);
            Person(pen * new Vector3(x + (k == 0 ? 0f : 0.1f), 0.06f, 1.65f), _away, "crew_work", new Color("#1b1b1f"), 0.1f);
        }

        // The media centre behind the motorhomes, facing them across the service road.
        var media = Upright(24f, 23.3f, toTrack, 5f);
        Put("media_centre", media);
        Occupied.Add((media.Origin, 8f, 7f * S));
        Sign(media, SignMedia, new Vector3(0, 6.95f, 5.10f), Vector3.Right, Vector3.Up, 10f);
        Sign(media, SignMedia, new Vector3(0, 4.4f, -5.02f), Vector3.Left, Vector3.Up, 12f);
        for (int k = 0; k < 6; k++) Person(At(21f + k * 1.3f, 20.4f + (float)_rng.NextDouble() * 0.4f), k % 2 == 0 ? _along : -_along, "fan_standing", Guest(), 0.6f);

        // Television compound: outside-broadcast trucks side by side, dishes looking south, a link mast.
        for (int k = 0; k < 3; k++) Put("ob_truck", Lying(At(31.2f + k * 1.9f, 23.2f), k == 1 ? _away : toTrack));
        for (int k = 0; k < 3; k++) Put("dish", Lying(At(31.2f + k * 1.9f, 27.0f), new Vector3(0, 0, 1)));
        Put("mast", Upright(37.4f, 26.4f, toTrack, 0));
        for (int k = 0; k < 3; k++) Person(At(32.1f + k * 1.9f, 25.6f), k == 1 ? _along : toTrack, "crew_stand", new Color("#1d4f9c"), 1.5f);
    }

    private void AddServices()
    {
        var toTrack = -_away;
        var medical = Upright(43.4f, 22.6f, toTrack, 3.6f);
        Put("medical_centre", medical);
        Occupied.Add((medical.Origin, 4.4f, 4f * S));
        Sign(medical, SignMedical, new Vector3(0, 4.5f, 3.73f), Vector3.Right, Vector3.Up, 6.8f);
        Put("ambulance", Lying(At(40.0f, 22.2f), toTrack));
        var pad = Upright(39.4f, 30.2f, _along, 0);
        Put("helipad", pad);
        Put("helicopter", pad.TranslatedLocal(new Vector3(0, 0.1f, 1.2f)));
        Put("buggy", Lying(At(27.5f, 20.2f), _along));
        Put("buggy", Lying(At(46.4f, 19.9f), -_along));
        Put("buggy", Lying(At(7.2f, 13.1f), _along));
    }

    private void AddGate()
    {
        float a = _end + 3.3f, d = (WalkFrom + WalkTo) / 2;
        var gate = Upright(a, d, _along, 0);
        Put("gate", gate);
        Sign(gate, SignPaddock, new Vector3(0, 4.35f, 1.67f), Vector3.Right, Vector3.Up, 8.8f);
        Sign(gate, SignPaddock, new Vector3(0, 4.35f, -1.67f), Vector3.Left, Vector3.Up, 8.8f);
        foreach (float s in new[] { -1f, 1f }) Person(At(a + 0.6f, d + s * 1.1f), _along, "marshal_standing", new Color("#e8a100"), 0.4f);
        for (int k = 0; k < 4; k++) Person(At(a + 1.5f + k * 0.35f, d - 0.6f + (k % 2) * 0.7f), -_along, "fan_standing", Guest(), 0.4f);
    }

    // ---------------------------------------------------------------- people on the move

    private sealed record Walker(float D, float Speed, float Offset, float Look);

    private readonly List<Walker> _walkers = new();
    private MultiMesh? _walking;
    private double _time;
    private float _walkFrom, _walkLength;

    private void AddWalkers()
    {
        if (CrowdBuilder.PersonMesh("fan_standing") is not { } mesh) return;
        _walkFrom = 6.6f;
        _walkLength = _end + 2.6f - _walkFrom;
        const int count = 22;
        _walking = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true, Mesh = mesh, InstanceCount = count };
        for (int k = 0; k < count; k++)
        {
            bool back = k % 2 == 1;
            _walkers.Add(new Walker(Mathf.Lerp(WalkFrom + 0.9f, WalkTo - 0.55f, (float)_rng.NextDouble()), (back ? -1 : 1) * (0.42f + 0.25f * (float)_rng.NextDouble()),
                (k + (float)_rng.NextDouble() * 0.7f) * _walkLength * 2 / count, _rng.Next(64) / 64f));
            var shirt = (k % 3 == 0 ? new Color(Teams.All[_rng.Next(Teams.All.Count)].Color) : Guest()).SrgbToLinear();
            _walking.SetInstanceCustomData(k, new Color(shirt.R, shirt.G, shirt.B, _walkers[k].Look));
        }
        AddChild(new MultiMeshInstance3D
        {
            Name = "Walkers", Multimesh = _walking, MaterialOverride = CrowdBuilder.RunnerMaterial(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            VisibilityRangeEnd = 0, CustomAabb = new Aabb(At(_walkFrom, WalkFrom), Vector3.Zero).Expand(At(_walkFrom + _walkLength, WalkTo)).Expand(At(_walkFrom, WalkTo)).Expand(At(_walkFrom + _walkLength, WalkFrom)).Grow(1),
        });
        DrawWalkers();
    }

    public override void _Process(double delta)
    {
        _time += delta;
        // Nobody can tell them walking from further away.
        if (_walking == null || GetViewport().GetCamera3D() is not { } camera) return;
        if (camera.GlobalPosition.DistanceSquaredTo(GlobalTransform * At(_end / 2, WalkFrom)) > 90 * 90) return;
        DrawWalkers();
    }

    private void DrawWalkers()
    {
        for (int k = 0; k < _walkers.Count; k++)
        {
            var w = _walkers[k];
            float s = Mathf.PosMod(w.Offset + w.Speed * (float)_time, _walkLength);
            var basis = Basis.Identity.Rotated(Vector3.Up, YawTo(w.Speed > 0 ? _along : -_along)).Scaled(Vector3.One * 0.42f);
            _walking!.SetInstanceTransform(k, new Transform3D(basis, At(_walkFrom + s, w.D) + Vector3.Up * 0.02f));
            _walking.SetInstanceColor(k, CrowdBuilder.Stride(s * 9f, 0.6f, false));
        }
    }

    // ---------------------------------------------------------------- drawing

    private void Flush()
    {
        foreach (var (model, list) in _models)
        {
            if (LoadMesh(model) is not { } mesh) continue;
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = mesh, InstanceCount = list.Count };
            for (int k = 0; k < list.Count; k++)
            {
                mm.SetInstanceTransform(k, list[k].At);
                mm.SetInstanceColor(k, list[k].Tint);
            }
            bool small = model is "fence" or "tyre_rack" or "table_set" or "planter" or "buggy" or "interview_pen";
            AddChild(new MultiMeshInstance3D
            {
                Name = model, Multimesh = mm, VisibilityRangeEnd = small ? 170 : 0,
                CastShadow = small ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On,
            });
        }
        AddChild(new MeshInstance3D
        {
            Name = "Signs", Mesh = _signs.Commit(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoTexture = GD.Load<Texture2D>(Dir + "team_signs.png"), Roughness = 0.6f, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
            },
        });
        AddChild(CrowdBuilder.CreateGroup("PaddockPeople", _people, 5));
    }

    /// <summary>A model's mesh, with its "Team" material taking the colour of each instance.</summary>
    private static Mesh? LoadMesh(string model)
    {
        if (!ResourceLoader.Exists(Dir + model + ".glb")) return null;
        var scene = GD.Load<PackedScene>(Dir + model + ".glb").Instantiate<Node3D>();
        var mesh = (scene as MeshInstance3D ?? scene.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().FirstOrDefault())?.Mesh;
        scene.Free();
        for (int k = 0; mesh != null && k < mesh.GetSurfaceCount(); k++)
            if (mesh.SurfaceGetMaterial(k) is StandardMaterial3D { ResourceName: "Team" } team)
            {
                team.VertexColorUseAsAlbedo = true;
                team.VertexColorIsSrgb = true;
            }
        return mesh;
    }
}
