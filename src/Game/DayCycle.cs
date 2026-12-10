using Godot;

namespace DemoRacing.Game;

/// <summary>
/// The look of a sunset turning into night, as a function of phase: 0 the sun just above the horizon
/// (golden light, long shadows), ~0.33 the sun gone (the blue hour: a pink-orange band on the horizon under a
/// deepening blue sky, lit mostly by the sky), 1 full night under the floodlights. Used by the circuits raced
/// from sunset into the night (see <see cref="Domain.Track.TimeOfDay.Twilight"/>).
///
/// The scene has one shadow-casting light. Until the sun has set it is the sun, low in the west, fading as it
/// goes down; from then on it is the floodlights' key light from high above, rising from nothing: the swap
/// happens where both are faint, so the shadows never swing round (a single light dragged from the horizon to
/// overhead looked like the sun coming back up). Only the real sun is drawn in the sky.
/// </summary>
public static class DayCycle
{
    public readonly record struct Look(
        Color Top, Color Horizon, Color AmbientColor, float AmbientEnergy,
        Color LightColor, float LightEnergy, Vector3 LightRotation, bool IsSun, float FogEnergy, float Glow);

    /// <summary>Phase at which the sun has set and the floodlights' key light takes over.</summary>
    public const float Sunset = 0.33f;

    private static readonly Vector3 SunLow = new(-13, 245, 0), SunSet = new(-3, 248, 0), FloodKey = new(-70, 20, 0);

    // Sky and ambient light.
    private static readonly (float At, Color Top, Color Horizon, Color Ambient, float AmbientEnergy, float Fog, float Glow)[] SkyKeys =
    {
        (0f, new Color("#5a6fa6"), new Color("#f0b27e"), new Color("#e9d4c0"), 0.66f, 0.80f, 0.25f),
        (0.2f, new Color("#41528e"), new Color("#ee9662"), new Color("#d2b4a8"), 0.60f, 0.75f, 0.35f),
        (0.4f, new Color("#22306a"), new Color("#c87566"), new Color("#9098c4"), 0.52f, 0.65f, 0.55f),
        (0.65f, new Color("#121b40"), new Color("#40406a"), new Color("#6676b0"), 0.42f, 0.52f, 0.8f),
        (1f, new Color("#0b1026"), new Color("#1d2a4a"), new Color("#5a6ca6"), 0.40f, 0.45f, 0.9f),
    };

    // The sun going down (phase 0..Sunset), then the floodlights' key light coming up (Sunset..1).
    private static readonly (float At, Color Color, float Energy)[] SunKeys =
    {
        (0f, new Color("#ffb46e"), 1.05f), (0.18f, new Color("#ff9460"), 0.6f), (Sunset, new Color("#ff7a50"), 0.12f),
    };
    private static readonly (float At, Color Color, float Energy)[] FloodKeys =
    {
        (Sunset, new Color("#d0d0f4"), 0.12f), (0.6f, new Color("#e2e8ff"), 0.7f), (1f, new Color("#eef2ff"), 1.2f),
    };

    public static Look Sample(float phase)
    {
        phase = Mathf.Clamp(phase, 0, 1);
        int k = 1;
        while (k < SkyKeys.Length - 1 && phase > SkyKeys[k].At) k++;
        var a = SkyKeys[k - 1];
        var b = SkyKeys[k];
        float t = Mathf.Clamp((phase - a.At) / (b.At - a.At), 0, 1);

        bool sun = phase < Sunset;
        var keys = sun ? SunKeys : FloodKeys;
        int j = 1;
        while (j < keys.Length - 1 && phase > keys[j].At) j++;
        var la = keys[j - 1];
        var lb = keys[j];
        float u = Mathf.Clamp((phase - la.At) / (lb.At - la.At), 0, 1);
        var rotation = sun ? SunLow.Lerp(SunSet, phase / Sunset) : FloodKey;

        return new Look(a.Top.Lerp(b.Top, t), a.Horizon.Lerp(b.Horizon, t), a.Ambient.Lerp(b.Ambient, t),
            Mathf.Lerp(a.AmbientEnergy, b.AmbientEnergy, t),
            la.Color.Lerp(lb.Color, u), Mathf.Lerp(la.Energy, lb.Energy, u), rotation, sun,
            Mathf.Lerp(a.Fog, b.Fog, t), Mathf.Lerp(a.Glow, b.Glow, t));
    }

    /// <summary>Sets a look onto the environment, sky and light.</summary>
    public static void Apply(Look look, Godot.Environment env, ProceduralSkyMaterial sky, DirectionalLight3D light)
    {
        sky.SkyTopColor = look.Top;
        sky.SkyHorizonColor = look.Horizon;
        env.AmbientLightColor = look.AmbientColor;
        env.AmbientLightEnergy = look.AmbientEnergy;
        env.GlowIntensity = look.Glow;
        light.LightColor = look.LightColor;
        light.LightEnergy = look.LightEnergy;
        light.RotationDegrees = look.LightRotation;
        light.SkyMode = look.IsSun ? DirectionalLight3D.SkyModeEnum.LightAndSky : DirectionalLight3D.SkyModeEnum.LightOnly;
    }
}
