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


    /// <summary>Amplitude (world metres) of the procedural hills for circuits without a measured profile.</summary>
    private static readonly Dictionary<string, double> Hilliness = new();

    /// <summary>Bahrain: like Silverstone, a little exaggerated so its gentle slopes show.</summary>
    private const double BahrainRealToWorld = 0.2;
    private const double SpaRealToWorld = 0.17;
    private const double AustriaRealToWorld = 0.17;
    private const double MelbourneRealToWorld = 0.22;
    private const double MadringRealToWorld = 0.22;
    private const double YasMarinaRealToWorld = 0.22;
    private const double AustinRealToWorld = 0.2;
    private const double MonzaRealToWorld = 0.22;
    /// <summary>Interlagos is drawn bigger than the others (0.19 units per metre, not 0.13): the same x1.5 exaggeration.</summary>
    private const double BrasilRealToWorld = 0.28;
    private const double SuzukaRealToWorld = 0.18;
    /// <summary>
    /// Suzuka's crossover: the cars are drawn far bigger than the circuit's scale, so the real ~7 m between the two roads
    /// wouldn't let them through. The bridge goes up and the road under it down by this much (world units), over these
    /// real metres either side.
    /// </summary>
    private const double BridgeRise = 2.35, BridgeReach = 340, UnderpassDip = 1.45, UnderpassReach = 200;
    /// <summary>Less than the others: the climb to the Blade is steep enough as it is.</summary>
    private const double QiddiyaRealToWorld = 0.16;

    /// <summary>Silverstone: a little more exaggeration than Barcelona, so its gentle crests still show.</summary>
    private const double SilverstoneRealToWorld = 0.22;

    public static double[] Build(string trackId, int samples)
    {
        var heights = new double[samples];
        if (trackId == "qiddiya-circuit")
        {
            // Real ground (~30 m between the Blade's foot and Turn 9), plus the Blade: 70 m up at Turn 1.
            for (int i = 0; i < samples; i++) heights[i] = SampleKeyframes(QiddiyaLandmarks.Heights, (double)i / samples) * QiddiyaRealToWorld;
            return heights;
        }
        if (trackId == "suzuka-circuit")
        {
            // Real profile: 40 m from the second corner (lowest) up to Spoon (highest), plus the room under the bridge.
            double Near(double p, double at, double reach)
            {
                double d = Math.Abs(p - at);
                d = Math.Min(d, 1 - d) * SuzukaLandmarks.LapMetres / reach;
                return d >= 1 ? 0 : 0.5 + 0.5 * Math.Cos(Math.PI * d);
            }
            for (int i = 0; i < samples; i++)
            {
                double p = (double)i / samples;
                heights[i] = SampleKeyframes(SuzukaLandmarks.Heights, p) * SuzukaRealToWorld
                    + BridgeRise * Near(p, SuzukaLandmarks.Bridge, BridgeReach) - UnderpassDip * Near(p, SuzukaLandmarks.Underpass, UnderpassReach);
            }
            return heights;
        }
        if (trackId == "brasil-circuit")
        {
            // Real profile: 43 m from Descida do Lago (lowest) up to the crest before the Senna S (highest).
            for (int i = 0; i < samples; i++) heights[i] = SampleKeyframes(BrasilLandmarks.Heights, (double)i / samples) * BrasilRealToWorld;
            return heights;
        }
        if (trackId == "monza-circuit")
        {
            // Real profile: ~13 m from the Parabolica (lowest) to the Lesmos (highest).
            for (int i = 0; i < samples; i++) heights[i] = SampleKeyframes(MonzaLandmarks.Heights, (double)i / samples) * MonzaRealToWorld;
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
            for (int i = 0; i < samples; i++) heights[i] = SampleKeyframes(BarcelonaLandmarks.Heights, (double)i / samples) * RealToWorld;
            return heights;
        }
        if (trackId == "yasmarina-circuit")
        {
            for (int i = 0; i < samples; i++) heights[i] = SampleKeyframes(YasMarinaLandmarks.Heights, (double)i / samples) * YasMarinaRealToWorld;
            return heights;
        }
        if (trackId == "austin-circuit")
        {
            // Real profile: ~41 m from Turn 12 (lowest) up the steep start straight to the Turn 1 hairpin (~39 m).
            for (int i = 0; i < samples; i++) heights[i] = SampleKeyframes(AustinLandmarks.Heights, (double)i / samples) * AustinRealToWorld;
            return heights;
        }
        if (trackId == "madring-circuit")
        {
            for (int i = 0; i < samples; i++) heights[i] = SampleKeyframes(MadringLandmarks.Heights, (double)i / samples) * MadringRealToWorld;
            return heights;
        }
        if (trackId == "austria-circuit")
        {
            // Real profile: ~63 m from Turn 10 (lowest) up the main straight and the long climb to Remus.
            for (int i = 0; i < samples; i++) heights[i] = SampleKeyframes(AustriaLandmarks.Heights, (double)i / samples) * AustriaRealToWorld;
            return heights;
        }
        if (trackId == "melbourne-circuit")
        {
            // Real profile: parkland round the lake, ~5 m from the lakeside (lowest) to the start straight.
            for (int i = 0; i < samples; i++) heights[i] = SampleKeyframes(MelbourneLandmarks.Heights, (double)i / samples) * MelbourneRealToWorld;
            return heights;
        }
        if (trackId == "spa-circuit")
        {
            for (int i = 0; i < samples; i++) heights[i] = SampleKeyframes(SpaLandmarks.Heights, (double)i / samples) * SpaRealToWorld;
            return heights;
        }
        if (trackId == "bahrain-circuit")
        {
            // Real profile: ~18 m from Turn 1 (lowest) up to Turns 9-10 (highest).
            for (int i = 0; i < samples; i++) heights[i] = SampleKeyframes(BahrainLandmarks.Heights, (double)i / samples) * BahrainRealToWorld;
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
    /// <summary>
    /// Height at lap progress <paramref name="p"/> from closed-loop keyframes: a monotone cubic through
    /// them (Fritsch-Carlson), so the slope changes smoothly at every keyframe (no flat spot then a sudden
    /// drop, which made the cars pitch and hop) and never overshoots between two keyframes.
    /// </summary>
    private static double SampleKeyframes((double P, double H)[] keys, double p)
    {
        int n = keys.Length;
        if (n == 1) return keys[0].H;
        if (p < keys[0].P) p += 1;
        double Pk(int k) => keys[((k % n) + n) % n].P + Math.Floor((double)k / n);
        double Hk(int k) => keys[((k % n) + n) % n].H;
        double Slope(int k) => (Hk(k + 1) - Hk(k)) / Math.Max(1e-9, Pk(k + 1) - Pk(k));
        double Tangent(int k)
        {
            double a = Slope(k - 1), b = Slope(k);
            if (a * b <= 0) return 0;
            double ha = Pk(k) - Pk(k - 1), hb = Pk(k + 1) - Pk(k);
            // Weighted harmonic mean (Fritsch-Butland): monotone, follows the shorter interval's slope.
            return 3 * (ha + hb) / ((2 * hb + ha) / a + (hb + 2 * ha) / b);
        }
        for (int i = 0; i < n; i++)
        {
            double p0 = Pk(i), p1 = Pk(i + 1);
            if (p < p0 || p >= p1) continue;
            double h = p1 - p0, t = (p - p0) / h;
            double t2 = t * t, t3 = t2 * t;
            return (2 * t3 - 3 * t2 + 1) * Hk(i) + (t3 - 2 * t2 + t) * h * Tangent(i)
                + (-2 * t3 + 3 * t2) * Hk(i + 1) + (t3 - t2) * h * Tangent(i + 1);
        }
        return keys[0].H;
    }
}
