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

    // Rows, as distances (d) from the garage doors: they follow from how deep the pit building is.
    private readonly float BackWall, TruckRow, WalkFrom, WalkTo, HomeRow;
    private const float HomePitch = 3.85f;
    private const float MaxLength = 48.1f;          // room for eleven motorhomes
    // Rows of team_signs.png: the teams, then these.
    private const int SignPaddock = 11, SignMedia = 12, SignMedical = 13, SignInterviews = 14, SignIfema = 15, SignRows = 16;

    /// <summary>Where everything but the trucks goes: the motorhomes and both ends of the walkway along the
    /// building, the press, television and services in (a, d), and the fence.</summary>
    private sealed record Site(float[] Homes, float WalkStart, float Gate, Vector2 Pen, Vector2 Media, Vector2 Television, float DishRow, Vector2 Mast,
        Vector2 Medical, Vector2 Ambulance, Vector2 Pad, Vector2[] Fence)
    {
        /// <summary>Halls over the walkway, by their centre along it (Madring's); three motorhomes in each.</summary>
        public float[] Halls { get; init; } = Array.Empty<float>();
        /// <summary>The interview pen against the pit building, facing the walkway from there.</summary>
        public bool PenByGarages { get; init; }
        public Vector2? Padel { get; init; }
    }

    private static float[] Row(float first) => Enumerable.Range(0, Teams.All.Count).Select(k => first + k * HomePitch).ToArray();

    private Site _site = null!;
    private readonly IReadOnlyList<Team> _teams;                  // in the order of their garages

    /// <summary>Barcelona's fills the triangle of infield behind the pits.</summary>
    private Site BarcelonaSite()
    {
        float end = Mathf.Min(_length, MaxLength);
        return new Site(Row(end + 0.5f - HomePitch * (Teams.All.Count - 1)), -0.7f, end + 3.3f, new(3.0f, 14.35f), new(24f, 23.3f), new(33.1f, 23.2f), 27f, new(37.4f, 26.4f),
            new(43.4f, 22.6f), new(40f, 22.2f), new(39.4f, 30.2f), new Vector2[]
            {
                new(-0.8f, BackWall), new(-0.4f, 13.0f), new(1.0f, 15.9f), new(7.3f, 19.35f), new(12f, 21.4f), new(20f, 25.6f), new(30f, 30.5f),
                new(36f, 33.6f), new(42f, 33.6f), new(45.5f, 28f), new(47.8f, 23.5f), new(end + 2.7f, 19.2f), new(end + 3.3f, WalkTo + 0.45f),
                new(end + 3.3f, WalkFrom - 0.45f), new(end + 2.9f, BackWall),
            });
    }

    /// <summary>
    /// With open ground behind the pits: the motorhomes centred on the building (they reach past both its ends
    /// if it is short), the interview pen before the first one, the turnstiles after the last, and a strip of
    /// services along the back.
    /// </summary>
    private Site OpenSite()
    {
        // Silverstone's is moved along, clear of the grandstand at Club, with the pen at the far end, by the gate.
        bool club = _layout.Def.Id == "silverstone-circuit";
        float mid = _length / 2 + (club ? 7f : 1f), first = mid - HomePitch * (Teams.All.Count - 1) / 2, last = 2 * mid - first;
        float left = first - (club ? 2.6f : 7.2f), gate = last + (club ? 8f : 3.4f), back = HomeRow + 4.0f;
        return new Site(Row(first), left, gate, new(club ? last + 4.4f : first - 4.3f, WalkTo - 0.5f), new(mid - 13f, back + 2.4f), new(mid - 2f, back + 2.4f), back + 6.3f, new(mid + 2.4f, back + 5.2f),
            new(mid + 7.2f, back + 1.8f), new(mid + 10.6f, back + 1.6f), new(mid + 15.2f, back + 3.0f), new Vector2[]
            {
                new(left, BackWall), new(left, back + 1f), new(left + 3f, back + 5.8f), new(mid - 6f, back + 7.6f), new(mid + 6f, back + 7.6f), new(gate - 3f, back + 6f), new(gate, back + 1f),
                new(gate, WalkTo + 0.45f), new(gate, WalkFrom - 0.45f), new(gate, BackWall),
            });
    }

    /// <summary>
    /// Madring's, as at the 2026 Grand Prix: the paddock goes through two IFEMA halls. McLaren and Mercedes are in the
    /// open at its start, then Red Bull, Ferrari and Williams in the first hall, a closed pavilion with the press,
    /// Racing Bulls, Aston Martin and Haas in the second, and Audi, Alpine and Cadillac in the open at the end, with
    /// the services and the padel court behind them.
    /// </summary>
    private Site IfemaSite()
    {
        const float start = -11.6f, hall = HallWidth, press = 12.7f;
        float one = -5.3f + hall / 2, two = press + 5.3f + hall / 2, open = two + hall / 2 + 2.3f, gate = open + 2 * HomePitch + 6f, back = HomeRow + 2.9f;
        float[] Three(float middle) => new[] { middle - HomePitch, middle, middle + HomePitch };
        return new Site(new[] { start, start + HomePitch }.Concat(Three(one)).Concat(Three(two)).Concat(Three(open + HomePitch)).ToArray(), start - 2.8f, gate,
            new(press, WalkFrom - 1.3f), new(press, WalkTo + 2.75f), new(open - 5.6f, back + 3.0f), back + 6.6f, new(open - 1.9f, back + 6.2f),
            new(open + 10f, back + 2.0f), new(open + 13.2f, back + 1.8f), new(open + 10.6f, back + 6.9f), new Vector2[]
            {
                new(start - 2.8f, BackWall), new(start - 2.8f, back), new(two - 3.4f, back), new(two - 2.4f, back + 8.2f), new(open + 4f, back + 9.8f), new(gate - 1.5f, back + 9.8f),
                new(gate, back + 6f), new(gate, WalkTo + 0.45f), new(gate, WalkFrom - 0.45f), new(gate, BackWall),
            }) { Halls = new[] { one, two }, PenByGarages = true, Padel = new(open + 3.4f, back + 3.2f) };
    }

    /// <summary>Across a hall (make_paddock.py hall(): 33.4 x 32 m), along the walkway and from the pit building's back wall.</summary>
    private const float HallWidth = 33.4f * S, HallDepth = 32f * S;

    private bool InHall(float a) => _site.Halls.Any(h => Mathf.Abs(a - h) < HallWidth / 2);

    private static readonly HashSet<string> Circuits = new() { "barcelona-circuit", "silverstone-circuit", "austria-circuit", "madring-circuit" };

    /// <summary>Circuits that have it.</summary>
    public static bool Has(TrackDefinition def) => Circuits.Contains(def.Id) && ResourceLoader.Exists(Dir + "motorhome_a.glb");

    /// <summary>What the rest of the scenery, the marshals and the cameras keep clear of: centre, size and height.</summary>
    public readonly List<(Vector3 Position, float Size, float Height)> Occupied = new();

    private readonly TrackLayout _layout;
    private readonly Vector3 _origin, _along, _away;
    private readonly float _length;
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
        _along = axis / _length;
        _away = new Vector3(-_along.Z, 0, _along.X);
        if (_away.Dot(doors[0].Facing) > 0) _away = -_away;
        _signs.Begin(Mesh.PrimitiveType.Triangles);

        BackWall = TrackBuilder.PitDepth;
        TruckRow = BackWall + 2.9f;
        WalkFrom = BackWall + 5.25f;
        WalkTo = WalkFrom + 2.9f;
        HomeRow = WalkTo + 1.95f;
        _site = layout.Def.Id switch { "barcelona-circuit" => BarcelonaSite(), "madring-circuit" => IfemaSite(), _ => OpenSite() };
        _teams = PitBoxes.TeamsInOrder(layout.Def.Id);
        var outline = _site.Fence;
        AddPavement(outline);
        AddFence(outline);
        AddTeams();
        AddHalls();
        AddPress();
        AddServices();
        AddGate();
        AddWalkers();
        Flush();
        for (float a = outline.Min(o => o.X) + 1.7f; a < outline.Max(o => o.X); a += 3.5f)
            for (float d = BackWall + 2; d < outline.Max(o => o.Y); d += 3.5f)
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
        p.Y = Height(p) + 0.09f;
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
        p.Y = Height(threshold) + 0.07f;
        return new Transform3D(new Basis(Vector3.Up.Cross(front).Normalized(), Vector3.Up, front).Scaled(Vector3.One * S), p);
    }

    /// <summary>The frame of something standing on its wheels or legs: it follows the slope.</summary>
    private Transform3D Lying(Vector3 p, Vector3 front)
    {
        var side = Vector3.Up.Cross(front).Normalized();
        var z = (front * 2 + Vector3.Up * (Height(p + front) - Height(p - front))).Normalized();
        var x = (side * 2 + Vector3.Up * (Height(p + side) - Height(p - side))).Normalized();
        var y = z.Cross(x).Normalized();
        return new Transform3D(new Basis(y.Cross(z).Normalized(), y, z).Scaled(Vector3.One * S), p with { Y = Height(p) + 0.09f });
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
        var floor = new Color("#8b9096");                            // the halls' polished concrete
        var walk = new Color("#a3a4a3");
        var line = new Color("#d8d8d4");
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        float a0 = outline.Min(o => o.X) + 0.08f, a1 = outline.Max(o => o.X) - 0.05f;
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
                    Mathf.Lerp(BackWall, fb, (float)j / nd), Mathf.Lerp(BackWall, fb, (float)(j + 1) / nd), InHall((aa + ab) / 2) && Mathf.Lerp(BackWall, fa, (j + 0.5f) / nd) < BackWall + 0.2f + HallDepth ? floor : asphalt, 0);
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
        // Round the back, and along the front where the paddock reaches past the ends of the pit building.
        var (first, last) = (outline[0], outline[^1]);
        if (first.X < -3) FenceLine(first, new Vector2(-1.6f, BackWall));
        if (last.X > _length + 4) FenceLine(new Vector2(_length + 1.6f, BackWall), last);
        for (int k = 0; k + 1 < outline.Length; k++)
        {
            if (k == outline.Length - 3) continue;                       // the turnstiles
            FenceLine(outline[k], outline[k + 1]);
        }
    }

    private void FenceLine(Vector2 p, Vector2 q)
    {
        int panels = Mathf.Max(1, Mathf.RoundToInt(p.DistanceTo(q) / (4 * S)));
        for (int j = 0; j < panels; j++)
        {
            var u = p.Lerp(q, (float)j / panels); var v = p.Lerp(q, (j + 1f) / panels);
            var from = At(u.X, u.Y); var to = At(v.X, v.Y);
            var x = (to - from) / (4 * S);                               // stretched to close the gap
            var z = x.Cross(Vector3.Up).Normalized();
            Put("fence", new Transform3D(new Basis(x * S, Vector3.Up * S, z * S), (from + to) / 2));
        }
    }

    // ---------------------------------------------------------------- the teams

    private void AddTeams()
    {
        var boxes = PitBoxes.Layout(_layout.Def, _teams.Select(t => t.Id));
        var toTrack = -_away;
        string[] designs = { "motorhome_a", "motorhome_b", "motorhome_c" };
        // Behind each team's own garage; shoulder to shoulder, in the same order, where the building is short.
        var places = _teams.Select(t => (_layout.Pose(boxes[t.Id], 0).Item1 - _origin).Dot(_along)).ToArray();
        float room = places.Zip(places.Skip(1), (x, y) => y - x).Min();
        if (room < 4.2f || places[0] < 0.2f || places[^1] > _length)
        {
            float from = Mathf.Max(-0.7f, _site.WalkStart + 0.5f);
            room = (_length + 1.2f - from) / Teams.All.Count;
            for (int k = 0; k < places.Length; k++) places[k] = from + room * (k + 0.5f);
        }
        bool tight = room < 4.2f;
        // Through the halls the trucks stand opposite their motorhomes, inside or outside like them.
        if (_site.Halls.Length > 0)
        {
            tight = true;
            room = 3.2f;
            for (int k = 0; k < places.Length; k++) places[k] = _site.Homes[k];
        }
        for (int k = 0; k < Teams.All.Count; k++)
        {
            var team = _teams[k];
            int sign = Teams.All.ToList().IndexOf(team);              // its row in team_signs.png
            var tint = new Color(team.Color);
            float a = tight ? places[k] : Mathf.Clamp(places[k], 1.3f, _length - 0.4f);
            // Two trucks with the tyres between them, or one with the tyres beside it.
            float spacing = tight ? room / 2 - 0.35f : 1.45f;
            foreach (float side in tight ? new[] { -1f } : new[] { -1f, 1f })
            {
                float ta = a + side * spacing;
                if (!Free(ta, TruckRow, 0.5f, 2.4f)) continue;
                var truck = Lying(At(ta, TruckRow), _away);
                Put("truck", truck, tint);
                Sign(truck, sign, new Vector3(0, 4.07f, -1.9f), Vector3.Forward * side, Vector3.Left * side, 9.2f);
                foreach (float s in new[] { -1f, 1f }) Sign(truck, sign, new Vector3(s * 1.295f, 2.75f, -1.9f), Vector3.Forward * s, Vector3.Up, 8.6f);
            }
            float gap = tight ? a + 0.5f : a;
            foreach (float d in new[] { TruckRow - 1.9f, TruckRow - 0.6f })
                Put("tyre_rack", Lying(At(gap + ((float)_rng.NextDouble() - 0.5f) * 0.2f, d), _away));
            for (int m = 0; m < 2; m++)
                Person(At(gap + (m - 0.5f) * 0.7f, TruckRow + 0.5f + (float)_rng.NextDouble() * 1.2f), m == 0 ? toTrack : _away, m == 0 ? "crew_work" : "crew_stand", tint, 1.2f);
            // Every other team, a table under its parasol on the edge of the walkway.
            if (k % 2 == 0) Put("table_set", Lying(At(gap, WalkFrom + 0.25f), toTrack), tint);

            // Its motorhome across the walkway.
            float h = _site.Homes[k];
            if (!Free(h, HomeRow, HomePitch / 2 - 0.1f, 1.8f)) { GD.Print($"[paddock] no room for {team.Id}"); continue; }
            string design = designs[k % 3];
            var home = Upright(h, HomeRow, toTrack, 5.2f);
            Put(design, home, tint);
            Occupied.Add((home.Origin, 3.7f, 10.5f * S));
            Sign(home, sign, new Vector3(0, design == "motorhome_b" ? 4.05f : 3.98f, design switch { "motorhome_a" => 4.26f, "motorhome_b" => 4.22f, _ => 4.56f }), Vector3.Right, Vector3.Up, 8.6f);
            Sign(home, sign, new Vector3(0, 6.4f, design == "motorhome_a" ? -4.79f : -4.83f), Vector3.Left, Vector3.Up, 8.8f);
            if (design == "motorhome_b") Sign(home, sign, new Vector3(0, 10.40f, 0), Vector3.Right, Vector3.Forward, 7.6f, badge: true);
            if (design == "motorhome_a") Sign(home, sign, new Vector3(0, 10.05f, 0.2f), Vector3.Right, Vector3.Forward, 8.8f);

            // On its deck and terrace: guests, and somebody from the team.
            Person(home * new Vector3(-2.6f, 0.15f, 4.4f), toTrack, "crew_stand", tint);
            Person(home * new Vector3(2.9f, 0.15f, 4.4f), toTrack, "fan_standing", Guest(), 1.5f);
            float terrace = design switch { "motorhome_a" => 10.05f, "motorhome_b" => 7.9f, _ => 9.0f };
            for (int g = 0; g < 3; g++)
                Person(home * new Vector3(design == "motorhome_c" ? (g - 1) * 3.4f + (g == 1 ? 2.6f : 0) : (g - 1) * 2.6f + 1.2f, terrace, 3.3f), toTrack, "fan_standing", g == 0 ? tint : Guest(), 1.2f);
            if (k + 1 < _teams.Count && _site.Homes[k + 1] - h < HomePitch + 0.1f) Put("planter", Lying(At(h + HomePitch / 2, WalkTo + 0.1f), toTrack));
        }
    }

    private void AddHalls()
    {
        foreach (float a in _site.Halls)
        {
            var hall = Upright(a, BackWall + 0.2f + HallDepth / 2, -_away, 0);
            Put("hall", hall);
            Occupied.Add((hall.Origin, 12f, 18.8f * S));
            // Over both ways in, and along the back.
            foreach (float s in new[] { -1f, 1f })
                foreach (float side in new[] { -1f, 1f })
                    Sign(hall, SignIfema, new Vector3(s * 16.7f + side * 0.28f, 7.5f, -1.1f), new Vector3(0, 0, -side), Vector3.Up, 9f);
            Sign(hall, SignIfema, new Vector3(0, 12.2f, -16.2f), Vector3.Left, Vector3.Up, 13f);
        }
    }

    // ---------------------------------------------------------------- press and television

    private void AddPress()
    {
        var toTrack = -_away;
        // The interview pen, at the quiet end of the walkway: a driver in each stall, the press in front.
        var facing = _site.PenByGarages ? _away : toTrack;
        var pen = Upright(_site.Pen.X, _site.Pen.Y, facing, 0);
        Put("interview_pen", pen);
        for (int k = 0; k < 2; k++) Sign(pen, SignInterviews, new Vector3(k == 0 ? -2.3f : 2.3f, 1.75f, -2.35f), Vector3.Right, Vector3.Up, 4.4f);
        var stars = new[] { 2, 4, 1 };
        for (int k = 0; k < 3; k++)
        {
            float x = (k - 1) * 3.2f;
            Person(pen * new Vector3(x, 0.06f, -1.5f), facing, "crew_stand", new Color(Teams.All[stars[k]].Color), 0.2f);
            foreach (float dx in new[] { -0.9f, 0.7f }) Person(pen * new Vector3(x + dx, 0.06f, 0.15f), -facing, "fan_standing", Guest(), 0.3f);
            Person(pen * new Vector3(x + (k == 0 ? 0f : 0.1f), 0.06f, 1.65f), -facing, "crew_work", new Color("#1b1b1f"), 0.1f);
        }

        // The media centre behind the motorhomes, facing them across the service road.
        if (_site.Halls.Length > 0)
        {
            var expo = Upright(_site.Media.X, _site.Media.Y, toTrack, 6.2f);
            Put("expo_hall", expo);
            Occupied.Add((expo.Origin, 9.5f, 15f * S));
            Sign(expo, SignMedia, new Vector3(0, 9.7f, 6.24f), Vector3.Right, Vector3.Up, 15f);
            Sign(expo, SignMedia, new Vector3(0, 9.7f, -6.24f), Vector3.Left, Vector3.Up, 15f);
        }
        else
        {
            var media = Upright(_site.Media.X, _site.Media.Y, toTrack, 5f);
            Put("media_centre", media);
            Occupied.Add((media.Origin, 8f, 7f * S));
            Sign(media, SignMedia, new Vector3(0, 6.95f, 5.10f), Vector3.Right, Vector3.Up, 10f);
            Sign(media, SignMedia, new Vector3(0, 4.4f, -5.02f), Vector3.Left, Vector3.Up, 12f);
        }
        if (_site.Padel is { } court)
        {
            var padel = Upright(court.X, court.Y, toTrack, 0);
            Put("padel", padel);
            foreach (var (x, z) in new[] { (-7f, 2f), (-4f, -2.5f), (6.5f, -2f), (3.5f, 2.2f) })
                Person(padel * new Vector3(x, 0.12f, z), x < 0 ? _along : -_along, "fan_standing", Guest(), 0.5f);
        }
        for (int k = 0; k < 6; k++) Person(At(_site.Media.X - 3f + k * 1.3f, _site.Media.Y - (_site.Halls.Length > 0 ? 3.1f : 2.9f) + (float)_rng.NextDouble() * 0.4f), k % 2 == 0 ? _along : -_along, "fan_standing", Guest(), 0.6f);

        // Television compound: outside-broadcast trucks side by side, dishes looking south, a link mast.
        for (int k = 0; k < 3; k++) Put("ob_truck", Lying(At(_site.Television.X + (k - 1) * 1.9f, _site.Television.Y), k == 1 ? _away : toTrack));
        for (int k = 0; k < 3; k++) Put("dish", Lying(At(_site.Television.X + (k - 1) * 1.9f, _site.DishRow), new Vector3(0, 0, 1)));
        Put("mast", Upright(_site.Mast.X, _site.Mast.Y, toTrack, 0));
        for (int k = 0; k < 3; k++) Person(At(_site.Television.X - 1f + k * 1.9f, _site.Television.Y + 2.4f), k == 1 ? _along : toTrack, "crew_stand", new Color("#1d4f9c"), 1.5f);
    }

    private void AddServices()
    {
        var toTrack = -_away;
        var medical = Upright(_site.Medical.X, _site.Medical.Y, toTrack, 3.6f);
        Put("medical_centre", medical);
        Occupied.Add((medical.Origin, 4.4f, 4f * S));
        Sign(medical, SignMedical, new Vector3(0, 4.5f, 3.73f), Vector3.Right, Vector3.Up, 6.8f);
        Put("ambulance", Lying(At(_site.Ambulance.X, _site.Ambulance.Y), toTrack));
        var pad = Upright(_site.Pad.X, _site.Pad.Y, _along, 0);
        Put("helipad", pad);
        Put("helicopter", pad.TranslatedLocal(new Vector3(0, 0.1f, 1.2f)));
        Put("buggy", Lying(At(_site.Halls.Length > 0 ? _site.Medical.X - 1f : _site.Media.X + 3.5f, HomeRow + 3.25f), _along));
        Put("buggy", Lying(At(_site.Medical.X + 3f, HomeRow + 2.95f), -_along));
        Put("buggy", Lying(At(_site.Pen.X + (_site.Pen.X > _site.Homes[0] && !_site.PenByGarages ? -4.2f : 4.2f), WalkFrom + 1f), _along));
    }

    private void AddGate()
    {
        float a = _site.Gate, d = (WalkFrom + WalkTo) / 2;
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
        bool through = _site.PenByGarages, penLast = !through && _site.Pen.X > _site.Homes[0];
        _walkFrom = penLast || through ? _site.WalkStart + 0.8f : _site.Pen.X + 3.6f;
        _walkLength = (penLast ? _site.Pen.X - 2.8f : _site.Gate - 0.7f) - _walkFrom;
        int count = Mathf.RoundToInt(_walkLength / 2);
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
        if (camera.GlobalPosition.DistanceSquaredTo(GlobalTransform * At(_length / 2, WalkFrom)) > 90 * 90) return;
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
                CastShadow = small || model == "hall" ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On,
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
