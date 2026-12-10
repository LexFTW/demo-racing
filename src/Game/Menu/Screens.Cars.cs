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
        if (MyTeam is { } mine) _dev = await Menu.Call(Menu.Api.GetDevelopment(_leagueId, mine.Id), false);
    }

    private static Dictionary<CarStat, double> StatsOf(LeagueCarResponse car) =>
        CarDevelopment.Stats.ToDictionary(s => s, s => car.Stats.TryGetValue(s.ToString(), out var v) ? v : 0);

    /// <summary>The circuit the cars are judged on: the next round (or the first one before the season).</summary>
    private string NextTrackId => NextRound?.TrackId ?? _league?.Calendar.FirstOrDefault() ?? TrackLibrary.DefaultTrackId;

    private static string PartName(string type) => Enum.TryParse<CarPartType>(type, out var t) ? CarDevelopment.Name(t) : type;

    private void BuildCars()
    {
        var mine = MyTeam;
        if (mine == null || _dev == null || _cars.Count == 0) { _body.AddChild(Ui.Paragraph("Todavía no hay coches en esta liga.")); return; }
        var weights = CarDevelopment.EraWeights(TrackLibrary.Get(NextTrackId).SpeedKmh, CurrentEra);
        var paces = GridPace(weights);


        // What the next circuit asks for.
        var track = Ui.Card(Ui.Background2, Ui.Border, 20, 14);
        _body.AddChild(track);
        var tv = Ui.VBox(6, track);
        tv.AddChild(Ui.Caption($"Lo que pide {LeagueCalendar.Get(NextTrackId).Name}", 16));
        var th = Ui.HBox(18, tv);
        foreach (var s in CarDevelopment.Stats.OrderByDescending(s => weights[s]))
        {
            var col = Ui.VBox(4, th);
            col.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            col.AddChild(Ui.Label($"{CarDevelopment.Name(s)}  {weights[s]:P0}", 17, Ui.TextSecondary));
            col.AddChild(Ui.Meter(weights[s] / weights.Values.Max(), Ui.Secondary, 0, 10));
        }

        // The two cars.
        double statMax = Math.Max(15, _cars.SelectMany(c => c.Stats.Values).DefaultIfEmpty(0).Max());
        var row = Ui.HBox(18, _body);
        foreach (int slot in new[] { 1, 2 })
        {
            var car = _cars.FirstOrDefault(c => c.LeagueTeamId == mine.Id && c.Slot == slot);
            if (car == null) continue;
            var card = Ui.Card();
            card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(card);
            var v = Ui.VBox(6, card);
            var h = Ui.HBox(10, v);
            string driver = mine.DriverIds.Count >= slot ? DriverName(mine.DriverIds[slot - 1]) : "sin piloto";
            h.AddChild(Ui.Expand(Ui.Label($"Coche {slot} · {driver}", 24, Ui.Text, Ui.Bold)));
            double delta = (paces[car.CarId] - 1) * 100;
            h.AddChild(Ui.Label($"{(delta >= 0 ? "+" : "")}{delta:0.00} % ritmo", 19, delta >= 0 ? Ui.Success : Ui.Danger, Ui.Bold));
            double fail = CarDevelopment.CarFailureChance(car.Parts.Select(p => new CarDevelopment.FittedPart(Enum.Parse<CarPartType>(p.Type), p.Performance, p.Reliability, p.Condition)));
            v.AddChild(Ui.Label($"Riesgo de avería por carrera: {fail:P0}", 16, fail > 0.15 ? Ui.Danger : fail > 0.09 ? Ui.Warning : Ui.TextMuted));
            foreach (var s in CarDevelopment.Stats)
            {
                var sh = Ui.HBox(10, v);
                var name = Ui.Label(CarDevelopment.Name(s), 17, Ui.TextSecondary);
                name.CustomMinimumSize = new Vector2(170, 0);
                sh.AddChild(name);
                var m = Ui.Meter(StatsOf(car)[s] / statMax, Ui.Secondary, 0, 10);
                m.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                m.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                sh.AddChild(m);
                sh.AddChild(Ui.Label($"{StatsOf(car)[s]:0.0}", 17, Ui.Text, Ui.Bold));
            }
            v.AddChild(new ColorRect { Color = Ui.Border, CustomMinimumSize = new Vector2(0, 2) });
            foreach (var part in _dev.Parts.Where(p => p.FittedTo == slot).OrderBy(p => Enum.Parse<CarPartType>(p.Type)))
                v.AddChild(PartRow(part, mine, fitted: true));
        }

        var worn = _dev.Parts.Where(p => p.FittedTo != null && p.Condition < 0.7).ToList();
        if (worn.Count > 0)
        {
            var rh = Ui.HBox(12, _body);
            rh.AddChild(Ui.Expand(Ui.Label($"{worn.Count} pieza{(worn.Count > 1 ? "s" : "")} por debajo del 70 %: más riesgo de avería.", 18, Ui.Warning, Ui.Bold)));
            rh.AddChild(Ui.Button($"REPARAR TODAS ({Ui.Money(worn.Count * CarDevelopment.RepairCost)})", async () =>
            {
                foreach (var part in worn)
                    if (await Menu.Call(Menu.Api.RepairPart(_leagueId, mine.Id, part.Id)) == null) break;
                Menu.Toast("Piezas reparadas", MainMenu.ToastKind.Success);
                await Refresh();
            }, Ui.Variant.Primary, 0, 58));
        }

        // Parts store.
        var spares = _dev.Parts.Where(p => p.FittedTo == null).ToList();
        _body.AddChild(Ui.Title("Almacén de piezas", 26));
        if (spares.Count == 0) _body.AddChild(Ui.Paragraph("No hay piezas de repuesto. Las nuevas piezas llegan aquí al terminar su diseño.", 17, Ui.TextMuted));
        foreach (var part in spares.OrderBy(p => Enum.Parse<CarPartType>(p.Type)).ThenByDescending(p => p.Performance))
        {
            var card = Ui.Card(Ui.Panel, Ui.Border, 18, 8);
            _body.AddChild(card);
            card.AddChild(PartRow(part, mine, fitted: false));
        }

    }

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
    private Control PartRow(CarPartResponse part, LeagueTeamResponse mine, bool fitted)
    {
        var h = Ui.HBox(10);
        var name = Ui.Label(part.Name, 18, Ui.Text, Ui.Bold);
        name.CustomMinimumSize = new Vector2(250, 0);
        h.AddChild(name);
        var perf = Ui.Label(part.Performance > 0 ? $"+{part.Performance}" : "0", 18, part.Performance > 0 ? Ui.Success : Ui.TextSecondary, Ui.Bold);
        perf.CustomMinimumSize = new Vector2(52, 0);
        h.AddChild(perf);
        var rel = Ui.Label($"Fiab. {part.Reliability:P0}", 16, part.Reliability < 0.78 ? Ui.Warning : Ui.TextSecondary);
        rel.CustomMinimumSize = new Vector2(120, 0);
        h.AddChild(rel);
        var cond = Ui.Meter(part.Condition, part.Condition < 0.35 ? Ui.Danger : part.Condition < 0.6 ? Ui.Warning : Ui.Success, 0, 10);
        cond.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        cond.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        h.AddChild(cond);
        h.AddChild(Ui.Label($"{part.Condition:P0}", 16, Ui.TextSecondary));
        if (part.Condition < 0.7)
            h.AddChild(Ui.Button($"REPARAR ({Ui.Money(CarDevelopment.RepairCost)})", () => DevAction(Menu.Api.RepairPart(_leagueId, mine.Id, part.Id), "Pieza reparada"), Ui.Variant.Ghost, 0, 48));
        if (!fitted)
            foreach (int slot in new[] { 1, 2 })
                h.AddChild(Ui.Button($"MONTAR C{slot}", () => DevAction(Menu.Api.FitPart(_leagueId, mine.Id, part.Id, slot), $"{part.Name} montado en el coche {slot}"), Ui.Variant.Secondary, 0, 48));
        return h;
    }

    private async void DevAction(System.Threading.Tasks.Task<ApiResult<DevelopmentResponse>> call, string ok)
    {
        var r = await Menu.Call(call);
        if (r == null) return;
        Menu.Toast(ok, MainMenu.ToastKind.Success);
        await Refresh();
    }

    // ---------- Fábrica ----------

    private void BuildFactory(LeagueTeamResponse mine)
    {

        foreach (var p in _dev!.Projects)
        {
            var card = Ui.Card(new Color(Ui.Secondary, 0.08f), new Color(Ui.Secondary, 0.5f), 18, 10);
            _body.AddChild(card);
            var h = Ui.HBox(12, card);
            h.AddChild(Ui.Expand(Ui.Label($"{PartName(p.Type)} · {CarDevelopment.Name(Enum.Parse<DesignApproach>(p.Approach))} · {p.Units} unidad{(p.Units > 1 ? "es" : "")}", 19, Ui.Text, Ui.Bold)));
            h.AddChild(Ui.Label($"+{p.MinGain} a +{p.MaxGain}", 18, Ui.Success));
            h.AddChild(Ui.Label(p.DaysLeft <= 1 ? "llega mañana" : $"faltan {p.DaysLeft} días", 18, Ui.TextSecondary, Ui.Bold));
        }
        bool open = _league!.Status is not (LeagueStatus.Waiting or LeagueStatus.Closed);
        bool full = _dev.Projects.Count >= _dev.MaxProjects;
        if (!open) { _body.AddChild(Ui.Paragraph("La fábrica abre cuando empieza la liga.", 17, Ui.TextMuted)); return; }

        var card2 = Ui.Card();
        _body.AddChild(card2);
        var v = Ui.VBox(10, card2);
        v.AddChild(Ui.Label(full ? $"La fábrica está al máximo ({_dev.MaxProjects} diseños a la vez)." : "Nuevo diseño", 22, Ui.Text, Ui.Bold));
        if (full) return;

        var parts = Ui.HBox(8, v);
        foreach (var t in CarDevelopment.Parts)
        {
            bool busy = _dev.Projects.Any(p => p.Type == t.ToString());
            var chip = Ui.Chip(CarDevelopment.Name(t).ToUpperInvariant(), t == _designType, () => { _designType = t; Build(); });
            chip.Disabled = busy;
            parts.AddChild(chip);
        }
        var approaches = Ui.HBox(8, v);
        foreach (var a in Enum.GetValues<DesignApproach>())
            approaches.AddChild(Ui.Chip(CarDevelopment.Name(a).ToUpperInvariant(), a == _designApproach, () => { _designApproach = a; Build(); }));
        approaches.AddChild(Ui.Spacer());
        foreach (int u in new[] { 1, 2 })
            approaches.AddChild(Ui.Chip(u == 1 ? "1 UNIDAD" : "2 UNIDADES", u == _designUnits, () => { _designUnits = u; Build(); }));

        string dept = CarDevelopment.Department(_designType);
        int chief = _dev.Chiefs.GetValueOrDefault(dept);
        var spec = CarDevelopment.Spec(_designApproach);
        var facility = Eras.For(dept);
        double factor = CarDevelopment.GainFactor(_designType, chief, CurrentEra, _dev.Facilities.GetValueOrDefault(facility.ToString(), 1));
        var (min, max) = CarDevelopment.ExpectedGain(_designApproach, factor);
        long cost = CarDevelopment.Cost(_designApproach, _designUnits, CurrentEra, _dev.Facilities.GetValueOrDefault(nameof(Facility.Factory), 1));
        var best = _dev.Parts.Where(p => p.Type == _designType.ToString()).Select(p => p.Performance).DefaultIfEmpty(0).Max();
        double rel = CarDevelopment.ExpectedReliability(_designApproach, chief, CurrentEra);
        string deptName = dept switch { "AERO" => "Aerodinámica", "POWERTRAIN" => "Motor", _ => "Chasis" };
        v.AddChild(Ui.Paragraph($"Tu mejor {CarDevelopment.Name(_designType).ToLowerInvariant()} da +{best}. Este diseño: +{min} a +{max} sobre ella, fiabilidad ~{rel:P0}, "
            + $"{spec.Days} días de fabricación, {_designUnits} unidad{(_designUnits > 1 ? "es" : "")}.", 18, Ui.TextSecondary));
        v.AddChild(Ui.Paragraph(chief > 0 ? $"Jefe de {deptName}: media {chief} ({(CarDevelopment.ChiefFactor(chief) - 1) * 100:+0;-0} % de mejora)."
            : $"Sin jefe de {deptName}: el diseño rinde un 20 % menos. Fíchalo en el Mercado.", 17, chief > 0 ? Ui.TextMuted : Ui.Warning));
        if (Math.Abs(CurrentEra.Gain(dept) - 1) > 0.01)
            v.AddChild(Ui.Paragraph($"{CurrentEra.Name}: los diseños de {deptName.ToLowerInvariant()} rinden un {(CurrentEra.Gain(dept) - 1) * 100:+0;-0} %.", 17, CurrentEra.Gain(dept) < 1 ? Ui.Warning : Ui.Success));
        bool overCap = _dev.BudgetCap > 0 && _dev.SeasonSpent + cost > _dev.BudgetCap;
        var foot = Ui.HBox(14, v);
        foot.AddChild(Ui.Expand(Ui.Label($"Coste: {Ui.Money(cost)}", 22, _dev.Funds >= cost ? Ui.Text : Ui.Danger, Ui.Bold)));
        var go = Ui.Button("INICIAR DISEÑO  ›", () => DevAction(Menu.Api.StartDesign(_leagueId, mine.Id,
            new DesignRequest { Type = _designType.ToString(), Approach = _designApproach.ToString(), Units = _designUnits }),
            $"Diseño de {CarDevelopment.Name(_designType).ToLowerInvariant()} en marcha"), Ui.Variant.Primary, 300, 64);
        go.Disabled = _dev.Funds < cost || overCap || _dev.Projects.Any(p => p.Type == _designType.ToString());
        if (overCap) v.AddChild(Ui.Label("Este diseño supera el tope de gasto de la temporada.", 17, Ui.Danger));
        foot.AddChild(go);
    }

    // ---------- Comparativa ----------

    private void BuildGridComparison(Dictionary<string, double> paces)
    {
        _body.AddChild(Ui.Title($"La parrilla en {LeagueCalendar.Get(NextTrackId).Name}", 26));
        var rows = _cars.Select(c => (Car: c, Pace: paces[c.CarId])).OrderByDescending(x => x.Pace).ToList();
        string? mineTeam = MyTeam?.TeamId;
        int pos = 0;
        foreach (var (car, pace) in rows)
        {
            pos++;
            var team = Team(car.TeamId);
            var lt = _leagueTeams.FirstOrDefault(t => t.Id == car.LeagueTeamId);
            string driver = lt != null && lt.DriverIds.Count >= car.Slot ? DriverName(lt.DriverIds[car.Slot - 1]) : $"Coche {car.Slot}";
            var card = Ui.Card(car.TeamId == mineTeam ? new Color(team?.Branding.PrimaryColor ?? "#333333").Darkened(0.6f) : Ui.Panel, Ui.Border, 14, 4);
            _body.AddChild(card);
            var h = Ui.HBox(12, card);
            var p = Ui.Label(pos.ToString(), 19, Ui.Text, Ui.Black, HorizontalAlignment.Center);
            p.CustomMinimumSize = new Vector2(44, 0);
            h.AddChild(p);
            h.AddChild(new ColorRect { Color = new Color(team?.Branding.PrimaryColor ?? "#888888"), CustomMinimumSize = new Vector2(5, 30) });
            h.AddChild(Ui.Expand(Ui.Label($"{team?.Name} · coche {car.Slot} ({driver})", 18, Ui.Text)));
            double d = (pace - 1) * 100;
            h.AddChild(Ui.Label($"{(d >= 0 ? "+" : "")}{d:0.00} %", 18, d >= 0 ? Ui.Success : Ui.Danger, Ui.Bold));
        }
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
