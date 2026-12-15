using Godot;

namespace DemoRacing.Game;

/// <summary>
/// A <see cref="ScrollContainer"/> that scrolls by dragging anywhere on it, also on top of buttons and cards,
/// with a fling when the finger lets go: the phone way. Godot's own drag only starts on empty parts of the
/// container (buttons and panels keep the touch to themselves).
/// It watches the pointer in <see cref="_Input"/>: a press over it arms it; once the finger travels past the
/// dead zone along a direction it can scroll, it takes over (the button underneath gets a release away from
/// it, so it does not fire) and moves the content until the finger lifts.
/// </summary>
public partial class TouchScroll : ScrollContainer
{
    /// <summary>Pixels the finger must travel before it is a drag and not a tap.</summary>
    public float DragThreshold { get; set; } = 14;

    /// <summary>The scroller that is dragging right now (one at a time, so nested ones don't fight).</summary>
    private static TouchScroll? _active;
    private static bool _injecting;

    private bool _armed, _dragging;
    private Vector2 _start, _last;
    private Vector2 _velocity;
    private ulong _lastTicks;

    private bool CanH => HorizontalScrollMode != ScrollMode.Disabled;
    private bool CanV => VerticalScrollMode != ScrollMode.Disabled;

    public override void _Ready()
    {
        // Our own drag replaces Godot's (which would start a second, competing one on empty areas).
        ScrollDeadzone = 100000;
    }

    public override void _Input(InputEvent e)
    {
        if (_injecting || !IsVisibleInTree()) return;
        switch (e)
        {
            case InputEventMouseButton b when b.ButtonIndex == MouseButton.Left:
                if (b.Pressed)
                {
                    if (_active != null || !GetGlobalRect().HasPoint(b.Position)) return;
                    _armed = true;
                    _dragging = false;
                    _start = _last = b.Position;
                    _velocity = Vector2.Zero;
                    _lastTicks = Time.GetTicksMsec();
                }
                else if (_armed)
                {
                    _armed = false;
                    if (_dragging)
                    {
                        _dragging = false;
                        if (_active == this) _active = null;
                        if (Time.GetTicksMsec() - _lastTicks > 80) _velocity = Vector2.Zero; // held still before lifting
                        GetViewport().SetInputAsHandled();
                    }
                }
                break;
            case InputEventMouseMotion m when _armed:
                if (!_dragging)
                {
                    var d = m.Position - _start;
                    bool wantH = CanH && Mathf.Abs(d.X) > DragThreshold && Mathf.Abs(d.X) > Mathf.Abs(d.Y);
                    bool wantV = CanV && Mathf.Abs(d.Y) > DragThreshold && Mathf.Abs(d.Y) >= Mathf.Abs(d.X);
                    if (!wantH && !wantV)
                    {
                        // A drag the other way belongs to someone else (an outer scroller, a 3D view).
                        if (d.Length() > DragThreshold * 2) _armed = false;
                        return;
                    }
                    if ((_active != null && _active != this) || !UnderPointer()) { _armed = false; return; }
                    _active = this;
                    _dragging = true;
                    _last = m.Position;
                    CancelPress();
                }
                var delta = m.Position - _last;
                _last = m.Position;
                Move(delta);
                ulong now = Time.GetTicksMsec();
                float dt = Mathf.Max(1, now - _lastTicks) / 1000f;
                _lastTicks = now;
                _velocity = _velocity.Lerp(delta / dt, 0.35f);
                GetViewport().SetInputAsHandled();
                break;
        }
    }

    public override void _Process(double delta)
    {
        if (_dragging || _velocity.LengthSquared() < 400) { if (!_dragging) _velocity = Vector2.Zero; return; }
        Move(_velocity * (float)delta);
        _velocity *= Mathf.Pow(0.04f, (float)delta); // eases out over about a second
    }

    public override void _ExitTree()
    {
        if (_active == this) _active = null;
    }

    private void Move(Vector2 delta)
    {
        if (CanH) ScrollHorizontal -= (int)Mathf.Round(delta.X);
        if (CanV) ScrollVertical -= (int)Mathf.Round(delta.Y);
    }

    /// <summary>
    /// Whether the finger is on this scroller and not on something drawn over it (a dialog): by the time it
    /// moves, the control it pressed is the hovered one, and it must be inside this scroller.
    /// </summary>
    private bool UnderPointer()
    {
        var hovered = GetViewport().GuiGetHoveredControl();
        return hovered == null || hovered == this || IsAncestorOf(hovered);
    }

    /// <summary>Lets go of whatever was pressed under the finger far away from it, so a button there does not fire.</summary>
    private void CancelPress()
    {
        _injecting = true;
        var away = new Vector2(-100000, -100000);
        var vp = GetViewport();
        vp.PushInput(new InputEventMouseMotion { Position = away, GlobalPosition = away, ButtonMask = MouseButtonMask.Left }, true);
        vp.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = away, GlobalPosition = away }, true);
        _injecting = false;
    }
}
