namespace DemoRacing.Simulation;

/// <summary>
/// Deterministic PRNG (mulberry32), bit-for-bit port of the web demo's <c>SeededRandom</c>.
/// Every random decision in the simulation MUST flow through an instance of this class
/// (never <see cref="System.Random"/>), so the same seed always produces the same race.
/// </summary>
public sealed class SeededRandom
{
    private int _state;

    public SeededRandom(uint seed)
    {
        _state = unchecked((int)seed);
    }

    /// <summary>Returns a double in [0, 1).</summary>
    public double Next()
    {
        unchecked
        {
            _state += 0x6D2B79F5;
            int s = _state;
            int t = (s ^ (int)((uint)s >> 15)) * (1 | s);
            t = (t + (t ^ (int)((uint)t >> 7)) * (61 | t)) ^ t;
            return ((uint)t ^ ((uint)t >> 14)) / 4294967296.0;
        }
    }

    /// <summary>Returns a double in [min, max).</summary>
    public double Range(double min, double max) => min + Next() * (max - min);

    /// <summary>Bell-shaped noise centred on 0, scaled by <paramref name="amplitude"/> (sum of 3 uniforms).</summary>
    public double Noise(double amplitude)
    {
        double sum = Next() + Next() + Next() - 1.5;
        return sum / 1.5 * amplitude;
    }

    /// <summary>True with probability <paramref name="p"/> (0..1).</summary>
    public bool Chance(double p) => Next() < p;

    /// <summary>Derives a new independent generator for a sub-system.</summary>
    public SeededRandom Fork() => new((uint)System.Math.Floor(Next() * 0xFFFFFFFF));
}
