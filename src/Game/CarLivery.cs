using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// F1-style team liveries for the F1 car model, painted by a shader from the bodywork's position in the
/// car's own frame (glTF units: nose at +Z ~7, gearbox at -Z ~-5, floor at Y ~0.5, airbox top Y ~2.5,
/// sidepods out to |X| ~1.35). No textures: every team is a few colour zones.
/// </summary>
public sealed record CarLivery(
    Color Main,            // most of the bodywork
    Color Second,          // lower split / rear / nose zone
    Color Stripe,          // centre stripe along the engine cover and nose
    Color Band,            // diagonal band across the sidepod and engine cover
    Color Tip,             // nose tip
    float LowY = -10f,     // below this height: Second (two-tone split)
    float RearZ = -100f,   // behind this: Second (rear fade)
    float NoseZ = 100f,    // ahead of this: Second
    float BandCentre = 0f, // band: |z + 0.6 y - centre| < width
    float BandWidth = 0f,
    float StripeWidth = 0f,
    float TipZ = 6.4f,
    float FadeFront = 0f,  // Fade: Main at z > FadeFront, Second at z < -FadeFront (0 = no fade)
    bool Chevron = false)  // band as a V over the engine cover (|x| instead of height)
{
    private static readonly Color White = new("#f2f2f2"), Black = new("#15151a"), Carbon = new("#24242a");

    /// <summary>Team id → custom livery chosen in the league on show (see <see cref="UseLeague"/>).</summary>
    private static Dictionary<string, LiveryResponse> _custom = new();
    /// <summary>A livery being tried in the paint shop: shown for that team instead of the saved one.</summary>
    private static (string TeamId, LiveryResponse? Livery)? _preview;

    /// <summary>Show the league's custom liveries from now on (null or empty: every team in its real colours).</summary>
    public static void UseLeague(IEnumerable<LeagueCarResponse>? cars)
    {
        _custom = cars?.Where(c => c.Livery != null).GroupBy(c => c.TeamId).ToDictionary(g => g.Key, g => g.First().Livery!) ?? new();
    }

    /// <summary>Try a livery on a team's car (null livery: its real one); <see cref="EndPreview"/> to stop.</summary>
    public static void Preview(string teamId, LiveryResponse? livery) => _preview = (teamId, livery);
    public static void EndPreview() => _preview = null;

    /// <summary>The team's livery: the one being tried, its custom one in this league, or its real one.</summary>
    public static CarLivery For(Team team)
    {
        if (_preview is { } p && p.TeamId == team.Id) return p.Livery != null ? FromDesign(p.Livery) : Real(team);
        return _custom.TryGetValue(team.Id, out var l) ? FromDesign(l) : Real(team);
    }

    private static Color Hex(string s, Color fallback) => Liveries.IsColour(s) ? new Color(s) : fallback;

    /// <summary>A custom livery: the layout of its template painted in its three colours.</summary>
    public static CarLivery FromDesign(LiveryResponse d)
    {
        var p = Hex(d.Primary, new Color("#d8001f"));
        var s = Hex(d.Secondary, Black);
        var a = Hex(d.Accent, White);
        var t = Enum.TryParse<LiveryTemplate>(d.Template, out var tt) ? tt : LiveryTemplate.Classic;
        return t switch
        {
            LiveryTemplate.Band => new(p, p.Darkened(0.35f), a, s, a, LowY: 0.8f, BandCentre: 0.6f, BandWidth: 0.5f, StripeWidth: 0.09f),
            LiveryTemplate.Arrow => new(p, s, a, a, s, LowY: 0.85f, RearZ: -0.6f, BandCentre: 0.2f, BandWidth: 0.06f, StripeWidth: 0.1f),
            LiveryTemplate.Nose => new(p, s, a, a, s, LowY: 0.85f, NoseZ: 3.2f, BandCentre: 1.4f, BandWidth: 0.06f),
            LiveryTemplate.Fade => new(p, s, a, a, a, BandCentre: 0.3f, BandWidth: 0.05f, FadeFront: 2.5f),
            LiveryTemplate.Chevron => new(p, s, a, a, a, LowY: 0.85f, BandCentre: 1.6f, BandWidth: 0.28f, Chevron: true),
            _ => new(p, s, a, a, a, LowY: 0.95f, StripeWidth: 0.1f),
        };
    }

    /// <summary>Approximate 2025-26 colours and layouts per team; other teams get a generic two-tone.</summary>
    public static CarLivery Real(Team team) => team.Id switch
    {
        "ferrari" => new(new("#d8001f"), Black, White, White, new("#d8001f"), LowY: 0.95f, BandCentre: 0.3f, BandWidth: 0.12f, TipZ: 100f),
        "redbull" => new(new("#1b2a4e"), new("#121c36"), new("#d4002a"), new("#d4002a"), new("#ffd400"), LowY: 0.8f, BandCentre: 0.6f, BandWidth: 0.55f, StripeWidth: 0.12f),
        "mercedes" => new(new("#c3c8cc"), Black, new("#00d2be"), new("#00d2be"), Black, LowY: 0.85f, RearZ: -0.6f, BandCentre: 0.2f, BandWidth: 0.06f, StripeWidth: 0.1f),
        "mclaren" => new(new("#ff8000"), Carbon, Carbon, new("#47c7fc"), Carbon, LowY: 1.3f, BandCentre: -1.2f, BandWidth: 0.05f),
        "astonmartin" => new(new("#00594f"), new("#00352f"), new("#cedc00"), new("#cedc00"), new("#cedc00"), LowY: 0.8f, BandCentre: 0.9f, BandWidth: 0.08f, StripeWidth: 0.08f),
        "alpine" => new(new("#0b5fbf"), Black, new("#ff87bc"), new("#ff87bc"), new("#ff87bc"), LowY: 1.0f, RearZ: -2.4f, BandCentre: 0.8f, BandWidth: 0.35f),
        "williams" => new(new("#0a2a6b"), new("#1868db"), White, new("#00a0de"), White, LowY: 1.15f, BandCentre: 0.5f, BandWidth: 0.07f, StripeWidth: 0.07f),
        "racingbulls" => new(White, new("#1534cc"), new("#1534cc"), new("#d4002a"), new("#1534cc"), LowY: 1.05f, BandCentre: 0.4f, BandWidth: 0.3f),
        "haas" => new(White, Black, Black, new("#e6002b"), Black, LowY: 1.1f, BandCentre: 0.2f, BandWidth: 0.18f, TipZ: 6.0f),
        "audi" => new(new("#b9bec2"), Black, new("#f50537"), new("#f50537"), Black, RearZ: 0.4f, LowY: 0.85f, BandCentre: 0.5f, BandWidth: 0.06f, StripeWidth: 0.06f),
        "cadillac" => new(Black, White, new("#b9bec2"), White, White, LowY: 0.85f, NoseZ: 3.2f, BandCentre: 1.4f, BandWidth: 0.05f),
        _ => new(new(team.Color), new Color(team.Color).Darkened(0.45f), White, White, White, LowY: 0.95f),
    };

    /// <summary>The colour the shader paints at a point of the car's frame.</summary>
    public Color At(Vector3 p)
    {
        if (p.Z > TipZ) return Tip;
        if (StripeWidth > 0 && Mathf.Abs(p.X) < StripeWidth && p.Y > 1.55f) return Stripe;
        if (BandWidth > 0 && p.Z < 3 && Mathf.Abs(p.Z + 0.6f * p.Y + (Chevron ? 0.9f * Mathf.Abs(p.X) : 0) - BandCentre) < BandWidth) return Band;
        if (p.Y < LowY || p.Z < RearZ || p.Z > NoseZ) return Second;
        return FadeFront > 0 ? Second.Lerp(Main, Mathf.SmoothStep(-FadeFront, FadeFront, p.Z)) : Main;
    }

    private static Shader? _shader;
    private static Shader Shader => _shader ??= new Shader { Code = ShaderCode };

    /// <summary>A material for one mesh of one car: <paramref name="toCar"/> takes that mesh's vertices to the car frame.</summary>
    public ShaderMaterial Material(Transform3D toCar)
    {
        var m = new ShaderMaterial { Shader = Shader };
        m.SetShaderParameter("to_car", new Projection(toCar));
        m.SetShaderParameter("col_main", Main);
        m.SetShaderParameter("col_second", Second);
        m.SetShaderParameter("col_stripe", Stripe);
        m.SetShaderParameter("col_band", Band);
        m.SetShaderParameter("col_tip", Tip);
        m.SetShaderParameter("low_y", LowY);
        m.SetShaderParameter("rear_z", RearZ);
        m.SetShaderParameter("nose_z", NoseZ);
        m.SetShaderParameter("band_centre", BandCentre);
        m.SetShaderParameter("band_width", BandWidth);
        m.SetShaderParameter("stripe_width", StripeWidth);
        m.SetShaderParameter("tip_z", TipZ);
        m.SetShaderParameter("fade_front", FadeFront);
        m.SetShaderParameter("chevron", Chevron ? 1.0f : 0.0f);
        return m;
    }

    private const string ShaderCode = @"
shader_type spatial;
uniform mat4 to_car;
uniform vec4 col_main : source_color;
uniform vec4 col_second : source_color;
uniform vec4 col_stripe : source_color;
uniform vec4 col_band : source_color;
uniform vec4 col_tip : source_color;
uniform float low_y;
uniform float rear_z;
uniform float nose_z;
uniform float band_centre;
uniform float band_width;
uniform float stripe_width;
uniform float tip_z;
uniform float fade_front;
uniform float chevron;
varying vec3 p;

void vertex() {
    p = (to_car * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
    vec3 c = col_main.rgb;
    if (fade_front > 0.0) c = mix(col_second.rgb, col_main.rgb, smoothstep(-fade_front, fade_front, p.z));
    if (p.y < low_y || p.z < rear_z || p.z > nose_z) c = col_second.rgb;
    float across = p.z + 0.6 * p.y + chevron * 0.9 * abs(p.x);
    if (band_width > 0.0 && abs(across - band_centre) < band_width && p.z < 3.0) c = col_band.rgb;
    if (stripe_width > 0.0 && abs(p.x) < stripe_width && p.y > 1.55) c = col_stripe.rgb;
    if (p.z > tip_z) c = col_tip.rgb;
    ALBEDO = c;
    ROUGHNESS = 0.38;
    METALLIC = 0.12;
    SPECULAR = 0.6;
}
";
}
