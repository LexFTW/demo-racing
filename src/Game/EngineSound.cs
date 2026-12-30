using System;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// A car's engine as it is heard (loops from tools/make_engine.py): eight gears with their shifts, and three
/// layers mixed by revs and throttle — on the throttle at low and at high revs, and the burble off it. One 3D
/// player a car (the layers share it), plus a second one for the crack of an upshift and the pops of a
/// downshift, only on the cars close by.
/// </summary>
public sealed class EngineSound
{
    /// <summary>Speed each gear reaches at <see cref="Redline"/>.</summary>
    private static readonly float[] Top = { 92, 128, 165, 202, 240, 278, 316, 355 };
    private const float Redline = 11800, ShiftUp = 11500, ShiftDown = 9800, Idle = 4500;
    private const int LowLayer = 0, HighLayer = 1, OffLayer = 2;

    private readonly Node _parent;
    private readonly AudioStreamPlayer3D _player;
    private readonly AudioStreamSynchronized _mix;
    private readonly float _tune;
    private readonly float _phase;
    private AudioStreamPlayer3D? _shift;
    private float _kmh, _rpm = Idle, _throttle, _cut, _blip, _time, _sinceShift = 1;
    private int _gear;

    private EngineSound(Node parent, AudioStreamSynchronized mix, int seed)
    {
        _parent = parent;
        _mix = mix;
        // No two cars sing exactly the same note (and side by side they beat against each other).
        _tune = 1 + (Math.Abs(seed) % 41 - 20) * 0.001f;
        _phase = Math.Abs(seed) % 63 / 10f;
        _player = new AudioStreamPlayer3D
        {
            Name = "Engine", Stream = mix, UnitSize = 3.5f, MaxDistance = 80f, VolumeDb = -30,
            AttenuationFilterCutoffHz = 4000, AttenuationFilterDb = -18, Bus = GameAudio.EngineBus, PanningStrength = 0.8f,
        };
        parent.AddChild(_player);
    }

    /// <summary>The engine of a car, under <paramref name="parent"/> (null without the sound files).</summary>
    public static EngineSound? Create(Node parent, int seed)
    {
        var mix = new AudioStreamSynchronized { StreamCount = 3 };
        string[] layers = { "engine_low", "engine_high", "engine_off" };
        for (int i = 0; i < layers.Length; i++)
        {
            if (GameAudio.Load(layers[i], true) is not { } loop) return null;
            mix.SetSyncStream(i, loop);
            mix.SetSyncStreamVolume(i, -60);
        }
        return new EngineSound(parent, mix, seed);
    }

    /// <summary>The loops' pitch for these revs (they hold the note of 8800 rpm; the top is kept a little down so it never gets shrill).</summary>
    public static float Pitch(float rpm) => 0.13f + 0.85f * rpm / 8800f;

    /// <summary>The revs of a car going steadily at this speed (the field heard from afar).</summary>
    public static float CruiseRpm(float kmh)
    {
        int gear = 0;
        while (gear < Top.Length - 1 && Rpm(kmh, gear) > 10800) gear++;
        return Rpm(kmh, gear);
    }

    private static float Rpm(float kmh, int gear) => Mathf.Clamp(kmh / Top[gear] * Redline, Idle, Redline + 200);

    public void Stop()
    {
        if (_player.Playing) _player.Stop();
    }

