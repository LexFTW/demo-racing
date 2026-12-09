using System;
using System.Collections.Generic;
using DemoRacing.Simulation;

namespace DemoRacing.Domain.Track;

/// <summary>
/// Height profile of each circuit's racing line, in metres of the 3D world.
/// Barcelona-Catalunya follows the real profile (~30 m of elevation: the main straight falls
/// towards T1, a climb through T3 to Repsol, down to Seat, the long climb to Campsa (the highest
/// point), then the plunge down the back straight to La Caixa (the lowest)). Heights are
/// exaggerated relative to the shrunken circuit so the hills still read on a phone screen.
/// Other circuits get smooth, seeded hills sized to their real character.
/// </summary>
public static class TrackElevation
{
    /// <summary>Real metres to world metres. The 3D circuit is ~15x smaller than the real one, so a straight
    /// conversion would flatten everything; this keeps slopes visible without becoming a rollercoaster.</summary>
    private const double RealToWorld = 0.17;

    /// <summary>(progress, real metres) keyframes for Barcelona, measured along our centre line (start line = 0).</summary>
    private static readonly (double P, double H)[] Barcelona =
    {
        (0.000, 12), (0.090, 9.5), (0.180, 6), (0.205, 5),   // main straight falls to T1-T2
        (0.260, 9), (0.320, 14), (0.390, 17),                 // T3 climbs to Repsol (T4)
        (0.470, 11),                                          // down to Seat (T5)
        (0.530, 14), (0.575, 19), (0.640, 28),                // T7-T8 and the climb to Campsa (T9), highest
        (0.700, 16), (0.765, 0),                              // back straight dives to La Caixa (T10), lowest
        (0.800, 4), (0.845, 9), (0.880, 12),                  // T11-T12 climb
        (0.920, 11), (0.960, 12),                             // final sector back onto the straight
    };

    /// <summary>Amplitude (world metres) of the procedural hills for circuits without a measured profile.</summary>
    private static readonly Dictionary<string, double> Hilliness = new()
    {
        ["spa-circuit"] = 5.5,          // the real one has >100 m of elevation change
        ["austria-circuit"] = 4.5,
        ["brasil-circuit"] = 3.5,
        ["bahrain-circuit"] = 0.8,
        ["madring-circuit"] = 1.0,
        ["summit-circuit"] = 2.0,
    };

    /// <summary>Monaco: real metres to world metres. Its layout is drawn at a larger scale than the others
    /// (see tools/monaco/make_monaco.py), so less exaggeration keeps the Beau Rivage climb believable.</summary>
    private const double MonacoRealToWorld = 0.3;

    /// <summary>Silverstone: a little more exaggeration than Barcelona, so its gentle crests still show.</summary>
    private const double SilverstoneRealToWorld = 0.22;

    public static double[] Build(string trackId, int samples)
    {
        var heights = new double[samples];
        if (trackId == "monaco-circuit")
        {
            // Real profile: harbour ~2 m, Casino Square ~46 m (lowest point at the swimming pool).
            for (int i = 0; i < samples; i++) heights[i] = SampleKeyframes(MonacoLandmarks.Heights, (double)i / samples) * MonacoRealToWorld;
            return heights;
        }
        if (trackId == "silverstone-circuit")
        {
            // Real profile: an airfield, ~11 m from Vale (lowest) up to the crest after Copse (highest).
            double low = 149.5;
            for (int i = 0; i < samples; i++) heights[i] = (SampleKeyframes(SilverstoneLandmarks.Heights, (double)i / samples) - low) * SilverstoneRealToWorld;
            return heights;
        }
        if (trackId == "barcelona-circuit")
        {
            for (int i = 0; i < samples; i++) heights[i] = SampleKeyframes(Barcelona, (double)i / samples) * RealToWorld;
            return heights;
        }

        double amplitude = Hilliness.TryGetValue(trackId, out var a) ? a : 1.5;
        uint seed = 0x51ed;
        foreach (char ch in trackId) seed = seed * 31 + ch;
        var rng = new SeededRandom(seed);
        // Sum of whole-lap harmonics so the profile closes seamlessly at the line.
        var waves = new (int K, double Amp, double Phase)[]
        {
            (1, 0.55, rng.Next() * Math.Tau),
            (2, 0.30, rng.Next() * Math.Tau),
            (3, 0.15, rng.Next() * Math.Tau),
        };
        for (int i = 0; i < samples; i++)
        {
            double p = (double)i / samples;
            double h = 0;
            foreach (var (k, amp, phase) in waves) h += amp * Math.Sin(Math.Tau * k * p + phase);
            heights[i] = (h + 1) * amplitude * 0.5;
        }
        return heights;
    }

    /// <summary>Periodic smooth (cosine) interpolation between keyframes.</summary>
    private static double SampleKeyframes((double P, double H)[] keys, double p)
    {
        int n = keys.Length;
        for (int i = 0; i < n; i++)
        {
            var a = keys[i];
            var b = keys[(i + 1) % n];
            double end = i == n - 1 ? 1.0 + b.P : b.P;
            if (p >= a.P && p < end)
            {
                double t = (p - a.P) / (end - a.P);
                double s = (1 - Math.Cos(t * Math.PI)) / 2;
                return a.H + (b.H - a.H) * s;
            }
        }
        return keys[0].H;
    }
}
