using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// The pit-wall card, compact (practice, qualifying and race): three readouts (tyre and, by session, the
/// gaps or the lap times), the controls you use often (race: the three driving modes; in the garage: the
/// compound, the set and the out-lap or the set-up) and one main action (box / out on track / back to the
/// garage). The header or MÁS opens the full card (tabs: driver, strategy, car) for that driver.
/// </summary>
public partial class RaceHud
{
    private string? _detailCarId;
    private static readonly Color Tile = new(1, 1, 1, 0.055f);
    private static readonly Color Segment = new("#1a1f27");
    private static readonly (DriverMode Mode, string Label, Color Color)[] QuickModes =
    {
        (DriverMode.Conserve, "CUIDAR", new Color("#4fd1d9")), (DriverMode.Normal, "NORMAL", new Color("#e8ecf2")), (DriverMode.Push, "ATACAR", new Color("#ff4d4d")),
    };

    private sealed class QuickParts
    {
        public required Control Panel;
        public required Label[] Captions, Values;
        public required TyreChip Tyre;
        public required Control Modes, Garage, SetRow, Track;
        public required Button[] ModeButtons;
        public required TyreChip[] Compounds;
        public required Button Set, Prep, Setup, Main, More;
        public required Label TrackText;
        public required ProgressBar TrackBar;
        public required Control BatteryRow;
        public required ProgressBar Battery;
        public required Label BatteryText;
        public Label? FuelText;
        public Button? FuelSave;
    }

    private readonly Dictionary<DriverCard, QuickParts> _quick = new();