    public void Update(Vector3 position, float kmh, bool followed, float delta)
    {
        delta = Mathf.Max(delta, 1e-3f);
        if (!_player.Playing)
        {
            _kmh = kmh;
            _gear = 0;
            while (_gear < Top.Length - 1 && Rpm(_kmh, _gear) > ShiftUp) _gear++;
            _rpm = Rpm(_kmh, _gear);
            _player.Play((float)(GD.Randf() * 2.2));
        }
        _player.GlobalPosition = position;
        _player.DopplerTracking = GameAudio.Doppler ? AudioStreamPlayer3D.DopplerTrackingEnum.IdleStep : AudioStreamPlayer3D.DopplerTrackingEnum.Disabled;
        _time += delta;
        _sinceShift += delta;

        float before = _kmh;
        _kmh = Mathf.Lerp(_kmh, kmh, 1f - Mathf.Exp(-delta * 10f));
        float accel = (_kmh - before) / delta;
        // How much throttle that takes: flat out while it gains or holds speed, shut under braking.
        float open = Mathf.SmoothStep(-32f, -4f, accel);
        _throttle = Mathf.Lerp(_throttle, open, 1f - Mathf.Exp(-delta * (open < _throttle ? 16f : 11f)));

        Shift(position, followed);

        // The revs follow the wheels; through a shift they take a moment to fall (or to be blipped up).
        _blip = Mathf.Max(0, _blip - delta);
        _cut = Mathf.Max(0, _cut - delta);
        float target = Rpm(_kmh, _gear) * (_blip > 0 ? 1.05f : 1f);
        _rpm = Mathf.Lerp(_rpm, target, 1f - Mathf.Exp(-delta * 26f));
        // A hint of life in the note: bumps, wind, the driver's foot.
        float wander = 1 + 0.0035f * Mathf.Sin(_time * 5.3f + _phase) + 0.0025f * Mathf.Sin(_time * 12.7f + _phase * 3);
        _player.PitchScale = Pitch(_rpm) * _tune * wander;

        float load = Mathf.Max(_throttle, _blip > 0 ? 0.55f : 0f);
        float high = Mathf.SmoothStep(8000f, 10800f, _rpm);
        Layer(LowLayer, load * (1 - high));
        Layer(HighLayer, load * high);
        Layer(OffLayer, 1 - load);

        // Louder with the revs, a dip while the ignition is cut, and off the throttle.
        float volume = (followed ? 5f : -4f) + 2.5f * (high - 1) - 1.5f * (1 - load) - (_cut > 0 ? 9f : 0f);
        _player.VolumeDb = _cut > 0 ? volume : Mathf.Lerp(_player.VolumeDb, volume, 1f - Mathf.Exp(-delta * 22f));
    }

    private void Layer(int layer, float share) => _mix.SetSyncStreamVolume(layer, share < 0.002f ? -60f : Mathf.LinearToDb(Mathf.Sqrt(share)));

    private void Shift(Vector3 position, bool followed)
    {
        int was = _gear;
        while (_gear < Top.Length - 1 && _kmh / Top[_gear] * Redline > ShiftUp) _gear++;
        // Down one at a time under braking, as the lower gear can take the speed.
        if (_gear == was && _gear > 0 && _sinceShift > 0.11f && _kmh / Top[_gear - 1] * Redline < ShiftDown) _gear--;
        if (_gear == was) return;
        _sinceShift = 0;
        bool up = _gear > was;
        if (up) _cut = 0.045f;
        else _blip = 0.09f;
        Crack(up ? "gear_up" : "gear_down", position, followed, up ? -8f : -4f);
    }

    private void Crack(string name, Vector3 position, bool followed, float volume)
    {
        if (!followed && (_parent.GetViewport()?.GetCamera3D() is not { } camera || camera.GlobalPosition.DistanceSquaredTo(position) > 25 * 25)) return;
        if (_shift == null)
        {
            _shift = new AudioStreamPlayer3D { Name = "Gearbox", UnitSize = 3.5f, MaxDistance = 45f, AttenuationFilterCutoffHz = 4000, AttenuationFilterDb = -18, Bus = GameAudio.EngineBus };
            _parent.AddChild(_shift);
        }
        _shift.Stream = GameAudio.Load(name);
        _shift.GlobalPosition = position;
        _shift.VolumeDb = volume + (followed ? 5f : -4f);
        _shift.PitchScale = 0.94f + 0.12f * GD.Randf();
        _shift.Play();
    }
}
