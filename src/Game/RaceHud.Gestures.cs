using System;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Taps on the race itself (anywhere the HUD doesn't take the touch): one tap changes the camera, two quick
/// taps hide or show the side panels. Drags and pinches stay the camera's (they are not taps).
/// </summary>
public partial class RaceHud
{
    private const double DoubleTapSeconds = 0.3;
    private const float TapSlop = 24;
    private Vector2 _tapStart;
    private ulong _tapStartMs;
    private int _fingers;
    private bool _tapPending;
    private ulong _lastTapMs;
    private int _tapSerial;

    public override void _UnhandledInput(InputEvent e)
    {
        switch (e)
        {
            case InputEventScreenTouch touch:
                if (touch.Pressed) { _fingers++; if (_fingers == 1) BeginTap(touch.Position); }
                else { _fingers = Math.Max(0, _fingers - 1); if (_fingers == 0) EndTap(touch.Position); }
                break;
            // A mouse (desktop): only where there is no touchscreen, so a phone doesn't count a tap twice.
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } mouse when !DisplayServer.IsTouchscreenAvailable():
                if (mouse.Pressed) BeginTap(mouse.Position);
                else EndTap(mouse.Position);
                break;
            case InputEventScreenDrag drag when drag.Position.DistanceTo(_tapStart) > TapSlop:
                _tapStartMs = 0; // a drag moves the camera; it is not a tap
                break;
        }
    }

    private void BeginTap(Vector2 at)
    {
        _tapStart = at;
        _tapStartMs = Time.GetTicksMsec();
    }

    private void EndTap(Vector2 at)
    {
        if (_tapStartMs == 0 || at.DistanceTo(_tapStart) > TapSlop || Time.GetTicksMsec() - _tapStartMs > 350) { _tapStartMs = 0; return; }
        _tapStartMs = 0;
        ulong now = Time.GetTicksMsec();
        if (_tapPending && now - _lastTapMs <= DoubleTapSeconds * 1000)
        {
            // Double tap: the panels, and no camera change.
            _tapPending = false;
            _tapSerial++;
            TogglePanels();
            return;
        }
        _tapPending = true;
        _lastTapMs = now;
        int serial = ++_tapSerial;
        GetTree().CreateTimer(DoubleTapSeconds).Timeout += () =>
        {
            if (serial != _tapSerial || !_tapPending) return;
            _tapPending = false;
            NextCamera();
        };
    }

    private void NextCamera()
    {
        int i = Array.IndexOf(CameraCycle, _cameraMode);
        CameraSelected?.Invoke(CameraCycle[(i + 1) % CameraCycle.Length]);
    }
}
