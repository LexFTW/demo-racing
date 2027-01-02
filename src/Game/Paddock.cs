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
    private const int SignPaddock = 11, SignMedia = 12, SignMedical = 13, SignInterviews = 14, SignIfema = 15, SignWalk = 16, SignRows = 17;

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
        /// <summary>The teams' buildings, taken in turn.</summary>
        public string[] Designs { get; init; } = { "motorhome_a", "motorhome_b", "motorhome_c" };
        /// <summary>Timber terraces behind the buildings, over the water (Melbourne's lake).</summary>
        public bool Boardwalk { get; init; }
        /// <summary>A harbour behind the buildings: its corners in (a, d) (Yas Marina's).</summary>
        public Rect2? Marina { get; init; }
        /// <summary>The fans' walk outside the gate: how far it goes along the paddock (Melbourne's).</summary>
        public float Walk { get; init; }
        /// <summary>The turnstiles at the start of the walkway, instead of at its end.</summary>
        public bool GateFirst { get; init; }
        /// <summary>Where the paddock starts, from the garage doors, before the pit building (a &lt; 0): it stands beside it.</summary>
        public float? Front { get; init; }
        /// <summary>The first so many buildings on the near side of the walkway, looking at the others across it (Bahrain's).</summary>
        public int Facing { get; init; }
        public float FacingRow { get; init; }
        /// <summary>Flight cases behind the garages, not by the buildings.</summary>
        public bool CasesByGarages { get; init; }
        /// <summary>Beds of palms along the middle of the walkway.</summary>
        public Vector2[] Islands { get; init; } = Array.Empty<Vector2>();
        /// <summary>Everything stands on a deck level with the pits, on columns where the ground falls away (Spa's).</summary>
        public bool Deck { get; init; }
        /// <summary>The trucks parked under the edge of the deck: the first one and the step along it.</summary>
        public Vector3? TrucksBelow { get; init; }
        /// <summary>Stairs down from the deck: where they leave it.</summary>
        public Vector2? Stairs { get; init; }
        /// <summary>A membrane roof over the walkway (Interlagos's).</summary>
        public bool Canopy { get; init; }
        /// <summary>Paved ground outside the fence, in (a, d): service roads, the television compound.</summary>
        public Rect2[] Yards { get; init; } = Array.Empty<Rect2>();
    }

    private float GateAt => _site.GateFirst ? _site.WalkStart : _site.Gate;

    /// <summary>Overseas nothing comes by road: flight cases behind the garages instead of trucks, and a narrower paddock.</summary>
    private readonly bool _flyaway;

    /// <summary>No service road behind the motorhomes.</summary>
    private bool OneRow => _flyaway || _layout.Def.Id == "monza-circuit";

    private static float[] Row(float first, float pitch = HomePitch) => Enumerable.Range(0, Teams.All.Count).Select(k => first + k * pitch).ToArray();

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

    /// <summary>
    /// Melbourne's strip between the pits and Albert Park lake: two-floor cabins with timber terraces out over the
    /// water, the press and services before them, and outside the gate the Melbourne Walk, where the drivers go in
    /// between the fans.
    /// </summary>
    private Site LakeSite()
    {
        const float pitch = 3.62f, first = -5.6f, left = -33.4f;
        float last = first + pitch * (Teams.All.Count - 1), gate = last + 3.2f, back = WalkTo + 4.4f, row = WalkTo + 2.3f;
        return new Site(Row(first, pitch), left, gate, new(-12.5f, WalkFrom - 0.95f), new(-12.2f, row - 0.2f), new(-20.2f, row), WalkFrom - 1.0f, new(-23.8f, row),
            new(-26.6f, row - 0.4f), new(-23.9f, WalkFrom - 0.9f), new(-30.9f, row), new Vector2[]
            {
                new(left, BackWall), new(left, back), new(first - 2.1f, back), new(first - 2.0f, HomeRow + 1.7f), new(gate, HomeRow + 1.7f), new(gate, WalkTo + 0.45f), new(gate, WalkFrom - 0.45f), new(gate, BackWall),
            }) { PenByGarages = true, Designs = new[] { "cabin_a", "cabin_b" }, Boardwalk = true, Walk = 13f };
    }

    /// <summary>
    /// Yas Marina's: the permanent team villas in a row between the pits and the marina, looking both ways. The hotel
    /// stands right behind the first garages here, so the row starts beside it and goes on past the pit building.
    /// </summary>
    private Site MarinaSite()
    {
        const float pitch = 3.62f, first = 17.6f;
        float last = first + pitch * (Teams.All.Count - 1), row = WalkTo + 2.3f, back = WalkTo + 4.2f, gate = last + 18.5f;
        return new Site(Row(first, pitch), first - 2.2f, gate, new(_length + 8f, WalkFrom - 0.95f), new(last + 6.4f, row - 0.2f), new(last + 14f, row), WalkFrom - 1.0f, new(last + 10.9f, WalkFrom - 1f),
            new(last + 13.3f, back + 3.2f), new(last + 16.6f, back + 3.0f), new(last + 14.5f, back + 9.5f), new Vector2[]
            {
                new(first - 2.2f, BackWall), new(first - 2.2f, back), new(first + 12f, back + 0.2f), new(first + 16f, back + 2.0f), new(last + 9.6f, back + 2.0f), new(last + 10.4f, back + 13f),
                new(gate, back + 13f), new(gate, WalkTo + 0.45f), new(gate, WalkFrom - 0.45f), new(gate, BackWall),
            }) { PenByGarages = true, Designs = new[] { "villa_a", "villa_b" }, Marina = new Rect2(first + 16f, back + 2.3f, last + 9.4f - first - 16f, 15f) };
    }

    /// <summary>
    /// Spa's upper paddock, stretched from the pits towards the chicane on columns: walkway and hospitality level with
    /// the garages, the trucks parked below its edge and the stairs between the two. Television and services stay on
    /// the ground outside the gate.
    /// </summary>
    private Site DeckSite()
    {
        const float pitch = 3.62f, first = -46f, left = -49.6f, edge = 11.6f, front = 0.9f;
        float last = first + pitch * (Teams.All.Count - 1);
        return new Site(Row(first, pitch), left, -2.2f, new(last + 3.6f, WalkFrom - 0.95f), new(last + 6.4f, 9.4f), new(-56.5f, 8f), 12.2f, new(3.2f, 9.9f),
            new(-62.8f, 5.0f), new(-59.9f, 4.6f), new(-62.6f, 10.6f), new Vector2[]
            {
                new(left, front), new(left, WalkFrom - 0.45f), new(left, WalkTo + 0.45f), new(left, edge), new(1f, edge), new(6f, 10.2f), new(12f, 9.1f), new(18f, 7.8f),
                new(_length + 0.6f, BackWall + 0.4f), new(_length + 0.6f, BackWall),
            }) { PenByGarages = true, Designs = new[] { "cabin_a", "cabin_b" }, GateFirst = true, Front = front, Deck = true, TrucksBelow = new(-45.2f, 14.2f, 2.15f), Stairs = new(-18.6f, edge + 0.42f),
                Yards = new Rect2[] { new(-66f, 1.6f, 16.2f, 13f), new(-46.6f, edge + 0.1f, 25.4f, 5.4f) } };
    }

    /// <summary>
    /// Bahrain's: the infield comes right up to the pits, so the permanent team buildings stand beside them, in two
    /// rows across a wide walkway with beds of tall palms and fairy lights along its middle.
    /// </summary>
    private Site OasisSite()
    {
        const float pitch = 3.62f, left = -30.6f, front = 0.7f, near = 2.55f;
        const int facing = 6;
        var homes = Enumerable.Range(0, Teams.All.Count).Select(k => k < facing ? -28.4f + k * pitch : -26.8f + (k - facing) * pitch).ToArray();
        return new Site(homes, left, -7.4f, new(-6.6f, near + 0.4f), new(-19f, 20.5f), new(-17.4f, 26.3f), 23.3f, new(-22.6f, 24.6f),
            new(-22.6f, 16.3f), new(-20.1f, 16.2f), new(-15.2f, 16.3f), new Vector2[]
            {
                new(left, front), new(left, WalkFrom - 0.45f), new(left, WalkTo + 0.45f), new(left, 14f), new(-28f, 15.4f), new(-25f, 18.4f), new(-24.2f, 28.6f), new(-13.6f, 28.6f),
                new(-13.2f, 16.8f), new(-10.2f, 14.2f), new(-7.4f, 12f), new(-5f, 9.8f), new(_length + 1.4f, 9.8f), new(_length + 1.4f, BackWall),
            }) { PenByGarages = true, Designs = new[] { "villa_a", "villa_b" }, GateFirst = true, Front = front, Facing = facing, FacingRow = near, CasesByGarages = true,
                Islands = Enumerable.Range(0, 6).Select(k => new Vector2(-27.6f + k * 3.7f, (WalkFrom + WalkTo) / 2)).ToArray() };
    }

    /// <summary>
    /// Austin's: temporary units in the narrow infield between the pits and the back of the last sector, under the tower;
    /// television and services in a compound of their own beyond the track.
    /// </summary>
    private Site InfieldSite()
    {
        const float pitch = 3.62f, first = -0.9f, left = -12.4f;
        float last = first + pitch * (Teams.All.Count - 1), back = HomeRow + 1.75f, end = last + 2.4f;
        return new Site(Row(first, pitch), left, end, new(-7.2f, WalkFrom - 0.95f), new(-7.2f, HomeRow - 0.2f), new(-42.5f, 7.6f), 11.8f, new(-38.6f, 11.6f),
            new(-49f, 5.0f), new(-46.2f, 4.6f), new(-48.6f, 10.6f), new Vector2[]
            {
                new(left, BackWall), new(left, WalkFrom - 0.45f), new(left, WalkTo + 0.45f), new(left, back), new(end, back), new(end, BackWall),
            }) { PenByGarages = true, Designs = new[] { "cabin_b", "cabin_a" }, GateFirst = true, Yards = new Rect2[] { new(-52.4f, 1.6f, 15.6f, 12.6f) } };
    }

    /// <summary>
    /// Interlagos's, the tightest of all: a lane hardly wider than a truck between the garages and the hospitality units,
    /// closed at its far end, where the last teams are; the rest squeezed in behind.
    /// </summary>
    private Site LaneSite()
    {
        const float pitch = 3.62f, left = -11.6f;
        float first = 3.0f, last = first + pitch * (Teams.All.Count - 1), end = last + 2.2f, back = HomeRow + 3.6f;
        return new Site(Row(first, pitch), left, end, new(-5.6f, WalkFrom - 0.95f), new(-5.4f, HomeRow - 0.1f), new(last - 14f, back + 1.6f), back + 5.0f, new(last - 9.4f, back + 1.4f),
            new(first + 2.0f, back + 0.4f), new(first + 5.0f, back + 0.4f), new(first + 9.6f, back + 1.4f), new Vector2[]
            {
                new(left, BackWall), new(left, WalkFrom - 0.45f), new(left, WalkTo + 0.45f), new(left, HomeRow + 2.2f), new(first - 2.4f, HomeRow + 2.2f), new(first - 0.4f, back + 3.8f), new(last - 18f, back + 6f), new(last - 7f, back + 6f),
                new(last - 5f, HomeRow + 1.8f), new(end, HomeRow + 1.8f), new(end, BackWall),
            }) { PenByGarages = true, Designs = new[] { "cabin_a", "cabin_b" }, GateFirst = true, Canopy = true };
    }

    /// <summary>
    /// Monza's: the infield is a strip between the pits and the straight from Ascari to the Parabolica, so everything goes in a single row
    /// behind the trucks: services, television and the press, the interview pen and the motorhomes up to the turnstiles.
    /// </summary>
    private Site StripSite()
    {
        const float left = -19.4f, first = 17.6f;
        float last = first + HomePitch * (Teams.All.Count - 1), gate = last + 3.4f, row = WalkTo + 2.2f;
        return new Site(Row(first), left, gate, new(first - 4.3f, WalkTo - 0.5f), new(4.2f, row - 0.1f), new(-4.6f, row), BackWall + 2.4f, new(-8.3f, row),
            new(-11.4f, row - 0.4f), new(-11.4f, BackWall + 3f), new(-16.2f, row - 1.6f), new Vector2[]
            {
                new(left, BackWall), new(left, row + 1.6f), new(-6f, row + 2.3f), new(first - 2f, row + 2.7f), new(gate, row + 2.9f),
                new(gate, WalkTo + 0.45f), new(gate, WalkFrom - 0.45f), new(gate, BackWall),
            });
    }

    /// <summary>
    /// Suzuka's: the units stand in one row between the pits and the Esses, which bend in close behind them; television and
    /// services have a compound of their own on the far side of the track.
    /// </summary>
    private Site EssesSite()
    {
        const float pitch = 3.62f, first = 6.4f, left = -5f, a = 62f, d = 37f;
        float last = first + pitch * (Teams.All.Count - 1), back = HomeRow + 1.75f, end = last + 2.4f;
        return new Site(Row(first, pitch), left, end, new(0.2f, WalkFrom - 0.95f), new(0.2f, HomeRow - 0.2f), new(a - 42.5f, d + 7.6f), d + 11.8f, new(a - 38.6f, d + 11.6f),
            new(a - 49f, d + 5.0f), new(a - 46.2f, d + 4.6f), new(a - 48.6f, d + 10.6f), new Vector2[]
            {
                new(left, BackWall), new(left, WalkFrom - 0.45f), new(left, WalkTo + 0.45f), new(left + 1.6f, back), new(end, back), new(end, BackWall),
            }) { PenByGarages = true, Designs = new[] { "cabin_a", "cabin_b" }, GateFirst = true, Yards = new Rect2[] { new(a - 52.4f, d + 1.6f, 15.6f, 12.6f) } };
    }

    /// <summary>Across a hall (make_paddock.py hall(): 33.4 x 32 m), along the walkway and from the pit building's back wall.</summary>
    private const float HallWidth = 33.4f * S, HallDepth = 32f * S;

    private bool InHall(float a) => _site.Halls.Any(h => Mathf.Abs(a - h) < HallWidth / 2);

    private static readonly HashSet<string> Circuits = new() { "barcelona-circuit", "silverstone-circuit", "austria-circuit", "madring-circuit", "melbourne-circuit", "yasmarina-circuit",
        "spa-circuit", "bahrain-circuit", "austin-circuit", "brasil-circuit", "monza-circuit", "qiddiya-circuit", "suzuka-circuit" };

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

        // (The kit's garages have no building behind: only their own back wall.)
        BackWall = TrackBuilder.PitDepth > 0 ? TrackBuilder.PitDepth : 3.15f;
        TruckRow = BackWall + 2.9f;
        _doorsRise = doors.Max(o => o.Foot.Y) - doors.Min(o => o.Foot.Y) > 0.5f;
        _flyaway = layout.Def.Id is "melbourne-circuit" or "yasmarina-circuit" or "spa-circuit" or "bahrain-circuit" or "austin-circuit" or "brasil-circuit" or "qiddiya-circuit" or "suzuka-circuit";
        (WalkFrom, float width) = layout.Def.Id switch
        {
            "spa-circuit" => (3.2f, 2.5f),
            "bahrain-circuit" => (4.8f, 5.2f),
            "austin-circuit" => (BackWall + 1.9f, 2.4f),
            "brasil-circuit" => (BackWall + 1.9f, 1.75f),
            _ => (BackWall + (_flyaway ? 2.0f : 5.25f), _flyaway ? 2.5f : 2.9f),
        };
        WalkTo = WalkFrom + width;
        HomeRow = WalkTo + (_flyaway ? 1.7f : 1.95f);
        _site = layout.Def.Id switch
        {
            "barcelona-circuit" => BarcelonaSite(), "madring-circuit" => IfemaSite(), "melbourne-circuit" => LakeSite(), "yasmarina-circuit" => MarinaSite(),
            "spa-circuit" => DeckSite(), "bahrain-circuit" => OasisSite(), "austin-circuit" => InfieldSite(), "brasil-circuit" => LaneSite(), "monza-circuit" or "qiddiya-circuit" => StripSite(), "suzuka-circuit" => EssesSite(), _ => OpenSite(),
        };
        // The whole of it, back along the building where it starts beside it.
        _ground = _site.Front is { } ahead ? _site.Fence.Concat(new Vector2[] { new(-1.7f, BackWall), new(-1.7f, ahead) }).ToArray() : _site.Fence;
        if (_site.Deck) _deck = Geometry2D.OffsetPolygon(_ground, 0.12f) is { Count: > 0 } grown ? grown[0] : _ground;
        _teams = PitBoxes.TeamsInOrder(layout.Def.Id);
        var outline = _site.Fence;
        AddPavement(outline);
        AddFence(outline);
        AddDeck();
        AddTeams();
        AddHalls();
        AddWaterside();
        AddIslands();
        AddPress();
        AddServices();
        AddGate();
        AddWalkers();
        Flush();
        for (float a = outline.Min(o => o.X) + 1.7f; a < outline.Max(o => o.X); a += 3.5f)
            for (float d = (_site.Front ?? BackWall) + 2; d < outline.Max(o => o.Y); d += 3.5f)
                if (Geometry2D.IsPointInPolygon(new Vector2(a, d), _ground)) Occupied.Add((At(a, d), 3.5f, 0));
        foreach (var yard in _site.Yards)
            for (float a = yard.Position.X + 1; a < yard.End.X + 1; a += 3.5f)
                for (float d = yard.Position.Y + 1; d < yard.End.Y + 1; d += 3.5f) Occupied.Add((At(a, d), 3.5f, 0));
    }

    private readonly Vector2[] _ground;
    private readonly Vector2[]? _deck;
    private readonly bool _doorsRise;

    // ---------------------------------------------------------------- placing

    /// <summary>The ground, with the bank that carries the pit building where it stands above the terrain (see TrackBuilder.BuildFoundations).</summary>
    private float Height(Vector3 p)
    {
        float a = (p - _origin).Dot(_along), outside = (p - _origin).Dot(_away) - BackWall;
        if (_deck != null && Geometry2D.IsPointInPolygon(new Vector2(a, outside + BackWall), _deck)) return _origin.Y;
        float terrain = _layout.TerrainHeight(p.X, p.Z), level = _origin.Y;
        if (_deck != null) return terrain;
        if (_doorsRise)
        {
            var doors = TrackBuilder.PitDoors;                           // the pits climb with their straight (Austin)
            float at = Mathf.Clamp(a / _length, 0, 1) * (doors.Count - 1);
            int k = Mathf.Min((int)at, doors.Count - 2);
            level = Mathf.Lerp(doors[k].Foot.Y, doors[k + 1].Foot.Y, at - k);
        }
        return Mathf.Max(terrain, Mathf.Lerp(level, terrain, Mathf.SmoothStep(0, 4.4f, outside)));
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
            float fa = Far(aa), fb = Far(ab), from = (aa + ab) / 2 < -1.3f ? _site.Front ?? BackWall : BackWall;
            int nd = Mathf.CeilToInt((Mathf.Max(fa, fb) - from) / 0.8f);
            for (int j = 0; j < nd; j++)
                Quad(aa, ab, Mathf.Lerp(from, fa, (float)j / nd), Mathf.Lerp(from, fa, (float)(j + 1) / nd),
                    Mathf.Lerp(from, fb, (float)j / nd), Mathf.Lerp(from, fb, (float)(j + 1) / nd), InHall((aa + ab) / 2) && Mathf.Lerp(BackWall, fa, (j + 0.5f) / nd) < BackWall + 0.2f + HallDepth ? floor : asphalt, 0);
            if (_site.Front != null && (aa < _site.WalkStart || ab > _site.Gate + 0.4f)) continue;
            // The walkway, paler, between two painted lines.
            for (float d = WalkFrom; d < WalkTo - 0.1f && Mathf.Min(fa, fb) > WalkTo; d += (WalkTo - WalkFrom) / 4)
                Quad(aa, ab, d, d + (WalkTo - WalkFrom) / 4, d, d + (WalkTo - WalkFrom) / 4, walk, 0.02f);
            if (Mathf.Min(fa, fb) > WalkTo)
                foreach (float d in new[] { WalkFrom, WalkTo - 0.07f }) Quad(aa, ab, d, d + 0.07f, d, d + 0.07f, line, 0.03f);
        }
        for (float a = _site.Gate; a < _site.Gate + _site.Walk + 1f; a += 0.8f)
            for (int j = 0; j < 3 && _site.Walk > 0; j++)
                Quad(a, a + 0.8f, WalkFrom + 0.25f + j * 0.667f, WalkFrom + 0.25f + (j + 1) * 0.667f, WalkFrom + 0.25f + j * 0.667f, WalkFrom + 0.25f + (j + 1) * 0.667f, walk, 0);
        foreach (var yard in _site.Yards)
        {
            int ka = Mathf.CeilToInt(yard.Size.X / 0.8f), kd = Mathf.CeilToInt(yard.Size.Y / 0.8f);
            for (int i = 0; i < ka; i++)
                for (int j = 0; j < kd; j++)
                {
                    float aa = yard.Position.X + yard.Size.X * i / ka, ab = yard.Position.X + yard.Size.X * (i + 1) / ka;
                    float da = yard.Position.Y + yard.Size.Y * j / kd, db = yard.Position.Y + yard.Size.Y * (j + 1) / kd;
                    Quad(aa, ab, da, db, da, db, asphalt, 0);
                }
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
        if (first.X < -3) FenceLine(first, new Vector2(-1.6f, _site.Front ?? BackWall));
        if (last.X > _length + 4) FenceLine(new Vector2(_length + 1.6f, BackWall), last);
        for (int k = 0; k + 1 < outline.Length; k++)
        {
            if (k == (_site.GateFirst ? 1 : outline.Length - 3)) continue;                       // the turnstiles
            if (_site.Boardwalk && k == 3) continue;                     // the terraces are open to the lake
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

    /// <summary>What carries the deck: its edge beam and the columns, a wall towards the pit lane, the trucks below and the stairs.</summary>
    private void AddDeck()
    {
        if (!_site.Deck) return;
        float top = _origin.Y + 0.07f;
        float Ground(Vector2 q) { var p = _origin + _along * q.X + _away * q.Y; return _layout.TerrainHeight(p.X, p.Z); }
        Vector3 On(Vector2 q, float y) { var p = _origin + _along * q.X + _away * q.Y; p.Y = y; return p; }
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        void Face(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 normal, Color c)
        {
            // Clockwise from outside, as the engine wants them.
            bool flip = (p1 - p0).Cross(p2 - p0).Dot(normal) > 0;
            var q = new[] { p0, p1, p2, p3 };
            foreach (int k in flip ? new[] { 0, 2, 1, 0, 3, 2 } : new[] { 0, 1, 2, 0, 2, 3 })
            {
                st.SetNormal(normal);
                st.SetColor(c);
                st.AddVertex(q[k]);
            }
        }
        void Block(Vector2 q, float ha, float hd, float y0, float y1, Color c)
        {
            Vector3 P(float a, float d, float y) => On(q + new Vector2(a * ha, d * hd), y);
            Face(P(-1, -1, y0), P(1, -1, y0), P(1, -1, y1), P(-1, -1, y1), -_away, c);
            Face(P(-1, 1, y0), P(1, 1, y0), P(1, 1, y1), P(-1, 1, y1), _away, c);
            Face(P(-1, -1, y0), P(-1, 1, y0), P(-1, 1, y1), P(-1, -1, y1), -_along, c);
            Face(P(1, -1, y0), P(1, 1, y0), P(1, 1, y1), P(1, -1, y1), _along, c);
            Face(P(-1, -1, y1), P(1, -1, y1), P(1, 1, y1), P(-1, 1, y1), Vector3.Up, c);
        }
        var concrete = new Color("#b4b3ae");
        var shade = new Color("#77777a");
        var steel = new Color("#8d9298");
        const float beam = 0.42f;
        var rim = _site.Fence;
        // The beam round it; a retaining wall down to the ground on the pit lane's side.
        for (int k = 0; k < rim.Length; k++)
        {
            var (p, q) = k + 1 < rim.Length ? (rim[k], rim[k + 1]) : (new Vector2(-1.7f, rim[0].Y), rim[0]);
            if (p.X > _length && q.X > _length) continue;
            var side = q - p;
            var normal = (_along * -side.Y + _away * side.X).Normalized();
            int steps = Mathf.Max(1, Mathf.CeilToInt(side.Length() / 1.2f));
            for (int j = 0; j < steps; j++)
            {
                var u = p.Lerp(q, (float)j / steps); var v = p.Lerp(q, (j + 1f) / steps);
                bool wall = k + 1 == rim.Length;
                float yu = wall ? Mathf.Min(top - beam, Ground(u) - 0.3f) : top - beam, yv = wall ? Mathf.Min(top - beam, Ground(v) - 0.3f) : top - beam;
                Face(On(u, yu), On(v, yv), On(v, top + 0.03f), On(u, top + 0.03f), normal, concrete);
            }
        }
        // Its underside, and the columns wherever there is height for them.
        for (float a = rim[0].X; a < 1f; a += 2f)
            Face(On(new(a, rim[0].Y), top - beam), On(new(Mathf.Min(a + 2, 1), rim[0].Y), top - beam), On(new(Mathf.Min(a + 2, 1), 11.6f), top - beam), On(new(a, 11.6f), top - beam), Vector3.Down, shade);
        for (float a = rim[0].X + 0.4f; a < 1.2f; a += 3.22f)
            foreach (float d in new[] { 4.6f, 8.2f, 11.35f })
                if (Ground(new(a, d)) is var y && y < top - beam - 0.3f && (a < -1.4f || d > BackWall)) Block(new(a, d), 0.17f, 0.17f, y - 0.4f, top - beam, concrete);
        foreach (var q in new Vector2[] { new(4f, 10.5f), new(8f, 9.6f), new(12f, 8.9f), new(16f, 8.0f) })
            Block(q, 0.17f, 0.17f, Ground(q) - 0.4f, top - beam, concrete);

        if (_site.TrucksBelow is { } park)
            for (int k = 0; k < _teams.Count; k++)
            {
                float a = park.X + park.Z * k;
                if (!Free(a, park.Y, 0.5f, 2.3f)) continue;
                var truck = Lying(At(a, park.Y), _away);
                var tint = new Color(_teams[k].Color);
                int sign = Teams.All.ToList().IndexOf(_teams[k]);
                Put("truck", truck, tint);
                Sign(truck, sign, new Vector3(0, 4.07f, -1.9f), Vector3.Forward, Vector3.Left, 9.2f);
                foreach (float s in new[] { -1f, 1f }) Sign(truck, sign, new Vector3(s * 1.295f, 2.75f, -1.9f), Vector3.Forward * s, Vector3.Up, 8.6f);
            }
        if (_site.Stairs is { } head)
        {
            // Along the edge of the deck, with a landing at the top.
            const float rise = 0.125f, tread = 0.2f, wide = 0.42f;
            Block(head + new Vector2(-0.5f, 0), 0.5f, wide, top - 0.12f, top, steel);
            var at = head;
            float y = top;
            for (int k = 0; k < 60 && y - rise > Ground(at) + 0.05f; k++)
            {
                y -= rise;
                Block(at + new Vector2(tread / 2, 0), tread / 2 + 0.02f, wide, y - 0.1f, y, steel);
                foreach (float s in new[] { -1f, 1f }) Block(at + new Vector2(tread / 2, s * wide), tread / 2 + 0.01f, 0.02f, y + 0.30f, y + 0.36f + rise, shade);
                if (k % 5 == 2) foreach (float s in new[] { -1f, 1f }) Block(at + new Vector2(tread / 2, s * wide), 0.02f, 0.02f, k % 10 == 2 ? Ground(at) : y, y + 0.36f, shade);
                if (k % 6 == 3) Person(On(at + new Vector2(tread / 2, k % 12 == 3 ? 0.14f : -0.14f), y), k % 12 == 3 ? _along : -_along, "fan_standing", Guest(), 0.2f);
                at.X += tread;
            }
        }
        AddChild(new MeshInstance3D
        {
            Name = "Deck", Mesh = st.Commit(),
            MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.9f },
        });
    }

    // ---------------------------------------------------------------- the teams

    private void AddTeams()
    {
        var boxes = PitBoxes.Layout(_layout.Def, _teams.Select(t => t.Id));
        var toTrack = -_away;
        string[] designs = _site.Designs;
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
        if (_site.Halls.Length > 0 || _flyaway)
        {
            tight = true;
            room = 3.2f;
            for (int k = 0; k < places.Length && !_site.CasesByGarages; k++) places[k] = _site.Homes[k];
        }
        for (int k = 0; k < Teams.All.Count; k++)
        {
            var team = _teams[k];
            int sign = Teams.All.ToList().IndexOf(team);              // its row in team_signs.png
            var tint = new Color(team.Color);
            float a = tight ? places[k] : Mathf.Clamp(places[k], 1.3f, _length - 0.4f);
            // Two trucks with the tyres between them, or one with the tyres beside it.
            float spacing = tight ? room / 2 - 0.35f : 1.45f;
            float cases = _site.CasesByGarages ? BackWall + 1.15f : WalkFrom - 0.9f;
            if (_flyaway) Put("freight", Lying(At(a - 0.75f, cases - 0.15f), _away), tint);
            foreach (float side in _flyaway ? Array.Empty<float>() : tight ? new[] { -1f } : new[] { -1f, 1f })
            {
                float ta = a + side * spacing;
                if (!Free(ta, TruckRow, 0.5f, 2.4f)) continue;
                var truck = Lying(At(ta, TruckRow), _away);
                Put("truck", truck, tint);
                Sign(truck, sign, new Vector3(0, 4.07f, -1.9f), Vector3.Forward * side, Vector3.Left * side, 9.2f);
                foreach (float s in new[] { -1f, 1f }) Sign(truck, sign, new Vector3(s * 1.295f, 2.75f, -1.9f), Vector3.Forward * s, Vector3.Up, 8.6f);
            }
            float gap = tight ? a + 0.5f : a;
            foreach (float d in _flyaway ? new[] { cases } : new[] { TruckRow - 1.9f, TruckRow - 0.6f })
                Put("tyre_rack", Lying(At(gap + ((float)_rng.NextDouble() - 0.5f) * 0.2f, d), _away));
            for (int m = 0; m < 2; m++)
                Person(At(gap + (m - 0.5f) * 0.7f, (_flyaway ? cases + 0.55f : TruckRow + 0.5f) + (float)_rng.NextDouble() * (_flyaway ? 0.3f : 1.2f)), m == 0 ? toTrack : _away, m == 0 ? "staff_work" : "staff_stand", tint, 1.2f);
            // Every other team, a table under its parasol on the edge of the walkway.
            if (k % 2 == 0 && !_site.CasesByGarages) Put("table_set", Lying(At(gap, WalkFrom + 0.25f), toTrack), tint);

            // Its motorhome across the walkway.
            float h = _site.Homes[k], row = k < _site.Facing ? _site.FacingRow : HomeRow;
            toTrack = k < _site.Facing ? _away : -_away;                 // its front
            if (!Free(h, row, (_flyaway ? 1.7f : HomePitch / 2 - 0.1f), _flyaway ? 1.6f : 1.8f)) { GD.Print($"[paddock] no room for {team.Id}"); continue; }
            string design = designs[k % designs.Length];
            var home = Upright(h, row, toTrack, _flyaway ? 4.3f : 5.2f);
            Put(design, home, tint);
            Occupied.Add((home.Origin, _flyaway ? 3.4f : 3.7f, (_flyaway ? 7.5f : 10.5f) * S));
            if (_flyaway)
            {
                bool villa = design.StartsWith("villa");
                Sign(home, sign, new Vector3(0, 3.95f, villa ? 3.80f : 3.76f), Vector3.Right, Vector3.Up, villa ? 7.3f : 8.4f);
                Sign(home, sign, new Vector3(0, villa ? 3.95f : 4.1f, villa ? -4.60f : -4.33f), Vector3.Left, Vector3.Up, villa ? 7.3f : 8.4f);
                if (design == "cabin_a") Sign(home, sign, new Vector3(0, 7.45f, 1.4f), Vector3.Right, Vector3.Forward, 7.6f);
                Person(home * new Vector3(-2.3f, 0.15f, 3.9f), toTrack, "staff_stand", tint);
                Person(home * new Vector3(2.6f, 0.15f, 3.9f), toTrack, "fan_standing", Guest(), 1.5f);
                for (int g = 0; g < 3 && design != "cabin_a"; g++)
                {
                    bool front = (g + k / 2) % 2 == 0;
                    Person(home * new Vector3(villa ? (g - 1) * 1.7f - 0.6f : 1.0f + g * 0.9f, villa ? 6.7f : 3.2f, front ? 2.7f : -3.5f), front ? toTrack : -toTrack, "fan_standing", g == 0 ? tint : Guest(), 1.0f);
                }
                if (k + 1 < _teams.Count && k + 1 != _site.Facing) Put("planter", Lying(At((h + _site.Homes[k + 1]) / 2, k < _site.Facing ? WalkFrom - 0.1f : WalkTo + 0.1f), toTrack));
                continue;
            }
            Sign(home, sign, new Vector3(0, design == "motorhome_b" ? 4.05f : 3.98f, design switch { "motorhome_a" => 4.26f, "motorhome_b" => 4.22f, _ => 4.56f }), Vector3.Right, Vector3.Up, 8.6f);
            Sign(home, sign, new Vector3(0, 6.4f, design == "motorhome_a" ? -4.79f : -4.83f), Vector3.Left, Vector3.Up, 8.8f);
            if (design == "motorhome_b") Sign(home, sign, new Vector3(0, 10.40f, 0), Vector3.Right, Vector3.Forward, 7.6f, badge: true);
            if (design == "motorhome_a") Sign(home, sign, new Vector3(0, 10.05f, 0.2f), Vector3.Right, Vector3.Forward, 8.8f);

            // On its deck and terrace: guests, and somebody from the team.
            Person(home * new Vector3(-2.6f, 0.15f, 4.4f), toTrack, "staff_stand", tint);
            Person(home * new Vector3(2.9f, 0.15f, 4.4f), toTrack, "fan_standing", Guest(), 1.5f);
            float terrace = design switch { "motorhome_a" => 10.05f, "motorhome_b" => 7.9f, _ => 9.0f };
            for (int g = 0; g < 3; g++)
                Person(home * new Vector3(design == "motorhome_c" ? (g - 1) * 3.4f + (g == 1 ? 2.6f : 0) : (g - 1) * 2.6f + 1.2f, terrace, 3.3f), toTrack, "fan_standing", g == 0 ? tint : Guest(), 1.2f);
            if (k + 1 < _teams.Count && _site.Homes[k + 1] - h < HomePitch + 0.1f) Put("planter", Lying(At(h + HomePitch / 2, WalkTo + 0.1f), toTrack));
        }
    }

    private void AddIslands()
    {
        const float cover = 9.6f * S;
        for (float a = _site.Homes[0] - 1.8f + cover / 2; _site.Canopy && a < _site.Homes[^1] + 2; a += cover)
        {
            var over = Upright(a, (BackWall + WalkTo) / 2 - 0.05f, _away, 0);
            Put("canopy", over);
        }
        foreach (var bed in _site.Islands)
        {
            var island = Upright(bed.X, bed.Y, _along, 0);
            Put("palm_island", island);
            Occupied.Add((island.Origin, 2.4f, 11f * S));
            foreach (float s in new[] { -1f, 1f })
                if (_rng.NextDouble() < 0.75) Person(At(bed.X + s * 0.4f, bed.Y + s * 1.42f), s * -_along, "fan_standing", Guest(), 1.4f);
        }
    }

    /// <summary>What is behind the teams' buildings by the water, and the fans' walk.</summary>
    private void AddWaterside()
    {
        for (int k = 0; k < _teams.Count && (_site.Boardwalk || _site.Marina != null); k++)
        {
            var tint = new Color(_teams[k].Color);
            float h = _site.Homes[k];
            if (_site.Boardwalk)
            {
                // Level with the pits, on piles where the bank falls away into the lake.
                var deck = Upright(h, WalkTo + 5.55f, _away, 0);
                deck.Origin = deck.Origin with { Y = At(h, WalkTo + 2f).Y + 0.02f };
                Put("boardwalk", deck);
                foreach (float x in new[] { -2.4f, 1.9f })
                {
                    Put("table_set", deck.TranslatedLocal(new Vector3(x, 0.16f, x < 0 ? 0.8f : 2.4f)), tint);
                    Person(deck * new Vector3(x + 1.5f, 0.15f, 5.0f), _away, "fan_standing", Guest(), 0.8f);
                }
            }
            else if (h > _site.Marina!.Value.Position.X)
            {
                Put("table_set", Lying(At(h - 0.8f, WalkTo + 4.6f), _away), tint);
                Person(At(h + 0.7f, WalkTo + 5.3f), _away, "fan_standing", Guest(), 0.8f);
            }
        }
        if (_site.Marina is { } basin) AddMarina(basin);
        if (_site.Walk > 0) AddFansWalk();
    }

    /// <summary>A basin with stone quays, two pontoons and yachts moored stern to the villas.</summary>
    private void AddMarina(Rect2 basin)
    {
        // Its water stands a hand's breadth over the ground it is laid on, inside the quay walls.
        float level = float.MinValue;
        for (float u = 0; u <= 1; u += 0.1f)
            for (float v = 0; v <= 1; v += 0.1f)
                level = Mathf.Max(level, At(basin.Position.X + basin.Size.X * u, basin.Position.Y + basin.Size.Y * v).Y);
        Vector3 On(float a, float d, float y) => _origin + _along * a + _away * d + Vector3.Up * (y - _origin.Y);
        var turned = new Basis(_along, Vector3.Up, _along.Cross(Vector3.Up));
        var middle = basin.GetCenter();
        AddChild(new MeshInstance3D
        {
            Name = "Marina", Mesh = new PlaneMesh { Size = basin.Size }, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = TrackBuilder.WaterMaterial(new Color(0.03f, 0.26f, 0.33f), new Color(0.12f, 0.46f, 0.50f)),
            Transform = new Transform3D(turned, On(middle.X, middle.Y, level + 0.02f)),
        });
        var stone = new StandardMaterial3D { AlbedoColor = new Color("#d9cdb4"), Roughness = 0.9f };
        var timber = new StandardMaterial3D { AlbedoColor = new Color("#8a6a48"), Roughness = 0.9f };
        void Slab(string name, float a, float d, float sa, float sd, float top, float height, Material material) => AddChild(new MeshInstance3D
        {
            Name = name, Mesh = new BoxMesh { Size = new Vector3(sa, height, sd) }, MaterialOverride = material,
            Transform = new Transform3D(turned, On(a, d, top - height / 2)),
        });
        float quay = level + 0.2f;
        const float rim = 0.7f;
        Slab("QuayNear", middle.X, basin.Position.Y - rim / 2, basin.Size.X + 2 * rim, rim, quay, 1.6f, stone);
        Slab("QuayFar", middle.X, basin.End.Y + rim / 2, basin.Size.X + 2 * rim, rim, quay, 1.6f, stone);
        Slab("QuayStart", basin.Position.X - rim / 2, middle.Y, rim, basin.Size.Y, quay, 1.6f, stone);
        Slab("QuayEnd", basin.End.X + rim / 2, middle.Y, rim, basin.Size.Y, quay, 1.6f, stone);

        // Big yachts stern to the promenade, small ones on both sides of a pontoon along the middle.
        const string boats = "res://assets/props/monaco/";
        const float scale = 0.2f;                                        // a marina's, not Monaco's superyachts
        var fleet = new Dictionary<string, List<Transform3D>>();
        void Moor(string file, float a, float d, Vector3 bow)
        {
            if (!ResourceLoader.Exists(boats + file)) return;
            if (!fleet.TryGetValue(file, out var list)) fleet[file] = list = new();
            // (The yachts' bows are towards +X, as at Monaco.)
            list.Add(new Transform3D(new Basis(bow, Vector3.Up, bow.Cross(Vector3.Up)), On(a, d, level + 0.02f)));
        }
        string[] big = { "yacht_medium.glb", "yacht_dark.glb", "yacht_medium.glb", "yacht_large.glb" };
        float[] length = { 48, 56, 48, 70 }, beam = { 8.6f, 10f, 8.6f, 12.6f };
        float x = basin.Position.X + 1.6f;
        for (int k = 0; x < basin.End.X - 1.5f; k++)
        {
            int m = k % 4 == 3 ? 0 : k % 4 == 1 ? 1 : 0;
            Moor(big[m], x, basin.Position.Y + 0.35f + length[m] * scale * 0.5f * 0.62f, _away);
            x += beam[m] * scale + 1.0f;
        }
        float pontoon = basin.End.Y - 3.1f;
        Slab("Pontoon", middle.X, pontoon, basin.Size.X - 3f, 0.55f, level + 0.12f, 0.2f, timber);
        for (int k = 0; k < (int)((basin.Size.X - 4) / 1.7f); k++)
        {
            float a = basin.Position.X + 2.4f + k * 1.7f;
            Moor(k % 3 == 1 ? "boat_navy.glb" : "boat_white.glb", a, pontoon + 1.75f, _away);
        }
        foreach (var (file, list) in fleet) TrackBuilder.AddFleet(this, boats + file, file.StartsWith("yacht") ? scale * 0.62f : scale, list);
        for (float a = basin.Position.X - 1; a < basin.End.X + 2; a += 3.5f)
            for (float d = basin.Position.Y; d < basin.End.Y + 2; d += 3.5f) Occupied.Add((At(a, d), 5.5f, 0));
    }

    /// <summary>The way in from the gate between two lines of barriers, fans leaning on them and the drivers signing.</summary>
    private void AddFansWalk()
    {
        float from = _site.Gate + 1.5f, to = _site.Gate + _site.Walk, mid = (WalkFrom + WalkTo) / 2;
        for (float a = from; a < to; a += 2.5f * S)
            foreach (float side in new[] { -1f, 1f })
                Put("barrier", Lying(At(a + 1.25f * S, mid + side * 1.0f), side * _away));
        string[] poses = { "fan_cheering", "fan_standing", "fan_cheering", "fan_standing_wide" };
        for (float a = from; a < to - 0.2f; a += 0.36f)
            foreach (float side in new[] { -1f, 1f })
                for (int row = 0; row < 2; row++)
                    if (_rng.NextDouble() < (row == 0 ? 0.95 : 0.6))
                        Person(At(a + (float)_rng.NextDouble() * 0.14f, mid + side * (1.3f + row * 0.38f)), -side * _away, poses[_rng.Next(poses.Length)],
                            _rng.NextDouble() < 0.6 ? new Color(_teams[_rng.Next(_teams.Count)].Color) : Guest(), 0.3f);
        for (int k = 0; k < 4; k++)
        {
            float side = k % 2 == 0 ? 1 : -1;
            Person(At(from + 1.5f + k * (to - from - 3) / 3, mid + side * 0.62f), side * _away, "staff_work", new Color(_teams[(k * 3 + 1) % _teams.Count].Color), 0.2f);
        }
        var arch = Upright(to + 0.4f, mid, _along, 0);
        Put("arch", arch);
        foreach (float side in new[] { -1f, 1f }) Sign(arch, SignWalk, new Vector3(0, 4.6f, side * 0.42f), new Vector3(side, 0, 0), Vector3.Up, 9.2f);
        for (float a = from; a < to + 2; a += 3.5f)
            foreach (float d in new[] { WalkFrom - 0.5f, WalkTo + 0.5f }) Occupied.Add((At(a, d), 3.5f, 0));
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
            Person(pen * new Vector3(x, 0.06f, -1.5f), facing, "staff_stand", new Color(Teams.All[stars[k]].Color), 0.2f);
            foreach (float dx in new[] { -0.9f, 0.7f }) Person(pen * new Vector3(x + dx, 0.06f, 0.15f), -facing, "fan_standing", Guest(), 0.3f);
            Person(pen * new Vector3(x + (k == 0 ? 0f : 0.1f), 0.06f, 1.65f), -facing, "staff_work", new Color("#1b1b1f"), 0.1f);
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
        for (int k = 0; k < 3; k++) Person(At(_site.Television.X - 1f + k * 1.9f, _site.Television.Y + (OneRow ? -2.5f : 2.4f)), k == 1 ? _along : toTrack, "staff_stand", new Color("#1d4f9c"), 1.5f);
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
        if (!OneRow) Put("buggy", Lying(At(_site.Halls.Length > 0 ? _site.Medical.X - 1f : _site.Media.X + 3.5f, HomeRow + 3.25f), _along));
        if (!OneRow) Put("buggy", Lying(At(_site.Medical.X + 3f, HomeRow + 2.95f), -_along));
        Put("buggy", Lying(At(_site.Pen.X + (_site.Pen.X > _site.Homes[0] && !_site.PenByGarages ? -4.2f : 4.2f), WalkFrom + 1f), _along));
    }

    private void AddGate()
    {
        float a = GateAt, d = (WalkFrom + WalkTo) / 2, s1 = _site.GateFirst ? -1 : 1;
        var outwards = _along * s1;
        var gate = Upright(a, d, outwards, 0);
        Put("gate", gate);
        Sign(gate, SignPaddock, new Vector3(0, 4.35f, 1.67f), Vector3.Right, Vector3.Up, 8.8f);
        Sign(gate, SignPaddock, new Vector3(0, 4.35f, -1.67f), Vector3.Left, Vector3.Up, 8.8f);
        foreach (float s in new[] { -1f, 1f }) Person(At(a + s1 * 0.6f, d + s * 1.1f), outwards, "marshal_standing", new Color("#e8a100"), 0.4f);
        for (int k = 0; k < 4; k++) Person(At(a + s1 * (1.5f + k * 0.35f), d - 0.6f + (k % 2) * 0.7f), -outwards, "fan_standing", Guest(), 0.4f);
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
            float lane = Mathf.Lerp(WalkFrom + (_site.Islands.Length > 0 ? 0.3f : WalkTo - WalkFrom < 2 ? 0.5f : 0.9f), WalkTo - (_site.Islands.Length > 0 ? 0.3f : 0.55f), (float)_rng.NextDouble());
            if (_site.Islands.Length > 0) lane = k % 4 < 2 ? Mathf.Lerp(WalkFrom + 0.2f, WalkFrom + 1.15f, (float)_rng.NextDouble()) : Mathf.Lerp(WalkTo - 1.15f, WalkTo - 0.2f, (float)_rng.NextDouble());
            _walkers.Add(new Walker(lane, (back ? -1 : 1) * (0.42f + 0.25f * (float)_rng.NextDouble()),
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
            // The vehicles' tyres on the ground (the sun's shadow map is too coarse for them).
            if (model is "truck" or "ob_truck" or "buggy")
            {
                var ground = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = CarShadow.MeshFor(CarShadow.Measure(model, new[] { ((Mesh)mesh, Transform3D.Identity) }), lit: false), InstanceCount = list.Count };
                for (int k = 0; k < list.Count; k++) ground.SetInstanceTransform(k, list[k].At);
                AddChild(new MultiMeshInstance3D { Name = CarShadow.NodeName + "_" + model, Multimesh = ground, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 60 });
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
