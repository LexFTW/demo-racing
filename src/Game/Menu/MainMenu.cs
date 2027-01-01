using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>A page of the menus. Rebuilt with <see cref="Refresh"/> whenever its data changes.</summary>
public abstract partial class MenuScreen : VBoxContainer
{
    protected MainMenu Menu = null!;

    public void Attach(MainMenu menu)
    {
        Menu = menu;
        SizeFlagsVertical = SizeFlags.ExpandFill;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddThemeConstantOverride("separation", 18);
    }

    /// <summary>Loads data and (re)builds the page.</summary>
    public abstract Task Refresh();

    /// <summary>The league this page belongs to (for realtime), if any.</summary>
    public virtual string? LeagueId => null;

    public virtual void OnRealtime(RealtimeMessage message) { }

    public virtual bool ShowHeader => true;

    /// <summary>A photo behind the whole screen (Inicio, Mis ligas while empty), or none.</summary>
    public virtual string? Photo => null;
    /// <summary>The photo darkened from the left (true, text on the left) or all over.</summary>
    public virtual bool PhotoFromLeft => true;
}

/// <summary>
/// The front end (Inicio, Mis ligas, Crear liga, sala de espera and the league pages), ported from the
/// web client. Root of scenes/Main.tscn; the race scene comes back here.
/// </summary>
public partial class MainMenu : Control
{
    private MarginContainer _root = null!;
    private Control _header = null!;
    private Label _serverLabel = null!;
    private HBoxContainer _userBox = null!;
    private MarginContainer _content = null!;
    private Control _overlay = null!;
    private BusyIndicator _busy = null!;
    private VBoxContainer _toasts = null!;
    private MenuScreen? _screen;
    private Control _photo = null!;
    private readonly List<(Control Item, double Born)> _toastItems = new();
    private double _time;
    private string? _realtimeLeague;

    public IGameApi Api => GameServices.Api;
    public UserSession? User => GameServices.Auth.Current;

    /// <summary>Started only to bake or check a circuit: no menu was built.</summary>
    private bool _tooling;

    public override void _Ready()
    {
        // Desktop tooling: bake or check a circuit's scenery and quit (see TrackBaker).
        if (TrackBaker.Run(this)) { _tooling = true; return; }
        GameServices.Init();
        GraphicsSettings.Load();
        if (GetViewport() is Window w && (OS.HasFeature("mobile") || Array.IndexOf(OS.GetCmdlineUserArgs(), "--mobile") >= 0))
            w.ContentScaleFactor = MenuScale();
        Engine.MaxFps = 60;

        SetAnchorsPreset(LayoutPreset.FullRect);
        Theme = Ui.BuildTheme();
        AddChild(new MenuAudio());
        AddChild(new Backdrop { AnchorRight = 1, AnchorBottom = 1, MouseFilter = MouseFilterEnum.Ignore });
        _photo = new Control { Visible = false, MouseFilter = MouseFilterEnum.Ignore };
        _photo.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_photo);

