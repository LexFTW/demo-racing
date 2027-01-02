using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Visual for one car: the low-poly F1 (or the Kenney race car as fallback) repainted in the team livery. It interpolates position and
/// lane between simulation snapshots (lanes now come from the simulation's traffic model, so cars
/// never drive through each other), follows the circuit's elevation with pitch, and only adds the
/// cosmetic moves the simulation doesn't model: the pit lane and sliding into the gravel.
/// </summary>
public sealed class CarView
{
    /// <summary>Kenney car-kit <c>race.glb</c> is 2.56 units long; this makes it ~2.2 m, matching the traffic model's footprint.</summary>
    private const float CarScale = 0.86f;
    /// <summary>
    /// The F1 car, modelled in Blender (tools/blender/make_car_hd.py); the Kenney car is the fallback. Scaled to the
    /// same ~2.3 m length as the traffic model's footprint.
    /// </summary>
    public const string F1Model = "res://assets/others/car/f1_hd.glb";
    private const float F1Length = 2.3f;
    private float _wheelRadius = 0.3f * CarScale;

    /// <summary>
    /// Repaints only the livery: texels close to race.glb's orange-red paint are swapped for the team
    /// colour (keeping their shading), everything else in the shared colormap stays untouched.
    /// </summary>
    private static readonly Shader LiveryShader = new()
    {
        Code = @"
shader_type spatial;
uniform sampler2D colormap : source_color, filter_nearest;
uniform vec4 team_color : source_color = vec4(1.0);

vec3 rgb2hsv(vec3 c) {
    vec4 K = vec4(0.0, -1.0 / 3.0, 2.0 / 3.0, -1.0);
    vec4 p = mix(vec4(c.bg, K.wz), vec4(c.gb, K.xy), step(c.b, c.g));
    vec4 q = mix(vec4(p.xyw, c.r), vec4(c.r, p.yzx), step(p.x, c.r));
    float d = q.x - min(q.w, q.y);
    return vec3(abs(q.z + (q.w - q.y) / (6.0 * d + 1e-10)), d / (q.x + 1e-10), q.x);
}

void fragment() {
    vec3 base = texture(colormap, UV).rgb;
    vec3 hsv = rgb2hsv(base);
    float hueDist = min(hsv.x, 1.0 - hsv.x);              // distance to red (hue 0)
    float paint = step(0.5, hsv.y) * (1.0 - smoothstep(0.035, 0.07, hueDist));
    vec3 tinted = team_color.rgb * clamp(hsv.z / 0.83, 0.0, 1.3);
    ALBEDO = mix(base, tinted, paint);
    ROUGHNESS = mix(0.8, 0.45, paint);
}
",
    };
    private const float Lift = 0.06f;
    /// <summary>View-only cool-down pace after the flag, so finished cars don't pile up on the line.</summary>
    private const double CoolDownLapsPerSimSecond = 0.5 / RaceOrderCalculator.BaseLapSeconds;

    private readonly TrackLayout _layout;
    private float _lateral;
    private float _lateralVelocity;
    /// <summary>Lane asked for in the last frame, to know how fast it is moving (null: nothing to compare with).</summary>
    private float? _lateralTarget;
    private float _yawOffset;
    private float _pitch;
    private double _coolDownDistance;
    private CarContactFx _contact = null!;
    /// <summary>How hard this car was hit since last asked (0 = not hit), for the camera.</summary>
    public float TakeImpact() => _contact.TakeImpact();
    private bool _placed;

