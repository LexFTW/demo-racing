using System.Collections.Generic;
using Godot;

namespace DemoRacing.Game;

public enum CameraMode { Chase, Tv, Overview, Onboard }

/// <summary>
/// Mobile-friendly race camera. Chase follows behind the selected car, TV orbits it from a high
/// broadcast angle, Overview frames the whole circuit. One finger drags (orbit or pan),
/// two fingers pinch to zoom; the mouse wheel and drag work too for testing on desktop.
/// </summary>
public partial class RaceCamera : Camera3D
{
    private readonly Dictionary<int, Vector2> _touches = new();
    private float _pinchStartDistance;
    private float _pinchStartZoom;

    private float _zoom = 1f;
    private float _orbitYaw;
    private Vector3 _pan;
    private Vector3 _smoothedTarget;
    private bool _hasTarget;

    public CameraMode Mode { get; private set; } = CameraMode.Tv;

    /// <summary>Distance from the camera to what it is looking at this frame (for fog and focus).</summary>
    public float SubjectDistance { get; private set; } = 20f;

    /// <summary>Centre and size of the circuit, for the overview framing.</summary>
    public Vector3 TrackCenter { get; set; }
    public Vector3 TrackSize { get; set; } = new(100, 0, 100);

    // Off by default: on the Mobile renderer the blur leaves halos/ghosting around cars and props.
    private readonly CameraAttributesPractical _dof = new()
    {
        DofBlurFarEnabled = false,
        DofBlurNearEnabled = false,
        DofBlurAmount = 0.1f,
    };

    /// <summary>Depth of field on/off (it costs a little GPU on low-end phones).</summary>
    public bool DepthOfField
    {
        get => _dof.DofBlurFarEnabled;
        set => _dof.DofBlurFarEnabled = _dof.DofBlurNearEnabled = value;
    }

    public override void _Ready()
    {
        Fov = 55;
        Near = 0.2f;
        Far = 800;
        Attributes = _dof;
        Current = true;
    }

    /// <summary>
    /// Keeps the focus plane on the subject: the followed car in Chase/TV (background and the
    /// nearest foreground melt away, broadcast-style), or a tilt-shift band in the map view that
    /// makes the circuit read like a miniature.
    /// </summary>
    private void UpdateFocus(float focusDistance)
    {
        if (Mode == CameraMode.Overview)
        {
            _dof.DofBlurFarDistance = focusDistance * 1.35f;
            _dof.DofBlurFarTransition = focusDistance * 0.8f;
            _dof.DofBlurNearDistance = focusDistance * 0.55f;
            _dof.DofBlurNearTransition = focusDistance * 0.3f;
            _dof.DofBlurAmount = 0.035f;
        }
        else
        {
            _dof.DofBlurFarDistance = focusDistance * 1.6f + 8f;
            _dof.DofBlurFarTransition = focusDistance * 4f + 25f;
            _dof.DofBlurNearDistance = Mathf.Max(focusDistance * 0.3f, 0.5f);
            _dof.DofBlurNearTransition = Mathf.Max(focusDistance * 0.25f, 0.5f);
            _dof.DofBlurAmount = Mode == CameraMode.Chase ? 0.025f : 0.035f;
        }
    }

    public void SetMode(CameraMode mode)
    {
        Mode = mode;
        // Onboard: wide lens, near plane close enough for the car's own bodywork in front of the lens.
        Fov = mode == CameraMode.Onboard ? 78 : 55;
        Near = mode == CameraMode.Onboard ? 0.03f : 0.2f;
        _zoom = 1f;
        _orbitYaw = 0;
        _pan = Vector3.Zero;
    }

    public CameraMode CycleMode()
    {
        SetMode(Mode switch { CameraMode.Chase => CameraMode.Onboard, CameraMode.Onboard => CameraMode.Tv, CameraMode.Tv => CameraMode.Overview, _ => CameraMode.Chase });
        return Mode;
    }

    /// <summary>Moves the camera towards where it should be for <paramref name="target"/> (a car pose) this frame.</summary>
    private Vector3 _smoothedForward;

