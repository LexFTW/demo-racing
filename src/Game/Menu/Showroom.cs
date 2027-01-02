using DemoRacing.Domain;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// The team's car turning slowly on a turntable in a light studio, as the background of the Paddock
/// (F1's My Team hub): own 3D world in a SubViewport, the team colour on the back wall's stripes.
/// </summary>
public partial class Showroom : SubViewportContainer
{
    private readonly Node3D _turntable = new();
    private readonly bool _spin;

    /// <summary>The studio camera (the garage projects its part markers through it).</summary>
    public Camera3D Camera { get; }
    /// <summary>The car on the turntable.</summary>
    public Node3D Car { get; }
    /// <summary>Turntable angle in degrees (the garage turns it by dragging).</summary>
    public float Yaw { get => _turntable.RotationDegrees.Y; set => _turntable.RotationDegrees = new Vector3(0, value, 0); }

    /// <param name="garage">Still car framed in the middle-left (the car screen), instead of turning slowly behind the Paddock.</param>
    public Showroom(Team team, Driver driver, bool garage = false, System.Collections.Generic.IReadOnlyDictionary<CarPartType, int>? parts = null)
    {
        _spin = !garage;
        Stretch = true;
        MouseFilter = MouseFilterEnum.Ignore;
        var vp = new SubViewport { OwnWorld3D = true, Msaa3D = Viewport.Msaa.Msaa2X, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        AddChild(vp);
        var world = new Node3D();
        vp.AddChild(world);
        var teamColor = new Color(team.Color);

        world.AddChild(new WorldEnvironment
        {
            Environment = new Environment
            {
                BackgroundMode = Environment.BGMode.Color,
                BackgroundColor = new Color(0.78f, 0.79f, 0.82f),
                AmbientLightSource = Environment.AmbientSource.Color,
                AmbientLightColor = new Color(0.92f, 0.94f, 1f),
                AmbientLightEnergy = 0.55f,
                TonemapMode = Environment.ToneMapper.Filmic,
                SsaoEnabled = false,
            },
        });

        static StandardMaterial3D Mat(Color c, float rough, float metal = 0, float emission = 0) => new()
        {
            AlbedoColor = c, Roughness = rough, Metallic = metal,
            EmissionEnabled = emission > 0, Emission = c, EmissionEnergyMultiplier = emission,
        };
        void Mesh(Mesh mesh, Material mat, Vector3 pos, Vector3? rot = null, Node3D? parent = null) =>
            (parent ?? world).AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Position = pos, RotationDegrees = rot ?? Vector3.Zero });

        // Studio: a glossy floor, the back wall with the team's stripes, side panels.
        Mesh(new PlaneMesh { Size = new Vector2(40, 40) }, Mat(new Color(0.66f, 0.67f, 0.7f), 0.22f, 0.15f), Vector3.Zero);
        Mesh(new BoxMesh { Size = new Vector3(18, 8, 0.2f) }, Mat(new Color(0.9f, 0.9f, 0.92f), 0.6f), new Vector3(0, 4, -5.5f));
        for (int i = 0; i < 3; i++)
            Mesh(new BoxMesh { Size = new Vector3(0.35f - i * 0.08f, 9, 0.05f) }, Mat(teamColor, 0.5f, 0, 0.25f),
                new Vector3(2.6f + i * 0.7f, 3.5f, -5.35f), new Vector3(0, 0, -28));
        Mesh(new BoxMesh { Size = new Vector3(0.2f, 8, 14) }, Mat(new Color(0.84f, 0.85f, 0.88f), 0.6f), new Vector3(-7.5f, 4, 0));

        // The turntable: a dark disc with a lit ring in the team colour.
        Mesh(new CylinderMesh { TopRadius = 1.75f, BottomRadius = 1.75f, Height = 0.05f, RadialSegments = 64 }, Mat(new Color(0.32f, 0.33f, 0.36f), 0.2f, 0.4f), new Vector3(0, 0.025f, 0));
        Mesh(new TorusMesh { InnerRadius = 1.74f, OuterRadius = 1.78f, Rings = 64 }, Mat(teamColor, 0.4f, 0, 0.9f), new Vector3(0, 0.05f, 0));
        world.AddChild(_turntable);
        _turntable.Position = new Vector3(0, 0.05f, 0);
        var car = CarView.Showroom(team, driver, parts);
        _turntable.AddChild(car);
        // (Beside the car, not in it: the garage and the cloth measure the car by what it holds.)
        _turntable.AddChild(CarShadow.Create(CarShadow.F1));
        Car = car;
        _turntable.RotationDegrees = new Vector3(0, garage ? 108 : 35, 0);

        world.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-58, 30, 0), LightEnergy = 1.25f, ShadowEnabled = true, ShadowBlur = 2.5f });
        world.AddChild(new OmniLight3D { Position = new Vector3(-3, 3.5f, 3), OmniRange = 12, LightEnergy = 1.1f, LightColor = new Color(0.95f, 0.97f, 1f) });
        world.AddChild(new OmniLight3D { Position = new Vector3(3.5f, 2.5f, -2), OmniRange = 10, LightEnergy = 0.7f, LightColor = teamColor.Lerp(Colors.White, 0.6f) });

        var cam = new Camera3D { Fov = 31, Current = true };
        world.AddChild(cam);
        Camera = cam;
        if (garage)
        {
            // Close, a little from above, the car left of centre (the sheet takes the right).
            cam.Fov = 34;
            cam.LookAtFromPosition(new Vector3(1.75f, 1.45f, 2.3f), new Vector3(0, 0.25f, 0), Vector3.Up);
            cam.HOffset = 0.38f;
            cam.VOffset = -0.05f;
        }
        else cam.LookAtFromPosition(new Vector3(2.35f, 1.0f, 2.6f), new Vector3(-0.55f, 0.28f, 0), Vector3.Up);
    }

    /// <summary>Frames the whole car in the middle, however narrow the picture is.</summary>
    public void Centre()
    {
        Camera.KeepAspect = Camera3D.KeepAspectEnum.Width;
        Camera.Fov = 48;
        Camera.LookAtFromPosition(new Vector3(2.35f, 1.35f, 2.6f), new Vector3(0, 0.4f, 0), Vector3.Up);
    }

    private CarCover? _cover;
    private ulong _coverOff;

    /// <summary>What the cloth hides: out of sight until it moves, so nothing shows through.</summary>
    private readonly System.Collections.Generic.List<Node3D> _under = new();

    /// <summary>Covers the car (<paramref name="key"/>: which one) with a cloth in <paramref name="tint"/>; from <paramref name="offAt"/> (engine ms; null = never) it is pulled off.</summary>
    public void Cover(string key, Color tint, ulong? offAt)
    {
        _cover = new CarCover(Car, key, tint);
        _coverOff = offAt ?? ulong.MaxValue;
        foreach (var n in Car.GetChildren())
            if (n is Node3D { Visible: true } part) { _under.Add(part); part.Visible = false; }
        Car.AddChild(_cover);
    }

    public override void _Process(double delta)
    {
        if (_cover != null)
        {
            ulong now = Time.GetTicksMsec();
            float t = now <= _coverOff ? 0 : Mathf.Min(1, (now - _coverOff) / 1900f);
            _cover.Pull = t * t * (3 - 2 * t);
            if (t > 0 && _under.Count > 0)
            {
                foreach (var part in _under) part.Visible = true;
                _under.Clear();
            }
            if (t >= 1) { _cover.QueueFree(); _cover = null; }
        }
        if (_spin) _turntable.RotateY((float)delta * 0.22f);
    }
}
