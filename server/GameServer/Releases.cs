using System.Net.Http.Headers;
using System.Text.Json;
using DemoRacing.Online;

namespace DemoRacing.Server;

/// <summary>
/// The latest app published on GitHub Releases (the release workflow tags them <c>build-N</c> and attaches
/// <c>demo-racing.apk</c>). The number comes from where github.com/…/releases/latest redirects to (no API:
/// its unsigned limit is per IP, and Render's are shared); the notes from the API, when it answers.
/// Asked at most every couple of minutes.
/// </summary>
public sealed class Releases
{
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(2);
    private readonly HttpClient _web = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(8) };
    private readonly HttpClient _api = new() { Timeout = TimeSpan.FromSeconds(8) };
    private readonly string _repo;
    private readonly ILogger? _log;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private VersionResponse _latest = new() { Protocol = GameVersion.Protocol };
    private DateTime _fetched = DateTime.MinValue;

    public Releases(string repo, ILogger? log = null)
    {
        _repo = repo;
        _log = log;
        foreach (var http in new[] { _web, _api })
            http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("demo-racing-server", "1"));
        _api.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
    }

    public async Task<VersionResponse> Latest()
    {
        if (DateTime.UtcNow - _fetched < Fresh) return _latest;
        await _gate.WaitAsync();
        try
        {
            if (DateTime.UtcNow - _fetched < Fresh) return _latest;
            _fetched = DateTime.UtcNow;
            using var response = await _web.GetAsync($"https://github.com/{_repo}/releases/latest", HttpCompletionOption.ResponseHeadersRead);
            string tag = response.Headers.Location?.ToString().Split('/').LastOrDefault() ?? "";
            int build = tag.StartsWith("build-") && int.TryParse(tag[6..], out var b) ? b : 0;
            if (build == 0)
            {
                _log?.LogWarning("Releases: no build in {Status} {Location}", (int)response.StatusCode, response.Headers.Location);
                return _latest;
            }
            if (build != _latest.LatestBuild)
            {
                _latest = new VersionResponse
                {
                    Protocol = GameVersion.Protocol, LatestBuild = build, LatestName = $"Build {build}",
                    ApkUrl = $"https://github.com/{_repo}/releases/download/{tag}/demo-racing.apk",
                    Notes = await Notes(tag),
                };
                _log?.LogInformation("Releases: latest is {Tag}", tag);
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            _log?.LogWarning("Releases: GitHub can't be reached ({Message})", e.Message);
        }
        finally { _gate.Release(); }
        return _latest;
    }

    /// <summary>The release's notes (what changed), if the API answers; nothing otherwise.</summary>
    private async Task<string?> Notes(string tag)
    {
        try
        {
            using var doc = JsonDocument.Parse(await _api.GetStringAsync($"https://api.github.com/repos/{_repo}/releases/tags/{tag}"));
            if (!doc.RootElement.TryGetProperty("body", out var body) || body.GetString() is not { } text) return null;
            // Without the commits' signature lines.
            var lines = text.Split('\n').Select(l => l.TrimEnd()).Where(l => !l.StartsWith("Co-Authored-By") && !l.StartsWith("Claude-Session"));
            string notes = string.Join('\n', lines).Trim();
            return notes.Length > 0 ? notes : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { return null; }
    }
}
