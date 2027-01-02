using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// What a contact with another car looks like (the simulation decides it: <see cref="IncidentModel"/>): sparks and
/// a jolt when wheels rub; in the harder ones also bits of carbon fibre and smoke, the car going round if it spins,
/// and a front wing hanging askew or gone until the pits fit a new nose. One per car, made on its first contact.
/// </summary>
public sealed class CarContactFx
{
    /// <summary>Damage from which the front wing hangs askew, and from which it has gone.</summary>
    private const double WingAskew = 0.1, WingGone = 0.25;
    private const float SpinTurn = 0.75f;

    private readonly Node3D _car;
    private readonly Node3D? _wing;
    private CpuParticles3D? _sparks, _debris, _smoke;
    private AudioStreamPlayer3D? _hit;
    private int _seen = -1;
    private float _jolt, _joltAge = 10;
    private float _spinAge = -1, _spinSide = 1;
    private MistakeKind _mistake;
    private int _wingState;
    /// <summary>The front wing is still on (askew or not).</summary>
    public bool HasWing => _wingState < 2;

    public CarContactFx(Node3D car)
    {
        _car = car;
        _wing = Find(car, "KitFrontWing") ?? Find(car, "Front Wing Base");
    }

    /// <summary>Turn to add to the car's heading (radians): the jolt of a hit, or a whole spin.</summary>
    public float Yaw { get; private set; }
    /// <summary>Lean to add to the car (radians).</summary>
    public float Roll { get; private set; }
    /// <summary>How hard the car was hit since this was last read (0 = not hit), for the camera.</summary>
    public float TakeImpact()
    {
        float i = _impact;
        _impact = 0;
        return i;
    }
    private float _impact;

    /// <param name="side">World direction of +lateral at the car.</param>
    /// <param name="forward">World direction the car is moving in.</param>
    /// <param name="speed">Metres per real second, on screen.</param>
    public void Update(RaceCarState car, Vector3 side, Vector3 forward, float speed, double simSeconds, float delta)
    {
        // A new contact. (Not one the session was simulated past, nor one from before we were watching.)
        if (_seen >= 0 && car.Contacts > _seen && car.Contacts - _seen <= 2 && simSeconds > 0) Hit(car, side, forward, speed);
        _seen = car.Contacts;

        if (car.Mistake == MistakeKind.Spin && _mistake != MistakeKind.Spin)
        {
            _spinAge = 0;
            _spinSide = car.ContactForce >= 0 ? 1 : -1;
        }
        _mistake = car.Mistake;

        float yaw = 0;
        if (_spinAge >= 0)
        {
            // Round once: quick at first, easing as it comes back to face the right way.
            _spinAge += (float)simSeconds;
            float t = _spinAge / ((float)BattleModel.Effect(MistakeKind.Spin).Seconds * SpinTurn);
            if (t >= 1 || car.Retired) _spinAge = -1;
            else yaw = _spinSide * Mathf.Tau * (1 - Mathf.Pow(1 - t, 2.2f));
        }
        if (_joltAge < 1.2f)
        {
            _joltAge += delta;
            float wobble = _jolt * Mathf.Exp(-_joltAge * 5f);
            yaw += wobble * Mathf.Sin(_joltAge * 16f);
            Roll = wobble * 0.35f * Mathf.Cos(_joltAge * 20f);
        }
        else Roll = 0;
        Yaw = yaw;
        ShowWing(car.Damage);
    }

    private void Hit(RaceCarState car, Vector3 side, Vector3 forward, float speed)
    {
        float force = Mathf.Clamp((float)System.Math.Abs(car.ContactForce), 0.2f, 1f);
        float from = car.ContactForce >= 0 ? 1 : -1;
        bool hard = force > 0.4f;
        _impact = force;
        _jolt = -from * (0.06f + 0.22f * force);
        _joltAge = 0;

        // Where the wheels meet: beside the car, low down. The bits fly on with the cars and out behind them.
        var at = _car.GlobalPosition + side * from * 0.5f + Vector3.Up * 0.12f;
        Burst(_sparks ??= Sparks(), at, forward, speed * 0.75f);
        if (hard)
        {
            Burst(_debris ??= Debris(), at, forward, speed * 0.6f);
            Burst(_smoke ??= Smoke(), at, forward, speed * 0.35f);
        }
        if (GameAudio.Load("impact") is { } sound)
        {
            if (_hit == null)
            {
                _hit = new AudioStreamPlayer3D { Name = "Impact", Stream = sound, UnitSize = 4f, MaxDistance = 80f };
                _car.GetParent().AddChild(_hit);
            }
            _hit.GlobalPosition = at;
            _hit.VolumeDb = -14 + 14 * force;
            _hit.PitchScale = hard ? 0.9f : 1.25f;
            _hit.Play();
        }
    }

