using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Reveal screens: moments that deserve a screen of their own, with a short animation, instead of a toast or
/// a line in the messages. A new part out of the factory (it rises into a halo of light, its gain counts up,
/// and the forecast range shows where it landed and how it correlated), and the season's fuel contract (the
/// brand comes in over speed lines in its colour, with what it brings). Each part is shown once per device.
/// </summary>
public partial class LeagueScreen
{
    private const string RevealSection = "reveals";
    private bool _revealOpen;
    private Control? _revealRoot;
    private string? _revealPending;

    private static readonly Dictionary<string, Color> BrandColors = new()
    {
        ["VORTEX"] = new Color("#FF3B30"),
        ["HELION"] = new Color("#FFB300"),
        ["VERDA"] = new Color("#2ECC71"),
        ["DURATEC"] = new Color("#3D8BFF"),
    };

    private HashSet<string> RevealedIds()
    {
        var cfg = new ConfigFile();
        cfg.Load(UiPrefsPath);
        return ((string)cfg.GetValue(RevealSection, _leagueId, "")).Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
    }

    private void MarkRevealed(string id)
    {
        var cfg = new ConfigFile();
        cfg.Load(UiPrefsPath);
        var ids = ((string)cfg.GetValue(RevealSection, _leagueId, "")).Split(',', StringSplitOptions.RemoveEmptyEntries).Append(id).TakeLast(120);
        cfg.SetValue(RevealSection, _leagueId, string.Join(",", ids));
        cfg.Save(UiPrefsPath);
    }

    /// <summary>After a refresh: a part that arrived and hasn't been shown on this device gets its screen.</summary>
    private void CheckReveals()
    {
        // A reveal another dialog closed under us no longer counts as open.
        if (_revealOpen && (_revealRoot == null || !IsInstanceValid(_revealRoot) || !_revealRoot.IsInsideTree())) _revealOpen = false;
        if (_revealOpen || AuctionPhase || _endPage != null || _messages.Count == 0) return;
        var seen = RevealedIds();
        var next = _messages.Where(m => m.PartReveal != null && !seen.Contains(m.Id)).OrderBy(m => m.Day).FirstOrDefault();
        if (next == null) return;
        // Marked as seen only once it's closed: leaving the screen mid-reveal shows it again next time.
        _revealPending = next.Id;
        ShowPartReveal(next.PartReveal!);
    }

    // ---------- The frame every reveal shares ----------

    /// <summary>The dark stage with speed lines and a halo; returns the column to fill and the root.</summary>
    private (Control Root, VBoxContainer Column) RevealStage(Color tint)
    {
        _revealOpen = true;
        var root = new Control { MouseFilter = MouseFilterEnum.Stop };
        var bg = new ColorRect { Color = new Color(0.02f, 0.03f, 0.05f, 0.97f), MouseFilter = MouseFilterEnum.Ignore };
        bg.SetAnchorsPreset(LayoutPreset.FullRect);
        root.AddChild(bg);

        // Speed lines streaking across, some in the moment's colour.
        var size = GetViewportRect().Size;
        var rng = new Random(7);
        for (int i = 0; i < 16; i++)
        {
            float w = 160 + (float)rng.NextDouble() * 520, y = (float)rng.NextDouble() * size.Y;
            var line = new ColorRect
            {
                Color = i % 3 == 0 ? new Color(tint, 0.35f) : new Color(1, 1, 1, 0.06f + 0.06f * (float)rng.NextDouble()),
                Size = new Vector2(w, 2 + rng.Next(3)), Position = new Vector2(-w - (float)rng.NextDouble() * size.X, y),
                MouseFilter = MouseFilterEnum.Ignore,
            };
            root.AddChild(line);
            var t = line.CreateTween().SetLoops();
            float dur = 0.7f + (float)rng.NextDouble() * 1.1f;
            t.TweenProperty(line, "position:x", size.X + 40, dur).From(-w - 40);
            t.TweenInterval(rng.NextDouble() * 0.6);
        }

        // The halo, breathing.
        float g = Math.Min(size.X, size.Y) * 1.1f;
        var glow = new RevealGlow { Tint = tint, Size = new Vector2(g, g), Position = (size - new Vector2(g, g)) / 2, PivotOffset = new Vector2(g, g) / 2 };
        root.AddChild(glow);
        var gt = glow.CreateTween().SetLoops();
        gt.TweenProperty(glow, "scale", new Vector2(1.08f, 1.08f), 1.6).SetTrans(Tween.TransitionType.Sine);
        gt.TweenProperty(glow, "scale", Vector2.One, 1.6).SetTrans(Tween.TransitionType.Sine);

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(LayoutPreset.FullRect);
        root.AddChild(center);
        var col = Ui.VBox(14, center);
        col.Alignment = BoxContainer.AlignmentMode.Center;
        col.CustomMinimumSize = new Vector2(Math.Min(1100, size.X - 80), 0);
        Menu.OpenFullScreen(root);
        _revealRoot = root;
        root.Modulate = new Color(1, 1, 1, 0);
        root.CreateTween().TweenProperty(root, "modulate:a", 1f, 0.3f);
        return (root, col);
    }

