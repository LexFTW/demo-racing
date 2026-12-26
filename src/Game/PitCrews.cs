using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Each team's box in the pit lane and its pit crew. The box is painted on the lane in the team's colour with
/// its name and its drivers; the crew (in team kit) waits at the garage side. When one of the team's cars
/// comes in they run out: at each wheel a gun man, one who takes the old wheel off and one who puts the new
/// one on; the two jack men and the lollipop man. The wheels are the car's own (F1 model), with the stripe of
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
    private const float JackHeight = 0.05f;
    private const float Run = 2.8f;            // m per simulated second
    private const float PersonScale = 0.42f;
    private const float Ground = 0.05f;        // the lane's surface over the track's elevation
    private const float CallDistance = 10f;    // the crew comes out with the car this close (m)

    private enum Role { Gun, OldWheel, NewWheel, FrontJack, RearJack, Lollipop }

    private sealed class Member
    {
        public Role Role;
        public int Corner;
        public Vector2 Work, Clear, Idle;      // (along the car, towards the garages) from the box, m
        public float WorkYaw;                  // 0 = facing along the car, +90° = facing the garages
        public Vector2 At;
        public float Yaw;
        public float Look;
    }

    private sealed class Crew
    {
        public required string TeamId;
        public required double Box;
        public required Color Kit;
        public Vector3 Origin, Forward, Side;  // Side points to the garages
        public Basis Car;                      // a car standing at the box
        public readonly List<Member> Members = new();
        public bool Called;
        public string? Serviced;               // the car being worked on
        public double Elapsed, Total;
        public float Share => Total > 0 ? (float)Math.Min(1, Elapsed / Total) : 0;
        public bool HasNew, HasOld;            // wheels in the crew's hands
        public Color NewStripe, OldStripe;
    }

    private static readonly string[] Poses = { "mechanic_standing", "mechanic_gun", "mechanic_carry", "mechanic_lollipop", "mechanic" };

    private readonly TrackLayout _layout;
    private readonly List<Crew> _crews = new();
    private readonly Dictionary<string, MultiMesh> _people = new();
    private readonly Random _rng = new(7);
    private readonly IReadOnlyList<CarView.WheelModel> _wheels;
    private readonly List<(CarView.WheelModel Wheel, CarView.WheelPart Part, MultiMesh Mesh)> _loose = new();
    private string _teams = "";

    public PitCrews(TrackLayout layout)
    {
        _layout = layout;
        Name = "PitCrews";
        _wheels = CarView.WheelModels();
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
            AddMembers(crew);
            _crews.Add(crew);
            PaintBox(crew, team, cars.Where(c => c.TeamId == id).Select(c => Drivers.All.FirstOrDefault(d => d.Id == c.DriverId)).OfType<Driver>());
        }
        int people = _crews.Sum(c => c.Members.Count);
        foreach (var pose in Poses)
        {
            if (CrowdBuilder.PersonMesh(pose) is not { } mesh) continue;
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = mesh, InstanceCount = people, VisibleInstanceCount = 0 };
            AddChild(new MultiMeshInstance3D { Name = "Crew_" + pose, Multimesh = mm, MaterialOverride = CrowdBuilder.PeopleMaterial(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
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
        Draw();
    }

    /// <summary>Lap fraction of a team's box.</summary>
    public double BoxOf(string teamId) => _crews.FirstOrDefault(c => c.TeamId == teamId)?.Box ?? _layout.Def.PitLane.CenterProgress;

    private void AddMembers(Crew crew)
    {
        void Add(Role role, int corner, Vector2 work, float yaw, Vector2? clear = null)
        {
            // Waiting: two rows at the garage side of the lane.
            int k = crew.Members.Count;
            var idle = new Vector2(-1.05f + 0.30f * (k / 2) + (k % 2) * 0.15f, k % 2 == 0 ? 0.82f : 1.12f);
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
    }

    /// <summary>A wheel's hub from the box: (along the car, towards the garages).</summary>
    private Vector2 Hub(Crew crew, int wheel)
    {
        var p = crew.Car * _wheels[wheel].Hub;
        return new Vector2(p.Dot(crew.Forward), p.Dot(crew.Side));
    }

    /// <summary>The box painted on the lane in the team's colour, with its name and its drivers' in front.</summary>
    private void PaintBox(Crew crew, Team? team, IEnumerable<Driver> drivers)
    {
        var paint = new StandardMaterial3D { AlbedoColor = crew.Kit, Roughness = 0.8f };
        var holder = new Node3D { Name = "Box_" + crew.TeamId, Basis = crew.Car, Position = crew.Origin + Vector3.Up * (Ground + 0.006f) };
        void Line(float x, float z, float sx, float sz) => holder.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(sx, 0.008f, sz), Material = paint },
            Position = new Vector3(x, 0, z),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        const float hx = 0.60f, hz = 1.18f;
        Line(-hx, 0, 0.06f, 2 * hz);
        Line(hx, 0, 0.06f, 2 * hz);
        Line(0, -hz, 2 * hx, 0.06f);
        Line(0, hz, 2 * hx, 0.10f);
        // Flat on the lane, read from the track side (where the cameras are).
        float garage = (crew.Car.Inverse() * crew.Side).X;
        void Text(string text, float x, int size, float alpha) => holder.AddChild(new Label3D
        {
            Text = text, FontSize = size, PixelSize = 0.0035f, OutlineSize = 0, Modulate = new Color(1, 1, 1, alpha), Shaded = true,
            Position = new Vector3(-garage * x, 0.006f, 0),
            Basis = new Basis(Vector3.Up, garage > 0 ? -Mathf.Pi / 2 : Mathf.Pi / 2) * new Basis(Vector3.Right, -Mathf.Pi / 2),
            VisibilityRangeEnd = 60,
        });
        if (team != null) Text(team.ShortName.ToUpperInvariant(), -0.12f, 96, 0.95f);
        Text(string.Join("  ·  ", drivers.Select(d => d.Name.Split(' ')[^1].ToUpperInvariant())), 0.28f, 44, 0.85f);
        AddChild(holder);
    }

    /// <summary>Moves the crews and the wheels, and tells the cars being serviced (on the jacks, wheels off).</summary>
    public void Update(IReadOnlyList<RaceCarState> cars, IReadOnlyDictionary<string, CarView> views, double simSeconds)
    {
        float lap = _layout.LapLength;
        foreach (var crew in _crews)
        {
            RaceCarState? inBox = null, coming = null;
            foreach (var c in cars)
            {
                if (c.TeamId != crew.TeamId || !c.PitLane || c.InGarage || c.Retired || c.ReturnToGarage || c.Status != CarStatus.Pit) continue;
                if (c.PitStopSeconds > 0) inBox = c;
                else if (RaceMath.ForwardProgressDistance(c.Progress, crew.Box) * lap < CallDistance) coming = c;
            }
            if (inBox != null)
            {
                if (crew.Serviced != inBox.CarId)
                {
                    crew.Serviced = inBox.CarId;
                    crew.Elapsed = 0;
                    crew.HasNew = true;
                    crew.HasOld = false;
                    crew.OldStripe = CarView.CompoundColor(inBox.TyreCompound);
                }
                else crew.Elapsed += simSeconds;
                crew.Total = inBox.PitStopSeconds;
                crew.NewStripe = CarView.CompoundColor(inBox.NextCompound);
                float u = crew.Share;
                if (u >= OldOff) crew.HasOld = true;
                float lift = JackHeight * Mathf.SmoothStep(0, JacksUp, u) * (1 - Mathf.SmoothStep(JacksDown, 1, u));
                if (views.TryGetValue(inBox.CarId, out var view)) view.SetPitService(lift, u >= OldOff);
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
                crew.HasNew = true;
                crew.NewStripe = CarView.CompoundColor(coming.NextCompound);
            }
            else if (!called) crew.HasNew = false;
            crew.Called = called;

            float step = Run * (float)simSeconds;
            bool home = true;
            foreach (var m in crew.Members)
            {
                bool atCar = inBox != null && crew.Share < JacksDown;
                var target = !called ? m.Idle : atCar ? m.Work : m.Clear;
                var d = target - m.At;
                float len = d.Length();
                m.At = len <= step ? target : m.At + d / len * step;
                float yaw = len > 0.2f ? Mathf.Atan2(d.Y, d.X) : called ? m.WorkYaw : -Mathf.Pi / 2;
                m.Yaw = Mathf.LerpAngle(m.Yaw, yaw, 1 - Mathf.Exp(-(float)simSeconds * 7));
                if (len > 0.05f) home = false;
            }
            if (!called && home) crew.HasOld = false;   // the old set goes into the garage
        }
        Draw();
    }

    private void Draw()
    {
        var used = _people.Keys.ToDictionary(k => k, _ => 0);
        var loose = new int[_loose.Count];
        foreach (var crew in _crews)
        {
            float u = crew.Share;
            foreach (var m in crew.Members)
            {
                bool there = crew.Called && m.At.DistanceTo(m.Work) < 0.12f;
                bool newInHands = m.Role == Role.NewWheel && crew.HasNew && (crew.Serviced == null || u < NewOn);
                bool oldInHands = m.Role == Role.OldWheel && crew.HasOld;
                string pose = m.Role switch
                {
                    Role.Gun => there ? "mechanic_gun" : "mechanic_standing",
                    Role.NewWheel => newInHands ? "mechanic_carry" : "mechanic_standing",
                    Role.OldWheel => oldInHands ? "mechanic_carry" : there ? "mechanic" : "mechanic_standing",
                    Role.Lollipop => "mechanic_lollipop",
                    _ => there ? "mechanic" : "mechanic_standing",
                };
                var at = crew.Origin + crew.Forward * m.At.X + crew.Side * m.At.Y + Vector3.Up * Ground;
                var facing = crew.Forward * Mathf.Cos(m.Yaw) + crew.Side * Mathf.Sin(m.Yaw);
                if (_people.TryGetValue(pose, out var mm))
                {
                    int i = used[pose]++;
                    mm.SetInstanceTransform(i, new Transform3D(new Basis(Vector3.Up, Mathf.Atan2(facing.X, facing.Z)).Scaled(Vector3.One * PersonScale), at));
                    mm.SetInstanceCustomData(i, new Color(crew.Kit.R, crew.Kit.G, crew.Kit.B, m.Look));
                }
                // The wheels: in the man's hands, on their way to or from the hub, or on the car until it leaves.
                if (m.Role == Role.OldWheel && crew.HasOld)
                    Wheel(crew, m, at, facing, crew.Serviced == null ? 1 : Mathf.SmoothStep(OldOff, OldAway, u), crew.OldStripe, loose);
                else if (m.Role == Role.NewWheel && crew.HasNew)
                    Wheel(crew, m, at, facing, crew.Serviced == null ? 1 : 1 - Mathf.SmoothStep(NewIn, NewOn, u), crew.NewStripe, loose);
            }
        }
        foreach (var (pose, mm) in _people) mm.VisibleInstanceCount = used[pose];
        for (int k = 0; k < _loose.Count; k++) _loose[k].Mesh.VisibleInstanceCount = loose[k];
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
