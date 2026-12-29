using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace DemoRacing.Domain;

/// <summary>Paint layouts for a custom livery: each uses the team's three chosen colours its own way.</summary>
public enum LiveryTemplate { Classic, Band, Arrow, Nose, Fade, Chevron, Wave, Blade, Pixel, Facets, Split, Lines }

/// <summary>
/// Custom liveries (as in Motorsport Manager): a layout plus three colours (main, second, accent), chosen per
/// league team. A team that has not chosen one keeps its real livery.
/// </summary>
public static class Liveries
{
    public static readonly LiveryTemplate[] Templates = Enum.GetValues<LiveryTemplate>();

    public static string Name(LiveryTemplate t) => t switch
    {
        LiveryTemplate.Classic => "Clásica",
        LiveryTemplate.Band => "Banda",
        LiveryTemplate.Arrow => "Flecha",
        LiveryTemplate.Nose => "Morro",
        LiveryTemplate.Fade => "Degradado",
        LiveryTemplate.Chevron => "Chevrón",
        LiveryTemplate.Wave => "Onda",
        LiveryTemplate.Blade => "Cuchillas",
        LiveryTemplate.Pixel => "Píxeles",
        LiveryTemplate.Facets => "Facetas",
        LiveryTemplate.Split => "Mitades",
        _ => "Filetes",
    };

    public static string Describe(LiveryTemplate t) => t switch
    {
        LiveryTemplate.Classic => "El segundo color recorre los bajos y sube hacia la zaga, con un filete de acento.",
        LiveryTemplate.Band => "Una banda ancha cruza pontón y capó, entre dos líneas de acento.",
        LiveryTemplate.Arrow => "La zaga del segundo color entra en el pontón como una punta de flecha.",
        LiveryTemplate.Nose => "Morro y bajos del segundo color, separados por una curva de acento.",
        LiveryTemplate.Fade => "Del principal al segundo color con una trama de puntos.",
        LiveryTemplate.Chevron => "Una fila de uves sobre el capó, la primera en el color de acento.",
        LiveryTemplate.Wave => "Una ola del segundo color de la nariz a la zaga, con cintas de acento.",
        LiveryTemplate.Blade => "Cuchillas inclinadas que cubren la parte de atrás.",
        LiveryTemplate.Pixel => "La zaga se deshace en cuadros, algunos en el color de acento.",
        LiveryTemplate.Facets => "Caras de cristal tallado por todo el costado.",
        LiveryTemplate.Split => "Delante un color y detrás otro, con una curva de tres líneas entre los dos.",
        _ => "Casi todo del principal, con filetes finos de los otros dos.",
    };

    /// <summary>Colours to pick from (hex, #RRGGBB).</summary>
    public static readonly IReadOnlyList<string> Palette = new[]
    {
        "#f2f2f2", "#b9bec2", "#5a5f66", "#15151a",
        "#d8001f", "#ff2b5e", "#ff8000", "#ffd400",
        "#cedc00", "#30d158", "#00594f", "#00d2be",
        "#47c7fc", "#1868db", "#0a2a6b", "#1b2a4e",
        "#6a2bd9", "#ff87bc", "#8b5a2b", "#c9a227",
    };

    private static readonly Regex Hex = new("^#[0-9a-fA-F]{6}$", RegexOptions.Compiled);

    public static bool IsColour(string? s) => s != null && Hex.IsMatch(s);

    /// <summary>The starting colours for a team's first design: its own colour, a dark one and white.</summary>
    public static (string Primary, string Secondary, string Accent) Defaults(Team team)
    {
        string p = IsColour(team.Color) ? team.Color.ToLowerInvariant() : Palette[4];
        return (p, "#15151a", "#f2f2f2");
    }
}