    public CarView(Node3D parent, TrackLayout layout, Driver driver, Team team, IReadOnlyDictionary<CarPartType, int>? parts = null)
    {
        _layout = layout;
        CarId = driver.Id;
        Driver = driver;
        Team = team;
        Color = new Color(team.Color);

        if (ResourceLoader.Exists(F1Model))
        {
            Root = BuildF1(team, driver, HelmetAccent(driver), out _wheelRadius, out _tyreStripe, parts);
            CollectF1Wheels(Root);
            _flap = MovableFlap(Root);
        }
        else
        {
            Root = ModelLibrary.Instance(ModelLibrary.CarKit + "race.glb", CarScale);
            ApplyLivery(Root, Color);
            CollectWheels(Root);
        }
        Root.Name = driver.Id;
        parent.AddChild(Root);
        _contact = new CarContactFx(Root);
        _engine = EngineSound.Create(Root.GetParent(), driver.Id.Aggregate(17, (h, c) => h * 31 + c));
        // T-cam: on the F1 model, sitting on the car's own onboard-camera pod above the airbox (behind it the
        // pod filled the picture), so the driver's helmet shows just below and ahead; otherwise from the car's size.
        if (FindNode(Root, "Onboard Camera") is Node3D pod && ModelLibrary.ComputeAabb(pod, RelativeTo(pod, Root.GetParent() as Node ?? Root)) is { } podBox)
            OnboardEye = new Vector3(0, podBox.End.Y + 0.03f, podBox.End.Z + 0.01f);
        else if (ModelLibrary.ComputeAabb(Root, Root.Transform) is { } box)
            OnboardEye = new Vector3(0, box.Size.Y * 0.98f + 0.04f, -box.Size.Z * 0.1f);

        _rig = new WheelRig(_wheelRadius, 1.39f);
        foreach (var wheel in _wheels) _rig.Add(wheel, Root, IsFront(wheel));

        // On the ground, whatever the body does (see PlaceShadow); hidden with the car.
        _shadow = CarShadow.Create(CarShadow.F1, lit: true);
        _shadow.TopLevel = true;
        Root.AddChild(_shadow);
    }

    private readonly MeshInstance3D _shadow;
    private float _shadowRaised;
    private bool _shadowWinged = true;

    /// <summary>
    /// Lays the shadow on the road under the car, turned like it: with the real slope of the road there, without the
    /// body's eased pitch, a knock's roll or the lift of the jacks.
    /// </summary>
    private void PlaceShadow(Vector3 ground, double heading, float pitch, float bankGrade)
    {
        var basis = Basis.FromEuler(new Vector3(pitch, Root.Rotation.Y, 0));
        if (bankGrade != 0) basis = new Basis(basis.Z, Mathf.Atan(bankGrade * basis.X.Dot(TrackLayout.SideOf(heading)))) * basis;
        _shadow.GlobalTransform = new Transform3D(basis, ground);
        float raised = _wheelsOff ? 1 : Mathf.Clamp(_jacks / 0.05f, 0, 1);
        if (raised != _shadowRaised) CarShadow.SetRaised(_shadow, _shadowRaised = raised);
        if (_contact.HasWing != _shadowWinged) CarShadow.SetWinged(_shadow, _shadowWinged = _contact.HasWing);
    }

    private readonly List<Node3D> _wheels = new();
    private readonly WheelRig _rig;

    /// <summary>The regulation has DRS: the rear wing's flap opens while the car uses it.</summary>
    public bool Drs { get; set; }
    private readonly Node3D? _flap;
    private float _flapOpen;
    /// <summary>How far the flap turns when it opens (degrees): from its slope to almost flat.</summary>
    private const float FlapTravel = 33f;

    /// <summary>The flap of the rear wing the car wears (its own or its kit's), turning about its trailing edge.</summary>
    public static Node3D? MovableFlap(Node car) =>
        car.FindChildren("DRS Flap*", nameof(MeshInstance3D), true, false).OfType<Node3D>().FirstOrDefault(f => f.GetParent() is not Node3D { Visible: false });
    /// <summary>Sidewall stripe of the F1 tyres, coloured by the compound fitted (S red, M yellow, H white).</summary>
    private StandardMaterial3D? _tyreStripe;
    private TyreCompound? _shownCompound;
    private Vector3 _lastPosition;

    private static void ApplyLivery(Node node, Color color)
    {
        foreach (var child in node.GetChildren()) ApplyLivery(child, color);
        if (node is not MeshInstance3D mi || mi.Mesh == null || !mi.Name.ToString().StartsWith("body")) return;
        for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
        {
            if (mi.GetActiveMaterial(s) is not BaseMaterial3D original || original.AlbedoTexture == null) continue;
            var livery = new ShaderMaterial { Shader = LiveryShader };
            livery.SetShaderParameter("colormap", original.AlbedoTexture);
            livery.SetShaderParameter("team_color", color);
            mi.SetSurfaceOverrideMaterial(s, livery);
        }
    }

    /// <summary>
    /// The F1 model faces the same way as the Kenney car (what <see cref="TrackLayout.YawOf"/> expects),
    /// scaled to <see cref="F1Length"/> and repainted: main body in the team colour, the second colour a
    /// darker shade of it and the accent colour white. Materials are duplicated per car.
    /// </summary>
    /// <summary>Driver's helmet (Blender, tools/blender/make_circuit_props.py) sitting in the cockpit under the halo.</summary>
    public const string HelmetModel = "res://assets/props/driver_helmet.glb";
    /// <summary>Where the helmet sits in the F1 model's own frame (glTF units: the car is ~12 long, 1 m = 2.17).</summary>
    private static readonly Vector3 HelmetSeat = new(0, 1.78f, 1.3f);

