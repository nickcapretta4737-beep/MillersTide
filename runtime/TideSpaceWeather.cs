using System;

namespace MillersTide;

// Derive the next event from the shared world clock. Joining, reloading or
// pausing must not roll a new event or leave the power reduction active.
internal static class TideSpaceWeather
{
    internal const double Warning = 30d;
    internal const double Duration = 90d;
    private static volatile float lunarYield = 1f;
    internal static float LunarYield => lunarYield;
    internal static int Forecast { get; private set; } = -1;
    internal static int Remaining { get; private set; }

    internal static double Start(long number, int seed)
    {
        uint x = unchecked((uint)seed + (uint)number * 0x9e3779b9u);
        x = unchecked((x ^ (x >> 16)) * 0x7feb352du);
        x = unchecked((x ^ (x >> 15)) * 0x846ca68bu);
        // Midday on a date 3–5 planetary days after the preceding storm.
        return number * 4d - ((x ^ (x >> 16)) & 1) + 0.69d;
    }

    internal static double Age(double elapsed, double period, int seed)
    {
        long slot = Math.Max(1, (long)(elapsed / (4d * period)));
        double age = elapsed - Start(slot, seed) * period;
        return age >= Duration ? elapsed - Start(slot + 1, seed) * period : age;
    }

    internal static void Update(double elapsed, double period, int seed)
    {
        if (!double.IsFinite(period) || period < 30d || !double.IsFinite(elapsed) || elapsed < 0d)
        {
            Clear();
            return;
        }
        double age = Age(elapsed, period, seed);
        Forecast = age < 0 && age >= -Warning ? (int)Math.Ceiling(-age) : -1;
        Remaining = age >= 0 && age < Duration ? (int)Math.Ceiling(Duration - age) : 0;
        float pulse = (float)Math.Clamp(Math.Min(age, Duration - age) / 5d, 0d, 1d);
        lunarYield = 1f - 0.8f * pulse * pulse * (3f - 2f * pulse);
    }

    internal static void Clear()
    {
        Forecast = -1;
        Remaining = 0;
        lunarYield = 1f;
    }
}
