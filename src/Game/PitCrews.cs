using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// The teams' garages and their pit crews. Over each garage door hangs a sign with its driver's number and name
/// in the team's colour. Nobody stands outside: when one of the team's cars comes in, the door goes up and the
/// crew runs out of the garage, and once the car has gone they go back in and it closes. At each wheel a gun man, one who takes the old wheel off and one who puts the new
/// one on; also the two jack men and the lollipop man. The wheels are the car's own (F1 model), with the stripe of
/// the compound. The stop follows the simulation's length (<see cref="RaceCarState.PitStopSeconds"/>).
/// All crews share one MultiMesh per pose, and one per wheel corner.
/// </summary>
public sealed partial class PitCrews : Node3D
{
    /// <summary>A car at its box sits this far (m) towards the garages from the middle of the lane...</summary>
    public const float BoxShift = 0.75f;
    /// <summary>...and the ones driving through keep this far to the other side, clear of the crews.</summary>
    public const float FastLaneShift = -0.5f;

    // The stop, as a share of its length: jacks up, old wheels off, new ones on, jacks down.
    private const float JacksUp = 0.10f, OldOff = 0.18f, OldAway = 0.42f, NewIn = 0.40f, NewOn = 0.68f, JacksDown = 0.90f;
    private const float HoseOut = 0.92f;
    private const double TyreSeconds = 3.4;    // the wheels, when the fuel takes longer
    private const float JackHeight = 0.05f;
    private const float Run = 2.8f;            // m per simulated second
    private const float PersonScale = 0.43f;
    private const float Ground = 0.05f;        // the lane's surface over the track's elevation
    private const float CallDistance = 34f;    // the crew comes out with the car this close to the box (m)
    private const float DoorSeconds = 0.9f;    // simulated seconds for the door to go up or down
    private const float Inside = 0.35f;        // how far (m) behind the doorway the first ones wait

    private enum Role { Gun, OldWheel, NewWheel, FrontJack, RearJack, Lollipop, Fuel, Hose }

    private sealed class Member
    {
        public Role Role;
        public int Corner;
        public Vector2 Work, Clear, Idle;      // (along the car, towards the garages) from the box, m; Idle: inside the garage
        public float WorkYaw;                  // 0 = facing along the car, +90° = facing the garages
        public Vector2 At;
        public float Yaw;
        public float Stride, Moving;           // for the legs
        public float Look;
    }

    private sealed class Crew
    {
        public required string TeamId;
        public required double Box;
        public required Color Kit;
        public Color Paint;                    // the kit for the people shader, which works in linear colour
        public Vector3 Origin, Forward, Side;  // Side points to the garages
        public Basis Car;                      // a car standing at the box
        public readonly List<Member> Members = new();
        public readonly List<TrackBuilder.PitDoor> Doors = new();
        public float Open;                     // 0 doors closed, 1 open
        public bool Called;
        public string? Serviced;               // the car being worked on
        public double Elapsed, Total;
        /// <summary>The tyres' share of the stop: while the fuel still goes in, the car already stands on its new wheels.</summary>
        public float Share => Total > 0 ? (float)Math.Min(1, Elapsed / (Fuelling ? Math.Min(Total, TyreSeconds) : Total)) : 0;
        public float FuelShare => Total > 0 ? (float)Math.Min(1, Elapsed / Total) : 0;
        public bool Fuelling;                  // fuel goes in too
        public bool NewTyres = true;           // false: it takes fuel only, on the set it has
        public bool HasNew, HasOld;            // wheels in the crew's hands
        public Color NewStripe, OldStripe;
    }

    /// <summary>The regulation has refuelling: a man with the nozzle and one behind him with the hose, on the garage side.</summary>
    public bool Refuelling { get; init; }
    /// <summary>False: one set for the whole race (<see cref="RaceRules.TyreChanges"/>), only changed for the rain or when destroyed.</summary>
    public bool TyreChanges { get; init; } = true;
    private bool TakesTyres(RaceCarState car) => TyreChanges || Dry(car.NextCompound) != Dry(car.TyreCompound) || !Dry(car.NextCompound) && car.NextCompound != car.TyreCompound || car.TyreWear >= 0.93;
    private static bool Dry(TyreCompound c) => c is TyreCompound.Soft or TyreCompound.Medium or TyreCompound.Hard;
    // The hose: from the garage, along the ground, up to the nozzle in the car's side.
    private const int HoseParts = 14;
    private const float HoseRadius = 0.022f;
    private MultiMesh? _hose, _nozzle;