    /// <summary>A child that slides up and fades in after <paramref name="delay"/> seconds.</summary>
    private static T Enter<T>(T c, float delay) where T : Control
    {
        c.Modulate = new Color(1, 1, 1, 0);
        var t = c.CreateTween();
        t.TweenInterval(delay);
        t.TweenProperty(c, "modulate:a", 1f, 0.35f);
        return c;
    }

    private void CloseReveal(Action? then = null)
    {
        _revealOpen = false;
        if (_revealPending != null) { MarkRevealed(_revealPending); _revealPending = null; }
        Menu.CloseDialog();
        then?.Invoke();
        // Another part may be waiting.
        Callable.From(CheckReveals).CallDeferred();
    }

    private static Label Centered(Label l)
    {
        l.HorizontalAlignment = HorizontalAlignment.Center;
        return l;
    }

    // ---------- A new part ----------

    private void ShowPartReveal(PartRevealResponse p)
    {
        var verdictColor = p.Correlation.StartsWith("por encima") || p.Correlation.Contains("más alto") ? Ui.Success
            : p.Correlation.StartsWith("por debajo") || p.Correlation.Contains("más bajo") ? Ui.Danger : Ui.Secondary;
        var (_, col) = RevealStage(Ui.Secondary);

        col.AddChild(Enter(Centered(Ui.Label("NUEVA PIEZA · DEPARTAMENTO DE DISEÑO", 18, Ui.Secondary, Ui.Bold)), 0.15f));

        // The part rises into the light.
        var artBox = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        col.AddChild(artBox);
        if (Enum.TryParse<CarPartType>(p.Type, out var type))
        {
            var art = PartArt(type, 460, 250);
            artBox.AddChild(art);
            art.PivotOffset = new Vector2(230, 125);
            art.Scale = new Vector2(0.4f, 0.4f);
            art.Modulate = new Color(1, 1, 1, 0);
            var at = art.CreateTween().SetParallel();
            at.TweenProperty(art, "scale", Vector2.One, 0.7f).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out).SetDelay(0.25f);
            at.TweenProperty(art, "modulate:a", 1f, 0.4f).SetDelay(0.25f);
        }
        col.AddChild(Enter(Centered(Ui.Title(p.Name, 46)), 0.55f));
        col.AddChild(Enter(Centered(Ui.Label(p.Units == 1 ? "1 unidad lista para montar" : $"{p.Units} unidades listas: una por coche", 18, Ui.TextSecondary)), 0.65f));

        // The gain counts up.
        var gain = Centered(Ui.Label("+0", 96, Ui.Success, Ui.Black));
        col.AddChild(Enter(gain, 0.8f));
        var gt = gain.CreateTween();
        gt.TweenInterval(0.9f);
        gt.TweenMethod(Callable.From<float>(v => gain.Text = $"+{Mathf.RoundToInt(v)}"), 0f, p.Gain, 0.9f).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        col.AddChild(Enter(Centered(Ui.Label("de rendimiento sobre tu mejor pieza", 18, Ui.TextMuted)), 0.9f));

