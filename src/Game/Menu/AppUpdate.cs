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
/// (another protocol) it is required to play online, and offline play stays open. ACTUALIZAR downloads the
/// APK into the app's files and hands it to Android's installer (the AppUpdater plugin): it goes in over
/// this one, keeping the session and the leagues. Off Android it opens the download in the browser.
/// </summary>
public static class AppUpdate
{
    private const string ApkPath = "user://update.apk";
    private static bool _checked;
    private static bool _downloading;
    private static VersionResponse? _info;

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
        _info = await Fetch();
        if (_info == null || !GodotObject.IsInstanceValid(menu)) return;
        if (_info.Protocol != GameVersion.Protocol && GameServices.IsOnline) Show(menu, true);
        // Development builds (0, from the editor) don't nag.
        else if (GameServices.Build > 0 && _info.LatestBuild > GameServices.Build && _info.ApkUrl != null) Show(menu, false);
    }

    /// <summary>The server turned this app away: it has to update to play online.</summary>
    public static async void ShowRequired(MainMenu menu)
    {
        if (_info?.ApkUrl == null) _info = await Fetch() ?? _info;
        if (GodotObject.IsInstanceValid(menu)) Show(menu, true);
    }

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
        if (_info?.ApkUrl == null)
        {
            go.Disabled = true;
            status.Visible = true;
            status.Text = "Todavía no hay una versión publicada para descargar. Vuelve a intentarlo en un rato.";
        }
        menu.OpenDialog(v, 1100, required ? "ACTUALIZACIÓN NECESARIA" : "VERSIÓN NUEVA");
    }

    private static async void Download(MainMenu menu, Label status, ProgressBar bar, Button go)
    {
        if (_downloading || _info?.ApkUrl is not { } url) return;
        status.Visible = true;
        // Off Android (or an app built without the plugin): the browser downloads it.
        if (OS.GetName() != "Android" || !Engine.HasSingleton("AppUpdater"))
        {
            OS.ShellOpen(url);
            status.Text = "Se ha abierto la descarga en el navegador.";
            return;
        }
        var plugin = Engine.GetSingleton("AppUpdater");
        if (!plugin.Call("canInstall").AsBool())
        {
            status.Text = "Android pide permiso para que Demo Racing instale su actualización: actívalo en la pantalla que se abre y vuelve a pulsar ACTUALIZAR.";
            plugin.Call("openInstallSettings");
            return;
        }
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
                        status.Text = total > 0 ? $"Descargando… {done / 1048576.0:0.0} de {total / 1048576.0:0.0} MB" : $"Descargando… {done / 1048576.0:0.0} MB";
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
}
