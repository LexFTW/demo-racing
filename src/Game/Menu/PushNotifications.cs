using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Phone notifications of the online leagues (Android, the PushNotifications plugin): the manager is asked
/// once, when he has a league; then every start tells the server where to send them
/// (<see cref="Sync"/>). The menu's settings switch them on and off, all or by kind (<see cref="PushKind"/>).
/// A tapped notification opens its league on the screen it was about (<see cref="TakeTapped"/>).
/// What he chose is kept in user://push.cfg.
/// </summary>
public static class PushNotifications
{
    private const string Path = "user://push.cfg";
    private static ConfigFile? _cfg;
    private static bool _syncing, _askedNow;
    /// <summary>This phone's token, once the server has it.</summary>
    private static string _token = "";
    private static bool _connected;
    private static Action<bool>? _permission;
    private static Action<string?>? _tokenReady;

    private static ConfigFile Cfg
    {
        get { if (_cfg == null) { _cfg = new ConfigFile(); _cfg.Load(Path); } return _cfg; }
    }

    private static GodotObject? Plugin =>
        OS.GetName() == "Android" && Engine.HasSingleton("PushNotifications") ? Engine.GetSingleton("PushNotifications") : null;

    /// <summary>Only in the app, and playing online: the server is who sends them.</summary>
    public static bool Available => Plugin != null && GameServices.IsOnline;

    /// <summary>The manager wants them (null = not asked yet).</summary>
    public static bool? Wanted
    {
        get => Cfg.HasSectionKey("push", "on") ? (bool)Cfg.GetValue("push", "on") : null;
        private set { Cfg.SetValue("push", "on", value ?? false); Cfg.Save(Path); }
    }

    /// <summary>On, and the phone lets them through.</summary>
    public static bool On => Wanted == true && Plugin?.Call("state").AsString() == "granted";

    public static List<string> Off => ((string)Cfg.GetValue("push", "off", "")).Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();

    public static void SetKind(string kind, bool on)
    {
        var off = Off.Where(k => k != kind).ToList();
        if (!on) off.Add(kind);
        Cfg.SetValue("push", "off", string.Join(",", off));
        Cfg.Save(Path);
        _ = Sync();
    }

    private static HttpGameApi? Server => GameServices.Api as HttpGameApi;

    private static void Connect(GodotObject plugin)
    {
        if (_connected) return;
        _connected = true;
        // (The plugin answers from Android's threads: on to the game's.)
        plugin.Connect("permission_answered", Callable.From<bool>(ok => Callable.From(() => { _permission?.Invoke(ok); _permission = null; }).CallDeferred()));
        plugin.Connect("token_ready", Callable.From<string>(t => Callable.From(() => { _tokenReady?.Invoke(t); _tokenReady = null; }).CallDeferred()));
        plugin.Connect("token_failed", Callable.From<string>(e => Callable.From(() => { GD.PushWarning("Push: " + e); _tokenReady?.Invoke(null); _tokenReady = null; }).CallDeferred()));
    }

    /// <summary>Tells the server where this phone is and what it wants. Null when done; otherwise, what went wrong.</summary>
    public static async Task<string?> Sync()
    {
        if (!Available || Wanted != true || Plugin is not { } plugin || Server is not { } server) return "Las notificaciones son para las ligas online";
        if (plugin.Call("state").AsString() != "granted") return "Android no deja que el juego envíe notificaciones";
        if (_syncing) return null;
        _syncing = true;
        try
        {
            Connect(plugin);
            if (_token.Length == 0)
            {
                var config = await server.GetPushConfig();
                if (config.Value is not { } c) return config.Error?.Message ?? "El servidor no responde";
                plugin.Call("configure", c.ProjectId, c.AppId, c.ApiKey, c.SenderId);
                var got = new TaskCompletionSource<string?>();
                _tokenReady = t => got.TrySetResult(t);
                plugin.Call("fetchToken");
                await Task.WhenAny(got.Task, Task.Delay(20000));
                if (!got.Task.IsCompleted || got.Task.Result is not { Length: > 0 } token) return "Google no ha dado acceso a las notificaciones. Inténtalo más tarde";
                _token = token;
            }
            var r = await server.RegisterDevice(new PushDeviceRequest { Token = _token, Build = GameServices.Build, Off = Off });
            return r.IsSuccess ? null : r.Error?.Message ?? "El servidor no responde";
        }
        finally { _syncing = false; }
    }

    /// <summary>Switches them on: Android's permission if it is missing, and this phone to the server.</summary>
    public static async Task<string?> TurnOn()
    {
        if (Plugin is not { } plugin) return "Solo en el móvil";
        Connect(plugin);
        string state = plugin.Call("state").AsString();
        if (state == "ask")
        {
            var answer = new TaskCompletionSource<bool>();
            _permission = ok => answer.TrySetResult(ok);
            plugin.Call("askPermission");
            if (!await answer.Task) { Wanted = false; return "Sin el permiso de Android no podemos avisarte"; }
        }
        else if (state == "denied")
        {
            // Android no longer asks: only its settings can.
            Wanted = true;
            plugin.Call("openSettings");
            return "Activa las notificaciones del juego en los ajustes de Android y vuelve";
        }
        Wanted = true;
        return await Sync();
    }

    public static async Task TurnOff()
    {
        Wanted = false;
        await Leave();
    }

