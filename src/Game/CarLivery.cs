using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// The liveries of the F1 car: a design (a mask in assets/liveries, drawn by tools/liveries/make_liveries.py) in four
/// colours and with a finish. The shader looks the mask up by where each point is on the car (glTF units: nose at +Z ~7,
/// gearbox at -Z ~-4, floor at Y ~0.3, airbox top Y ~2.5, sidepods out to |X| ~1.35), from the side and, for what faces
/// up, also from above. The wings of the later kits (<see cref="Wing"/>) are painted plainly.
/// </summary>
/// <param name="Design">The mask's name.</param>
/// <param name="Main">Most of the bodywork.</param>
public sealed record CarLivery(string Design, Color Main, Color Second, Color Third, Color Accent, float Rough = 0.36f, float Metal = 0.1f)
{
    private static readonly Color White = new("#f2f2f2"), Black = new("#15151a");

    /// <summary>The driver's number on the engine cover (null: none).</summary>
    public Texture2D? Number { get; init; }
    /// <summary>For the wings: the main colour, with the ends in the second.</summary>
    public bool Wing { get; init; }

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
        return new("t_" + t.ToString().ToLowerInvariant(), p, s, p.Lerp(s, 0.45f), a);
    }

    /// <summary>Our own design for each team, in its colours; other teams get the classic one.</summary>
    public static CarLivery Real(Team team) => team.Id switch
    {
        "ferrari" => new("ferrari", new("#d8001f"), Black, new("#8c0014"), White, 0.42f),
        "redbull" => new("redbull", new("#18254a"), new("#d4002a"), new("#24407e"), new("#ffd400"), 0.5f, 0.15f),
        "mercedes" => new("mercedes", new("#c3c8cc"), Black, new("#7d858c"), new("#00d2be"), 0.3f, 0.3f),
        "mclaren" => new("mclaren", new("#ff8000"), new("#24242a"), new("#d95f00"), new("#47c7fc"), 0.38f),
        "astonmartin" => new("astonmartin", new("#00665a"), new("#003b34"), new("#101614"), new("#cedc00"), 0.3f, 0.25f),
        "alpine" => new("alpine", new("#0b63c8"), new("#ff87bc"), Black, White, 0.36f, 0.15f),
        "williams" => new("williams", new("#0a2a6b"), new("#1868db"), new("#47a8f0"), White, 0.34f, 0.15f),
        "racingbulls" => new("racingbulls", White, new("#1534cc"), new("#0a1a66"), new("#e4002b"), 0.36f, 0),
        "haas" => new("haas", White, Black, new("#4a4d54"), new("#e6002b"), 0.4f, 0),
        "audi" => new("audi", new("#b9bec2"), Black, new("#43484d"), new("#f50537"), 0.32f, 0.3f),
        "cadillac" => new("cadillac", new("#141418"), White, new("#5a5f66"), new("#b9bec2"), 0.34f),
        _ => new("t_classic", new(team.Color), new Color(team.Color).Darkened(0.55f), new Color(team.Color).Darkened(0.3f), White),
    };

    // ---------------------------------------------------------------- the mask

    private const string Dir = "res://assets/liveries/";
    // Where the mask is on the car, as in make_liveries.py.
    private const float Rear = -5.2f, Length = 12.4f, Top = 2.9f, Units = 1024 / 12.4f;
    private const int Width = 1024, Height = 384, Side = 224;

    /// <summary>The mask of a design (the classic one if it isn't there).</summary>
    public static Texture2D? Mask(string design)
    {
        string path = Dir + design + ".png";
        if (!ResourceLoader.Exists(path)) path = Dir + "t_classic.png";
        return ResourceLoader.Exists(path) ? GD.Load<Texture2D>(path) : null;
    }
    public static Texture2D? SideView => ResourceLoader.Exists(Dir + "side.png") ? GD.Load<Texture2D>(Dir + "side.png") : null;

    private static readonly Dictionary<string, Image?> Images = new();

    /// <summary>The colour the shader paints at a point of the car's side.</summary>
    public Color At(Vector3 p)
    {
        if (Wing) return Main;
        if (!Images.TryGetValue(Design, out var image))
        {
            image = Mask(Design)?.GetImage();
            if (image != null && image.IsCompressed()) image.Decompress();
            Images[Design] = image;
        }
        if (image == null) return Main;
        var m = image.GetPixel(Math.Clamp((int)((p.Z - Rear) * Units), 0, Width - 1), Math.Clamp((int)((Top - p.Y) * Units), 0, Side - 1));
        return m.B > 0.5f ? Accent : m.G > 0.5f ? Third : m.R > 0.5f ? Second : Main;
    }

    private static Shader? _shader;
    private static Shader Shader => _shader ??= new Shader { Code = ShaderCode };

    /// <summary>A material for one mesh of one car: <paramref name="toCar"/> takes that mesh's vertices to the car frame.</summary>
    public ShaderMaterial Material(Transform3D toCar)
    {
        var m = new ShaderMaterial { Shader = Shader };
        m.SetShaderParameter("to_car", new Projection(toCar));
        m.SetShaderParameter("design", Mask(Design)!);
        m.SetShaderParameter("col_main", Main);
        m.SetShaderParameter("col_second", Second);
        m.SetShaderParameter("col_third", Third);
        m.SetShaderParameter("col_accent", Accent);
        m.SetShaderParameter("rough", Rough);
        m.SetShaderParameter("metal", Metal);
        m.SetShaderParameter("wing", Wing ? 1.0f : 0.0f);
        if (Number != null && !Wing)
        {
            m.SetShaderParameter("number", Number);
            m.SetShaderParameter("numbered", 1.0f);
            m.SetShaderParameter("ink", Ink(At(new Vector3(0, 1.78f, -0.70f))));
        }
        return m;
    }

    private static Shader? _picture;

    /// <summary>The car from the side in a livery, flat, for the menus.</summary>
    public static Control Picture(CarLivery livery)
    {
        var m = new ShaderMaterial { Shader = _picture ??= new Shader { Code = PictureCode } };
        m.SetShaderParameter("design", Mask(livery.Design)!);
        m.SetShaderParameter("col_main", livery.Main);
        m.SetShaderParameter("col_second", livery.Second);
        m.SetShaderParameter("col_third", livery.Third);
        m.SetShaderParameter("col_accent", livery.Accent);
        return new TextureRect
        {
            Texture = SideView, Material = m, MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps,
        };
    }

    private const string PictureCode = @"
