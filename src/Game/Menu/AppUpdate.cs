using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using DemoRacing.Online;
using Godot;
using FileAccess = Godot.FileAccess;
using HttpClient = System.Net.Http.HttpClient;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Updating the game by itself: at start the app asks the server (GET /version) for the latest published
/// build, and if there is a newer one (or the online game needs one) it downloads it straight away, no
/// questions asked, through Android's DownloadManager (the AppUpdater plugin): the download carries on with
/// the game in the background or the phone locked. The header shows how it goes (<see cref="UpdateBadge"/>).
/// When it is done the installer opens (Android always asks the player to confirm), at once if the game is
/// in front or as soon as the player comes back; the badge can open it again. The download in progress is
/// remembered (user://update.cfg) if the game is closed. Apps whose plugin predates the background download
/// download inside the game; off Android nothing is downloaded (development).
/// </summary>
public static class AppUpdate
{
    public enum Phase { None, Downloading, Paused, Ready, NeedsPermission, Failed }

    private const string ApkPath = "user://update.apk";
    private const string StatePath = "user://update.cfg";
    /// <summary>First build whose plugin downloads in the background.</summary>
    private const int BackgroundSince = 108;
    private static bool _checked;
    private static bool _inApp;
    private static VersionResponse? _info;

    public static Phase State { get; private set; }
    /// <summary>0..1 while downloading.</summary>
    public static double Progress { get; private set; }
    public static int TargetBuild { get; private set; }
    /// <summary>The online game needs this update (the server turned this app away).</summary>
    public static bool Required { get; private set; }
    /// <summary>The state changed (the badge repaints).</summary>
    public static event Action? Changed;

    internal sealed record Pending(long Id, int Build, string File);
    internal static Pending? Current;

    internal static GodotObject? Plugin =>
        OS.GetName() == "Android" && Engine.HasSingleton("AppUpdater") ? Engine.GetSingleton("AppUpdater") : null;

    internal static void Set(Phase phase, double progress = 0)
    {
        if (phase == State && Math.Abs(progress - Progress) < 0.005) return;
        State = phase;
        Progress = progress;
        Changed?.Invoke();
    }

    private static async Task<VersionResponse?> Fetch()
    {
        var r = await new HttpGameApi(GameServices.ApiUrl).GetVersion();
        return r.IsSuccess ? r.Value : null;
    }