        _root = new MarginContainer();
        _root.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_root);
        var col = Ui.VBox(14, _root);
        _header = BuildHeader();
        col.AddChild(_header);
        _content = new MarginContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        col.AddChild(_content);

        _overlay = new Control { Visible = false };
        _overlay.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_overlay);
        TouchScroll.RegisterModal(_overlay);

        _busy = new BusyIndicator();
        AddChild(_busy);

        _toasts = Ui.VBox(10);
        _toasts.MouseFilter = MouseFilterEnum.Ignore;
        _toasts.SetAnchorsPreset(LayoutPreset.TopRight);
        _toasts.GrowHorizontal = GrowDirection.Begin;
        _toasts.Position = new Vector2(-40, 110);
        AddChild(_toasts);

        ApplySafeArea();
        GetViewport().SizeChanged += ApplySafeArea;
        GameServices.RealtimeMessage += OnRealtime;
        GameServices.Changed += OnServerChanged;

        if (User == null) Go(new LoginScreen());
        else if (PushNotifications.TakeTapped() is { } tapped) { GameSession.Clear(); Go(tapped); }
        else if (GameSession.LeagueId is { } leagueId) { GameSession.Clear(); Go(new LeagueScreen(leagueId)); }
        else { GameSession.Clear(); Go(new HomeScreen()); }
        AppUpdate.CheckOnce(GetTree());
    }

    public override void _Notification(int what)
    {
        // (Both come on Android when the game returns to the front; the second finds nothing left to do.)
        if ((what == NotificationApplicationResumed || what == NotificationApplicationFocusIn) && _screen != null && !_tooling) PushNotifications.OnResumed(this);
    }

    public override void _ExitTree()
    {
        if (_tooling) return;
        GameServices.RealtimeMessage -= OnRealtime;
        GameServices.Changed -= OnServerChanged;
        // The race scene applies its own scale; hand it a clean window.
        if (GetViewport() is Window w) w.ContentScaleFactor = 1f;
    }

    /// <summary>Canvas width the menus are laid out for (the Paddock's three columns, the garage and its sheet).</summary>
    private const float MenuDesignWidth = 2350;

    /// <summary>
    /// Phones: the menus are scaled so the part of the screen outside the notch is about
    /// <see cref="MenuDesignWidth"/> canvas pixels wide. Wide phones such as a 20:9 screen with a punch-hole
    /// otherwise get the race HUD's 1.12 and the columns crowd each other.
    /// </summary>
    private static float MenuScale()
    {
        var screen = DisplayServer.ScreenGetSize();
        var safe = DisplayServer.GetDisplaySafeArea();
        if (screen.Y <= 0) return 1f;
        float usable = safe.Size.X > 0 ? safe.Size.X : screen.X;
        float stretch = screen.Y / 1080f;
        return Mathf.Clamp(usable / (stretch * MenuDesignWidth), 0.82f, GraphicsSettings.UiScale);
    }

    /// <summary>
    /// Side margin (canvas pixels) that keeps the menus out of a phone's rounded corners: about 6 % of the
    /// screen's short side (the corners' radius on most phones), whatever the safe area says.
    /// </summary>
    public static int RoundedCornerMargin(Vector2I screen, float canvasPerPixel) =>
        (int)(Math.Min(screen.X, screen.Y) * 0.06f * canvasPerPixel);

    private void ApplySafeArea()
    {
        var safe = DisplayServer.GetDisplaySafeArea();
        var screen = DisplayServer.ScreenGetSize();
        var vp = GetViewportRect().Size;
        float sx = screen.X > 0 ? vp.X / screen.X : 1, sy = screen.Y > 0 ? vp.Y / screen.Y : 1;
        int left = 28, top = 18, right = 28, bottom = 18;
        if (safe.Size.X > 0 && OS.HasFeature("mobile"))
        {
            left = Math.Max(left, (int)(safe.Position.X * sx) + 8);
            top = Math.Max(top, (int)(safe.Position.Y * sy) + 4);
            right = Math.Max(right, (int)((screen.X - safe.End.X) * sx) + 8);
            bottom = Math.Max(bottom, (int)((screen.Y - safe.End.Y) * sy) + 4);
        }
        if (OS.HasFeature("mobile") && screen.Y > 0)
        {
            // Rounded screen corners aren't in the safe area: keep the sides clear of them.
            int corner = RoundedCornerMargin(screen, sx);
            left = Math.Max(left, corner);
            right = Math.Max(right, corner);
        }
        _root.AddThemeConstantOverride("margin_left", left);
        _root.AddThemeConstantOverride("margin_top", top);
        _root.AddThemeConstantOverride("margin_right", right);
        _root.AddThemeConstantOverride("margin_bottom", bottom);
    }

    /// <summary>A page over the current screen, under the dialogs and the toasts, with the menu's own margins (notch included).</summary>
    public MarginContainer AddPage(Control page)
    {
        AddChild(page);
        MoveChild(page, _overlay.GetIndex());
        var margin = new MarginContainer();
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        foreach (var side in new[] { "left", "top", "right", "bottom" }) margin.AddThemeConstantOverride("margin_" + side, _root.GetThemeConstant("margin_" + side));
        page.AddChild(margin);
        return margin;
    }

    private Control BuildHeader()
    {
        var bar = Ui.HBox(18);
        bar.CustomMinimumSize = new Vector2(0, 76);
        var logoTex = GD.Load<Texture2D>("res://assets/ui/logo.png");
        var logo = new TextureRect
        {
            Texture = logoTex,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = TextureFilterEnum.LinearWithMipmaps, CustomMinimumSize = new Vector2(176, 76),
        };
        var logoButton = new Button { Flat = true, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(176, 76) };
        logoButton.AddChild(logo);
        logo.SetAnchorsPreset(LayoutPreset.FullRect);
        logoButton.Pressed += () => { if (User != null) Go(new HomeScreen()); };
        bar.AddChild(logoButton);
        _serverLabel = Ui.Caption(GameServices.ServerLabel, 16);
        bar.AddChild(_serverLabel);
        bar.AddChild(Ui.Spacer());
        // The update downloading (or ready to install), when there is one.
        bar.AddChild(new UpdateBadge());
        _userBox = Ui.HBox(14, bar);
        // Settings and signing out live in one menu.
        bar.AddChild(Ui.Button("MENÚ", OpenSettings, Ui.Variant.Ghost, 130, 52));
        return bar;
    }

    /// <summary>The screen's full-bleed photo, darkened so its text reads.</summary>
    public void UpdatePhoto()
    {
        Ui.Clear(_photo);
        _photo.Visible = _screen?.Photo is { } path && ResourceLoader.Exists(path);
        if (!_photo.Visible) return;
        var tex = new TextureRect
        {
            Texture = GD.Load<Texture2D>(_screen!.Photo), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, MouseFilter = MouseFilterEnum.Ignore,
        };
        tex.SetAnchorsPreset(LayoutPreset.FullRect);
        _photo.AddChild(tex);
        Control shade = _screen.PhotoFromLeft
            ? new GradientShade { Tint = Ui.Background, MouseFilter = MouseFilterEnum.Ignore }
            : new ColorRect { Color = new Color(Ui.Background, 0.86f), MouseFilter = MouseFilterEnum.Ignore };
        shade.SetAnchorsPreset(LayoutPreset.FullRect);
        _photo.AddChild(shade);
        var stripe = new ColorRect { Color = Ui.Primary, MouseFilter = MouseFilterEnum.Ignore };
        stripe.SetAnchorsPreset(LayoutPreset.BottomWide);
        stripe.OffsetTop = -8;
        _photo.AddChild(stripe);
    }

    private void UpdateHeader()
    {
        _header.Visible = _screen?.ShowHeader != false;
        Ui.Clear(_userBox);
        if (User is not { } u) return;
        // Just the picture (the Google photo, or the initials): the name doesn't fit on the phone's bar.
        _userBox.AddChild(new AvatarView(u.FullName, u.Avatar, 52));
    }

    /// <summary>A setting: its name and a SÍ / NO button.</summary>
    public static Control Toggle(string label, Func<bool> on, Action toggle)
    {
        var row = Ui.HBox(14);
        row.AddChild(Ui.Expand(Ui.Label(label, 24, Ui.Text, Ui.Bold)));
        Button b = null!;
        void Paint() { b.Text = on() ? "SÍ" : "NO"; b.Modulate = new Color(1, 1, 1, on() ? 1 : 0.55f); }
        b = Ui.Button("", () => { toggle(); Paint(); }, Ui.Variant.Secondary, 150, 64);
        Paint();
        row.AddChild(b);
        return row;
    }

    /// <summary>The menu: who's signed in, music and sounds, notifications, and signing out.</summary>
    public void OpenSettings()
    {
        var v = Ui.VBox(18);
        if (User is { } u)
        {
            var who = Ui.Card(Ui.Surface, null, 20, 14);
            var h = Ui.HBox(18, who);
            h.AddChild(new AvatarView(u.FullName, u.Avatar, 72));
            var t = Ui.Expand(Ui.VBox(2));
            h.AddChild(t);
            t.AddChild(Ui.Label(u.FullName, 26, Ui.Text, Ui.Bold));
            if (!string.IsNullOrEmpty(u.Email)) t.AddChild(Ui.Label(u.Email, 18, Ui.TextMuted));
            t.AddChild(Ui.Caption(GameServices.IsOnline ? "Online · cuenta de Google" : "Sin conexión · en este dispositivo", 15));
            v.AddChild(who);
        }

        v.AddChild(Ui.Caption("Ajustes", 16));
        v.AddChild(Toggle("Música", () => MenuAudio.MusicOn, MenuAudio.ToggleMusic));
        v.AddChild(Toggle("Sonidos", () => MenuAudio.SoundsOn, MenuAudio.ToggleSounds));
        if (PushNotifications.Available)
        {
            var row = Ui.HBox(14, v);
            row.AddChild(Ui.Expand(Ui.Label("Notificaciones", 24, Ui.Text, Ui.Bold)));
            row.AddChild(Ui.Button(PushNotifications.On ? "AJUSTAR" : "ACTIVAR", () => PushNotifications.OpenSettings(this), Ui.Variant.Secondary, 150, 64));
        }

        if (DemoRacing.Online.FeatureFlags.BlindTimer)
        {
            v.AddChild(Ui.Caption("Minijuegos", 16));
            v.AddChild(Ui.Button("CRONÓMETRO A CIEGAS · PRÁCTICA", () => BlindTimerFlow.Practice(this), Ui.Variant.Secondary, 0, 68));
        }

        if (User != null)
        {
            v.AddChild(Ui.Spacer(false));
            v.AddChild(Ui.Button("CERRAR SESIÓN", async () =>
            {
                CloseDialog();
                // This phone stops getting his notifications (the server has to hear it with his session still here).
                if (PushNotifications.Available) await PushNotifications.Leave();
                GameServices.Auth.SignOut();
                Go(new LoginScreen());
            }, Ui.Variant.Danger, 0, 68));
        }
        OpenDialog(v, 640, "Menú");
    }

    /// <summary>Shows a page (replacing the current one) and loads it.</summary>
    public async void Go(MenuScreen screen)
    {
        CloseDialog();
        if (_screen != null) { _content.RemoveChild(_screen); _screen.QueueFree(); }
        _screen = screen;
        screen.Attach(this);
        _content.AddChild(screen);
        UpdateHeader();
        UpdatePhoto();
        string? league = screen.LeagueId;
        if (league != _realtimeLeague)
        {
            GameServices.Realtime.Disconnect();
            if (league != null) GameServices.Realtime.Connect(league);
            _realtimeLeague = league;
        }
        // A short slide-in, like the web's page transition.
        screen.Modulate = new Color(1, 1, 1, 0);
        var tween = CreateTween();
        tween.TweenProperty(screen, "modulate:a", 1f, 0.25f);
        _busy.Begin();
        try { await screen.Refresh(); }
        finally { _busy.End(); }
    }

    public async Task RefreshScreen()
    {
        if (_screen == null) return;
        _busy.Begin();
        try { await _screen.Refresh(); }
        finally { _busy.End(); }
    }

    private void OnRealtime(RealtimeMessage message) => _screen?.OnRealtime(message);

    /// <summary>Signed in with Google or went offline: new server label, and the league socket starts over.</summary>
    private void OnServerChanged()
    {
        _serverLabel.Text = GameServices.ServerLabel;
        _realtimeLeague = null;
    }

    public override void _Process(double delta)
    {
        if (_tooling) return;
        _time += delta;
        GameServices.Realtime.Poll();
        for (int i = _toastItems.Count - 1; i >= 0; i--)
        {
            var (item, born) = _toastItems[i];
            double age = _time - born;
            if (age > 4.5) { item.QueueFree(); _toastItems.RemoveAt(i); continue; }
            item.Modulate = new Color(1, 1, 1, (float)Math.Clamp(Math.Min(age * 6, (4.5 - age) / 0.5), 0, 1));
        }
    }

    // ---------- Feedback ----------

    public enum ToastKind { Info, Success, Error }

    public void Toast(string text, ToastKind kind = ToastKind.Info)
    {
        var color = kind switch { ToastKind.Success => Ui.Success, ToastKind.Error => Ui.Danger, _ => Ui.Secondary };
        MenuAudio.Play(kind == ToastKind.Error ? MenuAudio.Sfx.Error : MenuAudio.Sfx.Notify);
        var card = Ui.Card(new Color(0.06f, 0.08f, 0.11f, 0.97f), color, 22, 14);
        card.MouseFilter = MouseFilterEnum.Ignore;
        card.CustomMinimumSize = new Vector2(520, 0);
        var l = Ui.Paragraph(text, 21, Ui.Text);
        card.AddChild(l);
        _toasts.AddChild(card);
        _toastItems.Add((card, _time));
    }

    /// <summary>Awaits an API call; on failure shows the error and returns null.</summary>
    public async Task<T?> Call<T>(Task<ApiResult<T>> call, bool toastOnError = true) where T : class
    {
        _busy.Begin();
        ApiResult<T> result;
        try { result = await call; }
        finally { _busy.End(); }
        if (result.IsSuccess) return result.Value;
        // The server plays another version of the online game: this app has to update first.
        if (result.Error?.Name == GameVersion.UpgradeRequired)
        {
            if (AppUpdate.State == AppUpdate.Phase.None) Toast("Hay una versión nueva del juego: se está descargando para que puedas jugar online", ToastKind.Info);
            AppUpdate.OnUpgradeRequired(GetTree());
            return null;
        }
        if (toastOnError) Toast(result.Error?.Message ?? "Ha ocurrido un error inesperado", ToastKind.Error);
        return null;
    }

    /// <summary>Shows the loading ring while some other work runs (pair with <see cref="EndBusy"/>).</summary>
    public void BeginBusy() => _busy.Begin();
    public void EndBusy() => _busy.End();

    // ---------- Dialogs ----------

    /// <summary>Opens a modal card over a dimmed page. Tapping outside closes it.</summary>
    public PanelContainer OpenDialog(Control content, float width = 1100, string? title = null)
    {
        CloseDialog();
        _overlay.Visible = true;
        var dim = new ColorRect { Color = new Color(0, 0, 0, 0.7f) };
        dim.SetAnchorsPreset(LayoutPreset.FullRect);
        dim.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: false } or InputEventScreenTouch { Pressed: false }) CloseDialog();
        };
        _overlay.AddChild(dim);
        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(LayoutPreset.FullRect);
        _overlay.AddChild(center);
        var card = Ui.Card(Ui.Background2, new Color(1, 1, 1, 0.12f), 30, 24);
        float maxH = GetViewportRect().Size.Y - 60;
        card.CustomMinimumSize = new Vector2(Math.Min(width, GetViewportRect().Size.X - 60), 0);
        var col = Ui.VBox(16, card);
        if (title != null)
        {
            var head = Ui.HBox(12, col);
            head.AddChild(Ui.Expand(Ui.Title(title, 32)));
            head.AddChild(Ui.Button("×", CloseDialog, Ui.Variant.Ghost, 64, 56));
        }
        // Long dialogs scroll inside the screen height.
        var scroll = Ui.Scroll(content);
        scroll.CustomMinimumSize = new Vector2(0, Math.Min(content.GetCombinedMinimumSize().Y + 8, maxH - 140));
        col.AddChild(scroll);
        center.AddChild(card);
        content.Resized += () => scroll.CustomMinimumSize = new Vector2(0, Math.Min(content.GetCombinedMinimumSize().Y + 8, maxH - 140));
        return card;
    }

    /// <summary>Opens a full-screen page over everything (a mini-game); <see cref="CloseDialog"/> closes it.</summary>
    public void OpenFullScreen(Control content)
    {
        CloseDialog();
        _overlay.Visible = true;
        content.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _overlay.AddChild(content);
    }

    /// <summary>A dialog (or a full-screen page) is up.</summary>
    public bool DialogOpen => _overlay.Visible;

    public void CloseDialog()
    {
        if (_overlay == null) return;
        Ui.Clear(_overlay);
        _overlay.Visible = false;
    }

    // ---------- Scenes ----------

    /// <summary>Opens the race scene for a league weekend (or a quick race when <paramref name="leagueId"/> is null).</summary>
    public void LaunchRace(string? leagueId, string? playerTeamId, Dictionary<string, List<string>>? lineup, string? trackId = null, int? round = null, List<LeagueCarResponse>? cars = null, string? eraId = null, Dictionary<string, Dictionary<string, int>>? trained = null, string? liveLeagueTeamId = null)
    {
        GameSession.Live = liveLeagueTeamId != null;
        GameSession.LeagueTeamId = liveLeagueTeamId;
        GameSession.Trained = trained;
        GameSession.Cars = cars;
        CarDecals.UseLeague(leagueId != null ? cars : null);
        GameSession.EraId = eraId;
        GameSession.LeagueId = leagueId;
        GameSession.PlayerTeamId = playerTeamId;
        GameSession.Lineup = lineup;
        GameSession.TrackId = trackId;
        GameSession.Round = round;
        GetTree().ChangeSceneToFile(GameSession.RaceScene);
    }
}

/// <summary>Dark backdrop with a red speed stripe, drawn once.</summary>
public partial class Backdrop : Control
{
    public override void _Draw()
    {
        var s = Size;
        DrawRect(new Rect2(Vector2.Zero, s), Ui.Background);
        // Soft vertical light toward the top.
        for (int i = 0; i < 24; i++)
        {
            float t = i / 24f;
            DrawRect(new Rect2(0, t * s.Y * 0.6f, s.X, s.Y * 0.6f / 24 + 1), new Color(0.12f, 0.16f, 0.22f, 0.35f * (1 - t)));
        }
        // Racing stripes in the corner.
        var red = new Color(Ui.Primary, 0.16f);
        for (int k = 0; k < 3; k++)
        {
            float x = s.X - 520 + k * 70;
            DrawColoredPolygon(new[] { new Vector2(x, s.Y), new Vector2(x + 34, s.Y), new Vector2(x + 34 + 380, 0), new Vector2(x + 380, 0) }, new Color(red, red.A * (1 - k * 0.3f)));
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationResized) QueueRedraw();
    }
}