    private static readonly string[] Poses = { "crew_stand", "crew_gun", "crew_carry", "crew_lollipop", "crew_work" };

    private readonly TrackLayout _layout;
    private readonly List<Crew> _crews = new();
    private readonly Dictionary<string, MultiMesh> _people = new();
    private readonly Random _rng = new(7);
    private readonly IReadOnlyList<CarView.WheelModel> _wheels;
    private readonly List<(CarView.WheelModel Wheel, CarView.WheelPart Part, MultiMesh Mesh)> _loose = new();
    private readonly List<TrackBuilder.PitDoor> _doors;
    private MultiMesh? _doorways;
    private string _teams = "";

    public PitCrews(TrackLayout layout)
    {
        _layout = layout;
        Name = "PitCrews";
        _wheels = CarView.WheelModels();
        _doors = TrackBuilder.PitDoors.OrderBy(Along).ToList();
    }

    /// <summary>How far (m) along the pit lane from its entry a door is.</summary>
    private float Along(TrackBuilder.PitDoor door)
    {
        int i = Enumerable.Range(0, _layout.N).MinBy(k => ((_layout.Center[k] - door.Foot) with { Y = 0 }).LengthSquared());
        var forward = TrackLayout.DirectionOf(_layout.Def.Headings[i]);
        double p = RaceMath.WrapProgress((double)i / _layout.N + (door.Foot - _layout.Center[i]).Dot(forward) / _layout.LapLength);
        return (float)RaceMath.ForwardProgressDistance(_layout.Def.PitLane.EntryProgress, p) * _layout.LapLength;
    }

    /// <summary>
    /// The doors of each team, in the order of the boxes and as close to them as they can be: one per driver, or a
    /// single one for both where the garages would end up too far from the boxes (short pit lanes).
    /// </summary>
    private void AssignDoors()
    {
        var box = _crews.Select(c => (float)RaceMath.ForwardProgressDistance(_layout.Def.PitLane.EntryProgress, c.Box) * _layout.LapLength).ToList();
        var at = _doors.Select(Along).ToList();
        foreach (int each in new[] { 2, 1 })
        {
            int slots = at.Count - each + 1;
            if (slots < 1 || at.Count < each * box.Count) continue;
            // Best total distance with the teams kept in order.
            var cost = new float[box.Count + 1, slots + 1];
            var take = new bool[box.Count + 1, slots + 1];
            for (int t = 1; t <= box.Count; t++)
            {
                cost[t, 0] = float.PositiveInfinity;
                for (int d = 1; d <= slots; d++)
                {
                    float off = (at[d - 1] + at[d + each - 2]) / 2 - box[t - 1];
                    float before = d - each >= 0 ? cost[t - 1, d - each] : t == 1 ? 0 : float.PositiveInfinity;
                    float with = before + off * off;
                    take[t, d] = with < cost[t, d - 1];
                    cost[t, d] = Mathf.Min(with, cost[t, d - 1]);
                }
            }
            if (float.IsInfinity(cost[box.Count, slots])) continue;
            var first = new int[box.Count];
            for (int t = box.Count, d = slots; t >= 1; t--)
            {
                while (!take[t, d]) d--;
                first[t - 1] = d - 1;
                d = Math.Max(0, d - each);
            }
            float worst = Enumerable.Range(0, box.Count).Max(t => Mathf.Abs((at[first[t]] + at[first[t] + each - 1]) / 2 - box[t]));
            if (each == 2 && worst > 3.2f) continue;
            for (int t = 0; t < box.Count; t++) _crews[t].Doors.AddRange(_doors.GetRange(first[t], each));
            return;
        }
    }

