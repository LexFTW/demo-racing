using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Coches: the two cars of your team (stats, fitted parts, wear), the parts store, the factory (new designs)
/// and how the grid compares on the next circuit. Motorsport Manager style: each new part is built in one or
/// two units and fitted to one car, so the two cars can differ.
/// </summary>
public partial class LeagueScreen
{
    private List<LeagueCarResponse> _cars = new();
    private DevelopmentResponse? _dev;
    private CarPartType _designType = CarPartType.FrontWing;
    private DesignApproach _designApproach = DesignApproach.Balanced;
    private int _designUnits = 2;

    private List<LeagueCarResponse>? Cars() => _cars.Count > 0 ? _cars : null;

    private Era CurrentEra => Eras.Get(_league?.EraId);

    private static Dictionary<CarStat, double> StatsOf(LeagueCarResponse car) =>
        CarDevelopment.Stats.ToDictionary(s => s, s => car.Stats.TryGetValue(s.ToString(), out var v) ? v : 0);

    /// <summary>The circuit the cars are judged on: the next round (or the first one before the season).</summary>
    private string NextTrackId => NextRound?.TrackId ?? _league?.Calendar.FirstOrDefault() ?? TrackLibrary.DefaultTrackId;

    private static string PartName(string type) => Enum.TryParse<CarPartType>(type, out var t) ? CarDevelopment.Name(t) : type;

    private bool CarsReady(out LeagueTeamResponse mine)
    {
        mine = MyTeam!;
        if (mine != null && _dev != null && _cars.Count > 0) return true;
        _body.AddChild(Ui.Paragraph("Todavía no hay coches en esta liga."));
        return false;
    }

    private void BuildFactoryPage()
    {
        if (!CarsReady(out var mine)) return;
        var head = Ui.HBox(14, _body);
        string cap = _dev!.BudgetCap > 0 ? $"Tope de gasto: {Ui.Money(_dev.SeasonSpent)} de {Ui.Money(_dev.BudgetCap)}" : "Sin tope de gasto en esta era";
        head.AddChild(Ui.Expand(Ui.Label(cap, 19, Ui.Warning, Ui.Bold)));
        head.AddChild(Ui.Label($"Fondos {Ui.Money(_dev.Funds)}", 21, Ui.Success, Ui.Bold));
        BuildTransition(mine);
        BuildFactory(mine);
    }

    private Facility _hqSelected = Facility.Offices;
    private VBoxContainer? _hqPanel;
    /// <summary>The campus on show, kept while the page is rebuilt round it (it takes long to make, and where one was looking).</summary>
    private HqCampus? _campus;
    private string _campusKey = "";

    /// <summary>Before the page is cleared: the campus out of it, or gone if the page to come is another.</summary>
    private void KeepCampus()
    {
        if (_campus == null) return;
        _campus.GetParent()?.RemoveChild(_campus);
        if (_page == Page.Facilities) return;
        _campus.QueueFree();
        _campus = null;
        _campusKey = "";
    }

