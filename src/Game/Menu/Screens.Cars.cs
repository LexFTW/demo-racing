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
        var weights = CarDevelopment.TrackWeights(TrackLibrary.Get(NextTrackId).SpeedKmh);

        var head = Ui.HBox(14, _body);
        head.AddChild(Ui.Expand(Ui.Title($"Coches — {Team(mine.TeamId)?.Name}", 32)));
        head.AddChild(Ui.Label($"Fondos: {Ui.Money(_dev.Funds)}", 22, Ui.Success, Ui.Bold));
        _body.AddChild(Ui.Paragraph("Fondos = presupuesto de desarrollo + caja. Cada diseño se fabrica en una o dos unidades y cada unidad va a un coche: tus dos coches pueden llevar piezas distintas.", 17, Ui.TextMuted));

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
        var gridAvg = _cars.Average(c => CarDevelopment.Pace(StatsOf(c), weights));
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
            double pace = CarDevelopment.Pace(StatsOf(car), weights);
            double delta = (pace / gridAvg - 1) * 100;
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

        BuildFactory(mine);
        BuildGridComparison(weights);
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
        _body.AddChild(Ui.Title("Fábrica", 26));
        foreach (var p in _dev!.Projects)
        {
            var card = Ui.Card(new Color(Ui.Secondary, 0.08f), new Color(Ui.Secondary, 0.5f), 18, 10);
            _body.AddChild(card);
            var h = Ui.HBox(12, card);
            h.AddChild(Ui.Expand(Ui.Label($"{PartName(p.Type)} · {CarDevelopment.Name(Enum.Parse<DesignApproach>(p.Approach))} · {p.Units} unidad{(p.Units > 1 ? "es" : "")}", 19, Ui.Text, Ui.Bold)));
            h.AddChild(Ui.Label($"+{p.MinGain} a +{p.MaxGain}", 18, Ui.Success));
            h.AddChild(Ui.Label(p.RacesLeft == 1 ? "lista tras la próxima carrera" : $"faltan {p.RacesLeft} carreras", 18, Ui.TextSecondary, Ui.Bold));
        }
        bool open = _league!.Status is not (LeagueStatus.Waiting or LeagueStatus.Closed);
        bool full = _dev.Projects.Count >= CarDevelopment.MaxProjects;
        if (!open) { _body.AddChild(Ui.Paragraph("La fábrica abre cuando empieza la liga.", 17, Ui.TextMuted)); return; }

        var card2 = Ui.Card();
        _body.AddChild(card2);
        var v = Ui.VBox(10, card2);
        v.AddChild(Ui.Label(full ? $"La fábrica está al máximo ({CarDevelopment.MaxProjects} diseños a la vez)." : "Nuevo diseño", 22, Ui.Text, Ui.Bold));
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
        var (min, max) = CarDevelopment.ExpectedGain(_designApproach, chief);
        long cost = CarDevelopment.Cost(_designApproach, _designUnits);
        var best = _dev.Parts.Where(p => p.Type == _designType.ToString()).Select(p => p.Performance).DefaultIfEmpty(0).Max();
        double rel = Math.Clamp(spec.Reliability + CarDevelopment.ChiefReliability(chief), 0.5, 0.98);
        string deptName = dept switch { "AERO" => "Aerodinámica", "POWERTRAIN" => "Motor", _ => "Chasis" };
        v.AddChild(Ui.Paragraph($"Tu mejor {CarDevelopment.Name(_designType).ToLowerInvariant()} da +{best}. Este diseño: +{min} a +{max} sobre ella, fiabilidad ~{rel:P0}, "
            + $"{spec.Races} carrera{(spec.Races > 1 ? "s" : "")} de fabricación, {_designUnits} unidad{(_designUnits > 1 ? "es" : "")}.", 18, Ui.TextSecondary));
        v.AddChild(Ui.Paragraph(chief > 0 ? $"Jefe de {deptName}: media {chief} ({(CarDevelopment.ChiefFactor(chief) - 1) * 100:+0;-0} % de mejora)."
            : $"Sin jefe de {deptName}: el diseño rinde un 20 % menos. Fíchalo en el Mercado.", 17, chief > 0 ? Ui.TextMuted : Ui.Warning));
        var foot = Ui.HBox(14, v);
        foot.AddChild(Ui.Expand(Ui.Label($"Coste: {Ui.Money(cost)}", 22, _dev.Funds >= cost ? Ui.Text : Ui.Danger, Ui.Bold)));
        var go = Ui.Button("INICIAR DISEÑO  ›", () => DevAction(Menu.Api.StartDesign(_leagueId, mine.Id,
            new DesignRequest { Type = _designType.ToString(), Approach = _designApproach.ToString(), Units = _designUnits }),
            $"Diseño de {CarDevelopment.Name(_designType).ToLowerInvariant()} en marcha"), Ui.Variant.Primary, 300, 64);
        go.Disabled = _dev.Funds < cost || _dev.Projects.Any(p => p.Type == _designType.ToString());
        foot.AddChild(go);
    }

    // ---------- Comparativa ----------

    private void BuildGridComparison(Dictionary<CarStat, double> weights)
    {
        _body.AddChild(Ui.Title($"La parrilla en {LeagueCalendar.Get(NextTrackId).Name}", 26));
        var avg = _cars.Average(c => CarDevelopment.Pace(StatsOf(c), weights));
        var rows = _cars.Select(c => (Car: c, Pace: CarDevelopment.Pace(StatsOf(c), weights)))
            .OrderByDescending(x => x.Pace).ToList();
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
            double d = (pace / avg - 1) * 100;
            h.AddChild(Ui.Label($"{(d >= 0 ? "+" : "")}{d:0.00} %", 18, d >= 0 ? Ui.Success : Ui.Danger, Ui.Bold));
        }
    }
}