        // Where it landed in the forecast.
        var rangeBox = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        col.AddChild(Enter(rangeBox, 1.6f));
        var range = Ui.VBox(6, rangeBox);
        range.CustomMinimumSize = new Vector2(620, 0);
        var ends = Ui.HBox(0, range);
        ends.AddChild(Ui.Expand(Ui.Label($"PREVISTO +{p.MinGain}", 15, Ui.TextMuted, Ui.Bold)));
        ends.AddChild(Ui.Label($"+{p.MaxGain}", 15, Ui.TextMuted, Ui.Bold));
        var track = new PanelContainer { CustomMinimumSize = new Vector2(620, 16), MouseFilter = MouseFilterEnum.Ignore };
        track.AddThemeStyleboxOverride("panel", Ui.Box(new Color(1, 1, 1, 0.08f), 8, 0, 0));
        range.AddChild(track);
        var marker = new ColorRect { Color = verdictColor, Size = new Vector2(10, 28), Position = new Vector2(0, -6), MouseFilter = MouseFilterEnum.Ignore };
        // A plain Control holds the marker: the panel would stretch it over the whole track.
        var holder = new Control { MouseFilter = MouseFilterEnum.Ignore };
        track.AddChild(holder);
        holder.AddChild(marker);
        double span = Math.Max(1, p.MaxGain - p.MinGain);
        float at01 = (float)Math.Clamp((p.Gain - p.MinGain + 0.5) / (span + 1), 0, 1);
        var mt = marker.CreateTween();
        mt.TweenInterval(1.8f);
        mt.TweenProperty(marker, "position:x", at01 * 610, 0.8f).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);

        string verdict = (p.Aero ? "CORRELACIÓN TÚNEL–PISTA: " : "HA SALIDO ") + p.Correlation.ToUpperInvariant();
        var vBox = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        var chip = Ui.Card(new Color(verdictColor, 0.16f), verdictColor, 22, 10);
        chip.AddChild(Ui.Label(verdict, 20, verdictColor, Ui.Black));
        vBox.AddChild(chip);
        col.AddChild(Enter(vBox, 2.5f));
        if (p.Aero)
            col.AddChild(Enter(Centered(Ui.Label(p.TunnelHours > 0 ? $"Validado con {p.TunnelHours} h de túnel de viento" : "Sin horas de túnel de viento", 16, Ui.TextMuted)), 2.6f));

        var buttons = Ui.HBox(14);
        buttons.Alignment = BoxContainer.AlignmentMode.Center;
        buttons.AddChild(Ui.Button("MONTAR EN EL COCHE  ›", () => CloseReveal(() => Go(Page.Cars)), Ui.Variant.Primary, 360, 66));
        buttons.AddChild(Ui.Button("SEGUIR", () => CloseReveal(), Ui.Variant.Ghost, 200, 66));
        col.AddChild(Enter(buttons, 2.8f));
    }

    // ---------- The season's fuel contract ----------

    private void ShowSupplierReveal(FuelSupplierResponse s, int season)
    {
        var tint = BrandColors.GetValueOrDefault(s.Id, Ui.TextSecondary);
        var (_, col) = RevealStage(tint);
        col.AddChild(Enter(Centered(Ui.Label($"CONTRATO DE COMBUSTIBLE · TEMPORADA {season}", 18, tint, Ui.Bold)), 0.15f));

        // The brand sweeps in.
        var name = Centered(Ui.Label(s.Name.ToUpperInvariant(), 62, Ui.Text, Ui.Wide));
        var nameBox = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        nameBox.AddChild(name);
        col.AddChild(nameBox);
        name.Modulate = new Color(1, 1, 1, 0);
        var nt = name.CreateTween().SetParallel();
        nt.TweenProperty(name, "modulate:a", 1f, 0.45f).SetDelay(0.35f);
        nt.TweenProperty(name, "position:x", 0f, 0.6f).From(-260f).SetTrans(Tween.TransitionType.Expo).SetEase(Tween.EaseType.Out).SetDelay(0.35f);
        var bar = new ColorRect { Color = tint, CustomMinimumSize = new Vector2(0, 6), MouseFilter = MouseFilterEnum.Ignore };
        var barBox = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        barBox.AddChild(bar);
        col.AddChild(barBox);
        var bt = bar.CreateTween();
        bt.TweenInterval(0.7f);
        bt.TweenProperty(bar, "custom_minimum_size:x", 520f, 0.5f).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        col.AddChild(Enter(Centered(Ui.Label(s.Tagline, 22, Ui.TextSecondary, Ui.Semi)), 1.0f));

        // What it brings, one line after another.
        float d = 1.3f;
        foreach (var e in s.Effects)
        {
            bool cost = e.StartsWith("Cuesta") || e.StartsWith("+") && e.Contains("consumo");
            var row = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
            var c = Ui.Card(new Color(cost ? Ui.Warning : Ui.Success, 0.12f), new Color(cost ? Ui.Warning : Ui.Success, 0.6f), 22, 8);
            c.AddChild(Ui.Label(e, 22, cost ? Ui.Warning : Ui.Success, Ui.Black));
            row.AddChild(c);
            col.AddChild(Enter(row, d));
            d += 0.25f;
        }
        if (s.Effects.Count == 0) col.AddChild(Enter(Centered(Ui.Label("Sin contrato: ni ventajas ni pagos", 22, Ui.TextMuted, Ui.Bold)), d));
        col.AddChild(Enter(Centered(Ui.Label("Tu proveedor para la temporada", 18, Ui.TextMuted)), d + 0.2f));
        var go = new CenterContainer();
        go.AddChild(Ui.Button("CONTINUAR  ›", () => CloseReveal(), Ui.Variant.Primary, 320, 66));
        col.AddChild(Enter(go, d + 0.4f));
    }
}
