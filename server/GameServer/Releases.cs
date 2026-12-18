using System.Net.Http.Headers;
using System.Text.Json;
using DemoRacing.Online;

namespace DemoRacing.Server;

/// <summary>
/// The latest app published on GitHub Releases (the release workflow tags them <c>build-N</c> and attaches
/// <c>demo-racing.apk</c>), asked at most every few minutes (GitHub allows 60 unsigned requests an hour).
/// </summary>
public sealed class Releases
{
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(5);
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private readonly string _repo;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private VersionResponse _latest = new() { Protocol = GameVersion.Protocol };
    private DateTime _fetched = DateTime.MinValue;

    public Releases(string repo)
    {
        _repo = repo;
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("demo-racing-server", "1"));
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
    }

    public async Task<VersionResponse> Latest()
    {
        if (DateTime.UtcNow - _fetched < Fresh) return _latest;
        await _gate.WaitAsync();
        try
        {
            if (DateTime.UtcNow - _fetched < Fresh) return _latest;
            _fetched = DateTime.UtcNow;
            using var doc = JsonDocument.Parse(await _http.GetStringAsync($"https://api.github.com/repos/{_repo}/releases/latest"));
            var root = doc.RootElement;
            string tag = root.GetProperty("tag_name").GetString() ?? "";
            int build = tag.StartsWith("build-") && int.TryParse(tag[6..], out var b) ? b : 0;
            string? apk = null;
            foreach (var asset in root.GetProperty("assets").EnumerateArray())
                if (asset.GetProperty("name").GetString()?.EndsWith(".apk") == true) apk = asset.GetProperty("browser_download_url").GetString();
            _latest = new VersionResponse
            {
                Protocol = GameVersion.Protocol, LatestBuild = build, ApkUrl = apk,
                LatestName = root.TryGetProperty("name", out var n) ? n.GetString() : tag,
                Notes = root.TryGetProperty("body", out var body) ? body.GetString() : null,
            };
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            // No release yet, or GitHub can't be reached: keep what we had (try again in a few minutes).
        }
        finally { _gate.Release(); }
        return _latest;
    }
}
