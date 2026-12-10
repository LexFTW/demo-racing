using Godot;

namespace DemoRacing.Game;

/// <summary>
/// The look of a sunset turning into night, as a function of phase: 0 the sun on the horizon (golden light,
/// long shadows), ~0.45 the blue hour (the sun gone, a pink-orange band on the horizon under a deepening
/// blue sky), 1 full night (the floodlights' cool key light from high above). Used by the circuits raced
/// from sunset into the night (see <see cref="Domain.Track.TimeOfDay.Twilight"/>).
/// </summary>
public static class DayCycle
{
    public readonly record struct Look(
        Color Top, Color Horizon, Color AmbientColor, float AmbientEnergy,
        Color SunColor, float SunEnergy, Vector3 SunRotation, float FogEnergy, float Glow);

    private static readonly (float At, Look Look)[] Keys =
    {
        (0f, new Look(new Color("#5a6fa6"), new Color("#f0b27e"), new Color("#e9d4c0"), 0.72f,
            new Color("#ffb46e"), 1.1f, new Vector3(-9, 245, 0), 1.0f, 0.25f)),
        (0.22f, new Look(new Color("#3a4a86"), new Color("#f08a58"), new Color("#c9a8a0"), 0.65f,
            new Color("#ff9460"), 0.75f, new Vector3(-3, 248, 0), 0.95f, 0.4f)),
        (0.45f, new Look(new Color("#1d2c62"), new Color("#c06a62"), new Color("#8e90bc"), 0.55f,
            new Color("#b7a6d8"), 0.4f, new Vector3(-35, 250, 0), 0.8f, 0.65f)),
        (0.7f, new Look(new Color("#111a3c"), new Color("#3a3a62"), new Color("#7486c0"), 0.5f,
            new Color("#d8e0ff"), 0.65f, new Vector3(-65, 20, 0), 0.65f, 0.85f)),
        (1f, new Look(new Color("#0b1026"), new Color("#1d2a4a"), new Color("#6f86c0"), 0.5f,
            new Color("#dfe8ff"), 0.75f, new Vector3(-75, 20, 0), 0.6f, 0.9f)),
    };

    public static Look Sample(float phase)
    {
        phase = Mathf.Clamp(phase, 0, 1);
        for (int k = 1; k < Keys.Length; k++)
        {
            if (phase > Keys[k].At) continue;
            var (a0, a) = Keys[k - 1];
            var (_, b) = Keys[k];
            float t = (phase - a0) / (Keys[k].At - a0);
            return new Look(a.Top.Lerp(b.Top, t), a.Horizon.Lerp(b.Horizon, t), a.AmbientColor.Lerp(b.AmbientColor, t),
                Mathf.Lerp(a.AmbientEnergy, b.AmbientEnergy, t), a.SunColor.Lerp(b.SunColor, t), Mathf.Lerp(a.SunEnergy, b.SunEnergy, t),
                a.SunRotation.Lerp(b.SunRotation, t), Mathf.Lerp(a.FogEnergy, b.FogEnergy, t), Mathf.Lerp(a.Glow, b.Glow, t));
        }
        return Keys[^1].Look;
    }

    /// <summary>Sets a look straight onto the environment, sky and sun (at session start).</summary>
    public static void Apply(Look look, Godot.Environment env, ProceduralSkyMaterial sky, DirectionalLight3D sun)
    {
        sky.SkyTopColor = look.Top;
        sky.SkyHorizonColor = look.Horizon;
        env.AmbientLightColor = look.AmbientColor;
        env.AmbientLightEnergy = look.AmbientEnergy;
        env.GlowIntensity = look.Glow;
        sun.LightColor = look.SunColor;
        sun.LightEnergy = look.SunEnergy;
        sun.RotationDegrees = look.SunRotation;
    }
}