    /// <summary>Lays out a box and a crew per team in the session (again only if the teams change).</summary>
    public void Setup(IReadOnlyList<RaceCarState> cars, IReadOnlyDictionary<string, CarView> views)
    {
        string key = string.Join(",", cars.Select(c => c.TeamId).Distinct().OrderBy(t => t, StringComparer.Ordinal));
        if (key == _teams) return;
        _teams = key;
        foreach (var c in GetChildren()) c.QueueFree();
        _crews.Clear();
        _people.Clear();
        _loose.Clear();
        var boxes = PitBoxes.Layout(_layout.Def, cars.Select(c => c.TeamId));
        foreach (var car in cars) if (views.TryGetValue(car.CarId, out var view)) view.BoxProgress = boxes[car.TeamId];
        foreach (var (id, box) in boxes)
        {
            var team = Teams.All.FirstOrDefault(t => t.Id == id);
            float lateral = _layout.PitLateral(box) + _layout.PitSign * BoxShift;
            var (pos, heading, _) = _layout.Pose(box, lateral);
            var crew = new Crew
            {
                TeamId = id,
                Box = box,
                Kit = team != null ? new Color(team.Color) : new Color(0.5f, 0.5f, 0.5f),
                Origin = pos,
                Forward = TrackLayout.DirectionOf(heading),
                Side = TrackLayout.SideOf(heading) * _layout.PitSign,
                Car = new Basis(Vector3.Up, TrackLayout.YawOf(heading)),
            };
            crew.Paint = crew.Kit.SrgbToLinear();
            _crews.Add(crew);
        }
        AssignDoors();
        foreach (var crew in _crews)
        {
            AddMembers(crew);
            AddSigns(crew, cars.Where(c => c.TeamId == crew.TeamId).Select(c => Drivers.All.FirstOrDefault(d => d.Id == c.DriverId)).OfType<Driver>().ToList());
        }
        // The open doorways: the dark inside of the garage, uncovered from the ground up as the door rises.
        _doorways = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = new QuadMesh { Size = Vector2.One, CenterOffset = new Vector3(0, 0.5f, 0), Material = new StandardMaterial3D { AlbedoColor = new Color(0.05f, 0.055f, 0.065f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded } },
            InstanceCount = _crews.Sum(c => c.Doors.Count),
            VisibleInstanceCount = 0,
        };
        AddChild(new MultiMeshInstance3D { Name = "Doorways", Multimesh = _doorways, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        int people = _crews.Sum(c => c.Members.Count);
        foreach (var pose in Poses)
        {
            if (CrowdBuilder.PersonMesh(pose) is not { } mesh) continue;
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true, Mesh = mesh, InstanceCount = people, VisibleInstanceCount = 0 };
            AddChild(new MultiMeshInstance3D { Name = "Crew_" + pose, Multimesh = mm, MaterialOverride = CrowdBuilder.RunnerMaterial(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            _people[pose] = mm;
        }
        foreach (var wheel in _wheels)
            foreach (var part in wheel.Parts)
            {
                var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = part.Stripe, Mesh = part.Mesh, InstanceCount = _crews.Count * 2, VisibleInstanceCount = 0 };
                var node = new MultiMeshInstance3D { Name = $"Wheel_{wheel.Name}", Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                if (part.Stripe) node.MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.45f };
                AddChild(node);
                _loose.Add((wheel, part, mm));
            }
        if (Refuelling)
        {
            var rubber = new StandardMaterial3D { AlbedoColor = new Color(0.05f, 0.05f, 0.055f), Roughness = 0.7f };
            var steel = new StandardMaterial3D { AlbedoColor = new Color(0.72f, 0.74f, 0.77f), Roughness = 0.35f, Metallic = 0.5f };
            // (Each part a little longer than it is, so the bends don't open.)
            _hose = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = new CylinderMesh { TopRadius = HoseRadius, BottomRadius = HoseRadius, Height = 1.08f, RadialSegments = 7, Rings = 0, Material = rubber }, InstanceCount = _crews.Count * HoseParts, VisibleInstanceCount = 0 };
            _nozzle = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.034f, Height = 0.22f, RadialSegments = 10, Rings = 0, Material = steel }, InstanceCount = _crews.Count, VisibleInstanceCount = 0 };
            foreach (var (name, mesh) in new[] { ("Hose", _hose), ("Nozzle", _nozzle) })
                AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }
        Draw();
    }

    /// <summary>Lap fraction of a team's box.</summary>
    public double BoxOf(string teamId) => _crews.FirstOrDefault(c => c.TeamId == teamId)?.Box ?? _layout.Def.PitLane.CenterProgress;