    public void Follow(Vector3 target, double heading, float delta)
    {
        if (!_hasTarget || _smoothedTarget.DistanceTo(target) > 30)
        {
            _smoothedTarget = target;
            _hasTarget = true;
        }
        // Exponential smoothing: same feel at 30, 60 or 120 fps (a plain delta*k lerp is frame-rate dependent).
        _smoothedTarget = _smoothedTarget.Lerp(target, 1f - Mathf.Exp(-delta * 6f));
        var trackForward = TrackLayout.DirectionOf(heading);
        _smoothedForward = _smoothedForward == Vector3.Zero ? trackForward : _smoothedForward.Slerp(trackForward, 1f - Mathf.Exp(-delta * 5f)).Normalized();

        Vector3 desired;
        Vector3 lookAt;
        switch (Mode)
        {
            case CameraMode.Chase:
            {
                var forward = _smoothedForward.Rotated(Vector3.Up, _orbitYaw);
                float dist = 7.5f * _zoom;
                desired = _smoothedTarget - forward * dist + Vector3.Up * (2.8f * _zoom);
                lookAt = _smoothedTarget + forward * 3f + Vector3.Up * 0.6f;
                break;
            }
            case CameraMode.Tv:
            {
                var offset = new Vector3(0, 0, 1).Rotated(Vector3.Up, _orbitYaw + 0.6f);
                desired = _smoothedTarget + offset * (10f * _zoom) + Vector3.Up * (7.5f * _zoom);
                lookAt = _smoothedTarget;
                break;
            }
            default:
            {
                float fit = Mathf.Max(TrackSize.X / 1.45f, TrackSize.Z) * 0.72f;
                // Shift the framing right so the leaderboard on the left doesn't cover the circuit.
                var center = TrackCenter + _pan - new Vector3(TrackSize.X * 0.12f, 0, 0);
                desired = center + new Vector3(0, fit * 1.15f * _zoom, fit * 0.42f * _zoom);
                lookAt = center;
                break;
            }
        }

        float follow = Mode == CameraMode.Chase ? 7f : 4f;
        GlobalPosition = GlobalPosition.Lerp(desired, 1f - Mathf.Exp(-delta * follow));
        if (GlobalPosition.DistanceSquaredTo(lookAt) > 0.01f) LookAt(lookAt, Vector3.Up);
        SubjectDistance = GlobalPosition.DistanceTo(Mode == CameraMode.Overview ? lookAt : _smoothedTarget);
        UpdateFocus(SubjectDistance);
    }

    private Vector3 _onboardForward;
    // Onboard "feel": time for the vibration, smoothed speed / acceleration / cornering, current offsets.
    private float _shakeTime;
    private float _kmh, _accel, _yawRate, _lastYaw;
    private float _pitchOffset, _rollOffset;
    private float _kerbPhase;