    /// <summary>
    /// Sede › Instalaciones: the 3D campus fills the page; the selected building's card on the right
    /// (level, what it does now and at the next level, how this era values it, the works).
    /// </summary>
    private Control BuildHq()
    {
        var stage = new Control { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipContents = true };
        var mine = MyTeam;
        if (mine == null || _dev == null) { stage.AddChild(Ui.Paragraph("Todavía no hay instalaciones en esta liga.")); return stage; }
        var team = Teams.All.FirstOrDefault(t => t.Id == mine.TeamId);
        string key = $"{mine.Id}|{_dev.Works?.Facility}|{string.Join(",", _dev.Facilities.OrderBy(x => x.Key).Select(x => x.Key + x.Value))}";
        if (_campus != null && _campusKey == key) { stage.AddChild(_campus); _campus.Select(_hqSelected); }
        else
        {
            _campus?.QueueFree();
            _campus = null;
            _campusKey = key;
            // The page first, then the campus (it takes a moment the first time).
            var wait = Ui.Label("Cargando la sede…", 20, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center);
            wait.VerticalAlignment = VerticalAlignment.Center;
            wait.SetAnchorsPreset(LayoutPreset.FullRect);
            wait.OffsetRight = -660;
            stage.AddChild(wait);
            var (levels, works) = (_dev.Facilities, _dev.Works?.Facility);
            stage.TreeEntered += async () =>
            {
                for (int k = 0; k < 2; k++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                if (!IsInstanceValid(stage) || !stage.IsInsideTree() || _campus != null) return;
                _campus = new HqCampus(levels, works, _hqSelected, team, team != null ? new Color(team.Color) : Ui.Primary);
                _campus.Selected += f => { _hqSelected = f; if (MyTeam is { } me) FillHqPanel(me); };
                stage.AddChild(_campus);
                stage.MoveChild(_campus, 0);
                _campus.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
                wait.QueueFree();
            };
        }

        var card = Ui.Card(new Color(0.06f, 0.07f, 0.1f, 0.94f), Ui.Border, 24, 18);
        card.SetAnchorsPreset(LayoutPreset.RightWide);
        card.OffsetLeft = -640; card.OffsetTop = 8; card.OffsetRight = -8; card.OffsetBottom = -8;
        stage.AddChild(card);
        _hqPanel = Ui.VBox(10, card);
        FillHqPanel(mine);

        var hint = Ui.Label("Arrastra para moverte · pellizca para acercar · toca un edificio", 16, Colors.White);
        hint.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.8f));
        hint.AddThemeConstantOverride("outline_size", 6);
        hint.SetAnchorsPreset(LayoutPreset.BottomLeft);
        hint.OffsetLeft = 16; hint.OffsetTop = -40; hint.OffsetBottom = -12; hint.OffsetRight = 900;
        stage.AddChild(hint);
        return stage;
    }

    private void FillHqPanel(LeagueTeamResponse mine)
    {
        if (_hqPanel == null || _dev == null) return;
        Ui.Clear(_hqPanel);
        var f = _hqSelected;
        int level = _dev.Facilities.GetValueOrDefault(f.ToString(), 1);
        var era = CurrentEra;
        var top = Ui.HBox(10, _hqPanel);
        var name = Ui.Expand(Ui.Title(Eras.Name(f), Eras.Name(f).Length > 12 ? 25 : 34));
        name.ClipText = true;
        top.AddChild(name);
        var full = GD.Load<Texture2D>("res://assets/ui/icons/star_full.png");
        var empty = GD.Load<Texture2D>("res://assets/ui/icons/star_empty.png");
        for (int i = 1; i <= Eras.MaxLevel; i++)
            top.AddChild(new TextureRect { Texture = i <= level ? full : empty, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, CustomMinimumSize = new Vector2(28, 28) });

        // What is long goes in a list that scrolls; the button stays in sight.
        var info = Ui.VBox(8);
        var scroll = Ui.Scroll(info);
        scroll.SizeFlagsVertical = SizeFlags.ExpandFill;
        _hqPanel.AddChild(scroll);
        info.AddChild(Ui.Paragraph($"{char.ToUpper(Eras.What(f)[0])}{Eras.What(f)[1..]}.", 18, Ui.TextSecondary));
        info.AddChild(Ui.Paragraph($"Ahora: {Eras.Effect(f, level, era)}", 19, Ui.Success));
        if (level < Eras.MaxLevel) info.AddChild(Ui.Paragraph($"Nivel {level + 1}: {Eras.Effect(f, level + 1, era)}", 19, Ui.Text));
        if (Payback(f, level, era, mine) is { } pays) info.AddChild(Ui.Paragraph(pays, 18, Ui.Warning));

        // Against the others, and what the rules make of it.
        var rivals = _leagueTeams.Where(t => t.Id != mine.Id).Select(t => t.Facilities.GetValueOrDefault(f.ToString(), 1)).DefaultIfEmpty(1).ToList();
        double average = rivals.Average();
        info.AddChild(Ui.Label($"Rivales: nivel {average:0.0} de media, el mejor {rivals.Max()}", 17, level > average + 0.5 ? Ui.Success : level < average - 0.5 ? Ui.Danger : Ui.TextSecondary));
        string Worth(double impact) => impact > 1.01 ? $"vale más (×{impact:0.##})" : impact < 0.99 ? $"vale menos (×{impact:0.##})" : "vale lo normal";
        info.AddChild(Ui.Paragraph($"{era.Name}: {Worth(era.Impact(f))}." + (_dev.NextEraId is { } next ? $" La próxima, {Eras.Get(next).Name}: {Worth(Eras.Get(next).Impact(f))}." : ""), 17, era.Impact(f) > 1.01 ? Ui.Success : era.Impact(f) < 0.99 ? Ui.Warning : Ui.TextSecondary));
        info.AddChild(Ui.Label($"Mantenimiento: {Ui.Money(Eras.Upkeep(level))} por carrera{(level < Eras.MaxLevel ? $" ({Ui.Money(Eras.Upkeep(level + 1))} en el nivel {level + 1})" : "")}", 16, Ui.TextMuted));
        if (f == Facility.DataCentre && Specialties.Has(_dev.Specialties, f, "RIVALS"))
            info.AddChild(Ui.Button("VER LOS COCHES RIVALES ›", () => ShowRivalCars(mine), Ui.Variant.Secondary, 0, 60));
        foreach (int tier in Specialties.Tiers) info.AddChild(SpecialtyCard(mine, f, tier, level));

        if (_dev.Works is { } works)
        {
            bool here = works.Facility == f.ToString();
            string days = $"{works.DaysLeft} día{(works.DaysLeft > 1 ? "s" : "")}";
            _hqPanel.AddChild(Ui.Paragraph(!here ? $"Hay obras en {Eras.Name(Enum.Parse<Facility>(works.Facility)).ToLowerInvariant()} ({days}): solo una a la vez."
                : works.Specialty != null ? $"Cambiando de especialidad: {days}." : $"En obras: nivel {works.TargetLevel} en {days}.", 17, Ui.Warning));
        }
        if (level >= Eras.MaxLevel) _hqPanel.AddChild(Ui.Label("NIVEL MÁXIMO", 22, Ui.Success, Ui.Black));
        else
        {
            long cost = Eras.UpgradeCost(level, _dev.LastPlace);
            var b = Ui.Button($"AMPLIAR · {Ui.Money(cost)} · {Eras.UpgradeDays(level)} días", () => DevAction(Menu.Api.UpgradeFacility(_leagueId, mine.Id, f.ToString()), $"Obras en {Eras.Name(f).ToLowerInvariant()}"), Ui.Variant.Primary, 0, 76);
            b.Disabled = _dev.Works != null || _dev.Cash < cost;
            _hqPanel.AddChild(b);
            double off = 1 - Eras.PlaceFactor(_dev.LastPlace);
            string why = _dev.Cash < cost ? "No hay caja suficiente." : off > 0.001 ? $"Un {off * 100:0} % menos por acabar {_dev.LastPlace}.º la temporada pasada." : off < -0.001 ? $"Un {-off * 100:0} % más por acabar {_dev.LastPlace}.º la temporada pasada." : "";
            if (why != "") _hqPanel.AddChild(Ui.Label(why, 15, _dev.Cash < cost ? Ui.Danger : Ui.TextMuted));
        }
    }

    /// <summary>For what brings or saves money: when the next level will have paid for itself.</summary>
    private string? Payback(Facility f, int level, Era era, LeagueTeamResponse mine)
    {
        if (level >= Eras.MaxLevel || _dev == null) return null;
        long cost = Eras.UpgradeCost(level, _dev.LastPlace), upkeep = Eras.Upkeep(level + 1) - Eras.Upkeep(level);
        if (f == Facility.Offices)
        {
            // With nobody signed yet, what a mid-grid team usually gets.
            double more = (_dev.SponsorsPerRace > 0 ? _dev.SponsorsPerRace : 4_500_000) * (Eras.SponsorFactor(level + 1, era) / Eras.SponsorFactor(level, era) - 1)
                + LeagueCalendar.SponsorEventFee * (Eras.EventFactor(level + 1, era) - Eras.EventFactor(level, era)) - upkeep;
            return more <= 0 ? "Con lo que pagan tus patrocinadores ahora, no compensa: firma mejores contratos antes."
                : $"Deja unos {Ui.Money((long)(more / 10_000) * 10_000)} más por carrera con contratos nuevos: se paga en unas {Math.Ceiling(cost / more):0} carreras.";
        }
        if (f == Facility.Factory)
        {
            long now = CarDevelopment.Cost(DesignApproach.Balanced, 2, era, level), then = CarDevelopment.Cost(DesignApproach.Balanced, 2, era, level + 1);
            return now > then ? $"Ahorra unos {Ui.Money(now - then)} en cada diseño equilibrado para los dos coches." : null;
        }
        return null;
    }

    /// <summary>The specialty of a building at level 3 or 5: chosen (and how to change it), to choose, or what will come.</summary>
    private Control SpecialtyCard(LeagueTeamResponse mine, Facility f, int tier, int level)
    {
        var chosen = Specialties.Chosen(_dev!.Specialties, f, tier);
        bool open = level >= tier;
        var card = Ui.Card(new Color(1, 1, 1, 0.04f), open && chosen == null ? Ui.Secondary : Ui.Border, 14, 10);
        var v = Ui.VBox(6, card);
        v.AddChild(Ui.Label(!open ? $"ESPECIALIDAD DEL NIVEL {tier}" : chosen == null ? $"ELIGE ESPECIALIDAD (NIVEL {tier})" : $"ESPECIALIDAD (NIVEL {tier})", 14, open && chosen == null ? Ui.Secondary : Ui.TextMuted, Ui.Bold));
        foreach (var s in Specialties.For(f, tier))
        {
            bool on = chosen?.Id == s.Id;
            var h = Ui.HBox(10, v);
            var t = Ui.Expand(Ui.VBox(0));
            h.AddChild(t);
            t.AddChild(Ui.Label(s.Name + (on ? " ✓" : ""), 19, on ? Ui.Success : open ? Ui.Text : Ui.TextSecondary, Ui.Bold));
            t.AddChild(Ui.Paragraph($"{char.ToUpper(s.What[0])}{s.What[1..]}.", 16, Ui.TextMuted));
            if (!open || on) continue;
            Button b;
            if (chosen == null) b = Ui.Button("ELEGIR", () => DevAction(Menu.Api.ChooseSpecialty(_leagueId, mine.Id, f.ToString(), new SpecialtyRequest { Tier = tier, Id = s.Id }), $"{Eras.Name(f)}: {s.Name}"), Ui.Variant.Primary, 130, 56);
            else
            {
                long cost = Specialties.ChangeCost(tier);
                b = Ui.Button("CAMBIAR", () => Confirm(s.Name, $"Cambiar la especialidad cuesta {Ui.Money(cost)} y {Specialties.ChangeDays} días de obras. Hasta que terminen sigue la de ahora.", $"CAMBIAR · {Ui.Money(cost)}",
                    () => DevAction(Menu.Api.ChooseSpecialty(_leagueId, mine.Id, f.ToString(), new SpecialtyRequest { Tier = tier, Id = s.Id }), "Obras en marcha")), Ui.Variant.Ghost, 130, 56);
                b.Disabled = _dev.Works != null || _dev.Cash < cost;
            }
            b.AddThemeFontSizeOverride("font_size", 17);
            b.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            h.AddChild(b);
        }
        return card;
    }

    /// <summary>The data centre's «Espionaje legal»: every team's car, stat by stat, against mine.</summary>
    private void ShowRivalCars(LeagueTeamResponse mine)
    {
        var teams = _cars.GroupBy(c => c.TeamId).Select(g => (Id: g.Key, Stats: CarDevelopment.Stats.Select(s => g.Average(c => c.Stats.GetValueOrDefault(s.ToString()))).ToArray())).OrderByDescending(t => t.Stats.Sum()).ToList();
        var me = teams.FirstOrDefault(t => t.Id == mine.TeamId).Stats;
        var v = Ui.VBox(6);
        HBoxContainer Row(string name, IEnumerable<(string Text, Color Color)> cells, Color tone, int size)
        {
            var h = Ui.HBox(8, v);
            h.AddChild(Ui.Expand(Ui.Label(name, size, tone, Ui.Bold)));
            foreach (var (text, color) in cells) h.AddChild(Cell(text, 150, size, color, Ui.Bold, HorizontalAlignment.Center));
            return h;
        }
        Row("EQUIPO", CarDevelopment.Stats.Select(s => (CarDevelopment.Name(s).ToUpperInvariant(), Ui.TextMuted)), Ui.TextMuted, 14);
        foreach (var t in teams)
            Row(Team(t.Id)?.Name ?? t.Id, t.Stats.Select((x, i) => (x.ToString("0.0"), me == null || t.Id == mine.TeamId ? Ui.Text : x > me[i] + 0.5 ? Ui.Danger : x < me[i] - 0.5 ? Ui.Success : Ui.TextSecondary)), t.Id == mine.TeamId ? Ui.Warning : Ui.Text, 20);
        v.AddChild(Ui.Label("En rojo, donde te superan; en verde, donde vas por delante.", 16, Ui.TextMuted));
        Menu.OpenDialog(v, 1300, "Los coches rivales");
    }

    /// <summary>One part: name, performance, reliability, wear, and what you can do with it.</summary>
    private async void DevAction(System.Threading.Tasks.Task<ApiResult<DevelopmentResponse>> call, string ok)
    {
        var r = await Menu.Call(call);
        if (r == null) return;
        Menu.Toast(ok, MainMenu.ToastKind.Success);
        await Refresh();
    }

    // ---------- Fábrica ----------

    /// <summary>Fábrica in two steps: false = choosing the part, true = how it is designed.</summary>
    private bool _factoryHow;
    private Dictionary<string, CarDevelopment.DesignFocus>? _designFocus;
    private string? _designLead;
    private CarPartType? _planFor;

    private List<CarDevelopment.Designer> DesignTeam() => _dev?.Designers
        .Select(d => new CarDevelopment.Designer(d.Id, d.Name, d.Department, d.Design, d.Reliability, d.Innovation, d.Leadership)).ToList() ?? new();

    private static string DeptLabel(string dept) => dept switch { "AERO" => "Aerodinámica", "POWERTRAIN" => "Motor", _ => "Chasis" };

    /// <summary>
    /// Fábrica, step 1: which part to develop. A big card per part with its department, the stats it gives,
    /// the team's best and what each car has fitted (with its condition); one already in the works is shown
    /// as such. Tapping a card goes on to how it is designed.
    /// </summary>
    private void BuildPartChoice()
    {
        var head = Ui.HBox(12, _body);
        var hv = Ui.Expand(Ui.VBox(0));
        head.AddChild(hv);
        hv.AddChild(Ui.Caption("Paso 1 de 2", 15));
        hv.AddChild(Ui.Title("¿Qué pieza quieres desarrollar?", 32));
        head.AddChild(Ui.Label($"{_dev!.Projects.Count} de {_dev.MaxProjects} diseños en marcha", 19, Ui.TextSecondary, Ui.Bold));
        var grid = new GridContainer { Columns = 3 };
        grid.AddThemeConstantOverride("h_separation", 14);
        grid.AddThemeConstantOverride("v_separation", 14);
        _body.AddChild(grid);
        var mine = MyTeam;
        foreach (var t in CarDevelopment.Parts)
        {
            var project = _dev.Projects.FirstOrDefault(p => p.Type == t.ToString());
            int best = _dev.Parts.Where(p => p.Type == t.ToString()).Select(p => p.Performance).DefaultIfEmpty(0).Max();
            var b = new Button { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 440), SizeFlagsHorizontal = SizeFlags.ExpandFill, Disabled = project != null };
            foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled" })
                b.AddThemeStyleboxOverride(st, Ui.Box(st == "hover" ? Ui.SurfaceHover : st == "disabled" ? new Color(Ui.Secondary, 0.06f) : Ui.Panel, 12, 0, 0, st == "hover" ? Ui.Success : project != null ? new Color(Ui.Secondary, 0.5f) : Ui.Border, st == "hover" ? 3 : 2));
            var v = Ui.VBox(6);
            v.SetAnchorsPreset(LayoutPreset.FullRect);
            v.OffsetLeft = 22; v.OffsetRight = -18; v.OffsetTop = 16; v.OffsetBottom = -14;
            b.AddChild(v);
            var top = Ui.HBox(10, v);
            var tv = Ui.Expand(Ui.VBox(0));
            top.AddChild(tv);
            tv.AddChild(Ui.Caption(DeptLabel(CarDevelopment.Department(t)), 14));
            tv.AddChild(Ui.Label(CarDevelopment.Name(t).ToUpperInvariant(), 26, Ui.Text, Ui.Black));
            var bv = Ui.VBox(0, top);
            bv.AddChild(Ui.Label($"+{best}", 36, Ui.Success, Ui.Black, HorizontalAlignment.Right));
            bv.AddChild(Ui.Label("TU MEJOR", 12, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Right));
            v.AddChild(PartArt(t, 0, 170, project != null));
            v.AddChild(Ui.Label("Mejora " + string.Join(" y ", CarDevelopment.Contribution(t).OrderByDescending(x => x.Value).Select(x => CarDevelopment.Name(x.Key).ToLowerInvariant())), 17, Ui.TextSecondary));
            if (mine != null)
                foreach (var slot in new[] { 1, 2 })
                {
                    var f = Fitted(t, slot);
                    var h = Ui.HBox(10, v);
                    h.AddChild(Ui.Label($"Coche {slot}", 16, Ui.TextMuted));
                    h.AddChild(Ui.Label(f == null ? "—" : f.Performance > 0 ? $"+{f.Performance}" : "0", 17, Ui.Text, Ui.Bold));
                    var m = Ui.Meter(f?.Condition ?? 0, ConditionTone(f?.Condition ?? 0), 0, 10);
                    m.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                    m.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                    h.AddChild(m);
                    h.AddChild(Ui.Label(f == null ? "" : $"{f.Condition:P0}", 15, Ui.TextMuted));
                }
            // The card's call to action as a full-width, thumb-sized bar (MM4's big button under each part).
            v.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
            var cta = new PanelContainer { CustomMinimumSize = new Vector2(0, 84) };
            cta.AddThemeStyleboxOverride("panel", project != null
                ? Ui.Box(new Color(Ui.Secondary, 0.14f), 10, 18, 10, new Color(Ui.Secondary, 0.6f), 2)
                : Ui.Box(Ui.Success, 10, 18, 10));
            var ctaText = Ui.Label(project != null ? $"⚙ EN FÁBRICA · {(project.DaysLeft <= 1 ? "llega mañana" : $"faltan {project.DaysLeft} días")}" : "DESARROLLAR  ›",
                26, project != null ? Ui.Secondary : new Color(0.03f, 0.08f, 0.05f), Ui.Black, HorizontalAlignment.Center);
            ctaText.VerticalAlignment = VerticalAlignment.Center;
            cta.AddChild(ctaText);
            v.AddChild(cta);
            foreach (var c in v.FindChildren("*", "Control", true, false).OfType<Control>().Append(v)) c.MouseFilter = MouseFilterEnum.Ignore;
            var part = t;
            b.Pressed += () => { _designType = part; _factoryHow = true; Build(); };
            grid.AddChild(b);
        }
    }

    /// <summary>
    /// The part's picture (assets/ui/parts/&lt;Part&gt;.png, rendered by tools/blender/make_part_cards.py) on a dark
    /// stage with a soft light under it, like the part renders on Motorsport Manager's cards. Dimmed while that
    /// part is already in the factory.
    /// </summary>
    private static Control PartArt(CarPartType t, float width, float height, bool dim = false)
    {
        var stage = new PanelContainer { CustomMinimumSize = new Vector2(width, height), ClipChildren = CanvasItem.ClipChildrenMode.AndDraw, MouseFilter = MouseFilterEnum.Ignore };
        if (width <= 0) stage.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        stage.AddThemeStyleboxOverride("panel", Ui.Box(new Color(0.05f, 0.065f, 0.11f), 10, 0, 0));
        stage.AddChild(new TextureRect
        {
            Texture = GD.Load<Texture2D>($"res://assets/ui/parts/{t}.png"),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            Modulate = dim ? new Color(1, 1, 1, 0.45f) : Colors.White,
            MouseFilter = MouseFilterEnum.Ignore,
        });
        return stage;
    }

    /// <summary>Wind tunnel hours chosen for the design on screen (wings only).</summary>
    private int _designTunnel;

    /// <summary>
    /// Fábrica, step 2 (after Motorsport Manager 4's build screen): give each department chief a job on the part
    /// (performance or reliability, with what each would bring); pick who leads the build (their boost and
    /// the odds of a better or worse part). On the right the part as it would come out and what it would do
    /// to each car, the time and the cost, and BUILD.
    /// </summary>
    private void BuildFactory(LeagueTeamResponse mine)
    {
        if (_dev!.Projects.Count > 0)
        {
            var works = Ui.HBox(10, _body);
            works.AddChild(Ui.Caption("En fábrica", 15));
            foreach (var p in _dev.Projects)
            {
                var c = Ui.Card(new Color(Ui.Secondary, 0.1f), new Color(Ui.Secondary, 0.5f), 14, 6);
                c.AddChild(Ui.Label($"⚙ {PartName(p.Type)}  +{p.MinGain}/+{p.MaxGain}  ·  {(p.DaysLeft <= 1 ? "llega mañana" : $"{p.DaysLeft} días")}{(p.LeadName != null ? $"  ·  {p.LeadName}" : "")}{(p.TunnelHours > 0 ? $"  ·  {p.TunnelHours} h túnel" : "")}", 18, Ui.Text, Ui.Bold));
                works.AddChild(c);
            }
        }
        bool open = _league!.Status is not (LeagueStatus.Waiting or LeagueStatus.Closed);
        if (!open) { _body.AddChild(Ui.Paragraph("La fábrica abre cuando empieza la liga.", 19, Ui.TextMuted)); return; }
        if (_dev.Projects.Count >= _dev.MaxProjects)
        {
            _body.AddChild(Ui.Paragraph($"La fábrica está al máximo ({_dev.MaxProjects} diseños a la vez). Amplíala en la Sede para llevar más.", 20, Ui.Warning));
            return;
        }

        if (_dev.Projects.Any(p => p.Type == _designType.ToString()))
        {
            _designType = CarDevelopment.Parts.First(t => _dev.Projects.All(p => p.Type != t.ToString()));
            _factoryHow = false;
        }
        if (!_factoryHow) { BuildPartChoice(); return; }

        // Step 2 heading: the part chosen, and the way back to the choice.
        var top = Ui.HBox(14, _body);
        top.AddChild(Ui.Button("‹  CAMBIAR PIEZA", () => { _factoryHow = false; Build(); }, Ui.Variant.Ghost, 260, 60));
        top.AddChild(PartArt(_designType, 170, 96));
        var tv = Ui.Expand(Ui.VBox(0));
        top.AddChild(tv);
        tv.AddChild(Ui.Caption($"Paso 2 de 2 · cómo se diseña · {DeptLabel(CarDevelopment.Department(_designType))}", 15));
        tv.AddChild(Ui.Title(CarDevelopment.Name(_designType), 32));

        var team = DesignTeam();
        if (_designFocus == null || _planFor != _designType || team.Any(d => !_designFocus.ContainsKey(d.Id)))
        {
            var auto = CarDevelopment.AutoPlan(_designType, team);
            _designFocus = auto.Focus;
            _designLead = auto.Lead;
            _planFor = _designType;
        }
        if (_designLead != null && team.All(d => d.Id != _designLead)) _designLead = team.FirstOrDefault()?.Id;
        string dept = CarDevelopment.Department(_designType);
        int facilityLevel = _dev.Facilities.GetValueOrDefault(Eras.For(dept).ToString(), 1);
        // The wings can be validated in the wind tunnel first (hours from the team's bank).
        bool tunnel = CarDevelopment.UsesTunnel(_designType);
        int bank = (int)Math.Floor(_dev.TunnelHours);
        if (!tunnel || _designTunnel > bank) _designTunnel = tunnel ? Math.Min(_designTunnel, bank / CarDevelopment.TunnelStep * CarDevelopment.TunnelStep) : 0;
        var forecast = CarDevelopment.WithTunnel(CarDevelopment.Forecast(_designType, _designApproach, team, _designFocus, _designLead, CurrentEra, facilityLevel),
            _designTunnel, _dev.Facilities.GetValueOrDefault(nameof(Facility.WindTunnel), 1));
        // What the base specialises in; whether another team has a better one of these.
        int bestMine = _dev.Parts.Where(p => p.Type == _designType.ToString()).Select(p => p.Performance).DefaultIfEmpty(0).Max();
        forecast = Specialties.Apply(forecast, dept, _dev.Specialties,
            _cars.Any(c => c.TeamId != mine.TeamId && c.Parts.Any(p => p.Type == _designType.ToString() && p.Performance > bestMine)));

        var row = Ui.HBox(16, _body);
        var left = Ui.Expand(Ui.VBox(12));
        row.AddChild(left);

        // 1. Each chief's job on this part.
        left.AddChild(Ui.Label("1 · ASIGNA A CADA TÉCNICO SU TRABAJO", 18, Ui.TextSecondary, Ui.Black));
        var cards = Ui.HBox(12, left);
        foreach (var d in Department.All)
        {
            var who = team.FirstOrDefault(x => x.Department == d);
            var card = Ui.Card(Ui.Panel, Ui.Border, 16, 12);
            card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            cards.AddChild(card);
            var v = Ui.VBox(8, card);
            if (who == null)
            {
                v.AddChild(Ui.Caption($"Jefe de {DeptLabel(d)}", 14));
                v.AddChild(Ui.Label("PUESTO VACÍO", 22, Ui.Warning, Ui.Black));
                v.AddChild(Ui.Paragraph("Sin él, nadie aporta desde este departamento.", 16, Ui.TextMuted));
                v.AddChild(Ui.Button("FICHAR  ›", () => { _marketFilter = StaffRole.DepartmentChief; Go(Page.Market); }, Ui.Variant.Ghost, 0, 54));
                continue;
            }
            var head = Ui.HBox(8, v);
            var hv = Ui.Expand(Ui.VBox(0));
            head.AddChild(hv);
            hv.AddChild(Ui.Caption($"Jefe de {DeptLabel(d)}" + (d == dept ? " · SU PIEZA" : ""), 14));
            hv.AddChild(Ui.Label(who.Name.ToUpperInvariant(), 21, Ui.Text, Ui.Black));
            head.AddChild(Ui.Stars(_dev.Designers.First(x => x.Id == who.Id).Overall, 16));
            var (perf, rel) = CarDevelopment.Offer(who, _designType);
            var focus = _designFocus.GetValueOrDefault(who.Id);
            foreach (var (f, label, value) in new[] { (CarDevelopment.DesignFocus.Performance, "PRESTACIONES", $"+{perf * CurrentEra.Gain(dept):0.0}"), (CarDevelopment.DesignFocus.Reliability, "FIABILIDAD", $"+{rel * 100:0} %") })
            {
                bool on = focus == f;
                var opt = new Button { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 76) };
                foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed" })
                    opt.AddThemeStyleboxOverride(st, Ui.Box(on ? new Color(Ui.Secondary, 0.22f) : st == "hover" ? Ui.SurfaceHover : Ui.Surface, 8, 0, 0, on ? Ui.Secondary : Ui.Border, on ? 3 : 1));
                var ov = Ui.VBox(0);
                ov.MouseFilter = MouseFilterEnum.Ignore;
                ov.SetAnchorsPreset(LayoutPreset.FullRect);
                ov.Alignment = BoxContainer.AlignmentMode.Center;
                opt.AddChild(ov);
                var l1 = Ui.Label(label, 14, on ? Ui.Text : Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center);
                var l2 = Ui.Label(value, 28, on ? Ui.Text : Ui.TextSecondary, Ui.Black, HorizontalAlignment.Center);
                l1.MouseFilter = l2.MouseFilter = MouseFilterEnum.Ignore;
                ov.AddChild(l1); ov.AddChild(l2);
                string id = who.Id;
                var pick = f;
                opt.Pressed += () => { _designFocus[id] = pick; Build(); };
                v.AddChild(opt);
            }
        }

        // 2. Who leads the build.
        left.AddChild(Ui.Label("2 · ELIGE AL DISEÑADOR JEFE", 18, Ui.TextSecondary, Ui.Black));
        var leads = Ui.HBox(12, left);
        if (team.Count == 0) leads.AddChild(Ui.Paragraph("No tienes jefes de departamento: el diseño saldrá un 20 % peor y sin nadie que lo lidere.", 18, Ui.Warning));
        foreach (var who in team)
        {
            bool on = who.Id == _designLead;
            int boost = CarDevelopment.LeadBoost(who);
            var (better, worse) = CarDevelopment.LeadOdds(who);
            var card = Ui.Card(on ? new Color(Ui.Success, 0.12f) : Ui.Panel, on ? Ui.Success : Ui.Border, 16, 12);
            card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            leads.AddChild(card);
            var v = Ui.VBox(6, card);
            v.AddChild(Ui.Label(who.Name, 18, Ui.TextSecondary, Ui.Bold));
            v.AddChild(Ui.Label($"BOOST {boost:+0;-0;0}", 28, boost > 0 ? Ui.Success : boost < 0 ? Ui.Danger : Ui.Text, Ui.Black));
            var odds = Ui.HBox(14, v);
            odds.AddChild(Ui.Label($"{better:P0} MEJOR", 18, Ui.Success, Ui.Bold));
            odds.AddChild(Ui.Label($"{worse:P0} PEOR", 18, Ui.Danger, Ui.Bold));
            string id = who.Id;
            v.AddChild(Ui.Button(on ? "✓ LIDERA" : "ELEGIR", () => { _designLead = id; Build(); }, on ? Ui.Variant.Primary : Ui.Variant.Secondary, 0, 54));
        }
        left.AddChild(Ui.Paragraph("El boost suma a la pieza según su liderazgo; las probabilidades, según su innovación y liderazgo, dicen si la pieza puede salir por encima o por debajo de lo previsto.", 15, Ui.TextMuted));

        // The part as it would come out.
        var side = Ui.Card(new Color(0.06f, 0.07f, 0.1f, 0.96f), Ui.Border, 22, 16);
        side.CustomMinimumSize = new Vector2(640, 0);
        row.AddChild(side);
        var sv = Ui.VBox(10, side);
        sv.AddChild(Ui.Caption("Nueva pieza", 14));
        sv.AddChild(Ui.Title(CarDevelopment.Name(_designType), 30));
        var approaches = Ui.HBox(8, sv);
        foreach (var a in Enum.GetValues<DesignApproach>())
        {
            var chip = Ui.Chip($"{CarDevelopment.Name(a).ToUpperInvariant()} · {Specialties.Days(CarDevelopment.Spec(a).Days, dept, _dev.Specialties)} D", a == _designApproach, () => { _designApproach = a; Build(); });
            chip.CustomMinimumSize = new Vector2(0, 54);
            approaches.AddChild(Ui.Expand(chip));
        }
        var units = Ui.HBox(8, sv);
        foreach (int u in new[] { 1, 2 })
        {
            var chip = Ui.Chip(u == 1 ? "1 UNIDAD" : "2 UNIDADES (UNA POR COCHE)", u == _designUnits, () => { _designUnits = u; Build(); });
            chip.CustomMinimumSize = new Vector2(0, 50);
            units.AddChild(Ui.Expand(chip));
        }
        if (tunnel)
        {
            var th = Ui.HBox(8, sv);
            th.AddChild(Ui.Expand(Ui.Label($"TÚNEL DE VIENTO · {_dev.TunnelHours:0} h disponibles", 14, Ui.TextMuted, Ui.Bold)));
            th.AddChild(Ui.Label($"+{_dev.TunnelNext:0} h tras el próximo GP", 14, Ui.TextMuted));
            var hours = Ui.HBox(8, sv);
            foreach (int h in new[] { 0, 5, 10, 15, 20, 30 })
            {
                int hh = h;
                var chip = Ui.Chip(h == 0 ? "SIN TÚNEL" : $"{h} H", h == _designTunnel, () => { _designTunnel = hh; Build(); });
                chip.Disabled = h > bank;
                chip.CustomMinimumSize = new Vector2(0, 48);
                hours.AddChild(Ui.Expand(chip));
            }
            sv.AddChild(Ui.Paragraph("Validar el alerón en el túnel acerca lo previsto a lo que dará en pista: sube el mínimo y baja el riesgo de que no correlacione. El reglamento da más horas cuanto peor vas en constructores.", 14, Ui.TextMuted));
        }
        int bestNow = _dev.Parts.Where(p => p.Type == _designType.ToString()).Select(p => p.Performance).DefaultIfEmpty(0).Max();
        var res = Ui.HBox(16, sv);
        var gv = Ui.Expand(Ui.VBox(0));
        res.AddChild(gv);
        gv.AddChild(Ui.Label("MEJORA PREVISTA", 13, Ui.TextMuted, Ui.Bold));
        gv.AddChild(Ui.Label($"+{forecast.MinGain} a +{forecast.MaxGain}", 40, Ui.Success, Ui.Black));
        gv.AddChild(Ui.Label($"sobre tu mejor pieza (+{bestNow})", 15, Ui.TextMuted));
        var rv = Ui.VBox(0, res);
        rv.AddChild(Ui.Label("FIABILIDAD", 13, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Right));
        rv.AddChild(Ui.Label($"{forecast.Reliability:P0}", 40, forecast.Reliability < 0.8 ? Ui.Warning : Ui.Text, Ui.Black, HorizontalAlignment.Right));
        // Odds as one bar: better / as expected / worse.
        var bar = Ui.HBox(0, sv);
        bar.AddThemeConstantOverride("separation", 0);
        foreach (var (share, color, text) in new[] { (forecast.Better, Ui.Success, $"{forecast.Better:P0} mejor"), (1 - forecast.Better - forecast.Worse, Ui.TextMuted, "lo previsto"), (forecast.Worse, Ui.Danger, $"{forecast.Worse:P0} peor") })
        {
            var seg = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = (float)Math.Max(0.05, share), CustomMinimumSize = new Vector2(0, 32) };
            seg.AddThemeStyleboxOverride("panel", Ui.Box(new Color(color, 0.85f), 3, 6, 2));
            seg.AddChild(Ui.Label(text, 14, Colors.White, Ui.Bold, HorizontalAlignment.Center));
            bar.AddChild(seg);
        }
        // What it would do to each car (the middle of the range).
        sv.AddChild(Ui.Caption("Estadísticas estimadas", 14));
        int newPerf = bestNow + (forecast.MinGain + forecast.MaxGain) / 2;
        var myCars = _cars.Where(c => c.LeagueTeamId == mine.Id).OrderBy(c => c.Slot).ToList();
        var hdr = Ui.HBox(10, sv);
        var hl = Ui.Label("", 15, Ui.TextMuted);
        hl.CustomMinimumSize = new Vector2(200, 0);
        hdr.AddChild(hl);
        foreach (var c in myCars) hdr.AddChild(Ui.Expand(Ui.Label($"COCHE {c.Slot}", 14, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center)));
        foreach (var (stat, share) in CarDevelopment.Contribution(_designType).OrderByDescending(x => x.Value))
        {
            var h = Ui.HBox(10, sv);
            var l = Ui.Label(CarDevelopment.Name(stat), 18, Ui.TextSecondary);
            l.CustomMinimumSize = new Vector2(200, 0);
            h.AddChild(l);
            foreach (var c in myCars)
            {
                double now = StatsOf(c)[stat];
                int fitted = Fitted(_designType, c.Slot)?.Performance ?? 0;
                double after = now + Math.Max(0, newPerf - fitted) * share;
                bool fits = c.Slot == 1 || _designUnits == 2;
                h.AddChild(Ui.Expand(Ui.Label(fits ? $"{now:0.0} → {after:0.0} ▲" : $"{now:0.0}", 19, fits && after > now ? Ui.Success : Ui.Text, Ui.Bold, HorizontalAlignment.Center)));
            }
        }
        long cost = CarDevelopment.Cost(_designApproach, _designUnits, CurrentEra, _dev.Facilities.GetValueOrDefault(nameof(Facility.Factory), 1),
            Specialties.CostFactor(dept, _dev.Specialties));
        bool overCap = _dev.BudgetCap > 0 && _dev.SeasonSpent + cost > _dev.BudgetCap;
        var foot = Ui.HBox(12, sv);
        var fv = Ui.Expand(Ui.VBox(0));
        foot.AddChild(fv);
        fv.AddChild(Ui.Label($"{Specialties.Days(CarDevelopment.Spec(_designApproach).Days, dept, _dev.Specialties)} días de fabricación", 17, Ui.TextSecondary));
        fv.AddChild(Ui.Label(Ui.Money(cost), 28, _dev.Funds >= cost && !overCap ? Ui.Text : Ui.Danger, Ui.Black));
        var go = Ui.Button("CONSTRUIR PIEZA  ›", () =>
        {
            var call = Menu.Api.StartDesign(_leagueId, mine.Id, new DesignRequest
            {
                Type = _designType.ToString(), Approach = _designApproach.ToString(), Units = _designUnits,
                Focus = _designFocus.ToDictionary(x => x.Key, x => x.Value.ToString()), LeadId = _designLead,
                TunnelHours = _designTunnel,
            });
            _factoryHow = false;
            DevAction(call, $"{CarDevelopment.Name(_designType)} en fábrica");
        }, Ui.Variant.Primary, 320, 76);
        go.Disabled = _dev.Funds < cost || overCap;
        foot.AddChild(go);
        if (overCap) sv.AddChild(Ui.Label("Supera el tope de gasto de la temporada.", 17, Ui.Danger));
        else if (_dev.Funds < cost) sv.AddChild(Ui.Label("No hay fondos suficientes.", 17, Ui.Danger));
    }

    // ---------- Transición a la nueva era ----------

    private void BuildTransition(LeagueTeamResponse mine)
    {
        if (_dev!.NextEraId is not { } nextId) return;
        var next = Eras.Get(nextId);
        _body.AddChild(Ui.Title($"Preparación: {next.Name}", 26));
        _body.AddChild(Ui.Paragraph($"La próxima temporada empieza la {next.Name.ToLowerInvariant()} y todos los coches vuelven a piezas Mk1. Lo que inviertas ahora en cada departamento "
            + $"se convierte en puntos de partida para sus piezas (rendimientos decrecientes, máximo {Ui.Money(Eras.MaxPrep)} por departamento). Cuenta para el tope de gasto.", 17, Ui.TextMuted));
        foreach (var (dept, name) in new[] { ("AERO", "Aerodinámica (alerones)"), ("POWERTRAIN", "Motor (motor y caja)"), ("CHASSIS", "Chasis (suspensión y frenos)") })
        {
            long done = _dev.Prep.GetValueOrDefault(dept);
            var card = Ui.Card(Ui.Panel, Ui.Border, 18, 10);
            _body.AddChild(card);
            var h = Ui.HBox(14, card);
            var info = Ui.VBox(2);
            info.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            h.AddChild(info);
            info.AddChild(Ui.Label(name, 20, Ui.Text, Ui.Bold));
            info.AddChild(Ui.Label($"Invertido {Ui.Money(done)} → piezas iniciales +{Eras.PrepPoints((long)(done * (Specialties.Has(_dev.Specialties, Facility.TestTrack, "FUTURE") ? 1.3 : 1)), next, dept)}" + (Math.Abs(next.Gain(dept) - 1) > 0.01 ? $" (la nueva era: ×{next.Gain(dept):0.##})" : ""), 17, Ui.TextSecondary));
            foreach (long amount in new[] { 2_000_000L, 5_000_000L })
            {
                var b = Ui.Button($"+{Ui.Money(amount)}", () => DevAction(Menu.Api.InvestPrep(_leagueId, mine.Id, new PrepRequest { Department = dept, Amount = amount }), $"Inversión en {name.Split(' ')[0].ToLowerInvariant()} para la nueva era"), Ui.Variant.Secondary, 150, 54);
                b.Disabled = done >= Eras.MaxPrep || _dev.Funds < amount;
                h.AddChild(b);
            }
        }
    }
}