    /// <summary>Once per run of the app: a newer version, or one the server requires? Then download it.</summary>
    public static async void CheckOnce(SceneTree tree)
    {
        if (_checked) return;
        _checked = true;
        if (FileAccess.FileExists(ApkPath)) DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(ApkPath));
        LoadPending(tree);
        _info = await Fetch();
        if (_info == null) return;
        Required = _info.Protocol != GameVersion.Protocol;
        // Development builds (0, from the editor) leave it alone.
        if (GameServices.Build > 0 && _info.LatestBuild > GameServices.Build && _info.ApkUrl != null) Start(tree);
    }

    /// <summary>The server turned this app away: the update is needed to play online (it's on its way).</summary>
    public static async void OnUpgradeRequired(SceneTree tree)
    {
        Required = true;
        Changed?.Invoke();
        if (State is Phase.Downloading or Phase.Paused or Phase.Ready) return;
        if (_info?.ApkUrl == null) _info = await Fetch() ?? _info;
        if (_info?.ApkUrl != null && GameServices.Build > 0) Start(tree);
    }

    /// <summary>The badge, tapped: install what is ready, ask for the permission, or try again.</summary>
    public static void Tap(SceneTree tree)
    {
        switch (State)
        {
            case Phase.Ready:
            case Phase.NeedsPermission:
                UpdateWatcher.Ensure(tree)?.Install(force: true);
                break;
            case Phase.Failed:
                Start(tree);
                break;
        }
    }

    // ---------- The download ----------

    private static void Start(SceneTree tree)
    {
        if (_info?.ApkUrl is not { } url || Plugin is not { } plugin) return;
        TargetBuild = _info.LatestBuild;
        // That version downloading or downloaded already: carry on with it.
        if (Current != null && Current.Build == _info.LatestBuild) { UpdateWatcher.Ensure(tree)?.PollNow(); return; }
        if (Current != null) plugin.Call("cancelDownload", Current.Id);
        if (GameServices.Build >= BackgroundSince)
        {
            string file = $"demo-racing-{_info.LatestBuild}.apk";
            var id = plugin.Call("startDownload", url, file, $"Motorsport Manager · {_info.LatestName ?? "versión nueva"}");
            if (id.VariantType == Variant.Type.Int && id.AsInt64() >= 0)
            {
                Current = new Pending(id.AsInt64(), _info.LatestBuild, file);
                SavePending(Current);
                Set(Phase.Downloading);
                UpdateWatcher.Ensure(tree);
                return;
            }
        }
        DownloadInApp(tree, plugin, url);
    }

    private static void LoadPending(SceneTree tree)
    {
        var cfg = new ConfigFile();
        if (cfg.Load(StatePath) != Error.Ok) return;
        long id = (long)cfg.GetValue("update", "id", -1L);
        int build = (int)cfg.GetValue("update", "build", 0);
        string file = (string)cfg.GetValue("update", "file", "");
        if (id < 0 || Plugin == null) { ClearPending(); return; }
        // Already on that version (or a newer one): the download is done with.
        if (build <= GameServices.Build) { Plugin.Call("cancelDownload", id); ClearPending(); return; }
        Current = new Pending(id, build, file);
        TargetBuild = build;
        Set(Phase.Downloading);
        UpdateWatcher.Ensure(tree);
    }

    private static void SavePending(Pending p)
    {
        var cfg = new ConfigFile();
        cfg.SetValue("update", "id", p.Id);
        cfg.SetValue("update", "build", p.Build);
        cfg.SetValue("update", "file", p.File);
        cfg.Save(StatePath);
    }

    internal static void ClearPending()
    {
        Current = null;
        if (FileAccess.FileExists(StatePath)) DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(StatePath));
    }

    /// <summary>Apps whose plugin predates the background download: the game downloads it itself (while in front).</summary>
    private static async void DownloadInApp(SceneTree tree, GodotObject plugin, string url)
    {
        if (_inApp) return;
        _inApp = true;
        Set(Phase.Downloading);
        string path = ProjectSettings.GlobalizePath(ApkPath);
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(20) };
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            long total = response.Content.Headers.ContentLength ?? 0;
            await using (var from = await response.Content.ReadAsStreamAsync())
            await using (var to = File.Create(path))
            {
                var buffer = new byte[128 * 1024];
                long done = 0;
                int read;
                while ((read = await from.ReadAsync(buffer)) > 0)
                {
                    await to.WriteAsync(buffer.AsMemory(0, read));
                    done += read;
                    Set(Phase.Downloading, total > 0 ? (double)done / total : 0);
                }
            }
            Set(Phase.Ready, 1);
            InstallFile(plugin, path);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            GD.PushWarning("Update download: " + e.Message);
            Set(Phase.Failed);
        }
        finally { _inApp = false; }
    }

    /// <summary>The in-app download, finished: the installer (or the permission it needs first).</summary>
    internal static void InstallFile(GodotObject plugin, string path)
    {
        if (!plugin.Call("canInstall").AsBool()) { Set(Phase.NeedsPermission, 1); plugin.Call("openInstallSettings"); return; }
        plugin.Call("install", path);
    }
}

/// <summary>
/// Follows the background download (once a second, in any scene, and as soon as the game comes back to the
/// front), keeps <see cref="AppUpdate"/>'s state up to date, and opens the installer when it is done.
/// </summary>
public partial class UpdateWatcher : Node
{
    private double _wait;
    private long _openedFor = -1;

    /// <summary>The watcher (one, kept across scenes), while there is a download to follow.</summary>
    public static UpdateWatcher? Ensure(SceneTree tree)
    {
        if (AppUpdate.Current == null) return null;
        var existing = tree.Root.GetNodeOrNull<UpdateWatcher>("UpdateWatcher");
        if (existing != null) return existing;
        var w = new UpdateWatcher { Name = "UpdateWatcher", ProcessMode = ProcessModeEnum.Always };
        tree.Root.CallDeferred(Node.MethodName.AddChild, w);
        return w;
    }

    public override void _Process(double delta)
    {
        if ((_wait -= delta) > 0) return;
        _wait = 1;
        PollNow();
    }

    public override void _Notification(int what)
    {
        // Back in the game (the download may have finished, or the permission been given): look now.
        if (what == NotificationApplicationResumed || what == NotificationApplicationFocusIn) _wait = 0;
    }

