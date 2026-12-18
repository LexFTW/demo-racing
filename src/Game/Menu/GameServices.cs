using System;
using System.Collections.Generic;
using System.Threading.Tasks;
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
/// The backend the menus talk to, picked by how the manager signs in:
/// <list type="bullet">
/// <item>With Google (Supabase Auth): the online server (<see cref="HttpGameApi"/> and its WebSocket).</item>
/// <item>With a name: the on-device server (<see cref="LocalGameApi"/>), offline.</item>
/// </list>
/// <c>user://server.cfg</c> remembers the choice and the Google session, and can point the game at
/// another server (<c>[server] api_url</c>, <c>supabase_url</c>, <c>supabase_key</c>).
/// </summary>
public static class GameServices
{
    public const string ConfigPath = "user://server.cfg";
    public const string LocalDataPath = "user://league_server.json";

    // The online project: these are public (the web uses the same ones); the server checks every token.
    public const string DefaultApiUrl = "https://demo-racing-league-server.onrender.com";
    public const string DefaultSupabaseUrl = "https://yvuiwcbjkczvamggskvt.supabase.co";
    public const string DefaultSupabaseKey = "sb_publishable_2uhN5EiQdTwaPRc1-HhrrA_ye0atALw";
    /// <summary>
    /// The Google OAuth client of type "Web application" that Supabase's Google provider uses: the phone's
    /// account picker asks Google for a token for it. Empty = no native picker (the browser is used).
    /// </summary>
    public const string DefaultGoogleWebClientId = "197582024949-d6bs4rn2b4f42gqdoptkkihb6hkolrfs.apps.googleusercontent.com";

    private static bool _ready;
    private static ConfigFile _cfg = null!;
    private static LocalGameApi _local = null!;
    private static LocalAuthService _localAuth = null!;
    private static SupabaseAuthService _google = null!;
    private static ILeagueRealtime? _realtime;

    public static IGameApi Api { get; private set; } = null!;
    public static ILeagueRealtime Realtime => _realtime!;
    public static IAuthService Auth { get; private set; } = null!;
    /// <summary>The on-device server, when that's the one in use.</summary>
    public static LocalGameApi? Local { get; private set; }
    public static bool IsOnline { get; private set; }
    public static string ServerLabel => IsOnline ? "ONLINE" : "SERVIDOR LOCAL";

    /// <summary>League events from whichever server is in use (subscribe once).</summary>
    public static event Action<RealtimeMessage>? RealtimeMessage;
    /// <summary>The server changed (signed in with Google, or went back to playing offline).</summary>
    public static event Action? Changed;

    private static string Cfg(string section, string key, string fallback) =>
        (string)_cfg.GetValue(section, key, fallback) is { Length: > 0 } v ? v : fallback;

    /// <summary>This app's build number (the release workflow writes it into data/build.json; 0 = a development build).</summary>
    public static int Build { get; private set; }

    /// <summary>The online server's address (also asked for updates when playing offline).</summary>
    public static string ApiUrl => Cfg("server", "api_url", DefaultApiUrl);

    private static int ReadBuild()
    {
        try
        {
            using var f = FileAccess.Open("res://data/build.json", FileAccess.ModeFlags.Read);
            if (f == null) return 0;
            using var doc = System.Text.Json.JsonDocument.Parse(f.GetAsText());
            return doc.RootElement.TryGetProperty("build", out var b) ? b.GetInt32() : 0;
        }
        catch (System.Exception) { return 0; }
    }

    public static void Init()
    {
        if (_ready) return;
        _ready = true;
        Build = ReadBuild();
        RaceController.LoadRoster(); // league drivers come from the race grid

        _cfg = new ConfigFile();
        _cfg.Load(ConfigPath);

        _local = new LocalGameApi(new GodotFileStore(LocalDataPath));
        _local.SyncRoster();
        _ = RefreshRoster();
        _localAuth = new LocalAuthService(_local,
            () => (string)_cfg.GetValue("profile", "user_id", ""),
            id => { _cfg.SetValue("profile", "user_id", id ?? ""); _cfg.Save(ConfigPath); });
        _google = new SupabaseAuthService(
            Cfg("server", "supabase_url", DefaultSupabaseUrl),
            Cfg("server", "supabase_key", DefaultSupabaseKey),
            Cfg("server", "api_url", DefaultApiUrl),
            url => OS.ShellOpen(url),
            (string)_cfg.GetValue("auth", "session", ""),
            json => { _cfg.SetValue("auth", "session", json ?? ""); _cfg.Save(ConfigPath); });

        // Online when the last sign-in was with Google and that session is still here.
        Use((string)_cfg.GetValue("server", "mode", "local") == "online" && _google.Current != null);
    }

