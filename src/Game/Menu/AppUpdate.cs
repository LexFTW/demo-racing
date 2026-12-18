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
/// Updating the game from inside it: at start the app asks the server (GET /version) for the latest
/// published build. A newer one is offered (MÁS TARDE / ACTUALIZAR); when the online game has changed
/// (another protocol) it is required to play online, and offline play stays open.
///
/// ACTUALIZAR hands the download to Android (the AppUpdater plugin and its DownloadManager): it carries on
/// with the game in the background or the phone locked, with its progress in the notifications. When it is
/// done the installer opens, at once if the game is in front or as soon as the player comes back to it, and
/// puts the new version over this one, keeping the session and the leagues. A download already started is
/// remembered (user://update.cfg) if the game is closed. Apps built before the background download (or
/// without the plugin) download inside the game; off Android the browser does it.
/// </summary>
public static class AppUpdate
{
    private const string ApkPath = "user://update.apk";
    private const string StatePath = "user://update.cfg";
    private static bool _checked;
    private static bool _downloading;
    private static VersionResponse? _info;

    /// <summary>The background download under way (or finished, waiting to be installed).</summary>
    internal sealed record Pending(long Id, int Build, string File);
    internal static Pending? Current;
    /// <summary>The dialog's progress line and bar, while it is open.</summary>
    internal static Label? StatusLabel;
    internal static ProgressBar? Bar;
    internal static Button? GoButton;

    internal static GodotObject? Plugin =>
        OS.GetName() == "Android" && Engine.HasSingleton("AppUpdater") ? Engine.GetSingleton("AppUpdater") : null;

    /// <summary>The plugin can download in the background (apps from this version on).</summary>
    private static bool Background => Plugin is { } p && p.HasMethod("startDownload");

    private static async Task<VersionResponse?> Fetch()
    {
        var r = await new HttpGameApi(GameServices.ApiUrl).GetVersion();
        return r.IsSuccess ? r.Value : null;
    }

    /// <summary>Once per run of the app: is there a newer version, or one the server requires?</summary>
    public static async void CheckOnce(MainMenu menu)
    {
        if (_checked) return;
        _checked = true;
        // An update left over from last time (installed or not) is no use now.
        if (FileAccess.FileExists(ApkPath)) DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(ApkPath));
        LoadPending(menu.GetTree());
        _info = await Fetch();
        if (_info == null || !GodotObject.IsInstanceValid(menu)) return;
        if (_info.Protocol != GameVersion.Protocol && GameServices.IsOnline) Show(menu, true);
        // Development builds (0, from the editor) don't nag; neither does one already downloading.
        else if (GameServices.Build > 0 && _info.LatestBuild > GameServices.Build && _info.ApkUrl != null && Current?.Build != _info.LatestBuild) Show(menu, false);
    }

    /// <summary>The server turned this app away: it has to update to play online.</summary>
    public static async void ShowRequired(MainMenu menu)
    {
        if (_info?.ApkUrl == null) _info = await Fetch() ?? _info;
        if (GodotObject.IsInstanceValid(menu)) Show(menu, true);
    }

    // ---------- The download in the background, remembered ----------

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

    // ---------- The dialog ----------

    private static void Show(MainMenu menu, bool required)
    {
        var v = Ui.VBox(18);
        string name = _info?.LatestName is { Length: > 0 } n ? n : _info?.LatestBuild > 0 ? $"build {_info.LatestBuild}" : "";
        v.AddChild(Ui.Paragraph(required
            ? "El juego online ha cambiado y esta versión ya no puede jugar con el servidor. Actualiza para volver a tus ligas (sin conexión puedes seguir jugando)."
            : $"Hay una versión nueva del juego{(name.Length > 0 ? $" ({name})" : "")}. Se instala encima de esta: no pierdes tu sesión ni tus ligas.", 22));
        if (_info?.Notes is { Length: > 0 } notes)
        {
            var box = Ui.Card(Ui.Panel, Ui.Border, 18, 14);
            box.AddChild(Ui.Paragraph(notes.Length > 700 ? notes[..700] + "…" : notes, 19, Ui.TextSecondary));
            v.AddChild(box);
        }
        var status = Ui.Paragraph("", 19, Ui.TextSecondary);
        status.Visible = false;
        v.AddChild(status);
        var bar = new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0.001, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 14), Visible = false };
        v.AddChild(bar);
        var buttons = Ui.HBox(16, v);
        buttons.Alignment = BoxContainer.AlignmentMode.End;
        if (required)
            buttons.AddChild(Ui.Button("JUGAR SIN CONEXIÓN", () => { menu.CloseDialog(); GameServices.UseLocal(); menu.Go(new LoginScreen()); }, Ui.Variant.Ghost, 0, 80));
        else
            buttons.AddChild(Ui.Button("MÁS TARDE", menu.CloseDialog, Ui.Variant.Ghost, 0, 80));
        Button go = null!;
        go = Ui.Button("ACTUALIZAR", () => Download(menu, status, bar, go), Ui.Variant.Primary, 320, 80);
        buttons.AddChild(go);
        StatusLabel = status;
        Bar = bar;
        GoButton = go;
        if (_info?.ApkUrl == null)
        {
            go.Disabled = true;
            status.Visible = true;
            status.Text = "Todavía no hay una versión publicada para descargar. Vuelve a intentarlo en un rato.";
        }
        menu.OpenDialog(v, 1100, required ? "ACTUALIZACIÓN NECESARIA" : "VERSIÓN NUEVA");
        // A download already under way for this version: show how it goes.
        if (Current != null && Current.Build == _info?.LatestBuild) UpdateWatcher.Ensure(menu.GetTree())?.PollNow();
    }

    private static void Download(MainMenu menu, Label status, ProgressBar bar, Button go)
    {
        if (_downloading || _info?.ApkUrl is not { } url) return;
        status.Visible = true;
        var plugin = Plugin;
        // Off Android (or an app built without the plugin): the browser downloads it.
        if (plugin == null)
        {
            OS.ShellOpen(url);
            status.Text = "Se ha abierto la descarga en el navegador.";
            return;
        }
        if (!plugin.Call("canInstall").AsBool())
        {
            status.Text = "Android pide permiso para que Demo Racing instale su actualización: actívalo en la pantalla que se abre y vuelve a pulsar ACTUALIZAR.";
            plugin.Call("openInstallSettings");
            return;
        }
        if (!Background) { DownloadHere(plugin, url, status, bar, go); return; }
        // The same version downloading or downloaded already: pick it up.
        if (Current != null && Current.Build == _info.LatestBuild)
        {
            UpdateWatcher.Ensure(menu.GetTree())?.PollNow(reopen: true);
            return;
        }
        if (Current != null) plugin.Call("cancelDownload", Current.Id);
        string file = $"demo-racing-{_info.LatestBuild}.apk";
        long id = plugin.Call("startDownload", url, file, $"Demo Racing · {(_info.LatestName ?? "versión nueva")}").AsInt64();
        if (id < 0) { status.Text = "Android no ha podido empezar la descarga."; return; }
        Current = new Pending(id, _info.LatestBuild, file);
        SavePending(Current);
        go.Disabled = true;
        bar.Visible = true;
        status.Text = "Descargando… Puedes salir del juego o bloquear el móvil: la descarga sigue y la instalación se abre al volver.";
        UpdateWatcher.Ensure(menu.GetTree());
    }

    /// <summary>Apps from before the background download: the game downloads it itself (in front).</summary>
    private static async void DownloadHere(GodotObject plugin, string url, Label status, ProgressBar bar, Button go)
    {
        _downloading = true;
        go.Disabled = true;
        bar.Visible = true;
        string path = ProjectSettings.GlobalizePath(ApkPath);
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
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
                    if (GodotObject.IsInstanceValid(status))
                    {
                        bar.Value = total > 0 ? (double)done / total : 0;
                        status.Text = Progress(done, total);
                    }
                }
            }
            if (!GodotObject.IsInstanceValid(status)) return;
            status.Text = "Descargado. Confirma la instalación en la pantalla de Android.";
            if (!plugin.Call("install", path).AsBool()) status.Text = "No se ha podido abrir el instalador de Android.";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            if (GodotObject.IsInstanceValid(status)) status.Text = "No se ha podido descargar: " + e.Message;
        }
        finally
        {
            _downloading = false;
            if (GodotObject.IsInstanceValid(go)) go.Disabled = false;
        }
    }

    internal static string Progress(long done, long total) =>
        total > 0 ? $"Descargando… {done / 1048576.0:0.0} de {total / 1048576.0:0.0} MB" : $"Descargando… {done / 1048576.0:0.0} MB";
}

