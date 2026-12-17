using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using DemoRacing.Domain;

namespace DemoRacing.Online;

/// <summary>
/// The real drivers come from the backend (<see cref="DefaultUrl"/>), fetched once and kept in a cache file
/// for <see cref="Ttl"/>; after that the next start (or the server's hourly check) fetches them again. Without
/// a connection the cache is used however old it is, and without a cache the roster bundled with the game
/// (data/drivers.json). A season bonus the backend doesn't give is taken from the bundled roster.
/// </summary>
public static class RosterSource
{
    public const string DefaultUrl = "https://aaafastify.vercel.app/api/v1/drivers";
    public static readonly TimeSpan Ttl = TimeSpan.FromHours(12);

    /// <summary>True when the cache file exists and is younger than <see cref="Ttl"/>.</summary>
    public static bool Fresh(string cachePath) =>
        File.Exists(cachePath) && DateTime.UtcNow - File.GetLastWriteTimeUtc(cachePath) < Ttl;

    /// <summary>The cached roster (any age), or null.</summary>
    public static string? Cached(string cachePath) => File.Exists(cachePath) ? File.ReadAllText(cachePath) : null;

    /// <summary>Downloads the roster; null when it fails or comes back empty.</summary>
    public static async Task<string?> Fetch(string url, HttpClient? http = null)
    {
        try
        {
            using var own = http == null ? new HttpClient { Timeout = TimeSpan.FromSeconds(15) } : null;
            string json = await (http ?? own!).GetStringAsync(url);
            return DriverRoster.Parse(json).Count > 0 ? json : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Fetches the roster into the cache when it has expired (or <paramref name="force"/>). True when a new
    /// one was saved.
    /// </summary>
    public static async Task<bool> Refresh(string cachePath, string url = DefaultUrl, bool force = false, HttpClient? http = null)
    {
        if (!force && Fresh(cachePath)) return false;
        if (await Fetch(url, http) is not { } json) return false;
        if (Path.GetDirectoryName(cachePath) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
        File.WriteAllText(cachePath, json);
        return true;
    }

    /// <summary>
    /// Puts a roster on the grid (<see cref="Drivers.UseRoster"/>): the cached or fetched one, with the
    /// season bonuses of the bundled one where it has none. False when neither has drivers.
    /// </summary>
    public static bool Apply(string? json, string? bundled = null)
    {
        var roster = json != null ? DriverRoster.Parse(json) : Array.Empty<RosterEntry>();
        var fallback = bundled != null ? DriverRoster.Parse(bundled) : Array.Empty<RosterEntry>();
        if (roster.Count == 0) roster = fallback;
        if (roster.Count == 0) return false;
        var bonus = new System.Collections.Generic.Dictionary<string, int>();
        foreach (var r in fallback)
            if (r.SeasonBonus > 0) bonus[r.Id] = r.SeasonBonus;
        var merged = new System.Collections.Generic.List<RosterEntry>();
        foreach (var r in roster)
            merged.Add(r.SeasonBonus == 0 && bonus.TryGetValue(r.Id, out int b) ? r with { SeasonBonus = b } : r);
        Drivers.UseRoster(merged);
        return true;
    }
}
