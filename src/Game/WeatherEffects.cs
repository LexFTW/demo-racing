using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// What the weather looks like: rain streaks falling around the camera (as many as the rain is heavy),
/// a greyer, dimmer sky and light under cloud, and a duller, darker image while the track is wet.
/// Values ease towards the simulation's so showers roll in rather than switch on.
/// </summary>
public partial class WeatherEffects : Node3D
{
    private GpuParticles3D _rain = null!;
    private Godot.Environment? _env;
    private DirectionalLight3D? _sun;
    private ProceduralSkyMaterial? _sky;
    private float _baseSun, _baseAmbient, _baseFogEnergy;
    private Color _baseTop, _baseHorizon, _baseFogColor;
    private float _rainNow, _cloudNow, _wetNow, _lightsNow;
    private StandardMaterial3D? _lamps;

    /// <summary>How much the track itself shines: full at night, coming up through the sunset-to-night cycle.</summary>
    public float TrackGlow => _timeOfDay switch
    {
        Domain.Track.TimeOfDay.Night => 1f,
        Domain.Track.TimeOfDay.Twilight => Mathf.SmoothStep(DayCycle.Sunset, 0.8f, Mathf.Max(0, _phase)),
        _ => 0f,
    };

    /// <summary>How far the floodlights are up (0..1).</summary>
    public float LightsLevel => Mathf.Max(0, _lightsNow);
    /// <summary>How strongly their pools show: plain at night, softer at dusk or under a grey day sky.</summary>
    public float PoolStrength => _timeOfDay switch
    {
        Domain.Track.TimeOfDay.Night => 1.0f,
        Domain.Track.TimeOfDay.Evening => 0.35f,
        Domain.Track.TimeOfDay.Twilight => Mathf.Lerp(0.35f, 1.0f, Mathf.Max(0, _phase)),
        _ => 0.32f,
    };
    private float _phase;

    /// <summary>
    /// Sunset-into-night circuits: moves the dry baseline (sky, sun, ambient light, fog, glow) along
    /// <see cref="DayCycle"/>; the weather then works on top of it as usual.
    /// </summary>
    public void SetDayPhase(float phase)
    {
        if (_timeOfDay != Domain.Track.TimeOfDay.Twilight || _env == null || _sun == null) return;
        // Eased so a jump (a simulated session, a restart) fades over a few seconds instead of snapping.
        _phase = _phase < 0 ? phase : Mathf.MoveToward(_phase, phase, 0.02f);
        var look = DayCycle.Sample(_phase);
        _sun.LightColor = look.LightColor;
        _sun.RotationDegrees = look.LightRotation;
        _sun.SkyMode = look.IsSun ? DirectionalLight3D.SkyModeEnum.LightAndSky : DirectionalLight3D.SkyModeEnum.LightOnly;
        _env.AmbientLightColor = look.AmbientColor;
        _env.GlowIntensity = look.Glow;
        _baseSun = look.LightEnergy;
        _baseAmbient = look.AmbientEnergy;
        _baseFogEnergy = look.FogEnergy;
        _baseFogColor = look.Horizon;
        _baseTop = look.Top;
        _baseHorizon = look.Horizon;
    }
    private Domain.Track.TimeOfDay _timeOfDay;
    private static readonly Color LampOn = new("#fff4d6"), LampOff = new("#3a3d42");

    public override void _Ready()
    {
        var drop = new QuadMesh { Size = new Vector2(0.025f, 0.75f) };
        drop.Material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(0.78f, 0.85f, 0.95f, 0.42f),
            BillboardMode = BaseMaterial3D.BillboardModeEnum.FixedY,
            BillboardKeepScale = true,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        var process = new ParticleProcessMaterial
        {
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box,
            EmissionBoxExtents = new Vector3(28, 1, 28),
            Direction = new Vector3(0.08f, -1, 0.03f),
            Spread = 2,
            InitialVelocityMin = 26,
            InitialVelocityMax = 32,
            Gravity = new Vector3(0, -12, 0),
        };
        _rain = new GpuParticles3D
        {
            Name = "Rain",
            Amount = 2600,
            Lifetime = 1.2,
            Preprocess = 1.2,
            ProcessMaterial = process,
            DrawPass1 = drop,
            AmountRatio = 0,
            Emitting = false,
            LocalCoords = false,
            VisibilityAabb = new Aabb(new Vector3(-40, -40, -40), new Vector3(80, 80, 80)),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_rain);
    }