    private void AddMembers(Crew crew)
    {
        var queue = new int[Math.Max(1, crew.Doors.Count)];
        void Add(Role role, int corner, Vector2 work, float yaw, Vector2? clear = null)
        {
            // Inside the garage, in rows of four behind the nearest door: they come out a row at a time.
            var idle = new Vector2(work.X, 2f);
            if (crew.Doors.Count > 0)
            {
                Vector2 Local(Vector3 p) => new((p - crew.Origin).Dot(crew.Forward), (p - crew.Origin).Dot(crew.Side));
                int n = Enumerable.Range(0, crew.Doors.Count).MinBy(i => Mathf.Abs(Local(crew.Doors[i].Foot).X - work.X));
                var door = Local(crew.Doors[n].Foot);
                int k = queue[n]++;
                idle = new Vector2(door.X + (k % 4 - 1.5f) * crew.Doors[n].Width * 0.2f, door.Y + Inside + 0.35f * (k / 4));
            }
            crew.Members.Add(new Member
            {
                Role = role, Corner = corner, Work = work, WorkYaw = yaw, Clear = clear ?? work, Idle = idle, At = idle, Yaw = -Mathf.Pi / 2,
                Look = (_rng.Next(4) + 4 * _rng.Next(4) + 16 * _rng.Next(4)) / 64f,
            });
        }
        for (int w = 0; w < _wheels.Count; w++)
        {
            var hub = Hub(crew, w);
            float s = Mathf.Sign(hub.Y), facing = -s * Mathf.Pi / 2;
            float outer = hub.Y + s * (_wheels[w].Radius * 0.5f);
            float end = Mathf.Sign(hub.X);     // the gun man between the two who carry the wheels
            Add(Role.Gun, w, new Vector2(hub.X, outer + s * 0.32f), facing);
            Add(Role.OldWheel, w, new Vector2(hub.X + end * 0.30f, outer + s * 0.24f), facing);
            Add(Role.NewWheel, w, new Vector2(hub.X - end * 0.30f, outer + s * 0.24f), facing);
        }
        // The jacks wait beside the car's path: in as it stops, out before it goes.
        Add(Role.FrontJack, 0, new Vector2(1.32f, 0), Mathf.Pi, new Vector2(1.32f, 0.62f));
        Add(Role.RearJack, 0, new Vector2(-1.32f, 0), 0, new Vector2(-1.32f, 0.62f));
        Add(Role.Lollipop, 0, new Vector2(1.45f, 0.42f), Mathf.Pi);
        if (!Refuelling) return;
        // Between the wheels, where the filler is.
        Add(Role.Fuel, 0, new Vector2(-0.12f, 0.58f), -Mathf.Pi / 2, new Vector2(-0.12f, 0.95f));
        Add(Role.Hose, 0, new Vector2(-0.18f, 0.98f), -Mathf.Pi / 2, new Vector2(-0.18f, 1.3f));
    }

    /// <summary>A wheel's hub from the box: (along the car, towards the garages).</summary>
    private Vector2 Hub(Crew crew, int wheel)
    {
        var p = crew.Car * _wheels[wheel].Hub;
        return new Vector2(p.Dot(crew.Forward), p.Dot(crew.Side));
    }

