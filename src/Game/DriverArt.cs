using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using Godot;

namespace DemoRacing.Game;

/// <summary>Driver photos from the art pack (race HUD cards, Equipo › Pilotos).</summary>
public static class DriverArt
{
    /// <summary>
    /// The driver in the race suit of the team he drives for, else his default photo, else the anonymous
    /// driver in that team's suit; then <see cref="RaceHud.PortraitFolder"/> by roster id or surname.
    /// </summary>
    public static Texture2D? Portrait(string rosterId, string teamId, string name)
    {
        string team = Teams.All.Any(t => t.Id == teamId) ? Teams.Get(teamId).AssetId : "";
        var paths = new List<string>();
        if (!string.IsNullOrEmpty(rosterId))
        {
            string dir = $"{RaceHud.ArtPack}drivers/{rosterId}/{rosterId}";
            if (team != "") paths.Add($"{dir}_{team}.png");
            paths.Add($"{dir}_default.png");
        }
        if (team != "") paths.Add($"{RaceHud.ArtPack}drivers/default/default_{team}.png");
        foreach (string key in new[] { rosterId, Slug(name.Split(' ')[^1]), Slug(name) })
            if (!string.IsNullOrEmpty(key))
                foreach (string ext in new[] { ".png", ".jpg", ".jpeg", ".webp" }) paths.Add(RaceHud.PortraitFolder + key + ext);
        if (string.IsNullOrEmpty(rosterId)) paths.Add($"{RaceHud.ArtPack}drivers/default/default_default.png");
        foreach (string path in paths)
            if (ResourceLoader.Exists(path)) return GD.Load<Texture2D>(path);
        return null;
    }

    /// <summary>"Hülkenberg" -> "hulkenberg", "Max Verstappen" -> "max-verstappen".</summary>
    private static string Slug(string text)
    {
        var normalized = text.Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder();
        foreach (char c in normalized)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-');
        }
        return sb.ToString().Trim('-');
    }
}