    /// <summary>
    /// The drivers from the backend: fetched when the cache has expired (every 12 h), then put on the grid;
    /// new ones join the leagues on this device as free agents (the online server does the same for its own).
    /// </summary>
    private static async Task RefreshRoster()
    {
        if (!await RosterSource.Refresh(ProjectSettings.GlobalizePath(RaceController.RosterCachePath), Cfg("server", "roster_url", RosterSource.DefaultUrl))) return;
        RaceController.LoadRoster();
        if (_local?.SyncRoster() > 0) Changed?.Invoke();
    }

    /// <summary>
    /// Signs in with Google and switches to the online server: on Android with the phone's account picker
    /// (the GoogleSignIn plugin), elsewhere through the browser.
    /// </summary>
    public static async Task<ApiResult<UserSession>> SignInWithGoogle()
    {
        string clientId = Cfg("server", "google_web_client_id", DefaultGoogleWebClientId);
        var r = clientId.Length > 0 && Engine.HasSingleton("GoogleSignIn")
            ? await NativeGoogle(clientId)
            : await _google.SignInWithGoogle();
        if (r.IsSuccess) Use(true);
        return r;
    }

    private static async Task<ApiResult<UserSession>> NativeGoogle(string clientId)
    {
        var plugin = Engine.GetSingleton("GoogleSignIn");
        var (raw, hashed) = SupabaseAuthService.NewNonce();
        var done = new TaskCompletionSource<(string? Token, string? Error)>();
        var ok = Callable.From<string>(token => done.TrySetResult((token, null)));
        var fail = Callable.From<string, string>((_, message) => done.TrySetResult((null, message)));
        plugin.Connect("sign_in_succeeded", ok);
        plugin.Connect("sign_in_failed", fail);
        try
        {
            plugin.Call("signIn", clientId, hashed);
            var (token, error) = await done.Task;
            if (token == null) return ApiResult<UserSession>.Fail("AuthCancelled", error ?? "Inicio de sesión cancelado");
            return await _google.SignInWithIdToken(token, raw);
        }
        finally
        {
            plugin.Disconnect("sign_in_succeeded", ok);
            plugin.Disconnect("sign_in_failed", fail);
        }
    }

    /// <summary>Plays offline, on the device (the local profile signs in with a name).</summary>
    public static void UseLocal() => Use(false);

    private static void Use(bool online)
    {
        if (_ready && Api != null && IsOnline == online) return;
        _realtime?.Disconnect();
        if (_realtime != null) _realtime.MessageReceived -= Forward;

        IsOnline = online;
        if (online)
        {
            string url = Cfg("server", "api_url", DefaultApiUrl);
            Api = new HttpGameApi(url, _google.AccessToken);
            _realtime = new WebSocketRealtime(url, _google.AccessToken);
            Auth = _google;
            Local = null;
        }
        else
        {
            Api = _local;
            _realtime = new LocalRealtime(_local);
            Auth = _localAuth;
            Local = _local;
        }
        _realtime.MessageReceived += Forward;
        _cfg.SetValue("server", "mode", online ? "online" : "local");
        _cfg.Save(ConfigPath);
        Changed?.Invoke();
    }

    private static void Forward(RealtimeMessage m) => RealtimeMessage?.Invoke(m);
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
    /// <summary>A live online weekend (the server runs it): the manager's team in the league.</summary>
    public static bool Live;
    public static string? LeagueTeamId;

    public static void Clear()
    {
        Live = false;
        LeagueTeamId = null;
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
