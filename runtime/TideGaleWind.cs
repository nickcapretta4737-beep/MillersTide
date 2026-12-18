using System;

namespace MillersTide;

// The storm's signed Weather Station clock also works after loading or joining mid-gale.
internal static class TideGaleWind
{
    internal const float Sustained = 36f;
    internal const float Peak = 60f;
    private const double ArcInterval = 6.75d;
    private static volatile float speed = Sustained;
    internal static float Speed => speed;
    internal static double Elapsed { get; private set; }

    internal static void Update(double seconds)
    {
        Elapsed = double.IsFinite(seconds) && seconds > 0d ? seconds : 0d;
        // Beat a long swell against short gusts. Sharpen the peaks without
        // introducing frame-by-frame random forces or steps in the wind.
        double pulse = 0.5d + 0.32d * Math.Sin(0.89d * Elapsed) + 0.18d * Math.Sin(1.92d * Elapsed);
        speed = Sustained + (Peak - Sustained) * (float)(pulse * pulse * Math.Min(1d, Elapsed / 0.8d));
    }

    internal static void Reset()
    {
        Elapsed = 0d;
        speed = Sustained;
    }

    // One arc per interval, with independent onset jitter. Adjacent arcs are
    // 4.5–9 seconds apart, leaving room for the full channel to decay.
    internal static void LatestArc(double seconds, int worldSeed, out int index, out int seed, out float age)
    {
        index = (int)(seconds / ArcInterval);
        seed = ArcSeed(worldSeed, index);
        double start = ArcStart(index, seed);
        if (start > seconds)
        {
            index--;
            seed = ArcSeed(worldSeed, index);
            start = ArcStart(index, seed);
        }
        age = index < 0 ? float.PositiveInfinity : (float)(seconds - start);
    }

    private static double ArcStart(int index, int seed) =>
        index * ArcInterval + 1.1d + (seed & 0xffff) * (2.25d / 65535d);

    private static int ArcSeed(int worldSeed, int index)
    {
        unchecked
        {
            uint value = (uint)worldSeed ^ ((uint)index + 1u) * 0x9e3779b9u;
            value = (value ^ (value >> 16)) * 0x7feb352du;
            value = (value ^ (value >> 15)) * 0x846ca68bu;
            return (int)((value ^ (value >> 16)) & 0x7fffffffu);
        }
    }
}