shader_type canvas_item;
uniform sampler2D design : filter_linear_mipmap, repeat_disable;
uniform vec4 col_main;
uniform vec4 col_second;
uniform vec4 col_third;
uniform vec4 col_accent;
void fragment() {
    vec4 car = texture(TEXTURE, UV);
    vec3 a = smoothstep(vec3(0.25), vec3(0.75), texture(design, vec2(UV.x, clamp(UV.y * 248.0, 1.0, 222.0) / 384.0)).rgb);
    vec3 c = mix(mix(mix(col_main.rgb, col_second.rgb, a.r), col_third.rgb, a.g), col_accent.rgb, a.b);
    float light = car.r / max(car.a, 0.01);
    vec3 painted = (c + 0.05) * light * 1.12 + max(light - 0.82, 0.0) * 0.8;
    COLOR = vec4(mix(vec3(light * 0.55 + 0.10), painted, car.g / max(car.a, 0.01)), car.a);
}
";

    /// <summary>Ink that stands out on a paint.</summary>
    public static Color Ink(Color paint) => paint.Luminance > 0.45f ? new Color("#16161c") : new Color("#f4f4f4");

    private const string ShaderCode = @"
shader_type spatial;
uniform mat4 to_car;
uniform sampler2D design : filter_linear_mipmap, repeat_disable;
uniform sampler2D number : filter_linear_mipmap, repeat_disable, hint_default_transparent;
uniform float numbered = 0.0;
uniform vec4 ink : source_color;
uniform vec4 col_main : source_color;
uniform vec4 col_second : source_color;
uniform vec4 col_third : source_color;
uniform vec4 col_accent : source_color;
uniform float rough = 0.36;
uniform float metal = 0.1;
uniform float wing = 0.0;
varying vec3 p;
varying vec3 facing;

void vertex() {
    p = (to_car * vec4(VERTEX, 1.0)).xyz;
    facing = mat3(to_car) * NORMAL;
}

void fragment() {
    vec3 c = col_main.rgb;
    float across = abs(p.x);
    if (wing > 0.5) {
        // Front wing: the ends in the second colour, behind a line of accent; rear wing: the foot of its endplates.
        float over = p.z > 0.0 ? across - 1.95 : 1.62 - p.y;
        float soft = fwidth(over);
        c = mix(c, col_accent.rgb, smoothstep(-soft, soft, over));
        c = mix(c, col_second.rgb, smoothstep(-soft, soft, over - 0.07));
    } else {
        vec3 n = normalize(facing);
        float z = (p.z + 5.2) / 12.4;
        vec2 side = vec2(z, clamp((2.9 - p.y) * 82.58, 1.0, 222.0) / 384.0), top = vec2(z, (225.0 + clamp(across * 82.58, 0.0, 157.0)) / 384.0);
        // The mask's soft edges, cut as sharp as a pixel here allows; from far off, as they come.
        vec3 a = texture(design, side).rgb, b = texture(design, top).rgb;
        vec3 wa = clamp(fwidth(a) * 0.75, 0.02, 0.5), wb = clamp(fwidth(b) * 0.75, 0.02, 0.5);
        a = smoothstep(0.5 - wa, 0.5 + wa, a);
        b = smoothstep(0.5 - wb, 0.5 + wb, b) * smoothstep(0.35, 0.60, n.y);
        c = mix(mix(mix(c, col_second.rgb, a.r), col_third.rgb, a.g), col_accent.rgb, a.b);
        c = mix(mix(mix(c, col_second.rgb, b.r), col_third.rgb, b.g), col_accent.rgb, b.b);
        // The number on both sides of the engine cover, read from each.
        vec2 at = vec2(0.5 - sign(p.x) * (p.z + 0.70) / 0.62, 0.5 - (p.y - 1.78) / 0.62);
        float on = numbered * step(0.0, at.x) * step(at.x, 1.0) * step(0.0, at.y) * step(at.y, 1.0) * step(0.3, abs(n.x)) * step(across, 0.6);
        c = mix(c, ink.rgb, texture(number, clamp(at, 0.0, 1.0)).a * on);
        c *= mix(0.80, 1.0, smoothstep(0.30, 0.75, p.y));          // the shade under the car
    }
    ALBEDO = c;
    ROUGHNESS = rough;
    METALLIC = metal;
    SPECULAR = 0.6;
}
";
}
