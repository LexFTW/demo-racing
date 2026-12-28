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

    // Our own depth of field. The engine's needs to read the depth of the picture, which the Mobile renderer doesn't give
    // with MSAA: everything came out blurred, cars included. These are sheets standing in the scene, each further and
    // softer than the one before, that repaint only what is behind them, as any see-through thing would. They go before
    // the rest of what is see-through, so fences, smoke and rain stay sharp.
    private const int Sheets = 3;
    private static readonly Shader BlurShader = new()
    {
        Code = """
            shader_type spatial;
            render_mode unshaded, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;
            uniform sampler2D screen : hint_screen_texture, repeat_disable, filter_linear_mipmap;
            uniform float from = 40.0;
            uniform float radius = 0.004;

            void vertex() {
                vec4 p = PROJECTION_MATRIX * vec4(0.0, 0.0, -from, 1.0);
                POSITION = vec4(VERTEX.xy, p.z / p.w, 1.0);
            }

            void fragment() {
                float lod = clamp(log2(radius * VIEWPORT_SIZE.y * 0.6), 0.0, 2.0);
                vec2 reach = vec2(VIEWPORT_SIZE.y / VIEWPORT_SIZE.x, 1.0) * radius;
                vec3 sum = textureLod(screen, SCREEN_UV, lod * 0.5).rgb;
                for (int i = 0; i < 6; i++) {
                    float turn = float(i) * 1.0472 + 0.3;
                    sum += textureLod(screen, SCREEN_UV + vec2(cos(turn), sin(turn)) * reach, lod).rgb;
                }
                ALBEDO = sum / 7.0;
            }
            """,
    };
    private readonly MeshInstance3D[] _sheets = new MeshInstance3D[Sheets];

    /// <summary>A soft background, broadcast-style, that also hides how simple the distant scenery is. Never in the map view.</summary>
    public bool DepthOfField { get; set; }

    public override void _Ready()
    {
        Fov = 55;
        Near = 0.2f;
        Far = 800;
        for (int i = 0; i < Sheets; i++)
        {
            var material = new ShaderMaterial { Shader = BlurShader, RenderPriority = (int)Material.RenderPriorityMin + i };
            material.SetShaderParameter("radius", 0.0022f * (i + 1));
            AddChild(_sheets[i] = new MeshInstance3D
            {
                Name = "Blur", Mesh = new QuadMesh { Size = new Vector2(2, 2) }, MaterialOverride = material, Position = new Vector3(0, 0, -1),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, ExtraCullMargin = 16000, Visible = false,
            });
        }
        Current = true;
        DopplerTracking = DopplerTrackingEnum.IdleStep;
    }

    /// <summary>The blur starts well past the followed car, so its rivals, the kerbs and the barriers stay sharp, and grows from there.</summary>
    private void UpdateFocus(float focusDistance)
    {
        for (int i = 0; i < Sheets; i++)
        {
            _sheets[i].Visible = DepthOfField && Mode != CameraMode.Overview;
            ((ShaderMaterial)_sheets[i].MaterialOverride).SetShaderParameter("from", focusDistance * 1.15f + 10f + i * 13f);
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

    private float _impact, _impactTime;

    /// <summary>The followed car has been hit (0..1): a short shake, call every frame after placing the camera.</summary>
    public void ShakeImpact(float force, float delta)
    {
        if (force > 0)
        {
            _impact = Mathf.Max(_impact, force);
            _impactTime = 0;
        }
        _impactTime += delta;
        _impact = _impact < 0.01f ? 0 : _impact * Mathf.Exp(-delta * 6f);
        float size = _impact * (Mode == CameraMode.Onboard ? 0.05f : 0.12f);
        HOffset = Mathf.Sin(_impactTime * 61f) * size;
        VOffset = Mathf.Sin(_impactTime * 47f + 1f) * size;
    }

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
        // (Slerp has no axis for opposite vectors: a car put back in the garage facing the other way snaps.)
        _smoothedForward = _smoothedForward == Vector3.Zero || _smoothedForward.Dot(trackForward) < -0.995f
            ? trackForward
            : _smoothedForward.Normalized().Slerp(trackForward, 1f - Mathf.Exp(-delta * 5f)).Normalized();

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
                // Orbit from the usual side, or the nearest side that isn't inside a building (a car in its
                // garage under Silverstone's Wing: look at it from the pit lane instead of from inside the roof).
                desired = _smoothedTarget;
                for (int k = 0; k < 8; k++)
                {
                    float turn = (k + 1) / 2 * (k % 2 == 1 ? 1 : -1) * Mathf.Pi / 4;
                    var offset = new Vector3(0, 0, 1).Rotated(Vector3.Up, _orbitYaw + 0.6f + turn);
                    desired = _smoothedTarget + offset * (10f * _zoom) + Vector3.Up * (7.5f * _zoom);
                    if (!InsideBuilding(desired) && !InsideBuilding(_smoothedTarget.Lerp(desired, 0.5f))) break;
                }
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

    private static bool InsideBuilding(Vector3 p)
    {
        foreach (var (c, half, top) in TrackBuilder.CameraBlockers)
            if (p.Y < top + 0.8f && Mathf.Abs(p.X - c.X) < half + 0.8f && Mathf.Abs(p.Z - c.Z) < half + 0.8f) return true;
        return false;
    }

    private Vector3 _onboardForward;
    // Onboard "feel": time, smoothed speed / acceleration / cornering, smoothed camera height and up vector.
    private float _shakeTime;
    private float _kmh, _accel, _yawRate, _lastYaw;
    private float _pitchOffset, _rollOffset;
    private float _kerbPhase;
    private Vector3 _onboardUp;
    private float _eyeHeight;
    private bool _onboardPlaced;

    /// <summary>
    /// Onboard (T-cam) above the driver's head, looking down the nose. The camera is not bolted rigidly to
    /// the car's pose: its height and up direction are smoothed, so bumps in the track's elevation samples
    /// don't make the picture bounce. On top of that, very subtle touches: a fine vibration with speed, a
    /// light rattle on the kerbs, a slow gentle porpoising on fast straights, the nose dipping a little under
    /// braking, the horizon leaning slightly in corners and a touch more field of view at top speed.
    /// Dragging looks left/right.
    /// </summary>
    public void FollowOnboard(Transform3D car, Vector3 eyeLocal, float delta, float kmh, float kerb, bool mistake, bool running)
    {
        var basis = car.Basis.Orthonormalized();
        var forward = basis.Z; // the car's nose
        // Heading stays locked to the car (its bodywork never slides around in the picture, like a real T-cam).
        _onboardForward = forward;

                // Camera frame: the car's heading with a smoothed up direction (so the bodywork stays put in the picture).
        var upNow = _onboardUp == Vector3.Zero ? basis.Y : _onboardUp;
        var frameForward = (forward - upNow * forward.Dot(upNow)).Normalized();
        var level = Basis.LookingAt(-frameForward, upNow);
        var eyeRaw = car.Origin + level * eyeLocal;
        if (!_onboardPlaced || GlobalPosition.DistanceTo(eyeRaw) > 3f)
        {
            _eyeHeight = eyeRaw.Y;
            _onboardUp = basis.Y;
            _onboardPlaced = true;
        }
        _eyeHeight = eyeRaw.Y; // height rigid to the car (a lag dropped the lens into the airbox on climbs)
        _onboardUp = _onboardUp.Slerp(basis.Y, 1f - Mathf.Exp(-delta * 2.5f)).Normalized();
        var eye = new Vector3(eyeRaw.X, _eyeHeight, eyeRaw.Z);
        var look = _onboardForward.Rotated(Vector3.Up, _orbitYaw);

        // Smoothed driving state (per real second; clamped so fast-forward doesn't throw the camera about).
        float d = Mathf.Max(delta, 1e-4f);
        float smooth = 1f - Mathf.Exp(-delta * 4f);
        float accelNow = Mathf.Clamp((kmh - _kmh) / d, -400f, 250f);
        _kmh = Mathf.Lerp(_kmh, kmh, 1f - Mathf.Exp(-delta * 8f));
        _accel = Mathf.Lerp(_accel, accelNow, smooth);
        float yaw = Mathf.Atan2(forward.X, forward.Z);
        float yawRate = Mathf.Clamp(Mathf.AngleDifference(_lastYaw, yaw) / d, -3f, 3f);
        _lastYaw = yaw;
        _yawRate = Mathf.Lerp(_yawRate, yawRate, smooth);

        float speed01 = Mathf.Clamp(_kmh / 330f, 0f, 1f);
        if (running) _shakeTime += delta;
        float t = _shakeTime;

        var shake = Vector3.Zero;
        if (running)
        {
            // Fine vibration: tiny, high frequency, only really there at speed.
            float vib = 0.0006f * speed01 * speed01;
            shake.X = Mathf.Sin(t * 53f) * vib * 0.4f;
            shake.Y = (Mathf.Sin(t * 71f + 0.7f) + 0.5f * Mathf.Sin(t * 113f)) * vib;
            // Porpoising: a slow, soft bob on fast straights only.
            float straight = Mathf.Clamp(1f - Mathf.Abs(_yawRate) * 4f, 0f, 1f);
            float fast = Mathf.Clamp((_kmh - 230f) / 80f, 0f, 1f);
            shake.Y += Mathf.Sin(t * 2f * Mathf.Pi * 3.2f) * 0.0018f * fast * straight;
            // Kerbs: a light rattle.
            if (kerb > 0.05f)
            {
                _kerbPhase += delta * (16f + 8f * speed01);
                shake.Y += Mathf.Sin(_kerbPhase * Mathf.Pi) * 0.0018f * Mathf.Min(kerb, 1.2f);
            }
            if (mistake) shake.Y += Mathf.Sin(t * 41f) * 0.0015f;
        }

        // Braking dips the nose a little, corners lean the horizon a little.
        float pitchTarget = Mathf.Clamp(-_accel * 0.00004f, -0.01f, 0.005f);
        float rollTarget = Mathf.Clamp(-_yawRate * speed01 * 0.01f, -0.008f, 0.008f);
        _pitchOffset = Mathf.Lerp(_pitchOffset, pitchTarget, 1f - Mathf.Exp(-delta * 3f));
        _rollOffset = Mathf.Lerp(_rollOffset, rollTarget, 1f - Mathf.Exp(-delta * 3f));

        GlobalPosition = eye + level * shake;
        LookAt(eye + look * 20f - _onboardUp * 1.6f, _onboardUp);
        RotateObjectLocal(Vector3.Right, -_pitchOffset);
        RotateObjectLocal(Vector3.Forward, _rollOffset);
        Fov = 77f + 3f * speed01 * speed01;

        _smoothedTarget = car.Origin;
        _hasTarget = true;
        SubjectDistance = 0.5f;
        UpdateFocus(28f);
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