/// <summary>
/// Follows the background download (once a second, in any scene, and as soon as the game comes back to the
/// front): updates the dialog if it is open, and opens the installer when the download is done.
/// </summary>
public partial class UpdateWatcher : Node
{
    private double _wait;
    private long _installedFor = -1;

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
        // Back in the game (the download may have finished meanwhile): look now.
        if (what == NotificationApplicationResumed || what == NotificationApplicationFocusIn) _wait = 0;
    }

    /// <param name="reopen">Open the installer again even if it was opened for this download already (the player asked).</param>
    public void PollNow(bool reopen = false)
    {
        var p = AppUpdate.Current;
        var plugin = AppUpdate.Plugin;
        if (p == null || plugin == null) { QueueFree(); return; }
        var d = plugin.Call("downloadStatus", p.Id).AsGodotDictionary();
        string status = d["status"].AsString();
        long done = d["done"].AsInt64(), total = d["total"].AsInt64();
        var label = AppUpdate.StatusLabel;
        var bar = AppUpdate.Bar;
        bool shown = label != null && IsInstanceValid(label) && label.IsInsideTree();
        if (shown)
        {
            label!.Visible = true;
            bar!.Visible = status is "running" or "pending" or "paused" or "done";
            bar.Value = total > 0 ? (double)done / total : status == "done" ? 1 : 0;
        }
        switch (status)
        {
            case "done":
                if (shown) label!.Text = "Descargado. Confirma la instalación en la pantalla de Android.";
                if (_installedFor != p.Id || reopen)
                {
                    _installedFor = p.Id;
                    if (!plugin.Call("installDownload", p.Id, p.File).AsBool() && shown) label!.Text = "No se ha podido abrir el instalador de Android.";
                }
                if (AppUpdate.GoButton is { } go && IsInstanceValid(go)) { go.Disabled = false; go.Text = "INSTALAR"; }
                break;
            case "failed":
            case "unknown":
                if (shown) label!.Text = "La descarga ha fallado. Pulsa ACTUALIZAR para intentarlo de nuevo.";
                if (AppUpdate.GoButton is { } again && IsInstanceValid(again)) again.Disabled = false;
                AppUpdate.ClearPending();
                QueueFree();
                break;
            default:
                if (shown) label!.Text = AppUpdate.Progress(done, total) + (status == "paused" ? " (en pausa: esperando conexión)" : "") +
                    "\nPuedes salir del juego o bloquear el móvil: la descarga sigue y la instalación se abre al volver.";
                break;
        }
    }
}
