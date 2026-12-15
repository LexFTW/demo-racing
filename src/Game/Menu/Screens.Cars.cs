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

    /// <summary>Every car's pace on the next circuit in this era (relative to the grid's average car).</summary>
    private Dictionary<string, double> GridPace(Dictionary<CarStat, double> weights) =>
        CarDevelopment.GridPace(_cars.Select(c => (c.CarId, (IReadOnlyDictionary<CarStat, double>)StatsOf(c), c.SimulatorLevel)).ToList(), weights, CurrentEra);

    private async System.Threading.Tasks.Task LoadCars()
    {
        _cars = await Menu.Call(Menu.Api.GetLeagueCars(_leagueId), false) ?? new();
        CarDecals.UseLeague(_cars);
        if (MyTeam is { } mine) _dev = await Menu.Call(Menu.Api.GetDevelopment(_leagueId, mine.Id), false);
    }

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

    private void BuildGridPage()
    {
        if (!CarsReady(out _)) return;
        BuildGridComparison(GridPace(CarDevelopment.EraWeights(TrackLibrary.Get(NextTrackId).SpeedKmh, CurrentEra)));
    }

    private Facility _hqSelected = Facility.Offices;
    private VBoxContainer? _hqPanel;

    /// <summary>
    /// Sede › Instalaciones: the 3D campus fills the page; the selected building's card on the right
    /// (level, what it does now and at the next level, how this era values it, the works).
    /// </summary>
    private Control BuildHq()
    {
        var stage = new Control { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipContents = true };
        var mine = MyTeam;
        if (mine == null || _dev == null) { stage.AddChild(Ui.Paragraph("Todavía no hay instalaciones en esta liga.")); return stage; }
        var color = Teams.All.FirstOrDefault(t => t.Id == mine.TeamId) is { } team ? new Color(team.Color) : Ui.Primary;
        var campus = new HqCampus(_dev.Facilities, _dev.Works?.Facility, _hqSelected, color);
        campus.SetAnchorsPreset(LayoutPreset.FullRect);
        stage.AddChild(campus);
        campus.Selected += f => { _hqSelected = f; FillHqPanel(mine); };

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
        _hqPanel.AddChild(Ui.Caption($"Sede · caja {Ui.Money(_dev.Cash)}", 16));
        _hqPanel.AddChild(Ui.Title(Eras.Name(f), 36));
        var stars = Ui.HBox(4, _hqPanel);
        var full = GD.Load<Texture2D>("res://assets/ui/icons/star_full.png");
        var empty = GD.Load<Texture2D>("res://assets/ui/icons/star_empty.png");
        for (int i = 1; i <= Eras.MaxLevel; i++)
            stars.AddChild(new TextureRect { Texture = i <= level ? full : empty, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, CustomMinimumSize = new Vector2(34, 34) });
        stars.AddChild(Ui.Label($"  Nivel {level} de {Eras.MaxLevel}", 20, Ui.TextSecondary, Ui.Bold));
        _hqPanel.AddChild(Ui.Paragraph($"{char.ToUpper(Eras.What(f)[0])}{Eras.What(f)[1..]}.", 19, Ui.Text));
        _hqPanel.AddChild(Ui.Label($"Ahora: {Eras.Effect(f, level, era)}", 19, Ui.Success, Ui.Bold));
        if (level < Eras.MaxLevel) _hqPanel.AddChild(Ui.Label($"Nivel {level + 1}: {Eras.Effect(f, level + 1, era)}", 18, Ui.TextSecondary));
        double impact = era.Impact(f);
        if (Math.Abs(impact - 1) > 0.01) _hqPanel.AddChild(Ui.Label($"{era.Name}: vale ×{impact:0.##}", 18, impact > 1 ? Ui.Success : Ui.Warning, Ui.Bold));
        _hqPanel.AddChild(Ui.Label($"Mantenimiento: {Ui.Money(Eras.Upkeep(level))} por carrera", 17, Ui.TextMuted));
        _hqPanel.AddChild(Ui.Spacer(false));
        if (_dev.Works is { } works)
        {
            bool here = works.Facility == f.ToString();
            _hqPanel.AddChild(Ui.Paragraph(here ? $"En obras: nivel {works.TargetLevel} en {works.DaysLeft} día{(works.DaysLeft > 1 ? "s" : "")}."
                : $"Hay obras en {Eras.Name(Enum.Parse<Facility>(works.Facility)).ToLowerInvariant()} ({works.DaysLeft} días): solo una a la vez.", 18, Ui.Warning));
        }
        if (level >= Eras.MaxLevel) _hqPanel.AddChild(Ui.Label("NIVEL MÁXIMO", 22, Ui.Success, Ui.Black));
        else
        {
            long cost = Eras.UpgradeCost(level);
            var b = Ui.Button($"AMPLIAR · {Ui.Money(cost)} · {Eras.UpgradeDays(level)} días", () => DevAction(Menu.Api.UpgradeFacility(_leagueId, mine.Id, f.ToString()), $"Obras en {Eras.Name(f).ToLowerInvariant()}"), Ui.Variant.Primary, 0, 80);
            b.Disabled = _dev.Works != null || _dev.Cash < cost;
            _hqPanel.AddChild(b);
            if (_dev.Cash < cost) _hqPanel.AddChild(Ui.Label("No hay caja suficiente.", 16, Ui.Danger));
        }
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
                c.AddChild(Ui.Label($"⚙ {PartName(p.Type)}  +{p.MinGain}/+{p.MaxGain}  ·  {(p.DaysLeft <= 1 ? "llega mañana" : $"{p.DaysLeft} días")}{(p.LeadName != null ? $"  ·  {p.LeadName}" : "")}", 18, Ui.Text, Ui.Bold));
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
        var forecast = CarDevelopment.Forecast(_designType, _designApproach, team, _designFocus, _designLead, CurrentEra, facilityLevel);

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
            var chip = Ui.Chip($"{CarDevelopment.Name(a).ToUpperInvariant()} · {CarDevelopment.Spec(a).Days} D", a == _designApproach, () => { _designApproach = a; Build(); });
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
        long cost = CarDevelopment.Cost(_designApproach, _designUnits, CurrentEra, _dev.Facilities.GetValueOrDefault(nameof(Facility.Factory), 1));
        bool overCap = _dev.BudgetCap > 0 && _dev.SeasonSpent + cost > _dev.BudgetCap;
        var foot = Ui.HBox(12, sv);
        var fv = Ui.Expand(Ui.VBox(0));
        foot.AddChild(fv);
        fv.AddChild(Ui.Label($"{CarDevelopment.Spec(_designApproach).Days} días de fabricación", 17, Ui.TextSecondary));
        fv.AddChild(Ui.Label(Ui.Money(cost), 28, _dev.Funds >= cost && !overCap ? Ui.Text : Ui.Danger, Ui.Black));
        var go = Ui.Button("CONSTRUIR PIEZA  ›", () =>
        {
            var call = Menu.Api.StartDesign(_leagueId, mine.Id, new DesignRequest
            {
                Type = _designType.ToString(), Approach = _designApproach.ToString(), Units = _designUnits,
                Focus = _designFocus.ToDictionary(x => x.Key, x => x.Value.ToString()), LeadId = _designLead,
            });
            _factoryHow = false;
            DevAction(call, $"{CarDevelopment.Name(_designType)} en fábrica");
        }, Ui.Variant.Primary, 320, 76);
        go.Disabled = _dev.Funds < cost || overCap;
        foot.AddChild(go);
        if (overCap) sv.AddChild(Ui.Label("Supera el tope de gasto de la temporada.", 17, Ui.Danger));
        else if (_dev.Funds < cost) sv.AddChild(Ui.Label("No hay fondos suficientes.", 17, Ui.Danger));
    }

    // ---------- Comparativa ----------

    /// <summary>Grid columns that can sort the table.</summary>
    private enum GridSort { Total, Drivers, Engineers, Car }
    private GridSort _gridSort = GridSort.Total;

    private sealed record GridCell(int? Rating, string Name);
    private sealed record GridRow(TeamResponse? Team, string TeamId, GridCell D1, GridCell D2, GridCell E1, GridCell E2, double CarPace, int CarRating)
    {
        public double Drivers => ((D1.Rating ?? 0) + (D2.Rating ?? 0)) / 2.0;
        /// <summary>The engineers the team has (an empty seat only counts if both are).</summary>
        public double Engineers => new[] { E1.Rating, E2.Rating }.Where(x => x != null).Select(x => (double)x!.Value).DefaultIfEmpty(0).Average();
        /// <summary>Like MM4's team rating: drivers 40 %, engineers 20 %, car 40 %.</summary>
        public int Total => (int)Math.Round(Drivers * 0.4 + Engineers * 0.2 + CarRating * 0.4);
    }

    /// <summary>
    /// Coche › Parrilla, as Motorsport Manager's grid table: one row per team with its two drivers, their race
    /// engineers and the car (pace for the next circuit), each rated 0–100 and coloured by its place on the grid.
    /// </summary>
    private void BuildGridComparison(Dictionary<string, double> paces)
    {
        var head = Ui.HBox(14, _body);
        head.AddChild(Ui.Title($"Parrilla · {LeagueCalendar.Get(NextTrackId).Name}", 26));
        head.AddChild(Ui.Spacer());
        head.AddChild(Ui.Caption("Ordenar", 15));
        foreach (var (sort, label) in new[] { (GridSort.Total, "TOTAL"), (GridSort.Drivers, "PILOTOS"), (GridSort.Engineers, "INGENIEROS"), (GridSort.Car, "COCHE") })
        {
            var chip = Ui.Chip(label, _gridSort == sort, () => { _gridSort = sort; Build(); }, 130);
            chip.CustomMinimumSize = new Vector2(130, 52);
            head.AddChild(chip);
        }

        // The car's rating: its pace for this circuit spread over the grid (slowest 40, fastest 95).
        var teamPace = _cars.GroupBy(c => c.LeagueTeamId).ToDictionary(g => g.Key, g => g.Average(c => paces.GetValueOrDefault(c.CarId, 1)));
        double lo = teamPace.Values.DefaultIfEmpty(1).Min(), hi = teamPace.Values.DefaultIfEmpty(1).Max();
        int CarRating(double pace) => hi - lo < 1e-6 ? 70 : (int)Math.Round(40 + 55 * (pace - lo) / (hi - lo));

        GridCell Driver(LeagueTeamResponse lt, int slot)
        {
            if (lt.DriverIds.Count < slot) return new GridCell(null, "Sin piloto");
            var d = _drivers.FirstOrDefault(x => x.DriverId == lt.DriverIds[slot - 1]);
            return d == null ? new GridCell(null, DriverName(lt.DriverIds[slot - 1])) : new GridCell(d.Overall, $"{d.Identity.FirstName[..1]}. {d.Identity.LastName}");
        }
        GridCell Engineer(LeagueTeamResponse lt, int slot)
        {
            var e = _staff.FirstOrDefault(x => x.LeagueTeamId == lt.Id && x.Role == StaffRole.RaceEngineer && x.Assignment?.Kind == "driver" && x.Assignment.DriverSlot == slot);
            return e == null ? new GridCell(null, "Vacante") : new GridCell(Overall(e), StaffName(e).Split(' ') is { Length: > 1 } n ? $"{n[0][..1]}. {string.Join(' ', n[1..])}" : StaffName(e));
        }

        var rows = _leagueTeams.Select(lt => new GridRow(Team(lt.TeamId), lt.TeamId, Driver(lt, 1), Driver(lt, 2), Engineer(lt, 1), Engineer(lt, 2),
            teamPace.GetValueOrDefault(lt.Id, 1), CarRating(teamPace.GetValueOrDefault(lt.Id, 1)))).ToList();
        Func<GridRow, double> key = _gridSort switch
        {
            GridSort.Drivers => r => r.Drivers,
            GridSort.Engineers => r => r.Engineers,
            GridSort.Car => r => r.CarPace,
            _ => r => r.Total,
        };
        rows = rows.OrderByDescending(key).ThenByDescending(r => r.Total).ToList();

        // Colour by place on the grid for each column: top three green, bottom three red.
        Color Tone(IEnumerable<int?> column, int? value)
        {
            if (value == null) return Ui.TextMuted;
            var sorted = column.Select(v => v ?? 0).OrderByDescending(v => v).ToList();
            int rank = sorted.IndexOf(value.Value);
            return rank < 3 ? Ui.Success : rank >= sorted.Count - 3 ? Ui.Danger : Ui.Warning;
        }
        var d1s = rows.Select(r => r.D1.Rating).Concat(rows.Select(r => r.D2.Rating)).ToList();
        var es = rows.Select(r => r.E1.Rating).Concat(rows.Select(r => r.E2.Rating)).ToList();
        var cs = rows.Select(r => (int?)r.CarRating).ToList();
        var ts = rows.Select(r => (int?)r.Total).ToList();
        // Drivers and engineers rank among 22 people: green/red for the top/bottom six.
        Color PersonTone(List<int?> column, int? value)
        {
            if (value == null) return Ui.TextMuted;
            var sorted = column.Select(v => v ?? 0).OrderByDescending(v => v).ToList();
            int rank = sorted.IndexOf(value.Value);
            return rank < 6 ? Ui.Success : rank >= sorted.Count - 6 ? Ui.Danger : Ui.Warning;
        }

        float[] widths = { 48, 230, 175, 175, 175, 175, 165, 112 };
        Control Header(string text, int i, bool sorted = false)
        {
            var l = Ui.Label(text, 15, sorted ? Ui.Text : Ui.TextMuted, Ui.Bold, i is 0 or 7 ? HorizontalAlignment.Center : HorizontalAlignment.Left);
            l.CustomMinimumSize = new Vector2(widths[i], 0);
            if (i >= 2) l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            return l;
        }
        var hdr = Ui.Card(Ui.Background2, Ui.Border, 14, 8);
        _body.AddChild(hdr);
        var hh = Ui.HBox(8, hdr);
        hh.AddChild(Header("#", 0));
        hh.AddChild(Header("EQUIPO", 1));
        hh.AddChild(Header("PILOTO 1", 2, _gridSort == GridSort.Drivers));
        hh.AddChild(Header("PILOTO 2", 3, _gridSort == GridSort.Drivers));
        hh.AddChild(Header("INGENIERO 1", 4, _gridSort == GridSort.Engineers));
        hh.AddChild(Header("INGENIERO 2", 5, _gridSort == GridSort.Engineers));
        hh.AddChild(Header("COCHE", 6, _gridSort == GridSort.Car));
        hh.AddChild(Header("TOTAL", 7, _gridSort == GridSort.Total));

        string? mineTeam = MyTeam?.TeamId;
        int pos = 0;
        foreach (var r in rows)
        {
            pos++;
            bool mine = r.TeamId == mineTeam;
            var card = Ui.Card(mine ? new Color(r.Team?.Branding.PrimaryColor ?? "#333333").Darkened(0.62f) : Ui.Panel, mine ? new Color(r.Team?.Branding.PrimaryColor ?? "#888888") : Ui.Border, 14, 6);
            _body.AddChild(card);
            var h = Ui.HBox(8, card);
            var p = Ui.Label(pos.ToString(), 22, Ui.Text, Ui.Black, HorizontalAlignment.Center);
            p.CustomMinimumSize = new Vector2(widths[0], 0);
            h.AddChild(p);
            var team = Ui.HBox(10);
            team.CustomMinimumSize = new Vector2(widths[1], 0);
            team.AddChild(new ColorRect { Color = new Color(r.Team?.Branding.PrimaryColor ?? "#888888"), CustomMinimumSize = new Vector2(6, 44) });
            var tn = Ui.VBox(0, team);
            tn.AddChild(Ui.Label(r.Team?.Branding.Abbreviation ?? r.TeamId.ToUpperInvariant(), 20, Ui.Text, Ui.Black));
            tn.AddChild(Ui.Label(r.Team?.Name ?? r.TeamId, 14, Ui.TextSecondary));
            h.AddChild(team);
            h.AddChild(Cell(r.D1, PersonTone(d1s, r.D1.Rating), widths[2]));
            h.AddChild(Cell(r.D2, PersonTone(d1s, r.D2.Rating), widths[3]));
            h.AddChild(Cell(r.E1, PersonTone(es, r.E1.Rating), widths[4]));
            h.AddChild(Cell(r.E2, PersonTone(es, r.E2.Rating), widths[5]));
            double delta = (r.CarPace - 1) * 100;
            h.AddChild(Cell(new GridCell(r.CarRating, $"{(delta >= 0 ? "+" : "")}{delta:0.00} %"), Tone(cs, r.CarRating), widths[6]));
            var total = Ui.Label(r.Total.ToString(), 30, Tone(ts, r.Total), Ui.Black, HorizontalAlignment.Center);
            total.CustomMinimumSize = new Vector2(widths[7], 0);
            total.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            h.AddChild(total);
        }
        _body.AddChild(Ui.Paragraph("Valoraciones de 0 a 100. Coche: su ritmo en este circuito respecto a la parrilla. Total: pilotos 40 %, ingenieros de pista 20 %, coche 40 %. Verde, los mejores de la parrilla; rojo, los peores.", 16, Ui.TextMuted));
    }

    /// <summary>A table cell: the rating with a bar, and who it is underneath.</summary>
    private static Control Cell(GridCell c, Color tone, float width)
    {
        var v = Ui.VBox(3);
        v.CustomMinimumSize = new Vector2(width, 0);
        v.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var top = Ui.HBox(8, v);
        top.AddChild(Ui.Label(c.Rating?.ToString() ?? "—", 22, tone, Ui.Black));
        var m = Ui.Meter((c.Rating ?? 0) / 100.0, tone, 0, 8);
        m.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        m.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        top.AddChild(m);
        var name = Ui.Label(c.Name, 14, Ui.TextSecondary);
        name.ClipText = true;
        name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        name.CustomMinimumSize = new Vector2(width - 10, 0);
        v.AddChild(name);
        return v;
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
            info.AddChild(Ui.Label($"Invertido {Ui.Money(done)} → piezas iniciales +{Eras.PrepPoints(done, next, dept)}" + (Math.Abs(next.Gain(dept) - 1) > 0.01 ? $" (la nueva era: ×{next.Gain(dept):0.##})" : ""), 17, Ui.TextSecondary));
            foreach (long amount in new[] { 2_000_000L, 5_000_000L })
            {
                var b = Ui.Button($"+{Ui.Money(amount)}", () => DevAction(Menu.Api.InvestPrep(_leagueId, mine.Id, new PrepRequest { Department = dept, Amount = amount }), $"Inversión en {name.Split(' ')[0].ToLowerInvariant()} para la nueva era"), Ui.Variant.Secondary, 150, 54);
                b.Disabled = done >= Eras.MaxPrep || _dev.Funds < amount;
                h.AddChild(b);
            }
        }
    }
}