    public void PollNow()
    {
        var p = AppUpdate.Current;
        var plugin = AppUpdate.Plugin;
        if (p == null || plugin == null) { QueueFree(); return; }
        var d = plugin.Call("downloadStatus", p.Id).AsGodotDictionary();
        string status = d["status"].AsString();
        long done = d["done"].AsInt64(), total = d["total"].AsInt64();
        double progress = total > 0 ? (double)done / total : 0;
        switch (status)
        {
            case "done":
                if (AppUpdate.State is not (AppUpdate.Phase.Ready or AppUpdate.Phase.NeedsPermission)) AppUpdate.Set(AppUpdate.Phase.Ready, 1);
                // Once by itself; then from the badge.
                if (_openedFor != p.Id || AppUpdate.State == AppUpdate.Phase.NeedsPermission && plugin.Call("canInstall").AsBool()) Install(force: false);
                break;
            case "failed":
            case "unknown":
                AppUpdate.ClearPending();
                AppUpdate.Set(AppUpdate.Phase.Failed);
                QueueFree();
                break;
            case "paused":
                AppUpdate.Set(AppUpdate.Phase.Paused, progress);
                break;
            default:
                AppUpdate.Set(AppUpdate.Phase.Downloading, progress);
                break;
        }
    }

    /// <summary>Opens the installer on the finished download (asking for the permission first if needed).</summary>
    public void Install(bool force)
    {
        var p = AppUpdate.Current;
        var plugin = AppUpdate.Plugin;
        if (p == null || plugin == null) return;
        if (!force && _openedFor == p.Id && AppUpdate.State != AppUpdate.Phase.NeedsPermission) return;
        _openedFor = p.Id;
        if (!plugin.Call("canInstall").AsBool())
        {
            AppUpdate.Set(AppUpdate.Phase.NeedsPermission, 1);
            plugin.Call("openInstallSettings");
            return;
        }
        AppUpdate.Set(AppUpdate.Phase.Ready, 1);
        plugin.Call("installDownload", p.Id, p.File);
    }
}

/// <summary>
/// The update, at the side of the menus' header: its progress while it downloads (in the background), and
/// a button to install it once it is ready. Hidden when there is nothing to update.
/// </summary>
public partial class UpdateBadge : Button
{
    private ProgressBar _bar = null!;
    private Label _text = null!;

    public override void _Ready()
    {
        FocusMode = FocusModeEnum.None;
        CustomMinimumSize = new Vector2(300, 56);
        var v = Ui.VBox(4);
        v.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        v.OffsetLeft = 14; v.OffsetRight = -14; v.OffsetTop = 6; v.OffsetBottom = -6;
        v.Alignment = BoxContainer.AlignmentMode.Center;
        v.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(v);
        _text = Ui.Label("", 17, Ui.Text, Ui.Bold, HorizontalAlignment.Center);
        _text.MouseFilter = MouseFilterEnum.Ignore;
        v.AddChild(_text);
        _bar = new ProgressBar { MinValue = 0, MaxValue = 1, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 6), MouseFilter = MouseFilterEnum.Ignore };
        _bar.AddThemeStyleboxOverride("background", Ui.Box(new Color(1, 1, 1, 0.15f), 3, 0, 0, null, 0));
        _bar.AddThemeStyleboxOverride("fill", Ui.Box(Ui.Success, 3, 0, 0, null, 0));
        v.AddChild(_bar);
        Pressed += () => AppUpdate.Tap(GetTree());
        AppUpdate.Changed += Paint;
        Paint();
    }

    public override void _ExitTree() => AppUpdate.Changed -= Paint;

    private void Paint()
    {
        var phase = AppUpdate.State;
        Visible = phase != AppUpdate.Phase.None;
        if (!Visible) return;
        string build = AppUpdate.TargetBuild > 0 ? $" {AppUpdate.TargetBuild}" : "";
        (string text, Color color, bool bar) = phase switch
        {
            AppUpdate.Phase.Downloading => ($"ACTUALIZANDO{build} · {AppUpdate.Progress:P0}", Ui.Surface, true),
            AppUpdate.Phase.Paused => ($"ACTUALIZACIÓN EN PAUSA · {AppUpdate.Progress:P0}", Ui.Surface, true),
            AppUpdate.Phase.Ready => ($"INSTALAR BUILD{build}  ›", Ui.Primary, false),
            AppUpdate.Phase.NeedsPermission => ("PERMITE INSTALAR LA ACTUALIZACIÓN  ›", Ui.Primary, false),
            _ => ("REINTENTAR LA ACTUALIZACIÓN", Ui.Surface, false),
        };
        if (AppUpdate.Required && phase is AppUpdate.Phase.Downloading or AppUpdate.Phase.Paused) text = $"NECESARIA PARA JUGAR ONLINE · {AppUpdate.Progress:P0}";
        _text.Text = text;
        _bar.Visible = bar;
        _bar.Value = AppUpdate.Progress;
        foreach (var st in new[] { "normal", "hover", "pressed", "disabled" })
            AddThemeStyleboxOverride(st, Ui.Box(st == "hover" ? color.Lightened(0.08f) : color, 10, 0, 0, phase == AppUpdate.Phase.Downloading ? Ui.Border : null, 2));
    }
}