    private static readonly Color[] HelmetColours =
    {
        new("#ffd400"), new("#ffffff"), new("#ff3b30"), new("#2f80ff"), new("#00d084"), new("#ff7a00"), new("#c86bff"), new("#111111"),
    };

    /// <summary>Each driver's helmet stripe colour (stable per driver).</summary>
    private static Color HelmetAccent(Driver driver)
    {
        uint h = 2166136261u;
        foreach (char c in driver.Id) h = (h ^ c) * 16777619u;
        return HelmetColours[h % (uint)HelmetColours.Length];
    }

    private static Node? FindNode(Node node, string prefix)
    {
        if (node.Name.ToString().StartsWith(prefix)) return node;
        foreach (var c in node.GetChildren()) if (FindNode(c, prefix) is { } f) return f;
        return null;
    }

    /// <summary>Transform from <paramref name="node"/>'s frame to <paramref name="ancestor"/>'s frame (ancestor excluded).</summary>
    private static Transform3D RelativeTo(Node node, Node ancestor)
    {
        var t = Transform3D.Identity;
        for (var n = node; n != null && n != ancestor; n = n.GetParent())
            if (n is Node3D n3) t = n3.Transform * t;
        return t;
    }

    private static readonly HashSet<string> LiveryMaterials = new() { "BaseColor", "2ndColor", "3rdColor" };

    private static void PaintLivery(Node node, Node model, CarLivery livery)
    {
        foreach (var child in node.GetChildren()) PaintLivery(child, model, livery);
        if (node is not MeshInstance3D mi || mi.Mesh == null) return;
        ShaderMaterial? mat = null;
        for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
        {
            if (mi.GetActiveMaterial(s) is not BaseMaterial3D original || !LiveryMaterials.Contains(original.ResourceName)) continue;
            mat ??= livery.Material(RelativeTo(mi, model));
            mi.SetSurfaceOverrideMaterial(s, mat);
        }
    }

    /// <summary>The team's car on its own, for the menu's showroom (no track, no audio).</summary>
    public static Node3D Showroom(Team team, Driver driver, IReadOnlyDictionary<CarPartType, int>? parts = null)
    {
        if (ResourceLoader.Exists(F1Model)) return BuildF1(team, driver, HelmetAccent(driver), out _, out _, parts);
        var root = ModelLibrary.Instance(ModelLibrary.CarKit + "race.glb", CarScale);
        ApplyLivery(root, new Color(team.Color));
        return root;
    }