    /// <summary>Captures the session's lighting as the dry baseline (call after the lighting is built).</summary>
    public void Configure(Godot.Environment env, DirectionalLight3D sun, Domain.Track.TimeOfDay timeOfDay, StandardMaterial3D? lamps)
    {
        _timeOfDay = timeOfDay;
        _phase = -1;
        _lamps = lamps;
        _lightsNow = -1;
        _env = env;
        _sun = sun;
        _sky = env.Sky?.SkyMaterial as ProceduralSkyMaterial;
        _baseSun = sun.LightEnergy;
        _baseAmbient = env.AmbientLightEnergy;
        _baseFogEnergy = env.FogLightEnergy;
        _baseFogColor = env.FogLightColor;
        if (_sky != null)
        {
            _baseTop = _sky.SkyTopColor;
            _baseHorizon = _sky.SkyHorizonColor;
        }
        _env.AdjustmentEnabled = true;
        _rainNow = _cloudNow = _wetNow = -1; // snap to the first conditions
    }

    public void UpdateWeather(WeatherInfo weather, Camera3D camera, double delta)
    {
        if (_env == null || _sun == null) return;
        float rain = (float)weather.Rain;
        float upcoming = weather.Forecast.Count > 0 ? (float)weather.Forecast[0].RainChance : 0;
        float cloud = Mathf.Clamp(Mathf.Max(rain * 1.4f, Mathf.Max((float)weather.Wetness * 0.8f, upcoming >= 0.5f ? 0.45f : 0)), 0, 1);
        float k = 1 - Mathf.Exp(-(float)delta / 2.5f);
        _rainNow = _rainNow < 0 ? rain : Mathf.Lerp(_rainNow, rain, k);
        _cloudNow = _cloudNow < 0 ? cloud : Mathf.Lerp(_cloudNow, cloud, k);
        _wetNow = _wetNow < 0 ? (float)weather.Wetness : Mathf.Lerp(_wetNow, (float)weather.Wetness, k);

        // Rain follows the camera: a box of falling streaks just above and around it.
        bool raining = _rainNow > 0.03f;
        if (_rain.Emitting != raining) _rain.Emitting = raining;
        _rain.AmountRatio = Mathf.Clamp(_rainNow * 1.1f, 0, 1);
        if (camera != null) _rain.GlobalPosition = camera.GlobalPosition + new Vector3(0, 14, 0) - camera.GlobalBasis.Z * 10;

        // Overcast: less sun, flatter light, a grey sky and fog.
        var grey = new Color(0.55f, 0.58f, 0.62f);
        _sun.LightEnergy = _baseSun * (1 - 0.6f * _cloudNow);
        _env.AmbientLightEnergy = _baseAmbient * (1 + 0.15f * _cloudNow);
        _env.FogLightColor = _baseFogColor.Lerp(grey, _cloudNow * 0.7f);
        _env.FogLightEnergy = _baseFogEnergy * (1 - 0.25f * _cloudNow);
        if (_sky != null)
        {
            _sky.SkyTopColor = _baseTop.Lerp(grey.Darkened(0.25f), _cloudNow * 0.8f);
            _sky.SkyHorizonColor = _baseHorizon.Lerp(grey, _cloudNow * 0.75f);
            // Below the horizon the sky stays the fog's colour (no band where the world ends).
            _sky.GroundHorizonColor = _sky.SkyHorizonColor;
            _sky.GroundBottomColor = _sky.SkyHorizonColor;
        }
        // Floodlights: always on at night, half-up at dusk, and switched on when it clouds over or rains.
        // Lit, they give back part of the light the clouds take (a floodlit wet track is not a dark one).
        float dusk = _timeOfDay switch
        {
            Domain.Track.TimeOfDay.Evening => 0.6f,
            Domain.Track.TimeOfDay.Twilight => Mathf.Lerp(0.6f, 1f, Mathf.SmoothStep(0.1f, 0.6f, Mathf.Max(0, _phase))),
            _ => 0f,
        };
        float wantLights = _timeOfDay == Domain.Track.TimeOfDay.Night ? 1
            : Mathf.Max(dusk, Mathf.Clamp((_cloudNow - 0.3f) / 0.4f, 0, 1));
        _lightsNow = _lightsNow < 0 ? wantLights : Mathf.MoveToward(_lightsNow, wantLights, (float)delta * 0.5f);
        if (_lamps != null)
        {
            _lamps.EmissionEnergyMultiplier = 4f * _lightsNow;
            _lamps.AlbedoColor = LampOff.Lerp(LampOn, _lightsNow);
        }
        if (_timeOfDay != Domain.Track.TimeOfDay.Night && !(_timeOfDay == Domain.Track.TimeOfDay.Twilight && _phase > DayCycle.Sunset))
        {
            _sun.LightEnergy += _baseSun * 0.3f * _lightsNow * _cloudNow;
            _env.AmbientLightEnergy += _baseAmbient * 0.2f * _lightsNow;
        }
        // A wet day looks duller and darker.
        _env.AdjustmentSaturation = 1 - 0.28f * Mathf.Max(_cloudNow, _wetNow);
        _env.AdjustmentBrightness = 1 - 0.1f * Mathf.Max(_cloudNow, _wetNow) * (1 - 0.5f * _lightsNow);
        _env.AdjustmentContrast = 1 - 0.05f * _cloudNow;
    }
}
