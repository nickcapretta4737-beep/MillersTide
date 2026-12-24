using System;

namespace MillersTide;

// Publish a single immutable sample to the client and atmosphere threads.
// The same solar epoch drives tides, seaweed, and the year, including after reload.
internal sealed class TideClimate
{
    internal const int DaysPerSeason = 15;
    private const int Year = DaysPerSeason * 4;
    private const int SamplesPerDay = 1200;
    private static readonly string[] Names = { "Spring", "Summer", "Autumn", "Winter" };
    private static readonly TideClimate Off = new();
    private static volatile TideClimate current = Off;
    internal static TideClimate Current => current;
    internal static bool WinterActive => current.winter;
    internal static bool IceActive => current.ice;

    internal readonly bool Enabled;
    internal readonly string Status;
    internal readonly float Solar = 1f;
    internal readonly double SeaC;
    private readonly double night, amplitude;
    private readonly int stamp;
    private readonly bool winter, ice;

    private TideClimate() { }

    // Smoothly dim the disk across autumn and restore it in spring. Winter
    // spends two days cooling and two warming. Avoid a temperature step at dawn.
    private TideClimate(int tick)
    {
        Enabled = true;
        stamp = tick;
        double date = (double)tick / SamplesPerDay;
        int phase = (int)date / DaysPerSeason;
        int day = (int)date % DaysPerSeason + 1;
        winter = phase == 3;
        double warmth = Ease(Math.Min(date, 3 * DaysPerSeason - date) / DaysPerSeason);
        double cold = Ease(Math.Min(date - 3 * DaysPerSeason, Year - date) / 2d);
        night = 273.15d + 4d + 6d * warmth - 39d * cold;
        double peak = 273.15d + 78d + 72d * warmth - 86d * cold;
        amplitude = (peak - night) / 140d;
        Solar = (float)(0.80d + 0.20d * warmth - 0.45d * cold);
        // Deep water lags the disk by several days. Only the thin coastal
        // surface freezes. Native stored water keeps its own thermal energy.
        SeaC = 17d - 11d * Math.Cos((date + 2d) * (2d * Math.PI / Year));
        ice = winter && peak < 273.15d;
        string advice = phase == 2 && day >= DaysPerSeason - 2 ? "  •  Winter approaching" :
            ice ? "  •  Coastal ice" : winter ? (day < 8 ? "  •  Cooling" : "  •  Thaw") : "";
        Status = $"{Names[phase]}  {day}/{DaysPerSeason}  •  Sea {SeaC:F0} °C{advice}";
    }

    private static double Ease(double x) => x <= 0d ? 0d : x >= 1d ? 1d : x * x * (3d - 2d * x);

    internal double AirKelvin(double ambient, bool gale)
    {
        if (!Enabled) return gale ? 283.15d : ambient;
        if (gale) return night;
        if (!double.IsFinite(ambient) || ambient <= 0d) return ambient;
        // Keep Miller's native eased sunrise and weather deviations.
        return night + (ambient - 283.15d) * amplitude;
    }

    internal static void Update(bool enabled, long dawn, double untilDawn, double interval)
    {
        if (!enabled) { Reset(); return; }
        if (!double.IsFinite(untilDawn) || !double.IsFinite(interval) || interval <= 0d ||
            Math.Abs(untilDawn) > interval) return;
        // The first save starts the night before dawn zero. Don't start in
        // last year's thaw. At sunset the next dawn number is already in use.
        // Quantize only the fraction. Adding the year before flooring can
        // round consecutive seconds into the same tick and skip the next one.
        const int period = Year * SamplesPerDay;
        int offset = (int)Math.Floor(-untilDawn * SamplesPerDay / interval + 1e-8);
        int tick = dawn <= 0 && untilDawn >= 0d ? 0 :
            ((int)(dawn % Year) * SamplesPerDay + offset + 2 * period) % period;
        var prior = current;
        if (!prior.Enabled || prior.stamp != tick) current = new TideClimate(tick);
    }

    internal static void Reset() => current = Off;
}
