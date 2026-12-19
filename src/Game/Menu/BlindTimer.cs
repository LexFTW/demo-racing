using System;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// «Cronómetro a ciegas», the mini-game on its own (no server): count <see cref="TargetSeconds"/> without
/// a clock. A tap starts it, a second tap stops it (taps in the first <see cref="DeadTimeSeconds"/> are
/// ignored, so a double tap doesn't stop it at once), and the result shows the time to the thousandth, the
/// difference and a verdict. One attempt per instance: <see cref="Finished"/> fires once with the time.
/// <para>
/// The time comes from <see cref="Time.GetTicksUsec"/> (a monotonic clock, like the web's
/// performance.now()), read in the input event itself; touches count on the finger going down (not on
/// release), a mouse click and the space bar work too, and each tap gives a short vibration where the
/// phone allows it. While it runs nothing on screen follows the seconds: only "En marcha…" and a slow,
/// drifting animation whose speed keeps changing.
/// </para>
/// Full screen (add it to a full-rect parent); fits a phone first.
/// </summary>
public partial class BlindTimer : Control
{
    public enum Phase { Ready, Running, Done }

    /// <summary>Time to count (seconds); set before it is added.</summary>
    public double TargetSeconds { get; set; } = 10;
    /// <summary>Taps sooner than this after the start don't stop it.</summary>
    public const double DeadTimeSeconds = 0.3;
    /// <summary>The game's title over the instruction.</summary>
    public string Title { get; set; } = "Cronómetro a ciegas";
    /// <summary>Under the result (e.g. "Guardando…" or what the attempt is for).</summary>
    public string? Footnote { get; set; }

    /// <summary>The attempt, once: elapsed milliseconds.</summary>
    public event Action<double>? Finished;
    /// <summary>The close button (×): the attempt is not made if it hasn't started.</summary>
    public event Action? Closed;

    public Phase State { get; private set; } = Phase.Ready;
    public double ElapsedMs { get; private set; }

    private ulong _startUsec;
    private PanelContainer _zone = null!;
    private VBoxContainer _ready = null!, _running = null!, _result = null!;
    private Label _time = null!, _diff = null!, _verdict = null!, _note = null!;
    private Drift _drift = null!;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        var bg = new ColorRect { Color = Ui.Background, MouseFilter = MouseFilterEnum.Ignore };
        bg.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(bg);

        var margin = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        foreach (var side in new[] { "left", "right" }) margin.AddThemeConstantOverride($"margin_{side}", 40);
        foreach (var side in new[] { "top", "bottom" }) margin.AddThemeConstantOverride($"margin_{side}", 28);
        AddChild(margin);
        var col = Ui.VBox(18, margin);
        col.MouseFilter = MouseFilterEnum.Ignore;

        var head = Ui.HBox(12, col);
        var titles = Ui.Expand(Ui.VBox(2));
        head.AddChild(titles);
        titles.AddChild(Ui.Title(Title, 44));
        titles.AddChild(Ui.Label($"Cuenta {Seconds(TargetSeconds)} segundos sin mirar. Toca una vez para empezar y otra para parar.", 24, Ui.TextSecondary, Ui.Semi));
        head.AddChild(Ui.Button("×", () => { if (State != Phase.Running) Closed?.Invoke(); }, Ui.Variant.Ghost, 72, 64));

        // The tap zone: almost the whole screen.
        _zone = new PanelContainer { SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Stop };
        _zone.GuiInput += OnZoneInput;
        col.AddChild(_zone);
        PaintZone();
        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        _zone.AddChild(center);
        var stack = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        center.AddChild(stack);

        _ready = Ui.VBox(10, stack);
        _ready.AddChild(Ui.Label("TOCA PARA EMPEZAR", 40, Ui.Text, Ui.Wide, HorizontalAlignment.Center));
        _ready.AddChild(Ui.Label($"Objetivo: {Seconds(TargetSeconds)} s", 24, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center));

