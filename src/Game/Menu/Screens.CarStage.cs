using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Coche › Piezas as a garage (F1 Manager / Motorsport Manager): the car in 3D fills the screen with a
/// marker on each part; car 1 / car 2 switch at the top left, the car's stats against the next circuit at
/// the bottom left. Tapping a part slides in a sheet from the right with the fitted part, its repair, the
/// spares of that type to fit instead and a shortcut to design a new one.
/// </summary>
public partial class LeagueScreen
{
    private int _carSlot = 1;
    private CarPartType? _partSel;
    private VBoxContainer? _sheet;
    private PanelContainer? _sheetCard;
    private CarGarage? _garage;
    private float? _garageYaw;

    /// <summary>Opens the car screen with this part's sheet already out.</summary>
    public CarPartType? InitialPart { init => _partSel = value; }

    private static Color ConditionTone(double c) => c < 0.3 ? Ui.Danger : c < 0.6 ? Ui.Warning : Ui.Success;

    private CarPartResponse? Fitted(CarPartType t, int slot) =>
        _dev?.Parts.FirstOrDefault(p => p.FittedTo == slot && p.Type == t.ToString());

    private Control BuildCarStage()
    {
        var stage = new Control { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipContents = true };
        var mine = MyTeam;
        if (mine == null || _dev == null || _cars.Count == 0 || Teams.All.FirstOrDefault(t => t.Id == mine.TeamId) is not { } team)
        {
            stage.AddChild(Ui.Paragraph("Todavía no hay coches en esta liga."));
            return stage;
        }
        var car = _cars.FirstOrDefault(c => c.LeagueTeamId == mine.Id && c.Slot == _carSlot) ?? _cars.First(c => c.LeagueTeamId == mine.Id);
        _carSlot = car.Slot;
        var driverId = mine.DriverIds.Count >= _carSlot ? mine.DriverIds[_carSlot - 1] : null;
        var driver = Drivers.All.FirstOrDefault(d => d.Key == driverId || d.Id == driverId) ?? Drivers.All.FirstOrDefault(d => d.TeamId == team.Id) ?? Drivers.All[0];

        // The garage with a marker per part: gain and condition, coloured by wear.
        var markers = new List<CarGarage.Marker>();
        foreach (var t in CarDevelopment.Parts)
        {
            var part = Fitted(t, _carSlot);
            bool designing = _dev.Projects.Any(p => p.Type == t.ToString());
            string text = part == null ? $"{CarDevelopment.Name(t)} · sin pieza"
                : $"{CarDevelopment.Name(t)}  {(part.Performance > 0 ? "+" + part.Performance : "0")}  ·  {part.Condition:P0}{(designing ? "  ⚙" : "")}";
            markers.Add(new((int)t, CarGarage.Parts[t], text, part == null ? Ui.Danger : ConditionTone(part.Condition), _partSel == t));
        }
        var generations = CarKits.Generations(_dev!.Parts.Where(p => p.FittedTo == _carSlot));
        var garage = _garage = new CarGarage(team, driver, markers, generations) { Covered = 660 };
        if (_garageYaw is { } yaw) garage.Yaw = yaw;
        garage.SetAnchorsPreset(LayoutPreset.FullRect);
        stage.AddChild(garage);
        garage.Tapped += id => Rebuild(() => _partSel = _partSel == (CarPartType)id ? null : (CarPartType)id);

        // Top left: the two cars.
        var weights = CarDevelopment.EraWeights(TrackLibrary.Get(NextTrackId).SpeedKmh, CurrentEra);
        var switcher = Ui.Card(new Color(0.06f, 0.07f, 0.1f, 0.92f), Ui.Border, 8, 8);
        switcher.SetAnchorsPreset(LayoutPreset.TopLeft);
        switcher.Position = new Vector2(8, 8);
        stage.AddChild(switcher);
        var top = Ui.HBox(8, switcher);
        foreach (var c in _cars.Where(c => c.LeagueTeamId == mine.Id).OrderBy(c => c.Slot))
        {
            string dn = mine.DriverIds.Count >= c.Slot ? DriverName(mine.DriverIds[c.Slot - 1]) : "sin piloto";
            var chip = Ui.Chip($"COCHE {c.Slot} · {dn.ToUpperInvariant()}", c.Slot == _carSlot, () => Rebuild(() => _carSlot = c.Slot));
            chip.CustomMinimumSize = new Vector2(0, 60);
            top.AddChild(chip);
        }

        // Bottom left: the car's stats against what the next circuit asks for, and its failure risk.
        // Scaled on our own cars: the rivals' numbers aren't known (they show in the test and the races).
        double statMax = Math.Max(15, _cars.Where(c => c.LeagueTeamId == mine.Id).SelectMany(c => c.Stats.Values).DefaultIfEmpty(0).Max());
        var info = Ui.Card(new Color(0.06f, 0.07f, 0.1f, 0.9f), Ui.Border, 18, 12);
        info.SetAnchorsPreset(LayoutPreset.BottomLeft);
        info.GrowVertical = GrowDirection.Begin;
        info.OffsetLeft = 8; info.OffsetBottom = -8; info.OffsetRight = 640;
        stage.AddChild(info);
        var iv = Ui.VBox(6, info);
        iv.AddChild(Ui.Caption($"Coche {_carSlot} para {LeagueCalendar.Get(NextTrackId).Name}", 15));
        foreach (var s in CarDevelopment.Stats.OrderByDescending(s => weights[s]))
        {
            var row = Ui.HBox(10, iv);
            var name = Ui.Label(CarDevelopment.Name(s), 16, Ui.TextSecondary);
            name.CustomMinimumSize = new Vector2(190, 0);
            row.AddChild(name);
            var m = Ui.Meter(StatsOf(car)[s] / statMax, Ui.Secondary, 0, 10);
            m.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            m.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.AddChild(m);
            row.AddChild(Ui.Label($"{StatsOf(car)[s]:0.0}", 16, Ui.Text, Ui.Bold));
            var w = Ui.Label($"pesa {weights[s]:P0}", 14, Ui.TextMuted);
            w.CustomMinimumSize = new Vector2(92, 0);
            row.AddChild(w);
        }
        double fail = CarDevelopment.CarFailureChance(_dev.Parts.Where(p => p.FittedTo == _carSlot)
            .Select(p => new CarDevelopment.FittedPart(Enum.Parse<CarPartType>(p.Type), p.Performance, p.Reliability, p.Condition)));
        iv.AddChild(Ui.Label($"Riesgo de avería por carrera: {fail:P0}", 16, fail > 0.15 ? Ui.Danger : fail > 0.09 ? Ui.Warning : Ui.TextMuted, Ui.Bold));

        // The sheet on the right: the chosen part, or the car's summary.
        _sheetCard = Ui.Card(new Color(0.06f, 0.07f, 0.1f, 0.95f), Ui.Border, 24, 18);
        _sheetCard.SetAnchorsPreset(LayoutPreset.RightWide);
        _sheetCard.OffsetLeft = -660; _sheetCard.OffsetTop = 8; _sheetCard.OffsetRight = -8; _sheetCard.OffsetBottom = -8;
        stage.AddChild(_sheetCard);
        var scroll = Ui.Scroll(_sheet = Ui.VBox(12));
        _sheetCard.AddChild(scroll);
        if (_partSel is { } sel) FillPartSheet(mine, sel);
        else FillCarSheet(mine);

        var hint = Ui.Label("Toca una pieza · arrastra para girar el coche", 16, Colors.White);
        hint.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.8f));
        hint.AddThemeConstantOverride("outline_size", 6);
        hint.SetAnchorsPreset(LayoutPreset.CenterBottom);
        hint.GrowHorizontal = GrowDirection.Both;
        hint.OffsetTop = -36; hint.OffsetBottom = -10;
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        stage.AddChild(hint);

        // Slide the sheet in when a part is chosen.
        if (_partSel != null)
        {
            _sheetCard.Modulate = new Color(1, 1, 1, 0);
            Callable.From(() =>
            {
                if (_sheetCard == null || !IsInstanceValid(_sheetCard)) return;
                float x = _sheetCard.Position.X;
                _sheetCard.Position = new Vector2(x + 120, _sheetCard.Position.Y);
                var tw = _sheetCard.CreateTween().SetParallel().SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Cubic);
                tw.TweenProperty(_sheetCard, "position:x", x, 0.22);
                tw.TweenProperty(_sheetCard, "modulate:a", 1.0, 0.18);
            }).CallDeferred();
        }
        return stage;
    }

    /// <summary>No part chosen: worn parts, the parts store and the works in the factory.</summary>
    private void FillCarSheet(LeagueTeamResponse mine)
    {
        var v = _sheet!;
        v.AddChild(Ui.Caption("Coche " + _carSlot, 15));
        v.AddChild(Ui.Title("Piezas montadas", 30));
        foreach (var t in CarDevelopment.Parts)
        {
            var part = Fitted(t, _carSlot);
            // A part about to break stands out in red.
            bool broken = part == null || part.Condition < 0.3;
            var row = Ui.Card(broken ? Ui.Panel.Blend(new Color(Ui.Danger, 0.16f)) : Ui.Panel, broken ? Ui.Danger : Ui.Border, 14, 8);
            v.AddChild(row);
            var h = Ui.HBox(10, row);
            var b = Ui.Button(CarDevelopment.Name(t), () => Rebuild(() => _partSel = t), Ui.Variant.Ghost, 236, 48);
            b.Alignment = HorizontalAlignment.Left;
            h.AddChild(b);
            if (part == null) { h.AddChild(Ui.Label("sin pieza", 17, Ui.Danger, Ui.Bold)); continue; }
            h.AddChild(Ui.Label(part.Performance > 0 ? $"+{part.Performance}" : "0", 18, part.Performance > 0 ? Ui.Success : Ui.TextSecondary, Ui.Bold));
            var m = Ui.Meter(part.Condition, ConditionTone(part.Condition), 0, 10);
            m.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            m.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            h.AddChild(m);
            var state = Ui.Label($"{part.Condition:P0}", 17, broken ? Ui.Danger : Ui.TextSecondary, Ui.Bold, HorizontalAlignment.Right);
            state.CustomMinimumSize = new Vector2(66, 0);
            h.AddChild(state);
        }
        var worn = _dev!.Parts.Where(p => p.FittedTo == _carSlot && p.Condition < 0.7).ToList();
        if (worn.Count > 0)
            v.AddChild(Ui.Button($"REPARAR {worn.Count} PIEZA{(worn.Count > 1 ? "S" : "")} ({Ui.Money(worn.Count * Specialties.RepairCost(_dev.Specialties))})", async () =>
            {
                foreach (var part in worn)
                    if (await Menu.Call(Menu.Api.RepairPart(_leagueId, mine.Id, part.Id)) == null) break;
                Menu.Toast("Piezas reparadas", MainMenu.ToastKind.Success);
                await Refresh();
            }, Ui.Variant.Primary, 0, 58));
        int spares = _dev.Parts.Count(p => p.FittedTo == null);
        v.AddChild(Ui.Paragraph(spares == 0 ? "No hay piezas en el almacén." : $"{spares} pieza{(spares > 1 ? "s" : "")} en el almacén: toca una pieza del coche para cambiarla.", 17, Ui.TextMuted));
        foreach (var p in _dev.Projects)
            v.AddChild(Ui.Label($"⚙ {PartName(p.Type)}: {(p.DaysLeft <= 1 ? "llega mañana" : $"faltan {p.DaysLeft} días")}", 17, Ui.Secondary, Ui.Bold));
    }

    /// <summary>A part chosen: what it does, the fitted one, the spares to swap in and a new design.</summary>
    private void FillPartSheet(LeagueTeamResponse mine, CarPartType t)
    {
        var v = _sheet!;
        var head = Ui.HBox(10, v);
        var hv = Ui.Expand(Ui.VBox(2));
        head.AddChild(hv);
        hv.AddChild(Ui.Caption($"Coche {_carSlot} · {DeptName(CarDevelopment.Department(t))}", 15));
        hv.AddChild(Ui.Title(CarDevelopment.Name(t), 32));
        head.AddChild(Ui.Button("✕", () => Rebuild(() => _partSel = null), Ui.Variant.Ghost, 56, 56));
        v.AddChild(Ui.Paragraph("Mejora " + string.Join(", ", CarDevelopment.Contribution(t).OrderByDescending(x => x.Value)
            .Select(x => $"{CarDevelopment.Name(x.Key).ToLowerInvariant()} ({x.Value:P0})")) + ".", 17, Ui.TextSecondary));

        var part = Fitted(t, _carSlot);
        var card = Ui.Card(new Color(Ui.Secondary, 0.08f), new Color(Ui.Secondary, 0.45f), 18, 12);
        v.AddChild(card);
        var cv = Ui.VBox(8, card);
        if (part == null) cv.AddChild(Ui.Label("No hay ninguna pieza montada.", 19, Ui.Danger, Ui.Bold));
        else
        {
            var h = Ui.HBox(10, cv);
            h.AddChild(Ui.Expand(Ui.Label("Montada: " + part.Name, 21, Ui.Text, Ui.Bold)));
            h.AddChild(Ui.Label(part.Performance > 0 ? $"+{part.Performance}" : "0", 24, part.Performance > 0 ? Ui.Success : Ui.TextSecondary, Ui.Bold));
            var ch = Ui.HBox(10, cv);
            ch.AddChild(Ui.Label("Estado", 16, Ui.TextSecondary));
            var m = Ui.Meter(part.Condition, ConditionTone(part.Condition), 0, 12);
            m.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            m.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            ch.AddChild(m);
            ch.AddChild(Ui.Label($"{part.Condition:P0}", 17, Ui.Text, Ui.Bold));
            cv.AddChild(Ui.Label($"Fiabilidad {part.Reliability:P0} · rinde {CarDevelopment.Effective(part.Performance, part.Condition):+0.0;-0.0;0} ahora", 16, part.Reliability < 0.78 ? Ui.Warning : Ui.TextMuted));
            if (part.Condition < 0.7)
                cv.AddChild(Ui.Button($"REPARAR ({Ui.Money(Specialties.RepairCost(_dev!.Specialties))})", () => DevAction(Menu.Api.RepairPart(_leagueId, mine.Id, part.Id), "Pieza reparada"), Ui.Variant.Primary, 0, 54));
        }

        // The other car's one, for comparison, and the spares of this type.
        var other = Fitted(t, 3 - _carSlot);
        if (other != null) v.AddChild(Ui.Label($"En el coche {3 - _carSlot}: {other.Name} ({(other.Performance > 0 ? "+" + other.Performance : "0")}, {other.Condition:P0})", 16, Ui.TextMuted));
        var spares = _dev!.Parts.Where(p => p.FittedTo == null && p.Type == t.ToString()).OrderByDescending(p => p.Performance).ToList();
        v.AddChild(Ui.Caption("Almacén", 15));
        if (spares.Count == 0) v.AddChild(Ui.Paragraph("No hay repuestos de esta pieza.", 17, Ui.TextMuted));
        foreach (var sp in spares)
        {
            var row = Ui.Card(Ui.Panel, Ui.Border, 14, 8);
            v.AddChild(row);
            var h = Ui.HBox(10, row);
            var nv = Ui.Expand(Ui.VBox(0));
            h.AddChild(nv);
            nv.AddChild(Ui.Label(sp.Name, 18, Ui.Text, Ui.Bold));
            nv.AddChild(Ui.Label($"{(sp.Performance > 0 ? "+" + sp.Performance : "0")} · estado {sp.Condition:P0} · fiab. {sp.Reliability:P0}", 15, Ui.TextSecondary));
            int diff = sp.Performance - (part?.Performance ?? 0);
            if (diff != 0) h.AddChild(Ui.Label($"{diff:+0;-0}", 18, diff > 0 ? Ui.Success : Ui.Danger, Ui.Bold));
            h.AddChild(Ui.Button("MONTAR", () => DevAction(Menu.Api.FitPart(_leagueId, mine.Id, sp.Id, _carSlot), $"{sp.Name} montado en el coche {_carSlot}"), Ui.Variant.Secondary, 0, 50));
        }

        // Designing: the works in progress, or a shortcut to the factory.
        var project = _dev.Projects.FirstOrDefault(p => p.Type == t.ToString());
        if (project != null)
            v.AddChild(Ui.Label($"⚙ En fábrica: +{project.MinGain} a +{project.MaxGain}, {(project.DaysLeft <= 1 ? "llega mañana" : $"faltan {project.DaysLeft} días")}", 17, Ui.Secondary, Ui.Bold));
        else
            v.AddChild(Ui.Button($"NUEVO DISEÑO: {CarDevelopment.Name(t).ToUpperInvariant()}  ›", () => { _designType = t; _factoryHow = true; Go(Page.Factory); }, Ui.Variant.Primary, 0, 58));
    }

    /// <summary>Rebuilds the car screen keeping the car turned the way it was.</summary>
    private void Rebuild(Action change)
    {
        if (_garage != null && IsInstanceValid(_garage)) _garageYaw = _garage.Yaw;
        change();
        Build();
    }

    private static string DeptName(string dept) => dept switch { "AERO" => "Aerodinámica", "POWERTRAIN" => "Motor", _ => "Chasis" };
}
