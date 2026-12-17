using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Domain;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>Inicio: sign in with Google (online leagues) or with a name (offline, on this device).</summary>
public partial class LoginScreen : MenuScreen
{
    public override bool ShowHeader => false;

    public override Task Refresh()
    {
        Ui.Clear(this);
        var row = Ui.HBox(40, this);
        row.SizeFlagsVertical = SizeFlags.ExpandFill;

        // Card and photo share the width (more for the card), so narrower 16:9 phones keep both readable.
        var card = Ui.Card(Ui.Panel, null, 46, 40);
        card.CustomMinimumSize = new Vector2(760, 0);
        card.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        card.SizeFlagsStretchRatio = 1.2f;
        row.AddChild(card);
        var col = Ui.VBox(22, card);

        var logo = new TextureRect
        {
            Texture = GD.Load<Texture2D>("res://assets/ui/logo.png"),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspect,
            CustomMinimumSize = new Vector2(380, 166),
        };
        col.AddChild(logo);
        var appTitle = Ui.Title("Motorsport Manager Simulator 2026", 36);
        appTitle.AutowrapMode = TextServer.AutowrapMode.Word;
        appTitle.CustomMinimumSize = new Vector2(300, 0);
        col.AddChild(appTitle);
        col.AddChild(Ui.Paragraph("Entra con tu cuenta de Google para jugar ligas online con otros managers, o elige un nombre para jugar sin conexión en este dispositivo."));

        Button google = null!;
        async void Google()
        {
            google.Disabled = true;
            google.Text = Engine.HasSingleton("GoogleSignIn") ? "ENTRANDO CON GOOGLE…" : "ESPERANDO A GOOGLE…  (VUELVE AQUÍ AL TERMINAR)";
            var r = await GameServices.SignInWithGoogle();
            if (!IsInstanceValid(google)) return;
            google.Disabled = false;
            google.Text = "ENTRAR CON GOOGLE";
            if (r.IsFailure) { Menu.Toast(r.Error!.Message, MainMenu.ToastKind.Error); return; }
            Menu.Go(new HomeScreen());
        }
        google = Ui.Button("ENTRAR CON GOOGLE", Google, Ui.Variant.Primary, 0, 76);
        col.AddChild(google);
        col.AddChild(Ui.Caption("O JUEGA SIN CONEXIÓN", 16));

        var name = new LineEdit { PlaceholderText = "Nombre de manager", CustomMinimumSize = new Vector2(0, 72), MaxLength = 32 };
        if (GameServices.Local?.Snapshot.Users.FirstOrDefault(u => !u.IsBot) is { } known) name.Text = known.FullName;
        col.AddChild(name);
        async void SignIn()
        {
            GameServices.UseLocal();
            var r = await GameServices.Auth.SignIn(name.Text);
            if (r.IsFailure) { Menu.Toast(r.Error!.Message, MainMenu.ToastKind.Error); return; }
            Menu.Go(new HomeScreen());
        }
        name.TextSubmitted += _ => SignIn();
        col.AddChild(Ui.Button("JUGAR SIN CONEXIÓN", SignIn, Ui.Variant.Ghost, 0, 68));

        var features = Ui.HBox(26, col);
        features.AddChild(Feature("LIGAS", "Crea tu campeonato e invita a tus amigos con un código."));
        features.AddChild(Feature("MERCADO", "Puja por pilotos y negocia con ingenieros y mecánicos."));
        features.AddChild(Feature("CARRERAS", "Dirige a tus pilotos en directo, vuelta a vuelta."));

        var (hero, heroContent) = Ui.ImageCard("res://assets/ui/home/search-leagues.jpg", Ui.Background, Ui.Border, 40);
        hero.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(hero);
        var hv = Ui.VBox(10, heroContent);
        hv.Alignment = BoxContainer.AlignmentMode.End;
        var heroTitle = Ui.Title("Build your legacy", 46);
        heroTitle.AutowrapMode = TextServer.AutowrapMode.Word;
        heroTitle.CustomMinimumSize = new Vector2(200, 0);
        hv.AddChild(heroTitle);
        hv.AddChild(Ui.Paragraph("Dirige tu escudería, ficha a tus pilotos y compite contra tus amigos.", 22, Ui.Text));
        return Task.CompletedTask;
    }

    private static Control Feature(string title, string text)
    {
        var v = Ui.VBox(4);
        v.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var t = Ui.Label(title, 20, Ui.Primary, Ui.Black);
        v.AddChild(t);
        v.AddChild(Ui.Paragraph(text, 18, Ui.TextMuted));
        return v;
    }
}

/// <summary>Mis ligas, plus joining by code, creating a league and a quick race.</summary>
public partial class HomeScreen : MenuScreen
{
    public override async Task Refresh()
    {
        var leagues = await Menu.Call(Menu.Api.GetLeagues(Menu.User?.UserId)) ?? new();
        Ui.Clear(this);

        var row = Ui.HBox(22, this);
        row.SizeFlagsVertical = SizeFlags.ExpandFill;

        // Left: my leagues.
        var table = Ui.Card();
        table.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        table.SizeFlagsStretchRatio = 1.5f;
        row.AddChild(table);
        var col = Ui.VBox(12, table);
        var head = Ui.HBox(12, col);
        head.AddChild(Ui.Expand(Ui.Title("Mis ligas", 34)));
        head.AddChild(Ui.Caption($"{leagues.Count} {(leagues.Count == 1 ? "liga" : "ligas")}"));
        var list = Ui.VBox(10);
        col.AddChild(Ui.Scroll(list));
        if (leagues.Count == 0)
            list.AddChild(Ui.Paragraph("Todavía no participas en ninguna liga. Crea una o únete con un código de invitación."));
        foreach (var league in leagues) list.AddChild(LeagueRow(league));

        // Right: actions.
        var actions = Ui.VBox(18, row);
        actions.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        actions.AddChild(ActionCard("Crear una liga", "Crea tu propia competición, invita a tus amigos y dirige tu propio campeonato.",
            "CREAR LIGA", Ui.Primary, () => Menu.Go(new CreateLeagueScreen()), "res://assets/ui/home/create-league.jpg"));
        actions.AddChild(ActionCard("Unirse a una liga", "¿Te han pasado un código? Entra en su liga y elige escudería.",
            "INTRODUCIR CÓDIGO", Ui.Secondary, OpenJoin, "res://assets/ui/home/search-leagues.jpg"));
        actions.AddChild(ActionCard("Carrera rápida", "Un Gran Premio suelto: libres, clasificación y carrera.",
            "CORRER", Ui.Warning, () => Menu.LaunchRace(null, null, null)));
    }

    private Control LeagueRow(LeagueResponse league)
    {
        var card = Ui.Card(Ui.Surface, null, 18, 12);
        var h = Ui.HBox(18, card);
        h.AddChild(Ui.Badge(Initials(league.Name), Ui.Primary, 64, true));
        var info = Ui.VBox(2, h);
        info.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        info.AddChild(Ui.Label(league.Name, 26, Ui.Text, Ui.Bold));
        info.AddChild(Ui.Label(league.Description ?? "Temporada actual", 18, Ui.TextMuted));
        h.AddChild(Ui.Label($"{league.Players.Count} / {league.MaxPlayers}", 22, Ui.TextSecondary, Ui.Bold));
        h.AddChild(StatusPill(league.Status));
        h.AddChild(Ui.Button("ACCEDER  ›", () => Open(league), Ui.Variant.Secondary, 190, 60));
        return card;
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