    private static Node3D BuildF1(Team teamInfo, Driver driver, Color accent, out float wheelRadius, out StandardMaterial3D? tyreStripe, IReadOnlyDictionary<CarPartType, int>? parts = null)
    {
        var holder = ModelLibrary.Instance(F1Model, 1f);
        var model = (Node3D)holder.GetChild(0);
        if (ResourceLoader.Exists(HelmetModel))
        {
            var helmet = GD.Load<PackedScene>(HelmetModel).Instantiate<Node3D>();
            helmet.Name = "Helmet";
            helmet.Position = HelmetSeat;
            helmet.Scale = Vector3.One * 2.0f;
            model.AddChild(helmet);
        }
        var box = ModelLibrary.ComputeAabb(model, Transform3D.Identity) ?? new Aabb(Vector3.Zero, Vector3.One);
        float scale = F1Length / Mathf.Max(box.Size.Z, 0.01f);
        holder.Scale = Vector3.One * scale;
        // The model's nose already points the way the Kenney car does (+Z), which is what YawOf expects.
        wheelRadius = 0.9f * scale; // tyre mesh radius (0.9 after the model's own node scales)

        var livery = CarLivery.For(teamInfo) with { Number = CarDecals.Number(driver) };
        PaintLivery(model, model, livery);
        // The parts' development shows on the car (wings, gills, fins, ducts: CarKits).
        CarKits.Apply(holder, model, parts, livery);
        CarDecals.Apply(model, teamInfo, driver, livery, CarDecals.TeamLogo(teamInfo),
            CarDevelopment.VisualTier(parts?.GetValueOrDefault(CarPartType.RearWing) ?? 0));
        var team = livery.Main;
        var paint = new Dictionary<string, Color>
        {
            ["Bloody_Red"] = new Color("#ff3b30"),
            ["HelmetPaint"] = team,
            ["HelmetAccent"] = accent,
        };
        var made = new Dictionary<string, StandardMaterial3D>();
        Repaint(holder, paint, made);
        tyreStripe = made.GetValueOrDefault("Bloody_Red");
        // The bodywork, wings and wheels make the car's shadow: what is inside their outline needn't be drawn for it.
        foreach (var mi in holder.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
            if (((string)mi.Name).Contains("Floor") || ((string)mi.Name).Contains("Tub") || ((string)mi.Name).Contains("Helmet") || ((string)mi.Name).Contains("Decal"))
                mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        // The wheel covers are a single skin: cast from both sides, or the sun goes through them and the shadow is a ring.
        foreach (var tyre in holder.FindChildren("*_Tire", nameof(Node3D), true, false))
            foreach (var mi in tyre.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
                if (!((string)mi.Name).Contains("Stripe")) mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.DoubleSided;
        if (holder.FindChild("Helmet", true, false) is { } head)
            foreach (var mi in head.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>()) mi.VisibilityRangeEnd = 90;
        foreach (var mi in holder.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>()) MeshFlattener.Flatten(mi);
        return holder;
    }

    private static void Repaint(Node node, Dictionary<string, Color> paint, Dictionary<string, StandardMaterial3D> made)
    {
        foreach (var child in node.GetChildren()) Repaint(child, paint, made);
        if (node is not MeshInstance3D mi || mi.Mesh == null) return;
        for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
        {
            if (mi.GetActiveMaterial(s) is not BaseMaterial3D original) continue;
            string name = original.ResourceName;
            if (!paint.TryGetValue(name, out var color)) continue;
            if (!made.TryGetValue(name, out var mat))
            {
                mat = (StandardMaterial3D)original.Duplicate();
                mat.AlbedoColor = color;
                mat.Metallic = 0.1f;
                mat.Roughness = 0.45f;
                made[name] = mat;
            }
            mi.SetSurfaceOverrideMaterial(s, mat);
        }
    }

    private static bool IsFront(Node wheel) => ((string)wheel.Name).StartsWith("F") || ((string)wheel.Name).Contains("front");

    private void CollectF1Wheels(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is Node3D n3 && n3 is not MeshInstance3D && n3.Name.ToString().EndsWith("_Tire")) _wheels.Add(n3);
            CollectF1Wheels(child);
        }
    }