    private static void Burst(CpuParticles3D p, Vector3 at, Vector3 forward, float speed)
    {
        p.GlobalPosition = at;
        p.Direction = (forward + Vector3.Up * 0.25f).Normalized();
        p.InitialVelocityMin = speed * 0.5f;
        p.InitialVelocityMax = speed + 1.5f;
        p.Restart();
        p.Emitting = true;
    }

    private void ShowWing(double damage)
    {
        int state = damage >= WingGone ? 2 : damage >= WingAskew ? 1 : 0;
        if (_wing == null || state == _wingState) return;
        _wingState = state;
        _wing.Visible = state < 2;
        _wing.Rotation = new Vector3(0, 0, state == 1 ? Mathf.DegToRad(5) : 0);
    }

    // ---------------------------------------------------------------- particles

    private CpuParticles3D Particles(string name, Mesh mesh, int amount, double lifetime, float spread, float gravity)
    {
        var p = new CpuParticles3D
        {
            Name = name, Mesh = mesh, Amount = amount, Lifetime = lifetime, OneShot = true, Explosiveness = 0.95f, Emitting = false,
            LocalCoords = false, Spread = spread, Gravity = new Vector3(0, gravity, 0),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _car.GetParent().AddChild(p);
        return p;
    }

    private static Gradient Fade(Color from, Color to)
    {
        var g = new Gradient();
        g.SetColor(0, from);
        g.SetColor(1, to);
        return g;
    }

    private CpuParticles3D Sparks()
    {
        var mesh = new BoxMesh { Size = new Vector3(0.018f, 0.16f, 0.018f) };
        mesh.Material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, AlbedoColor = Colors.White,
        };
        var p = Particles("ContactSparks", mesh, 36, 0.45, 32, -7);
        // Streaks along the way they fly.
        p.ParticleFlagAlignY = true;
        p.ScaleAmountMin = 0.5f;
        p.ScaleAmountMax = 1.3f;
        p.ColorRamp = Fade(new Color(1f, 0.93f, 0.6f), new Color(1f, 0.4f, 0.05f, 0));
        return p;
    }

    private CpuParticles3D Debris()
    {
        var mesh = new BoxMesh { Size = new Vector3(0.10f, 0.015f, 0.06f) };
        mesh.Material = new StandardMaterial3D { AlbedoColor = new Color("#17191d"), Roughness = 0.6f };
        var p = Particles("ContactDebris", mesh, 16, 1.1, 48, -6);
        p.AngleMin = -180;
        p.AngleMax = 180;
        p.AngularVelocityMin = -500;
        p.AngularVelocityMax = 500;
        p.ScaleAmountMin = 0.5f;
        p.ScaleAmountMax = 1.5f;
        return p;
    }

    private CpuParticles3D Smoke()
    {
        var puff = new SphereMesh { Radius = 0.4f, Height = 0.8f, RadialSegments = 6, Rings = 3 };
        puff.Material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, AlbedoColor = Colors.White,
        };
        var p = Particles("ContactSmoke", puff, 14, 0.9, 40, 0.4f);
        p.DampingMin = 2;
        p.DampingMax = 4;
        p.ScaleAmountMin = 0.4f;
        p.ScaleAmountMax = 0.9f;
        p.ColorRamp = Fade(new Color(0.85f, 0.85f, 0.87f, 0.55f), new Color(0.85f, 0.85f, 0.87f, 0));
        return p;
    }

    private static Node3D? Find(Node node, string name)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is Node3D n && n.Name == name) return n;
            if (Find(child, name) is { } found) return found;
        }
        return null;
    }
}
