using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// "The game is working on it": while a page loads or a call to the server is out, after a short moment
/// (so quick answers don't flash it) the screen dims a little and a spinning ring shows, and taps wait.
/// </summary>
public partial class BusyIndicator : Control
{
    private const double Delay = 0.25;   // seconds before it shows
    private int _busy;
    private double _since;
    private float _angle;
    private float _alpha;
    private Spinner _spinner = null!;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;

        var dim = new ColorRect { Color = new Color(0, 0, 0, 0.35f), MouseFilter = MouseFilterEnum.Ignore };
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(dim);

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(center);
        var card = Ui.Card(Ui.Background2, new Color(1, 1, 1, 0.12f), 28, 20);
        card.MouseFilter = MouseFilterEnum.Ignore;
        center.AddChild(card);
        var row = Ui.HBox(18, card);
        _spinner = new Spinner { CustomMinimumSize = new Vector2(48, 48), MouseFilter = MouseFilterEnum.Ignore };
        row.AddChild(_spinner);
        var text = Ui.Label("CARGANDO…", 22, Ui.Text, Ui.Bold);
        text.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(text);
    }

    /// <summary>Something started (pair it with <see cref="End"/>).</summary>
    public void Begin()
    {
        if (_busy++ == 0) _since = 0;
    }

    public void End()
    {
        if (_busy > 0) _busy--;
    }

    public override void _Process(double delta)
    {
        if (_busy > 0) _since += delta;
        bool show = _busy > 0 && _since >= Delay;
        _alpha = Mathf.MoveToward(_alpha, show ? 1f : 0f, (float)delta * 6f);
        Visible = _alpha > 0.01f;
        if (!Visible) return;
        Modulate = new Color(1, 1, 1, _alpha);
        // While it shows, taps wait (no double bids or double taps on a page that's still loading).
        MouseFilter = show ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore;
        _angle += (float)delta * Mathf.Tau * 1.1f;
        _spinner.Angle = _angle;
        _spinner.QueueRedraw();
    }

    private partial class Spinner : Control
    {
        public float Angle;

        public override void _Draw()
        {
            var c = Size / 2;
            float r = Mathf.Min(Size.X, Size.Y) / 2 - 4;
            DrawArc(c, r, 0, Mathf.Tau, 48, new Color(1, 1, 1, 0.12f), 6, true);
            DrawArc(c, r, Angle, Angle + Mathf.Tau * 0.3f, 24, Ui.Primary, 6, true);
        }
    }
}
