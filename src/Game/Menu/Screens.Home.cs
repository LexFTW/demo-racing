using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Domain;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Inicio: the photo full screen, the logo, one line and "Entrar con Google"; playing offline (a name, on
/// this device) is a quiet link that swaps in the name field. A manager who signed in before skips it.
/// </summary>
public partial class LoginScreen : MenuScreen
{
    public override bool ShowHeader => false;
    public override string? Photo => "res://assets/ui/home/search-leagues.jpg";

    private bool _offline;

    public override Task Refresh()
    {
        Ui.Clear(this);
        var margin = new MarginContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        margin.AddThemeConstantOverride("margin_left", 110);
        AddChild(margin);
        var col = Ui.VBox(34);
        col.Alignment = BoxContainer.AlignmentMode.Center;
        col.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        col.CustomMinimumSize = new Vector2(680, 0);
        margin.AddChild(col);

        col.AddChild(new TextureRect
        {
            Texture = GD.Load<Texture2D>("res://assets/ui/logo.png"), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspect, CustomMinimumSize = new Vector2(500, 218), SizeFlagsHorizontal = SizeFlags.ShrinkBegin,
        });
        col.AddChild(Ui.Paragraph("Dirige tu escudería y compite contra tus amigos.", 34, new Color("C9CCD6")));

        if (!_offline)
        {
            Button google = null!;
            async void Google()
            {
                google.Disabled = true;
                google.Text = Engine.HasSingleton("GoogleSignIn") ? "ENTRANDO…" : "ESPERANDO A GOOGLE…";
                var r = await GameServices.SignInWithGoogle();
                if (!IsInstanceValid(google)) return;
                google.Disabled = false;
                google.Text = "ENTRAR CON GOOGLE";
                if (r.IsFailure) { Menu.Toast(r.Error!.Message, MainMenu.ToastKind.Error); return; }
                Menu.Go(new HomeScreen());
            }
            google = Ui.Button("ENTRAR CON GOOGLE", Google, Ui.Variant.Primary, 660, 100);
            google.AddThemeFontSizeOverride("font_size", 28);
            // White, as Google's own buttons are.
            google.AddThemeStyleboxOverride("normal", Ui.Box(Colors.White, 10, 0, 0, null, 0));
            google.AddThemeStyleboxOverride("hover", Ui.Box(new Color("E8EAED"), 10, 0, 0, null, 0));
            google.AddThemeStyleboxOverride("pressed", Ui.Box(new Color("D2D5DA"), 10, 0, 0, null, 0));
            google.AddThemeStyleboxOverride("disabled", Ui.Box(new Color("C9CCD6"), 10, 0, 0, null, 0));
            foreach (var k in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_disabled_color" }) google.AddThemeColorOverride(k, Ui.Background);
            google.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
            col.AddChild(google);
            col.AddChild(Link("Jugar sin conexión  ›", () => { _offline = true; _ = Refresh(); }));
        }
        else
        {
            var f = Ui.VBox(10, col);
            f.AddChild(Ui.Label("NOMBRE DE MANAGER", 22, new Color("C9CCD6"), Ui.Bold));
            var name = new LineEdit { PlaceholderText = "Tu nombre", CustomMinimumSize = new Vector2(660, 92), MaxLength = 32, SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
            name.AddThemeFontSizeOverride("font_size", 32);
            if (GameServices.Local?.Snapshot.Users.FirstOrDefault(u => !u.IsBot) is { } known) name.Text = known.FullName;
            f.AddChild(name);
            async void SignIn()
            {
                GameServices.UseLocal();
                var r = await GameServices.Auth.SignIn(name.Text);
                if (r.IsFailure) { Menu.Toast(r.Error!.Message, MainMenu.ToastKind.Error); return; }
                Menu.Go(new HomeScreen());
            }
            name.TextSubmitted += _ => SignIn();
            var go = Ui.Button("EMPEZAR  ›", SignIn, Ui.Variant.Primary, 660, 100);
            go.AddThemeFontSizeOverride("font_size", 28);
            go.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
            col.AddChild(go);
            var note = Ui.Paragraph("Las ligas se guardan en este dispositivo. Para jugar online con otros managers, entra con Google.", 22, Ui.TextMuted);
            note.CustomMinimumSize = new Vector2(660, 0);
            note.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
            col.AddChild(note);
            col.AddChild(Link("‹  Volver", () => { _offline = false; _ = Refresh(); }));
        }
        return Task.CompletedTask;
    }

    /// <summary>A quiet text link (a flat button, so it still has a big touch area).</summary>
    public static Button Link(string text, Action onPressed)
    {
        var b = new Button { Text = text, Flat = true, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 64), SizeFlagsHorizontal = SizeFlags.ShrinkBegin, Alignment = HorizontalAlignment.Left };
        b.AddThemeFontSizeOverride("font_size", 26);
        b.AddThemeColorOverride("font_color", new Color("C9CCD6"));
        b.AddThemeColorOverride("font_hover_color", Ui.Text);
        b.Pressed += onPressed;
        return b;
    }
}

/// <summary>
/// Mis ligas: one big card per league in the colour of the manager's team, with what comes next and how he
/// is doing (the whole card opens it), then "Crear liga", "Unirse con código" and the quick race. Without
/// leagues, a welcome over the photo.
/// </summary>
public partial class HomeScreen : MenuScreen
{
    private List<LeagueCardResponse>? _cards;
    private List<TeamResponse> _teams = new();

    public override string? Photo => _cards is { Count: 0 } ? "res://assets/ui/home/search-leagues.jpg" : null;
    public override bool PhotoFromLeft => false;

    public override async Task Refresh()
    {
        string me = Menu.User?.UserId ?? "";
        _cards = await Menu.Call(Menu.Api.GetLeagueCards(me)) ?? new();
        _teams = await Menu.Call(Menu.Api.GetTeams()) ?? new();
        Ui.Clear(this);
        Menu.UpdatePhoto();
        if (_cards.Count == 0) { Welcome(); return; }

        AddChild(Ui.Title("Mis ligas", 46));
        var row = Ui.HBox(22, this);
        row.CustomMinimumSize = new Vector2(0, 740);
        var strip = Ui.HBox(22);
        strip.SizeFlagsVertical = SizeFlags.ExpandFill;
        // The cards keep their width; when they don't fit, the row scrolls sideways (drag with the finger).
        // Few cards fill the width.
        bool fill = _cards.Count <= 2;
        strip.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var scroll = new TouchScroll { HorizontalScrollMode = ScrollContainer.ScrollMode.Auto, VerticalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(strip);
        row.AddChild(scroll);
        foreach (var c in _cards)
        {
            var card = LeagueCard(c, fill);
            if (!Menu.Api.IsLocal) { strip.AddChild(card); continue; }
            // Offline: the league lives on this device, so it can be deleted.
            var col = Ui.VBox(10);
            col.SizeFlagsHorizontal = card.SizeFlagsHorizontal;
            col.SizeFlagsVertical = SizeFlags.ExpandFill;
            col.AddChild(card);
            var delete = Ui.Button("BORRAR LIGA", () => ConfirmDelete(c.League), Ui.Variant.Ghost, 0, 56);
            delete.AddThemeColorOverride("font_color", Ui.Danger);
            col.AddChild(delete);
            strip.AddChild(col);
        }

        var side = Ui.VBox(18, row);
        side.CustomMinimumSize = new Vector2(380, 0);
        var create = Ui.Button("+   CREAR LIGA", () => Menu.Go(new CreateLeagueScreen()), Ui.Variant.Ghost, 380, 0);
        create.SizeFlagsVertical = SizeFlags.ExpandFill;
        create.AddThemeFontSizeOverride("font_size", 30);
        side.AddChild(create);
        side.AddChild(Ui.Button("UNIRSE CON CÓDIGO", OpenJoin, Ui.Variant.Secondary, 380, 96));
        side.AddChild(Ui.Button("CARRERA RÁPIDA", () => Menu.LaunchRace(null, null, null), Ui.Variant.Secondary, 380, 96));
    }

    private void Welcome()
    {
        var center = new CenterContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        AddChild(center);
        var v = Ui.VBox(26, center);
        v.AddChild(Ui.Label("Tu primera temporada te espera", 68, Ui.Text, Ui.Black, HorizontalAlignment.Center));
        v.AddChild(Ui.Label("Crea una liga e invita a tus amigos, o entra en la de alguien con su código.", 30, new Color("C9CCD6"), null, HorizontalAlignment.Center));
        var b = Ui.HBox(24, v);
        b.Alignment = BoxContainer.AlignmentMode.Center;
        b.AddChild(Ui.Button("+  CREAR LIGA", () => Menu.Go(new CreateLeagueScreen()), Ui.Variant.Primary, 450, 104));
        b.AddChild(Ui.Button("UNIRSE CON CÓDIGO", OpenJoin, Ui.Variant.Secondary, 450, 104));
        var link = LoginScreen.Link("o prueba una carrera rápida  ›", () => Menu.LaunchRace(null, null, null));
        link.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        v.AddChild(link);
    }

    /// <summary>Width of a league card (its widest line, "MUNDIAL DE CONSTRUCTORES" and the GP name, fit in it).</summary>
    private const float CardWidth = 470;

    /// <summary>A league: the team's colour and initials on top, then the league, what's next and the standing.</summary>
    private Control LeagueCard(LeagueCardResponse c, bool fill)
    {
        var team = c.TeamId != null ? _teams.FirstOrDefault(t => t.Id == c.TeamId) : null;
        var color = team != null ? new Color(team.Branding.PrimaryColor) : Ui.SurfaceLight;
        var ink = color.Luminance > 0.55f ? Ui.Background : Ui.Text;
        var button = new Button { FocusMode = FocusModeEnum.None, ClipContents = true, SizeFlagsVertical = SizeFlags.ExpandFill };
        // A Button doesn't take its size from what it holds: give it a width its content fits in.
        button.CustomMinimumSize = new Vector2(CardWidth, 0);
        if (fill) button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        button.AddThemeStyleboxOverride("normal", Ui.Box(Ui.Panel, 16, 0, 0, Ui.Border));
        button.AddThemeStyleboxOverride("hover", Ui.Box(Ui.Surface, 16, 0, 0, color));
        button.AddThemeStyleboxOverride("pressed", Ui.Box(Ui.Surface, 16, 0, 0, color));
        button.Pressed += () => Open(c.League);
        var v = Ui.VBox(0, button);
        v.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        v.MouseFilter = MouseFilterEnum.Ignore;

        var band = new PanelContainer { CustomMinimumSize = new Vector2(0, 210), MouseFilter = MouseFilterEnum.Ignore };
        var bandBox = Ui.Box(color, 16, 0, 0, null, 0);
        bandBox.CornerRadiusBottomLeft = bandBox.CornerRadiusBottomRight = 0;
        band.AddThemeStyleboxOverride("panel", bandBox);
        v.AddChild(band);
        var bm = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        foreach (var (side, px) in new[] { ("left", 30), ("right", 30), ("bottom", 18), ("top", 18) }) bm.AddThemeConstantOverride("margin_" + side, px);
        band.AddChild(bm);
        var bh = Ui.HBox(12, bm);
        var abbr = Ui.Label(team?.Branding.Abbreviation ?? "?", 92, ink, Ui.Black);
        abbr.SizeFlagsVertical = SizeFlags.ShrinkEnd;
        bh.AddChild(abbr);
        var tn = Ui.Label(team?.Name ?? "Sin escudería", 24, ink, Ui.Bold, HorizontalAlignment.Right);
        tn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        tn.ClipText = true;
        tn.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        tn.CustomMinimumSize = new Vector2(60, 0);
        tn.SizeFlagsVertical = SizeFlags.ShrinkEnd;
        bh.AddChild(tn);

        var body = new MarginContainer { SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
        foreach (var (side, px) in new[] { ("left", 30), ("right", 30), ("bottom", 26), ("top", 24) }) body.AddThemeConstantOverride("margin_" + side, px);
        v.AddChild(body);
        var bv = Ui.VBox(10, body);
        var name = Ui.Label(c.League.Name, 38, Ui.Text, Ui.Black);
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        name.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        name.CustomMinimumSize = new Vector2(200, 0);
        bv.AddChild(name);
        var meta = Ui.Label($"T{c.League.SeasonNumber} · {c.League.Players.Count} / {c.League.MaxPlayers} managers", 23, Ui.TextSecondary);
        meta.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        meta.CustomMinimumSize = new Vector2(200, 0);
        bv.AddChild(meta);
        var next = Ui.Label(c.Next, 26, c.Urgent ? Ui.Warning : Ui.Text, Ui.Bold);
        next.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        next.CustomMinimumSize = new Vector2(200, 0);
        bv.AddChild(next);
        bv.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
        var foot = Ui.VBox(8, bv);
        if (c.Messages > 0)
        {
            var badge = Ui.Card(Ui.Primary, null, 16, 4);
            badge.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
            badge.AddChild(Ui.Label($"{c.Messages} mensaje{(c.Messages > 1 ? "s" : "")}", 22, Ui.Text, Ui.Bold));
            foot.AddChild(badge);
        }
        var pos = Ui.VBox(0, foot);
        if (c.Position > 0)
        {
            pos.AddChild(Ui.Label($"{c.Position}.º", 66, Ui.Text, Ui.Black));
            pos.AddChild(Ui.Label("MUNDIAL DE CONSTRUCTORES", 18, Ui.TextSecondary, Ui.Bold));
        }
        else pos.AddChild(Ui.Label(c.League.Status == LeagueStatus.Waiting ? "ESPERANDO" : "SIN EMPEZAR", 20, Ui.TextMuted, Ui.Bold));
        foreach (var n in button.FindChildren("*", "", true, false).OfType<Control>()) n.MouseFilter = MouseFilterEnum.Ignore;
        return button;
    }

    public static string StatusLabel(string status) => status switch
    {
        LeagueStatus.Waiting => "SALA DE ESPERA",
        LeagueStatus.DriverAuction => "SUBASTA DE PILOTOS",
        LeagueStatus.StaffNegotiations => "NEGOCIACIÓN DE PERSONAL",
        LeagueStatus.Preseason => "PRETEMPORADA",
        LeagueStatus.Season => "TEMPORADA",
        LeagueStatus.Offseason => "FIN DE TEMPORADA",
        LeagueStatus.Closed => "FINALIZADA",
        _ => status.ToUpperInvariant(),
    };

    public static Control StatusPill(string status)
    {
        var color = status == LeagueStatus.Waiting ? Ui.Warning : status == LeagueStatus.Closed ? Ui.TextMuted : Ui.Success;
        var p = Ui.Card(new Color(color, 0.12f), new Color(color, 0.6f), 14, 6);
        var h = Ui.HBox(8, p);
        h.AddChild(new ColorRect { Color = color, CustomMinimumSize = new Vector2(10, 10), SizeFlagsVertical = SizeFlags.ShrinkCenter });
        h.AddChild(Ui.Label(StatusLabel(status), 16, color, Ui.Bold));
        return p;
    }

    private static string Initials(string name)
    {
        var words = name.Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
        return words.Length >= 2 ? $"{words[0][0]}{words[1][0]}".ToUpperInvariant() : name[..System.Math.Min(2, name.Length)].ToUpperInvariant();
    }

    private void Open(LeagueResponse league) =>
        Menu.Go(league.Status == LeagueStatus.Waiting ? new LobbyScreen(league.Id) : new LeagueScreen(league.Id));

    private static Control ActionCard(string title, string text, string action, Color accent, System.Action onPressed, string? image = null)
    {
        Control card;
        HBoxContainer h;
        if (image != null)
        {
            var (ic, content) = Ui.ImageCard(image, Ui.Background, new Color(accent, 0.45f));
            card = ic;
            h = Ui.HBox(20, content);
        }
        else
        {
            var pc = Ui.Card(Ui.Panel, new Color(accent, 0.45f), 26, 22);
            card = pc;
            h = Ui.HBox(20, pc);
        }
        card.SizeFlagsVertical = SizeFlags.ExpandFill;
        var stripe = new ColorRect { Color = accent, CustomMinimumSize = new Vector2(6, 0) };
        h.AddChild(stripe);
        var v = Ui.VBox(8, h);
        v.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        v.AddChild(Ui.Title(title, 30));
        var p = Ui.Paragraph(text, 18, Ui.Text);
        p.CustomMinimumSize = new Vector2(420, 0);
        p.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        v.AddChild(p);
        var b = Ui.Button(action + "  ›", onPressed, Ui.Variant.Ghost, 0, 58);
        b.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        v.AddChild(b);
        return card;
    }

    /// <summary>Asks before deleting an offline league (it can't be undone).</summary>
    private void ConfirmDelete(LeagueResponse league)
    {
        var v = Ui.VBox(18);
        var text = Ui.Paragraph($"Se borrará «{league.Name}» de este dispositivo con todo lo que tiene: temporadas, resultados, pilotos, coches y personal. No se puede deshacer.");
        v.AddChild(text);
        var row = Ui.HBox(16, v);
        var cancel = Ui.Button("CANCELAR", () => Menu.CloseDialog(), Ui.Variant.Secondary, 0, 70);
        cancel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(cancel);
        var ok = Ui.Button("BORRAR", async () =>
        {
            Menu.CloseDialog();
            var result = await Menu.Api.DeleteLeague(league.Id);
            if (!result.IsSuccess) { Menu.Toast(result.Error?.Message ?? "No se ha podido borrar la liga", MainMenu.ToastKind.Error); return; }
            Menu.Toast($"Liga «{league.Name}» borrada", MainMenu.ToastKind.Success);
            await Refresh();
        }, Ui.Variant.Danger, 0, 70);
        ok.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(ok);
        Menu.OpenDialog(v, 760, "¿Borrar la liga?");
    }

    private void OpenJoin()
    {
        var v = Ui.VBox(16);
        v.AddChild(Ui.Paragraph("Introduce el código de invitación de 6 caracteres que te ha pasado el creador de la liga."));
        var code = new LineEdit { PlaceholderText = "Ej. 4XI0O1", MaxLength = 6, CustomMinimumSize = new Vector2(0, 72) };
        code.AddThemeFontSizeOverride("font_size", 34);
        v.AddChild(code);
        async void Join()
        {
            string c = code.Text.Trim().ToUpperInvariant();
            if (c.Length == 0) { Menu.Toast("Escribe el código de invitación", MainMenu.ToastKind.Error); return; }
            // The server finds the league by its code (online and on the device alike).
            var joined = await Menu.Call(Menu.Api.JoinByCode(new AddParticipantRequest { PlayerId = Menu.User!.UserId, JoinCode = c }));
            if (joined == null) return;
            Menu.Toast($"Te has unido a {joined.Name}", MainMenu.ToastKind.Success);
            Menu.Go(new LobbyScreen(joined.Id));
        }
        code.TextSubmitted += _ => Join();
        v.AddChild(Ui.Button("UNIRME", Join, Ui.Variant.Primary, 0, 70));
        Menu.OpenDialog(v, 760, "Unirse a una liga");
    }
}

/// <summary>Crear una liga: name, description, players, visibility.</summary>
public partial class CreateLeagueScreen : MenuScreen
{
    private int _maxPlayers = 10;
    private string _visibility = "public";
    private bool _fillWithAi = true;
    private bool _testMode;
    private readonly HashSet<string> _calendar = new(LeagueCalendar.DefaultOrder);
    private readonly HashSet<int> _raceWeekdays = new() { 0 };
    private int _raceHour = LeagueSchedule.DefaultRaceHour;
    private int _auctionDays = LeagueSchedule.DefaultAuctionDays;
    private int _staffDays = LeagueSchedule.DefaultStaffDays;
    private int _preseasonDays = LeagueSchedule.DefaultPreseasonDays;

    public override Task Refresh()
    {
        Ui.Clear(this);
        var card = Ui.Card(Ui.Panel, null, 34, 26);
        card.SizeFlagsVertical = SizeFlags.ExpandFill;
        AddChild(card);
        var outer = Ui.VBox(14, card);
        outer.AddChild(Ui.Title("Crear una liga", 36));
        outer.AddChild(Ui.Caption("Configura tu campeonato y prepárate para competir"));

        var content = Ui.VBox(26);
        outer.AddChild(Ui.Scroll(content));
        var cols = Ui.HBox(36, content);

        var left = Ui.VBox(14, cols);
        left.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        left.AddChild(Section("Información de la liga", "Define la identidad de tu campeonato"));
        left.AddChild(Ui.Label("Nombre de la liga *", 20, Ui.TextSecondary));
        var name = new LineEdit { PlaceholderText = "Ej. Formula Racing Championship", MaxLength = 48, CustomMinimumSize = new Vector2(0, 70) };
        left.AddChild(name);
        left.AddChild(Ui.Label("Descripción", 20, Ui.TextSecondary));
        var description = new TextEdit { PlaceholderText = "Describe brevemente tu liga...", CustomMinimumSize = new Vector2(0, 170), WrapMode = TextEdit.LineWrappingMode.Boundary };
        left.AddChild(description);

        var right = Ui.VBox(14, cols);
        right.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        right.AddChild(Section("Configuración de la liga", "Define las reglas básicas de acceso"));
        right.AddChild(Ui.Label("Máximo de jugadores", 20, Ui.TextSecondary));
        var stepper = Ui.HBox(12, right);
        var count = Ui.Label(_maxPlayers.ToString(), 40, Ui.Text, Ui.Black, HorizontalAlignment.Center);
        count.CustomMinimumSize = new Vector2(110, 0);
        stepper.AddChild(Ui.Button("−", () => { _maxPlayers = System.Math.Max(2, _maxPlayers - 1); count.Text = _maxPlayers.ToString(); }, Ui.Variant.Secondary, 86, 70));
        stepper.AddChild(count);
        stepper.AddChild(Ui.Button("+", () => { _maxPlayers = System.Math.Min(10, _maxPlayers + 1); count.Text = _maxPlayers.ToString(); }, Ui.Variant.Secondary, 86, 70));
        stepper.AddChild(Ui.Label("de 2 a 10 managers (las escuderías libres las lleva la IA)", 18, Ui.TextMuted));

        right.AddChild(Ui.Label("Plazas sin cubrir", 20, Ui.TextSecondary));
        var seats = Ui.HBox(14, right);
        var ai = Option("Completar con IA", "Puedes iniciar la liga cuando quieras: las plazas que falten las lleva la IA del juego.", "ai");
        var wait = Option("Esperar a todos", "La liga solo empieza cuando se hayan unido todos los managers.", "wait");
        seats.AddChild(ai);
        seats.AddChild(wait);
        void PaintSeats()
        {
            Paint1(ai, _fillWithAi);
            Paint1(wait, !_fillWithAi);
        }
        ai.Pressed += () => { _fillWithAi = true; PaintSeats(); };
        wait.Pressed += () => { _fillWithAi = false; PaintSeats(); };
        PaintSeats();

        right.AddChild(Ui.Label("Visibilidad", 20, Ui.TextSecondary));
        var options = Ui.HBox(14, right);
        var pub = Option("Pública", "Cualquier jugador puede encontrar y unirse a la liga.", "public");
        var priv = Option("Privada", "Solo podrán entrar jugadores invitados.", "private");
        options.AddChild(pub);
        options.AddChild(priv);
        void Paint()
        {
            Paint1(pub, _visibility == "public");
            Paint1(priv, _visibility == "private");
        }
        pub.Pressed += () => { _visibility = "public"; Paint(); };
        priv.Pressed += () => { _visibility = "private"; Paint(); };
        Paint();

        // Online only: a league to try things in (its creator moves the time and the Grand Prix by hand).
        if (!Menu.Api.IsLocal)
        {
            right.AddChild(Ui.Label("Tipo de liga", 20, Ui.TextSecondary));
            var kinds = Ui.HBox(14, right);
            var real = Option("Normal", "El tiempo corre de verdad: un día de juego es un día real y el GP es a su hora.", "real");
            var test = Option("De pruebas", "Tú adelantas los días y el Gran Premio, para probarlo todo sin esperar.", "test");
            kinds.AddChild(real);
            kinds.AddChild(test);
            void PaintKind()
            {
                Paint1(real, !_testMode);
                Paint1(test, _testMode);
            }
            real.Pressed += () => { _testMode = false; PaintKind(); };
            test.Pressed += () => { _testMode = true; PaintKind(); };
            PaintKind();
        }

        Button create = null!;
        BuildCalendar(content, () => create);
        BuildSchedule(content, () => create);

        var foot = Ui.HBox(14, outer);
        foot.AddChild(Ui.Spacer());
        foot.AddChild(Ui.Button("CANCELAR", () => Menu.Go(new HomeScreen()), Ui.Variant.Secondary, 220, 70));
        create = Ui.Button("CREAR LIGA", async () =>
        {
            create.Disabled = true;
            var league = await Menu.Call(Menu.Api.CreateLeague(new CreateLeagueRequest
            {
                Name = name.Text,
                Description = description.Text,
                Type = _visibility,
                MaxPlayers = _maxPlayers,
                FillWithAi = _fillWithAi,
                OwnerId = Menu.User!.UserId,
                Calendar = LeagueCalendar.DefaultOrder.Where(_calendar.Contains).ToList(),
                RaceWeekdays = _raceWeekdays.OrderBy(d => d).ToList(),
                RaceHour = _raceHour,
                AuctionDays = _auctionDays,
                StaffDays = _staffDays,
                PreseasonDays = _preseasonDays,
                TestMode = _testMode && !Menu.Api.IsLocal,
            }));
            create.Disabled = _calendar.Count == 0 || _raceWeekdays.Count == 0;
            if (league != null) Menu.Go(new LobbyScreen(league.Id));
        }, Ui.Variant.Primary, 260, 70);
        foot.AddChild(create);
        return Task.CompletedTask;
    }

    /// <summary>
    /// When the league races: one real day is one day of the game. The weekdays with a Grand Prix, its
    /// hour (live for everyone) and how long the first season's auction, market and preseason last.
    /// </summary>
    private void BuildSchedule(VBoxContainer parent, Func<Button> createButton)
    {
        parent.AddChild(Section("Días de carrera", "Cada día real es un día de la liga. Elige qué días hay Gran Premio y a qué hora se corre, en directo para todos"));
        var days = Ui.HBox(10, parent);
        var summary = Ui.Label("", 20, Ui.TextSecondary, Ui.Bold);
        void Summary()
        {
            int perWeek = _raceWeekdays.Count;
            int races = Math.Max(1, _calendar.Count);
            int weeks = perWeek == 0 ? 0 : (int)Math.Ceiling(races / (double)perWeek);
            summary.Text = perWeek == 0 ? "Elige al menos un día"
                : $"{perWeek} carrera{(perWeek > 1 ? "s" : "")} por semana · temporada de unas {weeks} semana{(weeks > 1 ? "s" : "")} tras {_auctionDays + _staffDays + _preseasonDays} días de subasta, fichajes y pretemporada";
            if (createButton() is { } create) create.Disabled = _calendar.Count == 0 || _raceWeekdays.Count == 0;
        }
        // Monday first, as calendars in Spain.
        foreach (int d in new[] { 1, 2, 3, 4, 5, 6, 0 })
        {
            Button chip = null!;
            chip = Ui.Chip(LeagueSchedule.WeekdayNames[d][..3].ToUpperInvariant(), _raceWeekdays.Contains(d), () =>
            {
                if (!_raceWeekdays.Remove(d)) _raceWeekdays.Add(d);
                Ui.SetChip(chip, _raceWeekdays.Contains(d));
                Summary();
            }, 110);
            chip.CustomMinimumSize = new Vector2(110, 64);
            days.AddChild(chip);
        }
        var row = Ui.HBox(30, parent);
        void Stepper(string label, Func<int> get, Action<int> set, int min, int max, Func<int, string> show)
        {
            var box = Ui.VBox(6, row);
            box.AddChild(Ui.Caption(label, 16));
            var h = Ui.HBox(8, box);
            var value = Ui.Label(show(get()), 30, Ui.Text, Ui.Black, HorizontalAlignment.Center);
            value.CustomMinimumSize = new Vector2(110, 0);
            h.AddChild(Ui.Button("−", () => { set(Math.Max(min, get() - 1)); value.Text = show(get()); Summary(); }, Ui.Variant.Secondary, 64, 60));
            h.AddChild(value);
            h.AddChild(Ui.Button("+", () => { set(Math.Min(max, get() + 1)); value.Text = show(get()); Summary(); }, Ui.Variant.Secondary, 64, 60));
        }
        Stepper("Hora de la carrera", () => _raceHour, v => _raceHour = v, 0, 23, v => $"{v:00}:00");
        Stepper("Subasta", () => _auctionDays, v => _auctionDays = v, 1, 14, v => $"{v} d");
        Stepper("Fichajes", () => _staffDays, v => _staffDays = v, 1, 14, v => $"{v} d");
        Stepper("Pretemporada", () => _preseasonDays, v => _preseasonDays = v, 1, 21, v => $"{v} d");
        parent.AddChild(summary);
        Callable.From(Summary).CallDeferred();
    }

    /// <summary>The season: one toggle per Grand Prix, numbered in calendar order.</summary>
    private void BuildCalendar(VBoxContainer parent, Func<Button> createButton)
    {
        var head = Ui.HBox(14, parent);
        var section = Section("Calendario", "Elige los Grandes Premios de la temporada (se corren en el orden del campeonato)");
        section.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(section);
        var count = Ui.Label("", 22, Ui.Text, Ui.Bold);
        head.AddChild(count);
        var grid = new GridContainer { Columns = 5, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 12);
        grid.AddThemeConstantOverride("v_separation", 12);
        parent.AddChild(grid);
        var buttons = new List<(Button Button, Label Round, string TrackId)>();

        void Paint()
        {
            int round = 0;
            foreach (var (b, label, id) in buttons)
            {
                bool on = _calendar.Contains(id);
                Paint1(b, on);
                label.Text = on ? $"RONDA {++round}" : "NO SE CORRE";
                label.AddThemeColorOverride("font_color", on ? Ui.Primary : Ui.TextMuted);
            }
            count.Text = _calendar.Count == 1 ? "1 carrera" : $"{_calendar.Count} carreras";
            if (createButton() is { } create) create.Disabled = _calendar.Count == 0;
        }

        foreach (var e in LeagueCalendar.Events)
        {
            var b = new Button { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 118), SizeFlagsHorizontal = SizeFlags.ExpandFill };
            var v = Ui.VBox(2);
            v.MouseFilter = MouseFilterEnum.Ignore;
            v.SetAnchorsPreset(LayoutPreset.FullRect);
            v.OffsetLeft = 16; v.OffsetTop = 12; v.OffsetRight = -12; v.OffsetBottom = -10;
            var round = Ui.Label("", 15, Ui.Primary, Ui.Bold);
            v.AddChild(round);
            var name = Ui.Label(e.Name, 20, Ui.Text, Ui.Bold);
            name.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            v.AddChild(name);
            v.AddChild(Ui.Label(e.Country, 16, Ui.TextSecondary));
            foreach (var c in v.GetChildren()) if (c is Control ctl) ctl.MouseFilter = MouseFilterEnum.Ignore;
            b.AddChild(v);
            string id = e.TrackId;
            b.Pressed += () => { if (!_calendar.Remove(id)) _calendar.Add(id); Paint(); };
            grid.AddChild(b);
            buttons.Add((b, round, id));
        }

        var quick = Ui.HBox(12, parent);
        quick.AddChild(Ui.Button("TODOS", () => { _calendar.UnionWith(LeagueCalendar.DefaultOrder); Paint(); }, Ui.Variant.Ghost, 180, 58));
        quick.AddChild(Ui.Button("NINGUNO", () => { _calendar.Clear(); Paint(); }, Ui.Variant.Ghost, 180, 58));
        quick.AddChild(Ui.Label("Necesitas al menos un Gran Premio.", 17, Ui.TextMuted));
        Callable.From(Paint).CallDeferred();
    }

    private static Control Section(string title, string subtitle)
    {
        var v = Ui.VBox(6);
        v.AddChild(Ui.Label(title, 24, Ui.Text, Ui.Bold));
        v.AddChild(Ui.Caption(subtitle, 15));
        v.AddChild(new ColorRect { Color = Ui.Surface, CustomMinimumSize = new Vector2(0, 2) });
        return v;
    }

    private static Button Option(string title, string text, string value)
    {
        var b = new Button { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 130), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var v = Ui.VBox(4);
        v.MouseFilter = MouseFilterEnum.Ignore;
        v.SetAnchorsPreset(LayoutPreset.FullRect);
        v.OffsetLeft = 22; v.OffsetTop = 16; v.OffsetRight = -22; v.OffsetBottom = -12;
        v.AddChild(Ui.Label(title, 24, Ui.Text, Ui.Bold));
        var p = Ui.Paragraph(text, 18, Ui.TextSecondary);
        p.MouseFilter = MouseFilterEnum.Ignore;
        v.AddChild(p);
        b.AddChild(v);
        return b;
    }

    private static void Paint1(Button b, bool selected)
    {
        var bg = selected ? new Color(1, 1, 1, 0.04f) : new Color(0, 0, 0, 0);
        var border = selected ? Ui.Primary : new Color(1, 1, 1, 0.15f);
        foreach (var s in new[] { "normal", "hover", "pressed", "hover_pressed" })
            b.AddThemeStyleboxOverride(s, Ui.Box(bg, 8, 0, 0, border));
    }
}
