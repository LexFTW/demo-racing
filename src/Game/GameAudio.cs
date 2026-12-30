using System;
using System.Collections.Generic;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Circuit sound (tools/make_sounds.py; the engines, <see cref="EngineSound"/>, tools/make_engine.py): the crowd murmuring in the grandstands, cheers for overtakes, the
/// circuit PA every so often (with a stadium echo bus), tyre lock-up squeals and the start-light beeps.
/// </summary>
public partial class GameAudio : Node
{
    public const string Dir = "res://assets/sounds/";
    private const string PaBus = "PA";
    private const string AmbientBus = "Ambient";
    /// <summary>Bus for the cars' engines: highs rolled off so 22 engines never turn into a shrill buzz.</summary>
    public const string EngineBus = "Engines";

    /// <summary>Whether doppler is on (only at x1: fast-forward would bend the pitch wildly).</summary>
    public static bool Doppler { get; set; } = true;
    public static bool Muted
    {
        get => AudioServer.IsBusMute(0);
        set => AudioServer.SetBusMute(0, value);
    }

    private static readonly Dictionary<string, AudioStream?> Cache = new();
    private static readonly List<AudioStreamPlayer3D> CrowdSpots = new();

    private AudioStreamPlayer? _pa;
    // General circuit ambience (2D) for distant views: the field heard from afar and the whole crowd.
    private AudioStreamPlayer? _ambCrowd;
    private readonly List<AudioStreamPlayer> _ambEngines = new();
    private float _ambAmount;
    private AudioStreamPlayer? _beep;
    private double _paTimer = 25;
    private readonly Random _rng = new(5);

    /// <summary>Is the race clock running (engines and PA only sound then).</summary>
    public bool Running { get; set; }

    /// <summary>A sound file; <paramref name="loop"/> makes a WAV repeat seamlessly. Null if missing.</summary>
    public static AudioStream? Load(string name, bool loop = false)
    {
        string key = name + (loop ? ":loop" : "");
        if (Cache.TryGetValue(key, out var cached)) return cached;
        string path = Dir + name + ".wav";
        AudioStream? stream = null;
        if (ResourceLoader.Exists(path) && GD.Load<AudioStream>(path) is AudioStreamWav wav)
        {
            if (loop)
            {
                wav = (AudioStreamWav)wav.Duplicate();
                // Loop points in sample frames, from the length (works whatever the import compression:
                // Godot imports WAVs as QOA by default, so the data size is not the sample count).
                wav.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
                wav.LoopBegin = 0;
                wav.LoopEnd = Math.Max(1, (int)Math.Round(wav.GetLength() * wav.MixRate));
            }
            stream = wav;
        }
        return Cache[key] = stream;
    }

    public override void _Ready()
    {
        // Engines, crowd and PA together can go over the top: a limiter instead of a crackling speaker.
        if (AudioServer.GetBusEffectCount(0) == 0) AudioServer.AddBusEffect(0, new AudioEffectHardLimiter { CeilingDb = -0.5f });
        if (AudioServer.GetBusIndex(PaBus) < 0)
        {
            AudioServer.AddBus();
            int bus = AudioServer.BusCount - 1;
            AudioServer.SetBusName(bus, PaBus);
            AudioServer.SetBusSend(bus, "Master");
            AudioServer.AddBusEffect(bus, new AudioEffectReverb { RoomSize = 0.85f, Damping = 0.4f, Wet = 0.35f, Dry = 0.8f, Spread = 1f });
        }
        if (AudioServer.GetBusIndex(EngineBus) < 0)
        {
            AudioServer.AddBus();
            int bus = AudioServer.BusCount - 1;
            AudioServer.SetBusName(bus, EngineBus);
            AudioServer.SetBusSend(bus, "Master");
            AudioServer.AddBusEffect(bus, new AudioEffectLowPassFilter { CutoffHz = 5500, Resonance = 0.5f });
            AudioServer.AddBusEffect(bus, new AudioEffectCompressor { Threshold = -14, Ratio = 3, AttackUs = 20000, ReleaseMs = 250 });
        }
        if (AudioServer.GetBusIndex(AmbientBus) < 0)
        {
            AudioServer.AddBus();
            int bus = AudioServer.BusCount - 1;
            AudioServer.SetBusName(bus, AmbientBus);
            AudioServer.SetBusSend(bus, "Master");
            // Far away: the highs are gone and everything bounces around the circuit.
            AudioServer.AddBusEffect(bus, new AudioEffectLowPassFilter { CutoffHz = 1400, Resonance = 0.5f });
            AudioServer.AddBusEffect(bus, new AudioEffectReverb { RoomSize = 0.9f, Damping = 0.6f, Wet = 0.3f, Dry = 0.85f, Spread = 1f });
        }
        _ambCrowd = new AudioStreamPlayer { Stream = Load("crowd_loop", true), Bus = AmbientBus, VolumeDb = -80 };
        AddChild(_ambCrowd);
        // Several engine loops slightly detuned from each other: a pack of cars rather than one.
        foreach (float detune in new[] { 0.94f, 1.0f, 1.07f, 0.88f })
        {
            var engine = new AudioStreamPlayer { Stream = Load(_ambEngines.Count % 2 == 0 ? "engine_low" : "engine_high", true), Bus = AmbientBus, VolumeDb = -80, PitchScale = detune };
            engine.SetMeta("detune", detune);
            AddChild(engine);
            _ambEngines.Add(engine);
        }
        _pa = new AudioStreamPlayer { Stream = Load("pa_announcement"), Bus = PaBus, VolumeDb = -5 };
        AddChild(_pa);
        _beep = new AudioStreamPlayer { Stream = Load("light_on"), VolumeDb = -8 };
        AddChild(_beep);
    }

