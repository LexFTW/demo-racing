using System.Collections.Generic;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>Keeps the on-device server's JSON under user://.</summary>
public sealed class GodotFileStore : ILocalStore
{
    private readonly string _path;
    public GodotFileStore(string path) => _path = path;

    public string? Load() => FileAccess.FileExists(_path) ? FileAccess.GetFileAsString(_path) : null;

    public void Save(string json)
    {
        // Write next to the file and swap, so a crash mid-save can't corrupt the league.
        string tmp = _path + ".tmp";
        using (var f = FileAccess.Open(tmp, FileAccess.ModeFlags.Write)) f?.StoreString(json);
        DirAccess.RenameAbsolute(ProjectSettings.GlobalizePath(tmp), ProjectSettings.GlobalizePath(_path));
    }
}

/// <summary>
/// The backend the menus talk to. <c>user://server.cfg</c> picks it: <c>[server] mode="online"</c> with
/// <c>api_url</c> (the Fastify API, same as the web's VITE_API_URL) uses <see cref="HttpGameApi"/>;
/// anything else, the on-device <see cref="LocalGameApi"/>.
/// </summary>
public static class GameServices
{
    public const string ConfigPath = "user://server.cfg";
    public const string LocalDataPath = "user://league_server.json";

    private static bool _ready;
    public static IGameApi Api { get; private set; } = null!;
    public static ILeagueRealtime Realtime { get; private set; } = null!;
    public static IAuthService Auth { get; private set; } = null!;
    /// <summary>The on-device server, when that's the one in use.</summary>
    public static LocalGameApi? Local { get; private set; }
    public static string ServerLabel { get; private set; } = "";

    public static void Init()
    {
        if (_ready) return;
        _ready = true;
        RaceController.LoadRoster(); // league drivers come from the race grid

        var cfg = new ConfigFile();
        cfg.Load(ConfigPath);
        string mode = (string)cfg.GetValue("server", "mode", "local");
        string url = (string)cfg.GetValue("server", "api_url", "");

        // Auth stays local until Supabase is back: the local id is also the player id online.
        var local = new LocalGameApi(new GodotFileStore(LocalDataPath));
        Auth = new LocalAuthService(local,
            () => (string)cfg.GetValue("profile", "user_id", ""),
            id => { cfg.SetValue("profile", "user_id", id ?? ""); cfg.Save(ConfigPath); });

        if (mode == "online" && url.Length > 0)
        {
            Api = new HttpGameApi(url);
            Realtime = new LocalRealtime(local); // TODO: WebSocket /ws/leagues/{id} when the API is online
            ServerLabel = "ONLINE";
        }
        else
        {
            Local = local;
            Api = local;
            Realtime = new LocalRealtime(local);
            ServerLabel = "SERVIDOR LOCAL";
        }
    }
}

/// <summary>What the race scene needs from the menus (and where to go back to).</summary>
public static class GameSession
{
    public static string? PlayerTeamId;
    public static Dictionary<string, List<string>>? Lineup;
    /// <summary>League races: points each driver has trained (driver key → stat → points).</summary>
    public static Dictionary<string, Dictionary<string, int>>? Trained;
    public static string? LeagueId;
    public static string? TrackId;
    /// <summary>League round (1-based) this weekend scores for; null for a test or a quick race.</summary>
    public static int? Round;
    /// <summary>League races: every car's developed parts and stats. Null = the default grid.</summary>
    public static List<DemoRacing.Online.LeagueCarResponse>? Cars;
    /// <summary>League races: the era in force (car/driver weight, stat emphasis). Null = the starting era.</summary>
    public static string? EraId;

    public static void Clear()
    {
        PlayerTeamId = null;
        Lineup = null;
        Trained = null;
        LeagueId = null;
        TrackId = null;
        Round = null;
        Cars = null;
        EraId = null;
    }

    public const string MenuScene = "res://scenes/Main.tscn";
    public const string RaceScene = "res://scenes/Race.tscn";
}