    /// <summary>This phone gets no more: switched off, or the manager signs out (call it before his session goes).</summary>
    public static async Task Leave()
    {
        string token = _token;
        _token = "";
        if (token.Length > 0 && Server is { } server) await server.RemoveDevice(token);
        Plugin?.Call("forgetToken");
    }

    public static async Task<string?> Test()
    {
        if (await Sync() is { } problem) return problem;
        if (Server is not { } server) return "Sin conexión";
        var r = await server.SendTestPush();
        return r.IsSuccess ? null : r.Error?.Message ?? "El servidor no responde";
    }

    // ---------- In the menus ----------

    /// <summary>The manager has online leagues: keep the server up to date or, the first time, ask him.</summary>
    public static async void Offer(MainMenu menu)
    {
        if (!Available) return;
        if (Wanted is { } wanted)
        {
            if (wanted) await Sync();
            return;
        }
        if (_askedNow || menu.DialogOpen || Server is not { } server) return;
        // Nothing to offer while the server can't send them.
        if (!(await server.GetPushConfig()).IsSuccess || menu.DialogOpen || Wanted != null) return;
        _askedNow = true;
        menu.OpenDialog(Invitation(menu), 860, "¿Te avisamos?");
    }

    /// <summary>What they are for, and the two answers.</summary>
    public static Control Invitation(MainMenu menu)
    {
        var v = Ui.VBox(16);
        v.AddChild(Ui.Paragraph("Te enviamos una notificación cuando pase algo en tus ligas, para que entres a tiempo.", 22, Ui.TextSecondary));
        foreach (var (kind, text) in new[]
        {
            (PushKind.Race, "El día de carrera y cuando se abre la sala previa"),
            (PushKind.Factory, "Piezas terminadas y obras acabadas en la sede"),
            (PushKind.Market, "Subastas, ofertas y turnos para negociar"),
            (PushKind.Decisions, "Votaciones y mensajes de tu equipo por contestar"),
        })
        {
            var card = Ui.Card(Ui.Panel, Ui.Border, 20, 12);
            var c = Ui.VBox(2, card);
            c.AddChild(Ui.Label(PushKind.All.First(k => k.Id == kind).Name, 22, Ui.Text, Ui.Bold));
            c.AddChild(Ui.Label(text, 18, Ui.TextMuted));
            v.AddChild(card);
        }
        v.AddChild(Ui.Label($"De noche, de {LocalGameApi.PushQuietFrom}:00 a {LocalGameApi.PushQuietTo}:00, solo suenan tus carreras. Puedes cambiarlo en el menú.", 17, Ui.TextMuted));
        var h = Ui.HBox(14, v);
        h.AddChild(Ui.Expand(Ui.Button("AHORA NO", () => { Wanted = false; menu.CloseDialog(); }, Ui.Variant.Secondary, 0, 72)));
        h.AddChild(Ui.Expand(Ui.Button("ACTIVAR", async () =>
        {
            menu.CloseDialog();
            string? problem = await TurnOn();
            menu.Toast(problem ?? "Notificaciones activadas", problem == null ? MainMenu.ToastKind.Success : MainMenu.ToastKind.Error);
        }, Ui.Variant.Primary, 0, 72)));
        return v;
    }

    /// <summary>The settings: all of them on or off, each kind, and a try.</summary>
    public static void OpenSettings(MainMenu menu)
    {
        var v = Ui.VBox(14);
        v.AddChild(Ui.Paragraph($"Lo que pasa en tus ligas online, aunque no estés jugando. De noche, de {LocalGameApi.PushQuietFrom}:00 a {LocalGameApi.PushQuietTo}:00, solo suenan tus carreras.", 20, Ui.TextSecondary));
        v.AddChild(MainMenu.Toggle("Notificaciones", () => On, async () =>
        {
            string? problem = null;
            if (On) await TurnOff(); else problem = await TurnOn();
            if (problem != null) menu.Toast(problem, MainMenu.ToastKind.Error);
            OpenSettings(menu);
        }));
        if (On)
        {
            v.AddChild(Ui.Caption("Qué te avisamos", 16));
            foreach (var (id, name) in PushKind.All) v.AddChild(MainMenu.Toggle(name, () => !Off.Contains(id), () => SetKind(id, Off.Contains(id))));
            v.AddChild(Ui.Spacer(false));
            v.AddChild(Ui.Button("ENVIARME UNA DE PRUEBA", async () =>
            {
                string? problem = await Test();
                menu.Toast(problem ?? "Enviada: te llegará en unos segundos", problem == null ? MainMenu.ToastKind.Success : MainMenu.ToastKind.Error);
            }, Ui.Variant.Secondary, 0, 68));
        }
        menu.OpenDialog(v, 640, "Notificaciones");
    }

    /// <summary>The league of the notification just tapped, on the screen it was about (null = none was).</summary>
    public static LeagueScreen? TakeTapped()
    {
        if (Plugin is not { } plugin || GameServices.Auth.Current == null || !GameServices.IsOnline) return null;
        string opened = plugin.Call("takeOpened").AsString();
        if (opened.Length == 0) return null;
        var parts = opened.Split('|');
        return new LeagueScreen(parts[0], LeagueScreen.PageOf(parts.Length > 1 ? parts[1] : ""));
    }

    /// <summary>The game is back in front: a notification may have brought it, or the permission may have been given in the settings.</summary>
    public static void OnResumed(MainMenu menu)
    {
        if (TakeTapped() is { } screen) menu.Go(screen);
        else if (_token.Length == 0 && On && Available) _ = Sync();
    }
}