    /// <summary>The drivers' signs over the garage doors: number and surname on the team's colour.</summary>
    private void AddSigns(Crew crew, List<Driver> drivers)
    {
        if (crew.Doors.Count == 0 || drivers.Count == 0) return;
        var board = new StandardMaterial3D { AlbedoColor = crew.Kit, Roughness = 0.6f, EmissionEnabled = true, Emission = crew.Kit, EmissionEnergyMultiplier = 0.35f }; // lit from inside: readable at night
        var ink = crew.Kit.Luminance > 0.55f ? new Color(0.06f, 0.06f, 0.08f) : Colors.White;
        var font = GD.Load<Font>("res://assets/fonts/TitilliumWeb-Black.ttf");
        for (int k = 0; k < drivers.Count; k++)
        {
            // Two doors: one each. One door: half the sign each.
            var door = crew.Doors[k * crew.Doors.Count / drivers.Count];
            int share = Math.Max(1, drivers.Count / crew.Doors.Count);
            float width = door.Width / share, height = door.SignHeight;
            var basis = new Basis(Vector3.Up.Cross(door.Facing).Normalized(), Vector3.Up, door.Facing);
            var holder = new Node3D
            {
                Name = "Sign_" + drivers[k].Id,
                Basis = basis,
                Position = door.Sign + basis.X * ((k % share - (share - 1) / 2f) * width),
            };
            holder.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(width - 0.03f, height, 0.04f), Material = board },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
            string text = $"{drivers[k].Number}  {drivers[k].Name.Split(' ')[^1].ToUpperInvariant()}";
            const int size = 72;
            float pixel = height * 0.80f / size;
            float wide = font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X * pixel;
            holder.AddChild(new Label3D
            {
                Text = text, Font = font, FontSize = size, OutlineSize = 0, Modulate = ink, Shaded = false, DoubleSided = false,
                PixelSize = pixel * Mathf.Min(1, (width - 0.12f) / wide),
                Position = new Vector3(0, 0, 0.026f),
            });
            AddChild(holder);
        }
    }

    /// <summary>Moves the crews and the wheels, and tells the cars being serviced (on the jacks, wheels off).</summary>
    public void Update(IReadOnlyList<RaceCarState> cars, IReadOnlyDictionary<string, CarView> views, double simSeconds)
    {
        float lap = _layout.LapLength;
        foreach (var crew in _crews)
        {
            double ToBox(RaceCarState c) => RaceMath.ForwardProgressDistance(c.Progress, crew.Box) * lap;
            double fromEntry = RaceMath.ForwardProgressDistance(_layout.Def.PitLane.EntryProgress, crew.Box) * lap;
            RaceCarState? inBox = null, coming = null;
            foreach (var c in cars)
            {
                if (c.TeamId != crew.TeamId || c.InGarage || c.Retired || c.ReturnToGarage) continue;
                // On its way in: already in the pit lane, or called in and about to reach its entry.
                if (!(c.PitLane && c.Status == CarStatus.Pit) && !(c.PitRequested && c.Lap >= 1 && c.Status == CarStatus.Racing && ToBox(c) > fromEntry)) continue;
                if (c.PitStopSeconds > 0) inBox = c;
                else if (ToBox(c) < CallDistance) coming = c;
            }
            if (inBox != null)
            {
                if (crew.Serviced != inBox.CarId)
                {
                    crew.Serviced = inBox.CarId;
                    crew.Elapsed = 0;
                    crew.NewTyres = TakesTyres(inBox);
                    crew.HasNew = crew.NewTyres;
                    crew.HasOld = false;
                    crew.OldStripe = CarView.CompoundColor(inBox.TyreCompound);
                }
                else crew.Elapsed += simSeconds;
                crew.Total = inBox.PitStopSeconds;
                crew.Fuelling = inBox.RefuelKg > 0;
                crew.NewStripe = CarView.CompoundColor(inBox.NextCompound);
                float u = crew.Share;
                if (u >= OldOff && crew.NewTyres) crew.HasOld = true;
                float lift = !crew.NewTyres ? 0 : JackHeight * Mathf.SmoothStep(0, JacksUp, u) * (1 - Mathf.SmoothStep(JacksDown, 1, u));
                if (views.TryGetValue(inBox.CarId, out var view)) view.SetPitService(lift, crew.NewTyres && u >= OldOff);
            }
            else if (crew.Serviced != null)
            {
                // Away it goes, on its new wheels.
                if (views.TryGetValue(crew.Serviced, out var view)) view.SetPitService(0, false);
                crew.Serviced = null;
                crew.HasNew = false;
                crew.Total = 0;
            }
            bool called = inBox != null || coming != null;
            if (coming != null && inBox == null)
            {
                if (!crew.Called) crew.HasOld = false;
                crew.NewTyres = TakesTyres(coming);
                crew.HasNew = crew.NewTyres;
                crew.NewStripe = CarView.CompoundColor(coming.NextCompound);
            }
            else if (!called) crew.HasNew = false;
            crew.Called = called;

            float step = Run * (float)simSeconds;
            bool home = true;
            foreach (var m in crew.Members)
            {
                bool atCar = inBox != null && crew.NewTyres && crew.Share < JacksDown;
                // (The hose only when there is fuel to take, and out first.)
                if (m.Role is Role.Fuel or Role.Hose) atCar = inBox != null && crew.Fuelling && crew.FuelShare < HoseOut;
                // (With no tyres to change only the ones with the fuel come out, and the lollipop.)
                bool needed = called && (crew.NewTyres || m.Role is Role.Fuel or Role.Hose or Role.Lollipop);
                var target = !needed ? m.Idle : atCar ? m.Work : m.Clear;
                var d = target - m.At;
                float len = d.Length();
                m.At = len <= step ? target : m.At + d / len * step;
                m.Stride += Mathf.Min(len, step) * 6.5f;
                m.Moving = Mathf.MoveToward(m.Moving, len > 0.12f ? 1 : 0, (float)simSeconds * 5);
                float yaw = len > 0.2f ? Mathf.Atan2(d.Y, d.X) : needed ? m.WorkYaw : -Mathf.Pi / 2;
                m.Yaw = Mathf.LerpAngle(m.Yaw, yaw, 1 - Mathf.Exp(-(float)simSeconds * 7));
                if (len > 0.05f || needed) home = false;
            }
            if (!called && home) crew.HasOld = false;   // the old set goes into the garage
            crew.Open = Mathf.MoveToward(crew.Open, called || !home ? 1 : 0, (float)simSeconds / DoorSeconds);
        }
        Draw();
    }

    private void Draw()
    {
        var used = _people.Keys.ToDictionary(k => k, _ => 0);
        var loose = new int[_loose.Count];
        int doors = 0, hoses = 0;
        foreach (var crew in _crews)
        {
            if (crew.Open <= 0) continue;              // everybody inside, the door closed
            foreach (var d in crew.Doors)
            {
                var x = Vector3.Up.Cross(d.Facing).Normalized();
                _doorways!.SetInstanceTransform(doors++, new Transform3D(new Basis(x * d.Width, Vector3.Up * (d.Height * crew.Open), d.Facing), d.Foot));
            }
            float u = crew.Share;
            if (Refuelling && crew.Members.FirstOrDefault(m => m.Role == Role.Fuel) is { } fueller) Hose(crew, fueller, hoses++);
            foreach (var m in crew.Members)
            {
                bool there = crew.Called && m.At.DistanceTo(m.Work) < 0.12f;
                bool newInHands = m.Role == Role.NewWheel && crew.HasNew && (crew.Serviced == null || u < NewOn);
                bool oldInHands = m.Role == Role.OldWheel && crew.HasOld;
                string pose = m.Role switch
                {
                    Role.Gun => there ? "crew_gun" : "crew_stand",
                    Role.NewWheel => newInHands ? "crew_carry" : "crew_stand",
                    Role.OldWheel => oldInHands ? "crew_carry" : there ? "crew_work" : "crew_stand",
                    Role.Lollipop => "crew_lollipop",
                    Role.Fuel => "crew_gun",
                    Role.Hose => "crew_carry",
                    _ => there ? "crew_work" : "crew_stand",
                };
                var at = crew.Origin + crew.Forward * m.At.X + crew.Side * m.At.Y + Vector3.Up * Ground;
                var facing = crew.Forward * Mathf.Cos(m.Yaw) + crew.Side * Mathf.Sin(m.Yaw);
                if (_people.TryGetValue(pose, out var mm))
                {
                    int i = used[pose]++;
                    mm.SetInstanceTransform(i, new Transform3D(new Basis(Vector3.Up, Mathf.Atan2(facing.X, facing.Z)).Scaled(Vector3.One * PersonScale), at));
                    mm.SetInstanceColor(i, CrowdBuilder.Stride(m.Stride, pose == "crew_gun" && m.Role != Role.Fuel ? 0 : m.Moving, swingArms: pose == "crew_stand"));
                    mm.SetInstanceCustomData(i, new Color(crew.Paint.R, crew.Paint.G, crew.Paint.B, m.Look));
                }
                // The wheels: in the man's hands, on their way to or from the hub, or on the car until it leaves.
                if (m.Role == Role.OldWheel && crew.HasOld)
                    Wheel(crew, m, at, facing, crew.Serviced == null ? 1 : Mathf.SmoothStep(OldOff, OldAway, u), crew.OldStripe, loose);
                else if (m.Role == Role.NewWheel && crew.HasNew)
                    Wheel(crew, m, at, facing, crew.Serviced == null ? 1 : 1 - Mathf.SmoothStep(NewIn, NewOn, u), crew.NewStripe, loose);
            }
        }
        if (_doorways != null) _doorways.VisibleInstanceCount = doors;
        if (_hose != null) _hose.VisibleInstanceCount = hoses * HoseParts;
        if (_nozzle != null) _nozzle.VisibleInstanceCount = hoses;
        foreach (var (pose, mm) in _people) mm.VisibleInstanceCount = used[pose];
        for (int k = 0; k < _loose.Count; k++) _loose[k].Mesh.VisibleInstanceCount = loose[k];
    }

    /// <summary>The hose from the garage to the nozzle in the man's hands: down to the ground, across it and up again.</summary>
    private void Hose(Crew crew, Member man, int index)
    {
        Vector3 At(Vector2 p, float up) => crew.Origin + crew.Forward * p.X + crew.Side * p.Y + Vector3.Up * (Ground + up);
        // Pointing at the car from wherever he is.
        var facing = crew.Forward * Mathf.Cos(man.Yaw) + crew.Side * Mathf.Sin(man.Yaw);
        var hands = At(man.At, 0.40f) + facing * 0.20f;
        var mate = crew.Members.First(m => m.Role == Role.Hose);
        var held = At(mate.At, 0.36f);
        var door = At(mate.Idle, 0);
        var points = new[] { hands - facing * 0.10f, hands - facing * 0.26f + Vector3.Up * 0.02f, held, held.Lerp(door, 0.4f) with { Y = door.Y + 0.05f }, door + Vector3.Up * 0.03f, door + crew.Side * 0.6f + Vector3.Up * 0.03f };
        Vector3 Curve(float t)
        {
            float s = Mathf.Clamp(t, 0, 0.9999f) * (points.Length - 1);
            int i = (int)s;
            Vector3 P(int k) => points[Math.Clamp(k, 0, points.Length - 1)];
            return P(i).CubicInterpolate(P(i + 1), P(i - 1), P(i + 2), s - i);
        }
        Transform3D Along(Vector3 a, Vector3 b, bool stretch)
        {
            var d = b - a;
            float length = Math.Max(0.001f, d.Length());
            var y = d / length;
            var x = y.Cross(Mathf.Abs(y.Y) > 0.95f ? Vector3.Right : Vector3.Up).Normalized();
            return new Transform3D(new Basis(x, stretch ? y * length : y, x.Cross(y)), (a + b) / 2);
        }
        for (int k = 0; k < HoseParts; k++)
            _hose!.SetInstanceTransform(index * HoseParts + k, Along(Curve(k / (float)HoseParts), Curve((k + 1) / (float)HoseParts), true));
        _nozzle!.SetInstanceTransform(index, Along(hands - facing * 0.10f, hands + facing * 0.12f, false));
    }

    /// <param name="held">0 on the car's hub, 1 in the man's hands.</param>
    private void Wheel(Crew crew, Member m, Vector3 man, Vector3 facing, float held, Color stripe, int[] counts)
    {
        var wheel = _wheels[m.Corner];
        var hub = crew.Origin + Vector3.Up * (Ground + 0.01f + JackHeight) + crew.Car * wheel.Hub;
        var hands = man + facing * 0.17f + Vector3.Up * 0.42f;
        // Turned with the man: flat against him, the outer face towards him as on the car.
        float turn = m.Yaw - m.WorkYaw;
        var about = new Basis(crew.Forward.Cross(crew.Side).Normalized(), Mathf.LerpAngle(0, turn, held));
        var pos = hub.Lerp(hands, held);
        for (int k = 0; k < _loose.Count; k++)
        {
            var (w, part, mm) = _loose[k];
            if (w != wheel) continue;
            var local = part.Transform;
            local.Origin -= wheel.Hub;
            int i = counts[k]++;
            mm.SetInstanceTransform(i, new Transform3D(about * crew.Car, pos) * local);
            if (part.Stripe) mm.SetInstanceColor(i, stripe);
        }
    }
}