        _running = Ui.VBox(18, stack);
        _running.Visible = false;
        _drift = new Drift { CustomMinimumSize = new Vector2(260, 260), SizeFlagsHorizontal = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore };
        _running.AddChild(_drift);
        _running.AddChild(Ui.Label("En marcha…", 36, Ui.Text, Ui.Bold, HorizontalAlignment.Center));
        _running.AddChild(Ui.Label("Toca para parar", 22, Ui.TextMuted, Ui.Semi, HorizontalAlignment.Center));

        _result = Ui.VBox(6, stack);
        _result.Visible = false;
        _time = Ui.Label("", 96, Ui.Text, Ui.Black, HorizontalAlignment.Center);
        _result.AddChild(_time);
        _diff = Ui.Label("", 34, Ui.TextSecondary, Ui.Bold, HorizontalAlignment.Center);
        _result.AddChild(_diff);
        _verdict = Ui.Label("", 44, Ui.Success, Ui.Wide, HorizontalAlignment.Center);
        _result.AddChild(_verdict);
        _note = Ui.Label("", 20, Ui.TextMuted, Ui.Semi, HorizontalAlignment.Center);
        _note.Visible = false;
        _result.AddChild(_note);
        foreach (var n in new Node[] { _ready, _running, _result })
            foreach (var c in n.GetChildren()) if (c is Control ctl) ctl.MouseFilter = MouseFilterEnum.Ignore;
    }

    private void PaintZone()
    {
        Color fill = State == Phase.Running ? new Color(Ui.Secondary, 0.10f) : Ui.Surface;
        Color border = State == Phase.Running ? new Color(Ui.Secondary, 0.6f) : State == Phase.Done ? Ui.Border : new Color(Ui.Primary, 0.7f);
        _zone.AddThemeStyleboxOverride("panel", Ui.Box(fill, 18, 24, 24, border, 3));
    }

    /// <summary>
    /// The finger going down (not up) counts, and the clock is read right here. A touch also arrives as an
    /// emulated mouse click: only real mice (not the emulation) count as clicks.
    /// </summary>
    private void OnZoneInput(InputEvent e)
    {
        bool tap = e is InputEventScreenTouch { Pressed: true, Index: 0 }
            || e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } mb && mb.Device != InputEvent.DeviceIdEmulation;
        if (!tap) return;
        _zone.AcceptEvent();
        Tap();
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Space } && IsVisibleInTree())
        {
            GetViewport().SetInputAsHandled();
            Tap();
        }
    }

    /// <summary>Start, or stop (after the dead time); nothing once done.</summary>
    public void Tap()
    {
        ulong now = Time.GetTicksUsec();
        switch (State)
        {
            case Phase.Ready:
                _startUsec = now;
                State = Phase.Running;
                Buzz();
                _ready.Visible = false;
                _running.Visible = true;
                _drift.Restart();
                PaintZone();
                break;
            case Phase.Running:
                double elapsed = (now - _startUsec) / 1000.0;
                if (elapsed < DeadTimeSeconds * 1000) return;
                ElapsedMs = elapsed;
                State = Phase.Done;
                Buzz();
                ShowResult();
                Finished?.Invoke(elapsed);
                break;
        }
    }

    /// <summary>A short vibration, where the phone allows it (Android needs the vibrate permission).</summary>
    private static void Buzz()
    {
        if (OS.HasFeature("mobile")) Input.VibrateHandheld(25);
    }

    private void ShowResult()
    {
        _running.Visible = false;
        _result.Visible = true;
        PaintZone();
        double diff = ElapsedMs / 1000.0 - TargetSeconds;
        var (verdict, color) = Verdict(Math.Abs(diff));
        _time.Text = $"{Seconds(ElapsedMs / 1000.0, 3)} s";
        _diff.Text = $"{(diff < 0 ? "−" : "+")}{Seconds(Math.Abs(diff), 3)} s";
        _diff.AddThemeColorOverride("font_color", color);
        _verdict.Text = verdict.ToUpperInvariant();
        _verdict.AddThemeColorOverride("font_color", color);
        SetFootnote(Footnote);
    }

    /// <summary>Changes the line under the result (e.g. once the attempt is saved).</summary>
    public void SetFootnote(string? text)
    {
        Footnote = text;
        if (_note == null) return;
        _note.Text = text ?? "";
        _note.Visible = !string.IsNullOrEmpty(text) && State == Phase.Done;
    }

    /// <summary>Shows a result already played (e.g. a second visit to the same negotiation): no new attempt.</summary>
    public void ShowPlayed(double elapsedMs)
    {
        ElapsedMs = elapsedMs;
        State = Phase.Done;
        if (_ready == null) { Ready += () => ShowPlayed(elapsedMs); return; }
        _ready.Visible = false;
        ShowResult();
    }

    /// <summary>The verdict for a difference (seconds): under 0.1 nailed, 0.5 very good, 1 fair, else practice.</summary>
    public static (string Text, Color Color) Verdict(double absDiffSeconds) => absDiffSeconds switch
    {
        < 0.1 => ("¡Clavado!", Ui.Success),
        < 0.5 => ("Muy bien", Ui.Secondary),
        < 1.0 => ("Aceptable", Ui.Warning),
        _ => ("Toca mejorar", Ui.Danger),
    };

    /// <summary>"9,874" (Spanish decimal comma); whole seconds without decimals by default.</summary>
    public static string Seconds(double s, int decimals = -1) =>
        decimals < 0 && Math.Abs(s - Math.Round(s)) < 1e-9
            ? ((long)Math.Round(s)).ToString()
            : s.ToString("F" + Math.Max(0, decimals < 0 ? 1 : decimals), System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',');

    /// <summary>
    /// The running animation: soft blobs drifting on slow, ever-changing speeds (no beat, no sweep, nothing
    /// that ticks with the seconds).
    /// </summary>
    private partial class Drift : Control
    {
        private double _t;
        private readonly Random _rng = new();
        private double _speed = 1, _target = 1, _nextChange;

        public void Restart()
        {
            _t = _rng.NextDouble() * 100;
            _nextChange = 0;
        }

        public override void _Process(double delta)
        {
            if (!IsVisibleInTree()) return;
            // The speed wanders between 0.4x and 1.6x, changing target at irregular moments.
            _nextChange -= delta;
            if (_nextChange <= 0) { _target = 0.4 + _rng.NextDouble() * 1.2; _nextChange = 0.7 + _rng.NextDouble() * 2.3; }
            _speed += (_target - _speed) * Math.Min(1, delta * 0.8);
            _t += delta * _speed;
            QueueRedraw();
        }

        public override void _Draw()
        {
            var c = Size / 2;
            float r = Mathf.Min(Size.X, Size.Y) * 0.32f;
            DrawCircle(c, r * 1.25f, new Color(Ui.Secondary, 0.06f));
            // Three blobs on incommensurate paths (periods in no ratio to a second).
            double[] fx = { 0.173, 0.291, 0.127 }, fy = { 0.237, 0.149, 0.311 };
            Color[] colors = { new(Ui.Secondary, 0.55f), new(Ui.Primary, 0.45f), new(Colors.White, 0.35f) };
            for (int i = 0; i < 3; i++)
            {
                var p = c + new Vector2((float)Math.Sin(_t * fx[i] * Math.Tau + i * 2.1), (float)Math.Cos(_t * fy[i] * Math.Tau + i * 1.3)) * r;
                float size = r * (0.38f + 0.1f * (float)Math.Sin(_t * (0.11 + 0.07 * i) * Math.Tau + i));
                DrawCircle(p, size, colors[i]);
            }
        }
    }
}