    private void CollectWheels(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is Node3D n3 && n3.Name.ToString().StartsWith("wheel")) _wheels.Add(n3);
            CollectWheels(child);
        }
    }

    /// <summary>Lap fraction of the team's box in the pit lane (see <see cref="PitCrews"/>).</summary>
    public double? BoxProgress { get; set; }
    /// <summary>From how far (m) a car turns into its box.</summary>
    private const float BoxApproach = 4.2f;
    private float _jacks;
    private bool _wheelsOff;

    /// <summary>The crew at work: how high the car is on the jacks, and whether its wheels are off (the crew has them).</summary>
    public void SetPitService(float lift, bool wheelsOff)
    {
        _jacks = lift;
        if (_wheelsOff == wheelsOff) return;
        _wheelsOff = wheelsOff;
        foreach (var w in _wheels) w.Visible = !wheelsOff;
    }

    public static Color CompoundColor(TyreCompound compound) => compound switch
    {
        TyreCompound.Soft => new Color("#ff3b30"),
        TyreCompound.Medium => new Color("#ffd400"),
        TyreCompound.Hard => new Color("#f2f2f2"),
        TyreCompound.Intermediate => new Color("#3cc13b"),
        _ => new Color("#3d8bff"),
    };

    /// <param name="Transform">In the car's frame, at the car's size.</param>
    /// <param name="Stripe">The sidewall stripe (coloured by compound).</param>
    public sealed record WheelPart(Mesh Mesh, Transform3D Transform, bool Stripe);
    /// <summary>One of the F1 model's wheels on its own, for the pit crews.</summary>
    public sealed record WheelModel(string Name, Vector3 Hub, float Radius, IReadOnlyList<WheelPart> Parts);

    /// <summary>The four wheels of the F1 model (none without it).</summary>
    public static IReadOnlyList<WheelModel> WheelModels()
    {
        var wheels = new List<WheelModel>();
        if (!ResourceLoader.Exists(F1Model)) return wheels;
        var holder = ModelLibrary.Instance(F1Model, 1f);
        var model = (Node3D)holder.GetChild(0);
        var box = ModelLibrary.ComputeAabb(model, Transform3D.Identity) ?? new Aabb(Vector3.Zero, Vector3.One);
        float scale = F1Length / Mathf.Max(box.Size.Z, 0.01f);
        var size = new Transform3D(Basis.Identity.Scaled(Vector3.One * scale), Vector3.Zero);
        void Walk(Node node)
        {
            foreach (var child in node.GetChildren())
            {
                if (child is Node3D n3 && n3 is not MeshInstance3D && n3.Name.ToString().EndsWith("_Tire"))
                    wheels.Add(new WheelModel(n3.Name, (size * RelativeTo(n3, holder)).Origin, 0.9f * scale,
                        n3.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>()
                            .Select(mi => new WheelPart(mi.Mesh, size * RelativeTo(mi, holder), mi.Mesh.SurfaceGetMaterial(0)?.ResourceName == "Bloody_Red")).ToList()));
                else Walk(child);
            }
        }
        Walk(holder);
        holder.Free();
        return wheels;
    }

    /// <summary>The marshals have taken the car away (after an accident): no longer drawn.</summary>
    public bool Removed { get; set; }

    /// <summary>How far the marshals have pushed the stopped car (m): along the track and sideways.</summary>
    public Vector2 Pushed { get; set; }

    /// <summary>Where the car is on screen: lap fraction (without the push) and metres from the centre line.</summary>
    public double Progress { get; private set; }
    public float Lateral => _lateral;

    public string CarId { get; }
    public Driver Driver { get; }
    public Team Team { get; }
    public Color Color { get; }
    public Node3D Root { get; }

    /// <summary>Onboard camera position in the car's frame (metres, unscaled): above and just behind the driver's helmet.</summary>
    public Vector3 OnboardEye { get; private set; } = new(0, 0.75f, -0.25f);
    public Vector3 Position => Root.Position;
    public double Heading { get; private set; }

    /// <summary>
    /// Monotone cubic (Hermite) interpolation between <paramref name="p1"/> and <paramref name="p2"/>, with
    /// tangents from the neighbours (Catmull-Rom) limited so the curve never overshoots (Fritsch-Carlson).
    /// Returns the value and its derivative per tick.
    /// </summary>
    private static (double Value, double Slope) Smooth(double p0, double p1, double p2, double p3, double t)
    {
        double d = p2 - p1;
        double m1 = (p2 - p0) * 0.5, m2 = (p3 - p1) * 0.5;
        if (Math.Abs(d) < 1e-12) m1 = m2 = 0;
        else
        {
            if (Math.Sign(m1) != Math.Sign(d)) m1 = 0;
            if (Math.Sign(m2) != Math.Sign(d)) m2 = 0;
            double limit = 3 * Math.Abs(d);
            m1 = Math.Clamp(m1, -limit, limit);
            m2 = Math.Clamp(m2, -limit, limit);
        }
        double t2 = t * t, t3 = t2 * t;
        double value = (2 * t3 - 3 * t2 + 1) * p1 + (t3 - 2 * t2 + t) * m1 + (-2 * t3 + 3 * t2) * p2 + (t3 - t2) * m2;
        double slope = (6 * t2 - 6 * t) * p1 + (3 * t2 - 4 * t + 1) * m1 + (-6 * t2 + 6 * t) * p2 + (3 * t2 - 2 * t) * m2;
        return (value, slope);
    }

    /// <param name="before">This car one snapshot before <paramref name="prev"/> (for the curve's tangent).</param>
    /// <param name="prev">The snapshot the view is moving away from.</param>
    /// <param name="curr">The snapshot the view is moving towards (status, pit, finish come from it).</param>
    /// <param name="after">The newest snapshot (for the curve's tangent).</param>
    /// <param name="alpha">0..1 between <paramref name="prev"/> and <paramref name="curr"/>.</param>
    public void Update(RaceCarState before, RaceCarState prev, RaceCarState curr, RaceCarState after, float alpha, double frameSimSeconds, float delta)
    {
        if (_tyreStripe != null && _shownCompound != curr.TyreCompound)
        {
            _shownCompound = curr.TyreCompound;
            _tyreStripe.AlbedoColor = CompoundColor(curr.TyreCompound);
        }
        // Practice / qualifying: a car in its garage is not on the circuit; a recovered wreck is gone.
        Root.Visible = !curr.InGarage && !Removed;
        if (curr.InGarage || Removed)
        {
            _engine?.Stop();
            // Keep the (hidden) car at its pit box, so a camera following it looks at the pits, not at the map origin.
            if (curr.InGarage)
            {
                double box = BoxProgress ?? _layout.Def.PitLane.CenterProgress;
                var (garagePos, garageHeading, _) = _layout.Pose(box, _layout.PitLateral(box), Lift);
                Root.Position = garagePos;
                Heading = garageHeading;
            }
            return;
        }
        var (distance, distanceSlope) = Smooth(RaceMath.RaceDistance(before), RaceMath.RaceDistance(prev), RaceMath.RaceDistance(curr), RaceMath.RaceDistance(after), alpha);
        if (curr.Status == CarStatus.Finished)
        {
            _coolDownDistance += CoolDownLapsPerSimSecond * frameSimSeconds;
            distance = RaceMath.RaceDistance(curr) + _coolDownDistance;
        }
        Progress = RaceMath.WrapProgress(distance);
        double progress = RaceMath.WrapProgress(distance + Pushed.X / _layout.LapLength);

        // Lane from the simulation (track units -> metres), interpolated like the position.
        var (latValue, _) = Smooth(before.Lateral, prev.Lateral, curr.Lateral, after.Lateral, alpha);
        float simLateral = (float)latValue * TrackLayout.Scale;
        float target = simLateral;
        float rate = 0; // 0 = follow the simulation exactly
        if (curr.PitLane)
        {
            target = _layout.PitLateral(progress);
            if (BoxProgress is { } own)
            {
                // Along the fast lane, then across into its own box and out again.
                double ahead = RaceMath.ForwardProgressDistance(progress, own);
                float away = (float)(Math.Min(ahead, 1 - ahead) * _layout.LapLength);
                float into = 1 - Mathf.SmoothStep(0.15f, BoxApproach, away);
                target += _layout.PitSign * _layout.PitBlend(progress) * Mathf.Lerp(PitCrews.FastLaneShift, PitCrews.BoxShift, into);
            }
            rate = 10f;
        }
        else if (curr.OffTrack)
        {
            // Into the run-off of the corner the car is in; elsewhere off the road on the outside of the bend,
            // stopped against the barrier.
            var zone = _layout.Def.EscapeZones.FirstOrDefault(z => RaceMath.ProgressInRange(progress, z.EntryProgress - 0.01, z.ExitProgress + 0.01));
            target = zone != null
                ? _layout.EscapeSign(zone) * (_layout.HalfWidth + TrackLayout.KerbWidth + 2.2f)
                : _layout.OutsideSign(progress) * (_layout.HalfWidth + TrackLayout.KerbWidth + 0.6f);
            target += Pushed.Y;
            rate = 2.2f;
        }

        // Forward velocity in metres per real second, from the smooth curve.
        float tick = (float)RaceEngine.TickIntervalSeconds;
        float forwardVelocity = (float)(distanceSlope / tick) * _layout.LapLength;

        float lateralBefore = _lateral;
        if (!_placed)
        {
            _lateral = target;
            _lateralVelocity = 0;
            _lateralTarget = null;
            _placed = true;
        }
        else if (rate > 0)
        {
            // View-only pit / gravel moves.
            _lateral = Mathf.MoveToward(_lateral, target, rate * delta);
            _lateralVelocity = delta > 0 ? (_lateral - lateralBefore) / delta : 0;
            _lateralTarget = null;
        }
        else
        {
            // Track the simulation's lane through a critically damped spring: lane changes start and stop
            // with an S-curve instead of the simulation's constant-rate steps. The damping works against the
            // lane's own sideways speed, not against standing still: otherwise the car runs ~0.14 s behind the
            // racing line (a couple of metres of road) and misses both the apex and the edge on the way out.
            const float omega = 14f;
            float from = _lateralTarget ?? target;
            float sideLimit = 0.35f * Mathf.Max(forwardVelocity, 0f); // a jump of lane is not a real speed
            float targetVelocity = delta > 0 ? Mathf.Clamp((target - from) / delta, -sideLimit, sideLimit) : 0;
            _lateralTarget = target;
            float remaining = delta;
            while (remaining > 1e-5f)
            {
                float h = Mathf.Min(remaining, 1f / 120f);
                float accel = omega * omega * (target - targetVelocity * remaining - _lateral) + 2 * omega * (targetVelocity - _lateralVelocity);
                _lateralVelocity += accel * h;
                _lateral += _lateralVelocity * h;
                remaining -= h;
            }
        }

        float lateralVelocity = _lateralVelocity;

        var (pos, heading, pitch) = _layout.Pose(progress, _lateral, Lift);
        Heading = heading;
        // Point the car where it is actually going (track direction + sideways drift), eased so it never snaps.
        float offsetBefore = _yawOffset;
        float drift = Mathf.Clamp(Mathf.Atan2(-lateralVelocity, Mathf.Max(forwardVelocity, 2f)), -0.35f, 0.35f);
        _yawOffset = Mathf.Lerp(_yawOffset, drift, 1f - Mathf.Exp(-delta * 12f));
        // Eased: the elevation samples are coarse, a quick follow made the car (and the onboard view) bob.
        _pitch = Mathf.Lerp(_pitch, pitch, 1f - Mathf.Exp(-delta * 3f));
        float travelled = _placed && delta > 0 ? new Vector2(pos.X - _lastPosition.X, pos.Z - _lastPosition.Z).Length() : 0;
        _lastPosition = pos;

        Root.Position = pos + Vector3.Up * _jacks;
        _contact.Update(curr, TrackLayout.SideOf(heading), new Vector3((float)Math.Cos(heading), 0, (float)Math.Sin(heading)), forwardVelocity, frameSimSeconds, delta);
        Root.Rotation = new Vector3(_pitch, TrackLayout.YawOf(heading) + _yawOffset + _contact.Yaw, _contact.Roll);
        // The wheels: rolling with the distance covered this frame, steered along the path the car takes (the road's bend
        // plus its own across it). Paused, they stay as they are.
        if (frameSimSeconds > 0 && travelled < 5f)
        {
            bool rolling = travelled > 0.3f * delta;
            float across = travelled > 0.01f ? Mathf.Clamp(Mathf.AngleDifference(offsetBefore, _yawOffset) / travelled, -0.25f, 0.25f) : 0;
            _rig.Update(travelled, rolling ? WheelRig.Bend(_layout, progress) + across : 0, rolling ? _contact.Yaw : 0, curr.Mistake == MistakeKind.LockUp, delta);
        }
        // On banking, roll the car with the road surface.
        float bankGrade = _layout.BankGradientAt(progress, _lateral);
        PlaceShadow(pos, heading, pitch, bankGrade);
        if (bankGrade != 0)
        {
            var b = Root.Basis;
            float across = b.X.Normalized().Dot(TrackLayout.SideOf(heading));
            Root.Basis = new Basis(b.Z.Normalized(), Mathf.Atan(bankGrade * across)) * b;
        }
        UpdateTyreEffects(curr.Mistake, travelled);
        if (_flap != null && (_flapOpen > 0 || Drs && curr.OvertakeActive))
        {
            _flapOpen = Mathf.MoveToward(_flapOpen, Drs && curr.OvertakeActive ? 1 : 0, delta * 6);
            _flap.Rotation = new Vector3(-Mathf.DegToRad(FlapTravel) * _flapOpen, 0, 0);
        }

        // For the onboard camera: speed, how far up the kerb the car is, and whether it is in trouble.
        SpeedKmh = (float)curr.Speed;
        float kerbStart = _layout.HalfWidth + 0.15f;
        Kerb = Mathf.Clamp((Mathf.Abs(_lateral) - kerbStart) / TrackLayout.KerbWidth, 0f, 1.5f);
        Mistake = curr.Mistake;
        UpdateSound(curr, frameSimSeconds > 0, delta);
    }

    /// <summary>Speed from the simulation (km/h), for camera effects.</summary>
    public float SpeedKmh { get; private set; }
    /// <summary>0 on the asphalt, 1 across the kerb, more beyond it (grass).</summary>
    public float Kerb { get; private set; }
    public MistakeKind Mistake { get; private set; }

    // ---------- Sound ----------

    private readonly EngineSound? _engine;
    private AudioStreamPlayer3D? _squeal;
    private MistakeKind _lastMistake;

    /// <summary>Louder for the car being followed.</summary>
    public bool Followed { get; set; }

    private void UpdateSound(RaceCarState curr, bool running, float delta)
    {
        if (_engine == null) return;
        bool onTrack = Root.Visible && running && curr.Status != CarStatus.Retired && !curr.Retired;
        if (!onTrack)
        {
            _engine.Stop();
            return;
        }
        _engine.Update(Root.GlobalPosition, (float)curr.Speed, Followed, delta);

        // Lock-up squeal.
        if (curr.Mistake == MistakeKind.LockUp && _lastMistake != MistakeKind.LockUp && GameAudio.Load("lockup") is { } squeal)
        {
            if (_squeal == null)
            {
                _squeal = new AudioStreamPlayer3D { Name = "Squeal", Stream = squeal, UnitSize = 3f, MaxDistance = 60f, VolumeDb = -4 };
                Root.GetParent().AddChild(_squeal);
            }
            _squeal.GlobalPosition = Root.GlobalPosition;
            _squeal.Play();
        }
        else if (_squeal != null && _squeal.Playing) _squeal.GlobalPosition = Root.GlobalPosition;
        _lastMistake = curr.Mistake;
    }

    // ---------- Lock-up smoke and skid marks ----------

    private CpuParticles3D? _smoke;
    private readonly Dictionary<Node3D, Vector3> _markFrom = new();

    /// <summary>
    /// While the car makes a mistake (BattleModel): a lock-up smokes the front tyres and lays two black
    /// lines; running wide or off the track leaves fainter marks from all four tyres (and dust off the road).
    /// </summary>
    private void UpdateTyreEffects(MistakeKind mistake, float travelled)
    {
        if (_wheels.Count < 4) return;
        bool lockUp = mistake == MistakeKind.LockUp;
        bool sliding = mistake is MistakeKind.RunWide or MistakeKind.OffTrack or MistakeKind.Spin;
        bool moving = travelled > 0.0005f && travelled < 5f;

        // Smoke from the front axle (dust when off the track).
        if ((lockUp || mistake is MistakeKind.OffTrack or MistakeKind.Spin) && moving)
        {
            _smoke ??= CreateSmoke();
            var front = _wheels.Where(w => w.Name.ToString().StartsWith("F")).ToList();
            var at = front.Count > 0 ? front.Aggregate(Vector3.Zero, (a, w) => a + w.GlobalPosition) / front.Count : Root.GlobalPosition;
            _smoke.GlobalPosition = at - Vector3.Up * _wheelRadius * 0.6f;
            _smoke.Color = lockUp || mistake == MistakeKind.Spin ? new Color(0.92f, 0.92f, 0.92f) : new Color(0.62f, 0.55f, 0.42f);
            _smoke.Emitting = true;
        }
        else if (_smoke != null) _smoke.Emitting = false;

        // Rubber on the road.
        var marks = SkidMarks.Active;
        if (marks == null || !(lockUp || sliding) || !moving)
        {
            _markFrom.Clear();
            return;
        }
        float width = _wheelRadius * 0.75f;
        foreach (var wheel in _wheels)
        {
            bool front = wheel.Name.ToString().StartsWith("F");
            if (lockUp && !front) continue;
            var contact = wheel.GlobalPosition - Vector3.Up * _wheelRadius;
            if (_markFrom.TryGetValue(wheel, out var from))
            {
                if (from.DistanceTo(contact) < 0.12f) continue;
                marks.Add(from, contact, width, lockUp ? 0.85f : 0.45f);
            }
            _markFrom[wheel] = contact;
        }
    }

    private CpuParticles3D CreateSmoke()
    {
        var puff = new SphereMesh { Radius = 0.5f, Height = 1f, RadialSegments = 6, Rings = 3 };
        puff.Material = new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            VertexColorUseAsAlbedo = true,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = Colors.White,
        };
        var ramp = new Gradient();
        ramp.SetColor(0, new Color(1, 1, 1, 0.75f));
        ramp.SetColor(1, new Color(1, 1, 1, 0));
        var grow = new Curve();
        grow.AddPoint(new Vector2(0, 0.25f));
        grow.AddPoint(new Vector2(1, 1f));
        var smoke = new CpuParticles3D
        {
            Name = "TyreSmoke",
            Mesh = puff,
            Amount = 70,
            Lifetime = 1.6,
            LocalCoords = false,
            Emitting = false,
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Box,
            EmissionBoxExtents = new Vector3(0.25f, 0.02f, 0.05f),
            Direction = Vector3.Up,
            Spread = 60,
            Gravity = new Vector3(0, 0.35f, 0),
            InitialVelocityMin = 0.15f,
            InitialVelocityMax = 0.45f,
            DampingMin = 0.6f,
            DampingMax = 1.2f,
            ScaleAmountMin = 0.35f,
            ScaleAmountMax = 0.6f,
            ScaleAmountCurve = grow,
            ColorRamp = ramp,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        (Root.GetParent() ?? Root).AddChild(smoke);
        return smoke;
    }
}
