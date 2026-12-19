using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// The race card, compact: only what you look at every lap (tyre, the gaps ahead and behind) and what you
/// tap often (the three driving modes, the box call). Tapping the header opens the full card (battery and
/// energy, sectors, priority, strategy, car) for that driver; the other stays compact.
/// </summary>
public partial class RaceHud
{
    private string? _detailCarId;
    private static readonly (DriverMode Mode, string Label, Color Color)[] QuickModes =
    {
        (DriverMode.Conserve, "CUIDAR", new Color("#4fd1d9")), (DriverMode.Normal, "NORMAL", new Color("#3a4250")), (DriverMode.Push, "ATACAR", new Color("#ff4d4d")),
    };

    private void BuildQuick(DriverCard card, VBoxContainer cardBox)
    {
        var panel = new PanelContainer { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        panel.AddThemeStyleboxOverride("panel", Style(CarbonRow, 0, 12, 10));
        var v = Box(new VBoxContainer(), 8);

        var line = Box(new HBoxContainer(), 10);
        var tyre = Text("-", _bold, 18, Colors.White);
        tyre.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        var ahead = Text("▲ -", _bold, 17, Colors.White);
        var behind = Text("▼ -", _bold, 17, Muted);
        line.AddChild(tyre);
        line.AddChild(ahead);
        line.AddChild(behind);
        v.AddChild(line);

        var modes = Box(new HBoxContainer(), 4);
        var buttons = new Button[QuickModes.Length];
        for (int i = 0; i < QuickModes.Length; i++)
        {
            var (mode, label, _) = QuickModes[i];
            var b = new Button { Text = label, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 48), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            b.AddThemeFontOverride("font", _black);
            b.AddThemeFontSizeOverride("font_size", 15);
            b.Pressed += () => DriverModeSelected?.Invoke(card.CarId, mode);
            buttons[i] = b;
            modes.AddChild(b);
        }
        v.AddChild(modes);

        var box = new Button { Text = "LLAMAR A BOX", ToggleMode = true, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 50) };
        box.AddThemeFontSizeOverride("font_size", 18);
        box.Pressed += () => BoxPressed(card);
        v.AddChild(box);

        var hint = Text("Toca la cabecera para más órdenes", _semi, 12, Muted);
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        v.AddChild(hint);
        panel.AddChild(v);
        cardBox.AddChild(panel);
        cardBox.MoveChild(panel, 1);
        card.Quick = panel;
        card.QuickTyre = tyre;
        card.QuickAhead = ahead;
        card.QuickBehind = behind;
        card.QuickModes = buttons;
        card.QuickBox = box;
    }

    private void FillQuick(DriverCard card, RaceCarState car, DriverMode mode, bool active, bool box)
    {
        if (card.Quick == null || card.QuickModes == null) return;
        card.QuickTyre!.Text = $"{TyreLetter(car.TyreCompound)} · {car.TyreAge:0}v · {(1 - car.TyreWear) * 100:0}%";
        card.QuickTyre.AddThemeColorOverride("font_color", TyreColor(car.TyreCompound));
        card.QuickAhead!.Text = car.Position == 1 || car.Retired ? "▲ -" : $"▲ +{car.GapToCarAhead:0.0}";
        var behind = _last?.Cars.FirstOrDefault(c => c.Position == car.Position + 1);
        card.QuickBehind!.Text = behind == null || behind.Retired || car.Retired ? "▼ -" : $"▼ −{behind.GapToCarAhead:0.0}";
        for (int i = 0; i < card.QuickModes.Length; i++)
        {
            var (m, _, color) = QuickModes[i];
            bool on = m == mode;
            var b = card.QuickModes[i];
            foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled" })
                b.AddThemeStyleboxOverride(st, Style(on ? color : new Color("#20262e"), 6, 4, 4));
            b.AddThemeColorOverride("font_color", on ? (m == DriverMode.Normal ? Colors.White : Ink) : Muted);
            if (b.Disabled != !active) b.Disabled = !active;
        }
        var q = card.QuickBox!;
        if (q.Disabled != (!active || car.PitLane)) q.Disabled = !active || car.PitLane;
        if (q.ButtonPressed != box) q.SetPressedNoSignal(box);
        string text = car.PitLane ? "EN BOXES" : box ? "BOX ESTA VUELTA" : "LLAMAR A BOX";
        if (q.Text != text) q.Text = text;
    }

    /// <summary>Race: every card compact except the one opened (tapped), which shows the full card.</summary>
    private void FitRaceCards(int count)
    {
        if (_detailCarId != null && _cards.Take(count).All(c => c.CarId != _detailCarId)) _detailCarId = null;
        foreach (var c in _cards.Take(count))
        {
            bool detail = c.CarId == _detailCarId;
            var tabs = _tabs[c];
            if (c.CompactBox.Visible) c.CompactBox.Visible = false;
            if (c.Quick != null && c.Quick.Visible == detail) c.Quick.Visible = !detail;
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