    private Button Flat(string text, int size, float height)
    {
        var b = new Button { Text = text, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(0, height), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        b.AddThemeFontOverride("font", _black);
        b.AddThemeFontSizeOverride("font_size", size);
        return b;
    }

    private static void Paint(Button b, Color bg, Color fg, int radius = 6)
    {
        foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed", "focus" })
            b.AddThemeStyleboxOverride(st, Style(st is "hover" or "hover_pressed" ? bg.Lightened(0.08f) : bg, radius, 6, 4));
        b.AddThemeStyleboxOverride("disabled", Style(bg with { A = bg.A * 0.45f }, radius, 6, 4));
        foreach (var c in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" })
            b.AddThemeColorOverride(c, fg);
        b.AddThemeColorOverride("font_disabled_color", fg with { A = 0.35f });
    }

    private void BuildQuick(DriverCard card, VBoxContainer cardBox)
    {
        var panel = new PanelContainer { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        panel.AddThemeStyleboxOverride("panel", Style(Colors.Transparent, 0, 12, 10));
        var v = Box(new VBoxContainer(), 10);

        // Readouts: tyre · two values (gaps in the race, last / best lap in practice and qualifying).
        var stats = Box(new HBoxContainer(), 6);
        var captions = new Label[3];
        var values = new Label[3];
        TyreChip tyreChip = null!;
        for (int i = 0; i < 3; i++)
        {
            var tile = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsStretchRatio = i == 0 ? 1.5f : 1, MouseFilter = Control.MouseFilterEnum.Ignore };
            tile.AddThemeStyleboxOverride("panel", Style(Tile, 6, 8, 5));
            var tv = Box(new VBoxContainer(), 0);
            captions[i] = Text("", _bold, 11, Muted);
            values[i] = Text("-", _black, i == 0 ? 16 : 18, Colors.White);
            values[i].ClipText = true;
            tv.AddChild(captions[i]);
            if (i == 0)
            {
                var row = Box(new HBoxContainer(), 6);
                tyreChip = new TyreChip { CustomMinimumSize = new Vector2(22, 22), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore, LetterFont = _black };
                row.AddChild(tyreChip);
                values[i].SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                row.AddChild(values[i]);
                tv.AddChild(row);
            }
            else
            {
                values[i].HorizontalAlignment = HorizontalAlignment.Right;
                captions[i].HorizontalAlignment = HorizontalAlignment.Right;
                tv.AddChild(values[i]);
            }
            tile.AddChild(tv);
            stats.AddChild(tile);
        }
        v.AddChild(stats);

        // Race: the three driving modes, as one segmented control.
        var modesPanel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        modesPanel.AddThemeStyleboxOverride("panel", Style(Segment, 8, 4, 4));
        var modes = Box(new HBoxContainer(), 4);
        var modeButtons = new Button[QuickModes.Length];
        for (int i = 0; i < QuickModes.Length; i++)
        {
            var mode = QuickModes[i].Mode;
            var b = Flat(QuickModes[i].Label, 15, 44);
            // The mode carries the battery with it: attack deploys it, look after recharges it.
            b.Pressed += () =>
            {
                DriverModeSelected?.Invoke(card.CarId, mode);
                EnergyModeSelected?.Invoke(card.CarId, mode switch { DriverMode.Push => EnergyMode.Boost, DriverMode.Conserve => EnergyMode.Harvest, _ => EnergyMode.Balanced });
                if (_last != null) UpdateCards(_last, _last.Cars.OrderBy(c => c.Position).ToList());
            };
            modeButtons[i] = b;
            modes.AddChild(b);
        }
        modesPanel.AddChild(modes);
        v.AddChild(modesPanel);
        // The battery: how much charge is left for the attack.
        var batteryRow = Box(new HBoxContainer(), 8);
        batteryRow.AddChild(Text("BATERÍA", _bold, 11, Muted));
        var battery = new ProgressBar { MinValue = 0, MaxValue = 100, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 8), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
        battery.AddThemeStyleboxOverride("background", Style(new Color(1, 1, 1, 0.12f), 4, 0, 0));
        batteryRow.AddChild(battery);
        var batteryText = Text("80%", _black, 13, Colors.White);
        batteryText.CustomMinimumSize = new Vector2(40, 0);
        batteryText.HorizontalAlignment = HorizontalAlignment.Right;
        batteryRow.AddChild(batteryText);
        v.AddChild(batteryRow);
        // Race fuel and the order to save it.
        var fuelRow = Box(new HBoxContainer(), 8);
        fuelRow.AddChild(Text("GASOLINA", _bold, 11, Muted));
        var fuelText = Text("", _black, 13, Colors.White);
        fuelText.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        fuelRow.AddChild(fuelText);
        var fuelSave = Flat("AHORRAR", 12, 30);
        fuelSave.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
        fuelSave.CustomMinimumSize = new Vector2(110, 30);
        fuelSave.Pressed += () =>
        {
            if (_last?.Cars.FirstOrDefault(c => c.CarId == card.CarId) is { } fc) FuelSaveSelected?.Invoke(card.CarId, !fc.FuelSave);
        };
        fuelRow.AddChild(fuelSave);
        batteryRow.AddSibling(fuelRow);

        // Practice and qualifying, in the garage: the compound to fit, then the set and out-lap (qualifying)
        // or the set-up (practice).
        var garage = Box(new VBoxContainer(), 8);
        var compoundsPanel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        compoundsPanel.AddThemeStyleboxOverride("panel", Style(Segment, 8, 8, 5));
        var compoundRow = Box(new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center }, 0);
        var compounds = new TyreChip[AllCompounds.Length];
        for (int i = 0; i < AllCompounds.Length; i++)
        {
            var compound = AllCompounds[i];
            var chip = new TyreChip { Compound = compound, Clickable = true, CustomMinimumSize = new Vector2(46, 40), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, LetterFont = _black };
            chip.Picked += () =>
            {
                _compoundChoice[card.CarId] = compound;
                if (_last != null) UpdateCards(_last, _last.Cars.OrderBy(c => c.Position).ToList());
            };
            compounds[i] = chip;
            compoundRow.AddChild(chip);
        }
        compoundsPanel.AddChild(compoundRow);
        garage.AddChild(compoundsPanel);
        var setRow = Box(new HBoxContainer(), 6);
        var set = Flat("NUEVO", 14, 40);
        var prep = Flat("SALIDA", 14, 40);
        Paint(set, Segment, Colors.White);
        Paint(prep, Segment, Colors.White);
        set.Pressed += () => ToggleSet(card);
        prep.Pressed += () => CyclePrep(card);
        setRow.AddChild(set);
        setRow.AddChild(prep);
        garage.AddChild(setRow);
        var setup = Flat("REGLAJE", 15, 40);
        Paint(setup, new Color("#3a2a6b"), Colors.White);
        setup.Pressed += () => ShowSetup(card.CarId);
        garage.AddChild(setup);
        v.AddChild(garage);

        // Practice and qualifying, on track: what the car is doing and its tyre temperature.
        var track = Box(new HBoxContainer(), 8);
        var trackText = Text("", _black, 15, Colors.White);
        trackText.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        var trackBar = new ProgressBar { MinValue = 0, MaxValue = 60, ShowPercentage = false, CustomMinimumSize = new Vector2(90, 10), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
        trackBar.AddThemeStyleboxOverride("background", Style(new Color(1, 1, 1, 0.12f), 4, 0, 0));
        track.AddChild(trackText);
        track.AddChild(trackBar);
        v.AddChild(track);

        // The main action.
        var main = Flat("LLAMAR A BOX", 18, 52);
        main.Pressed += () => BoxPressed(card);
        v.AddChild(main);

        var more = new Button { Text = "MÁS ÓRDENES  ▾", FocusMode = Control.FocusModeEnum.None, Flat = true, CustomMinimumSize = new Vector2(0, 26) };
        more.AddThemeFontOverride("font", _bold);
        more.AddThemeFontSizeOverride("font_size", 12);
        more.AddThemeColorOverride("font_color", Muted);
        more.AddThemeColorOverride("font_hover_color", Colors.White);
        more.Pressed += () => ToggleDetail(card);
        v.AddChild(more);

        panel.AddChild(v);
        cardBox.AddChild(panel);
        cardBox.MoveChild(panel, 1);
        card.Quick = panel;
        _quick[card] = new QuickParts
        {
            Panel = panel, Captions = captions, Values = values, Tyre = tyreChip, Modes = modesPanel, Garage = garage, SetRow = setRow, Track = track,
            ModeButtons = modeButtons, Compounds = compounds, Set = set, Prep = prep, Setup = setup, Main = main, More = more,
            TrackText = trackText, TrackBar = trackBar, BatteryRow = batteryRow, Battery = battery, BatteryText = batteryText,
            FuelText = fuelText, FuelSave = fuelSave,
        };
    }

    private void ToggleDetail(DriverCard card)
    {
        _detailCarId = _detailCarId == card.CarId ? null : card.CarId;
        if (_last != null) UpdateCards(_last, _last.Cars.OrderBy(c => c.Position).ToList());
    }

    private static void Show(Control c, bool on) { if (c.Visible != on) c.Visible = on; }

    /// <summary>Fills the compact card from the same state the full card shows (called after it).</summary>
    private void FillQuick(DriverCard card, RaceCarState car, List<RaceCarState> ordered)
    {
        if (!_quick.TryGetValue(card, out var q)) return;
        var session = _last?.Session;
        bool timed = session is { IsTimed: true };
        bool garage = timed && car.InGarage;

        // Readouts.
        q.Captions[0].Text = garage ? "A MONTAR" : "NEUMÁTICO";
        var shownCompound = garage ? ChosenCompound(car.CarId) : car.TyreCompound;
        q.Tyre.Compound = shownCompound;
        q.Tyre.QueueRedraw();
        q.Values[0].Text = garage ? TyreName(shownCompound) : $"{(1 - car.TyreWear) * 100:0}%";
        q.Values[0].AddThemeColorOverride("font_color", garage ? TyreColor(shownCompound) : Colors.White);
        int dryIndex = TyreWeekend.Index(shownCompound);
        if (garage && session!.Type == SessionType.Practice && dryIndex >= 0)
        {
            // Practice: what the engineer knows of this compound (long runs teach him how it degrades).
            double data = car.TyreData is { Length: 3 } d ? d[dryIndex] : 0;
            q.Captions[1].Text = "DATOS";
            q.Values[1].Text = $"{data * 100:0}%";
            q.Values[1].AddThemeColorOverride("font_color", data >= 0.999 ? Gain : data <= 0.001 ? Loss : TyreMedium);
            q.Captions[2].Text = "DURA";
            q.Values[2].Text = LifeRange(car, dryIndex).Replace(" vueltas", "").Replace("–", "-");
            q.Values[2].AddThemeColorOverride("font_color", Colors.White);
        }
        else if (timed)
        {
            double best = session!.BestLap;
            q.Captions[1].Text = "ÚLTIMA";
            q.Values[1].Text = car.LastLap > 0 ? Lap(car.LastLap) : "-";
            q.Values[1].AddThemeColorOverride("font_color", TimeColor(car.LastLap, car.BestLap, best));
            q.Captions[2].Text = "MEJOR";
            q.Values[2].Text = car.BestLap > 0 ? Lap(car.BestLap) : "-";
            q.Values[2].AddThemeColorOverride("font_color", car.BestLap > 0 && car.BestLap <= best + 1e-9 ? SessionBest : Colors.White);
        }
        else
        {
            var behind = ordered.FirstOrDefault(c => c.Position == car.Position + 1);
            q.Captions[1].Text = "DELANTE";
            q.Values[1].Text = car.Position == 1 || car.Retired ? "-" : $"+{car.GapToCarAhead:0.0}";
            q.Values[1].AddThemeColorOverride("font_color", Colors.White);
            q.Captions[2].Text = "DETRÁS";
            q.Values[2].Text = behind == null || behind.Retired || car.Retired ? "-" : $"−{behind.GapToCarAhead:0.0}";
            q.Values[2].AddThemeColorOverride("font_color", behind != null && behind.GapToCarAhead < 1 ? Loss : Colors.White);
        }

        // Race: driving modes and the battery.
        Show(q.Modes, !timed);
        Show(q.BatteryRow, !timed && Rules.Hybrid != HybridKind.None);
        if (q.BatteryRow.GetChild(0) is Label powered) powered.Text = Rules.Hybrid == HybridKind.Kers ? "KERS" : "BATERÍA";
        if (!timed)
        {
            double pct = car.Battery * 100;
            q.Battery.Value = pct;
            var energy = EnergyProvider?.Invoke(car.CarId) ?? car.Energy;
            q.Battery.AddThemeStyleboxOverride("fill", Style(energy == EnergyMode.Boost ? new Color("#ff8a00") : energy == EnergyMode.Harvest ? new Color("#2ecc71") : Cyan, 4, 0, 0));
            q.BatteryText.Text = $"{pct:0}%";
            q.BatteryText.AddThemeColorOverride("font_color", pct < 15 && Rules.Hybrid == HybridKind.Battery ? Loss : Colors.White);
        }
        if (q.FuelText != null && q.FuelSave != null)
        {
            bool fuel = !timed && car.FuelPerLap > 0;
            Show(q.FuelText.GetParent<Control>(), fuel);
            if (fuel && _last != null)
            {
                double margin = FuelModel.MarginLaps(car, Math.Max(0, _last.TotalLaps - car.Lap + 1));
                q.FuelText.Text = FuelLine(car, margin);
                q.FuelText.AddThemeColorOverride("font_color", margin < 0 ? Loss : margin < 0.4 ? Amber : Colors.White);
                q.FuelSave.Text = car.FuelSave ? "AHORRANDO" : "AHORRAR";
                Paint(q.FuelSave, car.FuelSave ? new Color("#2e7d4f") : Segment, Colors.White);
                q.FuelSave.Disabled = car.Retired || car.Status == CarStatus.Finished || _last.Status == RaceStatus.Finished;
            }
        }
        if (!timed)
        {
            var mode = OrdersProvider?.Invoke(car.CarId)?.Mode ?? car.Mode;
            bool active = !car.Retired && _last?.Status != RaceStatus.Finished;
            for (int i = 0; i < q.ModeButtons.Length; i++)
            {
                var (m, _, color) = QuickModes[i];
                bool on = m == mode;
                Paint(q.ModeButtons[i], on ? color : Colors.Transparent, on ? Ink : Muted);
                if (q.ModeButtons[i].Disabled != !active) q.ModeButtons[i].Disabled = !active;
            }
        }

        // Garage: compound, set and out-lap / set-up.
        Show(q.Garage, garage && !car.Eliminated);
        if (garage)
        {
            bool over = session!.TimeRemaining <= 0 || session.Intermission || _last?.Status == RaceStatus.Finished;
            bool canAct = !car.Eliminated && !over;
            // The weekend's sets: how many of each compound are left (new and used), and which one goes on.
            var sets = TyreSetsProvider?.Invoke(car.CarId) ?? Array.Empty<TyreSet>();
            var choice = ChosenCompound(car.CarId);
            foreach (var chip in q.Compounds)
            {
                chip.Selected = chip.Compound == choice;
                chip.Count = sets.Count(s => s.Compound == chip.Compound);
                chip.Disabled = !canAct || chip.Count == 0;
                chip.QueueRedraw();
            }
            int fresh = QualifyingTyres.NewCount(sets, choice);
            var used = QualifyingTyres.BestUsed(sets, choice);
            bool wantNew = WantsNew(car.CarId);
            if (wantNew && fresh == 0 && used != null) wantNew = false;
            if (!wantNew && used == null && fresh > 0) wantNew = true;
            _newSetChoice[car.CarId] = wantNew;
            bool quali = session.Type == SessionType.Qualifying;
            q.Set.Text = fresh == 0 && used == null ? "SIN JUEGOS" : wantNew ? $"NUEVO ×{fresh}" : $"USADO {used!.Wear * 100:0}%";
            q.Set.Disabled = !canAct || fresh == 0 || used == null;
            Show(q.Prep, quali);
            Show(q.Setup, !quali);
            if (quali)
            {
                q.Prep.Text = card.PrepButton.Text;
                q.Prep.Disabled = card.PrepButton.Disabled;
            }
            else q.Setup.Disabled = card.SetupButton.Disabled;
            if (fresh == 0 && used == null) card.Box.Disabled = true;
        }

        // On track in practice / qualifying: what the car is doing, the tyre temperature.
        Show(q.Track, timed && !car.InGarage && !car.Eliminated);
        if (timed && !car.InGarage)
        {
            q.TrackText.Text = car.Run switch { RunPhase.OutLap => "VUELTA DE SALIDA", RunPhase.InLap => "VOLVIENDO A BOXES", _ => "VUELTA LANZADA" };
            q.TrackText.AddThemeColorOverride("font_color", car.Run == RunPhase.Flying ? Loss : Cyan);
            var spec = TyreModel.Spec(car.TyreCompound);
            q.TrackBar.Value = Math.Clamp(car.TyreTemp - (spec.WindowCentre - 30), 0, 60);
            var colour = car.TyreTemp < spec.WindowLow ? Cyan : car.TyreTemp > spec.WindowHigh ? Loss : new Color("#3ddc84");
            q.TrackBar.AddThemeStyleboxOverride("fill", Style(colour, 4, 0, 0));
        }

        // Main action (mirrors the full card's).
        q.Main.Text = card.Box.Text;
        q.Main.Disabled = card.Box.Disabled;
        bool pressed = card.Box.ButtonPressed;
        bool callToAction = timed && car.InGarage;
        Paint(q.Main, pressed ? Amber : callToAction ? F1Red : new Color("#2a313c"), pressed ? Ink : Colors.White, 8);
        q.More.Text = card.CarId == _detailCarId ? "MENOS  ▴" : "MÁS ÓRDENES  ▾";
    }

    /// <summary>Every card compact except the one opened (header or MÁS), which shows the full card.</summary>
    private void FitCompactCards(int count)
    {
        if (_detailCarId != null && _cards.Take(count).All(c => c.CarId != _detailCarId)) _detailCarId = null;
        foreach (var c in _cards.Take(count))
        {
            bool detail = c.CarId == _detailCarId;
            var tabs = _tabs[c];
            if (c.CompactBox.Visible) c.CompactBox.Visible = false;
            if (c.Quick != null) Show(c.Quick, !detail);
            if (detail)
            {
                if (!tabs.Strip.Visible || c.Collapsed) { tabs.Strip.Visible = true; ShowTab(tabs); }
            }
            else
            {
                if (tabs.Strip.Visible) tabs.Strip.Visible = false;
                foreach (var page in tabs.Pages) if (page.Visible) page.Visible = false;
            }
            c.Collapsed = !detail;
        }
    }
}

/// <summary>A tyre as on the TV graphics: a coloured ring with the compound's letter (filled when chosen).</summary>
public partial class TyreChip : Control
{
    public TyreCompound Compound = TyreCompound.Soft;
    public bool Selected = true, Clickable, Disabled;
    /// <summary>Sets of this compound left (drawn as a small number; -1 = not shown).</summary>
    public int Count = -1;
    public Font? LetterFont;
    public event Action? Picked;

    public override void _GuiInput(InputEvent e)
    {
        if (!Clickable || Disabled) return;
        if (e is InputEventMouseButton { Pressed: false, ButtonIndex: MouseButton.Left } || e is InputEventScreenTouch { Pressed: false })
        {
            Picked?.Invoke();
            AcceptEvent();
        }
    }

    private static Color ColorOf(TyreCompound c) => c switch
    {
        TyreCompound.Soft => new Color("#ff3b3b"), TyreCompound.Medium => new Color("#ffd400"), TyreCompound.Hard => new Color("#f2f2f2"),
        TyreCompound.Intermediate => new Color("#3ddc84"), _ => new Color("#3d8bff"),
    };

    private static string LetterOf(TyreCompound c) => c switch
    {
        TyreCompound.Soft => "S", TyreCompound.Medium => "M", TyreCompound.Hard => "H", TyreCompound.Intermediate => "I", _ => "W",
    };

    public override void _Draw()
    {
        var c = Size / 2;
        float r = Mathf.Min(Size.X, Size.Y) / 2 - 2;
        if (Clickable) r = Mathf.Min(r, 16);
        var col = ColorOf(Compound);
        float alpha = Disabled ? 0.35f : Clickable && !Selected ? 0.55f : 1f;
        DrawCircle(c, r, new Color(0.08f, 0.08f, 0.1f, 1));
        if (Selected && Clickable) DrawCircle(c, r + 3, col with { A = 0.28f * alpha });
        DrawArc(c, r - 1.5f, 0, Mathf.Tau, 40, col with { A = alpha }, Math.Max(2.5f, r * 0.24f), true);
        var font = LetterFont ?? ThemeDB.FallbackFont;
        int size = (int)(r * 1.05f);
        var text = LetterOf(Compound);
        var w = font.GetStringSize(text, HorizontalAlignment.Left, -1, size);
        DrawString(font, new Vector2(c.X - w.X / 2, c.Y + size * 0.36f), text, HorizontalAlignment.Left, -1, size, Colors.White with { A = alpha });
        if (Clickable && Count >= 0)
        {
            // How many sets of it are left, on a small dot at the corner.
            var at = c + new Vector2(r * 0.85f, -r * 0.8f);
            DrawCircle(at, 8, Count == 0 ? new Color("#5a1f1f") : new Color("#e8ecf2"));
            string n = Count.ToString();
            var nw = font.GetStringSize(n, HorizontalAlignment.Left, -1, 11);
            DrawString(font, new Vector2(at.X - nw.X / 2, at.Y + 4), n, HorizontalAlignment.Left, -1, 11, Count == 0 ? Colors.White : new Color("#15151e"));
        }
    }
}