    /// <summary>
    /// Onboard (T-cam): fixed to the car above the driver's head, looking down the nose, with what makes
    /// real onboards feel fast: a fine vibration that grows with speed, hard jolts over the kerbs, the nose
    /// diving under braking and lifting on the throttle, the horizon leaning through corners and a slightly
    /// wider lens at top speed. The view direction is lightly damped so heading wobbles don't shake the
    /// picture. Dragging looks left/right.
    /// </summary>
    public void FollowOnboard(Transform3D car, Vector3 eyeLocal, float delta, float kmh, float kerb, bool mistake, bool running)
    {
        var basis = car.Basis.Orthonormalized();
        var forward = basis.Z; // the car's nose
        _onboardForward = _onboardForward == Vector3.Zero ? forward : _onboardForward.Slerp(forward, 1f - Mathf.Exp(-delta * 14f)).Normalized();
        var eye = car.Origin + basis * eyeLocal;
        var look = _onboardForward.Rotated(Vector3.Up, _orbitYaw);

        // Smoothed driving state (per real second; clamped so fast-forward doesn't throw the camera about).
        float d = Mathf.Max(delta, 1e-4f);
        float smooth = 1f - Mathf.Exp(-delta * 6f);
        float accelNow = Mathf.Clamp((kmh - _kmh) / d, -400f, 250f);
        _kmh = Mathf.Lerp(_kmh, kmh, 1f - Mathf.Exp(-delta * 10f));
        _accel = Mathf.Lerp(_accel, accelNow, smooth);
        float yaw = Mathf.Atan2(forward.X, forward.Z);
        float yawRate = Mathf.Clamp(Mathf.AngleDifference(_lastYaw, yaw) / d, -3f, 3f);
        _lastYaw = yaw;
        _yawRate = Mathf.Lerp(_yawRate, yawRate, smooth);

        float speed01 = Mathf.Clamp(_kmh / 330f, 0f, 1f);
        if (running) _shakeTime += delta;
        float t = _shakeTime;

        // Fine high-frequency vibration (engine and road), stronger with speed.
        float vib = running ? 0.0004f + 0.0011f * speed01 * speed01 : 0f;
        var shake = new Vector3(
            (Mathf.Sin(t * 47f) + 0.6f * Mathf.Sin(t * 83f + 1.3f)) * vib * 0.5f,
            (Mathf.Sin(t * 61f + 0.7f) + 0.5f * Mathf.Sin(t * 109f)) * vib,
            0);
        // Kerbs: hard, lower-frequency jolts while the wheels are on them (and rattling across the grass).
        if (running && kerb > 0.05f)
        {
            _kerbPhase += delta * (14f + 10f * speed01);
            float hit = Mathf.Abs(Mathf.Sin(_kerbPhase * Mathf.Pi));
            shake.Y += (hit - 0.5f) * 0.006f * Mathf.Min(kerb, 1.3f) * (0.4f + speed01);
            shake.X += Mathf.Sin(_kerbPhase * 2.3f) * 0.002f * Mathf.Min(kerb, 1.3f);
        }
        // A lock-up or a slide: the car shudders.
        if (running && mistake) shake += new Vector3(Mathf.Sin(t * 37f), Mathf.Sin(t * 53f + 2f), 0) * 0.003f;

        // Braking dips the nose (camera pitches down), acceleration squats the car; corners lean the horizon.
        float pitchTarget = Mathf.Clamp(-_accel * 0.00006f, -0.015f, 0.008f);
        float rollTarget = Mathf.Clamp(-_yawRate * speed01 * 0.015f, -0.012f, 0.012f);
        _pitchOffset = Mathf.Lerp(_pitchOffset, pitchTarget, 1f - Mathf.Exp(-delta * 5f));
        _rollOffset = Mathf.Lerp(_rollOffset, rollTarget, 1f - Mathf.Exp(-delta * 4f));

        GlobalPosition = eye + basis * shake;
        LookAt(eye + look * 20f - basis.Y * 1.6f, basis.Y);
        RotateObjectLocal(Vector3.Right, -_pitchOffset + shake.Y * 0.15f);
        RotateObjectLocal(Vector3.Forward, _rollOffset + shake.X * 0.1f);
        // A touch more field of view at speed makes it feel faster.
        Fov = 77f + 3f * speed01 * speed01;

        _smoothedTarget = car.Origin;
        _hasTarget = true;
        SubjectDistance = 0.5f;
        // If depth of field is on, keep the road ahead sharp and only soften the far distance.
        _dof.DofBlurFarDistance = 120f;
        _dof.DofBlurFarTransition = 80f;
        _dof.DofBlurNearDistance = 0.05f;
        _dof.DofBlurNearTransition = 0.05f;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventScreenTouch touch:
                if (touch.Pressed) _touches[touch.Index] = touch.Position;
                else _touches.Remove(touch.Index);
                if (_touches.Count == 2) BeginPinch();
                break;

            case InputEventScreenDrag drag:
                _touches[drag.Index] = drag.Position;
                if (_touches.Count >= 2) UpdatePinch();
                else Drag(drag.Relative);
                break;

            case InputEventMouseButton { Pressed: true } wheel when wheel.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown:
                _zoom = Mathf.Clamp(_zoom * (wheel.ButtonIndex == MouseButton.WheelUp ? 0.9f : 1.1f), 0.35f, 2.5f);
                break;

            case InputEventMagnifyGesture magnify:
                _zoom = Mathf.Clamp(_zoom / magnify.Factor, 0.35f, 2.5f);
                break;
        }
    }

    private void BeginPinch()
    {
        var points = new List<Vector2>(_touches.Values);
        _pinchStartDistance = Mathf.Max(points[0].DistanceTo(points[1]), 1f);
        _pinchStartZoom = _zoom;
    }

    private void UpdatePinch()
    {
        var points = new List<Vector2>(_touches.Values);
        if (points.Count < 2) return;
        float d = Mathf.Max(points[0].DistanceTo(points[1]), 1f);
        _zoom = Mathf.Clamp(_pinchStartZoom * _pinchStartDistance / d, 0.35f, 2.5f);
    }

    private void Drag(Vector2 relative)
    {
        if (Mode == CameraMode.Overview)
        {
            float metresPerPixel = TrackSize.X / GetViewport().GetVisibleRect().Size.X * _zoom;
            _pan += new Vector3(-relative.X, 0, -relative.Y) * metresPerPixel;
            _pan = _pan.Clamp(-TrackSize / 2, TrackSize / 2);
        }
        else
        {
            _orbitYaw -= relative.X * 0.008f;
        }
    }
}