    public override void _Process(double delta)
    {
        if (!Running || _pa?.Stream == null) return;
        _paTimer -= delta;
        if (_paTimer > 0) return;
        _paTimer = 50 + _rng.NextDouble() * 60;
        _pa.Play();
    }

    /// <summary>
    /// The general ambience for views far from the cars (the map): <paramref name="amount"/> 0..1 how much of
    /// it to hear, <paramref name="avgKmh"/> the field's average speed (engine pitch) and how many cars are
    /// out (<paramref name="carsOut"/>; none: just the crowd).
    /// </summary>
    public void SetAmbience(float amount, float avgKmh, int carsOut, float delta)
    {
        _ambAmount = Mathf.Lerp(_ambAmount, amount, 1f - Mathf.Exp(-delta * 3f));
        float level = _ambAmount;
        if (_ambCrowd != null && _ambCrowd.Stream != null)
        {
            _ambCrowd.VolumeDb = level > 0.01f ? Mathf.LinearToDb(level) - 4f : -80f;
            if (level > 0.01f && !_ambCrowd.Playing) _ambCrowd.Play();
            else if (level <= 0.01f && _ambCrowd.Playing) _ambCrowd.Stop();
        }
        float field = Running ? Mathf.Clamp(carsOut / 12f, 0f, 1f) : 0f;
        float t = (float)Time.GetTicksMsec() / 1000f;
        for (int i = 0; i < _ambEngines.Count; i++)
        {
            var engine = _ambEngines[i];
            if (engine.Stream == null) continue;
            float lvl = level * field;
            if (lvl <= 0.01f) { if (engine.Playing) engine.Stop(); continue; }
            if (!engine.Playing) engine.Play(i * 0.23f);
            float detune = (float)engine.GetMeta("detune");
            // Cars come and go: each layer swells and fades slowly at its own pace.
            float swell = 0.6f + 0.4f * Mathf.Sin(t * (0.21f + 0.07f * i) + i * 1.7f);
            engine.PitchScale = EngineSound.Pitch(EngineSound.CruiseRpm(avgKmh)) * detune;
            engine.VolumeDb = Mathf.LinearToDb(lvl * swell) - 9f;
        }
    }

    /// <summary>A light of the start gantry came on.</summary>
    public void StartLight() => _beep?.Play();

    private AudioStreamPlayer? _radio;

    /// <summary>Team radio: the squelch and two-tone beep of the channel opening.</summary>
    public void RadioBeep()
    {
        if (_radio == null)
        {
            _radio = new AudioStreamPlayer { Stream = MakeRadioBeep(), VolumeDb = -10 };
            AddChild(_radio);
        }
        _radio.Play();
    }

    private static AudioStreamWav MakeRadioBeep()
    {
        const int rate = 22050;
        int n = (int)(rate * 0.32);
        var data = new byte[n * 2];
        var rng = new Random(7);
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / rate, v;
            if (t < 0.06) v = (rng.NextDouble() * 2 - 1) * 0.35 * (1 - t / 0.06);                  // squelch
            else if (t < 0.15) v = Math.Sin(2 * Math.PI * 1320 * t) * 0.3;                          // beep
            else if (t < 0.24) v = Math.Sin(2 * Math.PI * 990 * t) * 0.3;                           // second tone
            else v = (rng.NextDouble() * 2 - 1) * 0.08 * (1 - (t - 0.24) / 0.08);                   // static tail
            short s = (short)Math.Clamp(v * 32767, -32768, 32767);
            data[2 * i] = (byte)(s & 0xff);
            data[2 * i + 1] = (byte)((s >> 8) & 0xff);
        }
        return new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = rate, Stereo = false, Data = data };
    }

    // ---------------------------------------------------------------- crowd

    /// <summary>Clears the crowd emitters (new circuit).</summary>
    public static void ResetCrowd() => CrowdSpots.Clear();

    /// <summary>A crowd murmuring around <paramref name="position"/> (a group of grandstands).</summary>
    public static void AddCrowd(Node3D parent, Vector3 position, int seed)
    {
        if (Load("crowd_loop", true) is not { } loop) return;
        var spot = new AudioStreamPlayer3D
        {
            Name = "CrowdSound",
            Stream = loop,
            Position = position + Vector3.Up * 2f,
            UnitSize = 12f,
            MaxDistance = 100f,
            VolumeDb = -2,
            AttenuationFilterCutoffHz = 9000,
            Autoplay = false,
        };
        // Different starting point per stand so the loop doesn't line up between them.
        spot.Ready += () => spot.Play((float)(seed * 1.37 % 8.0));
        parent.AddChild(spot);
        CrowdSpots.Add(spot);
    }

    /// <summary>The grandstands nearest <paramref name="position"/> cheer (an overtake, the start, the flag).</summary>
    public static void Cheer(Vector3 position, float maxDistance = 70f)
    {
        if (Load("crowd_cheer") is not { } cheer) return;
        AudioStreamPlayer3D? best = null;
        float bestDistance = maxDistance;
        foreach (var spot in CrowdSpots)
        {
            if (!GodotObject.IsInstanceValid(spot) || !spot.IsInsideTree()) continue;
            float d = spot.GlobalPosition.DistanceTo(position);
            if (d < bestDistance) { best = spot; bestDistance = d; }
        }
        if (best == null) return;
        var shout = new AudioStreamPlayer3D { Stream = cheer, UnitSize = 10f, MaxDistance = 110f, VolumeDb = -2 };
        best.AddChild(shout);
        shout.Finished += shout.QueueFree;
        shout.Play();
    }
}
