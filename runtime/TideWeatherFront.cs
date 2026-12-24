using System;

namespace MillersTide;

// The persisted surface clock is common to a host and its joining clients.
// No rolled event state, local frame counter or pending timer needs saving.
internal readonly struct TideWeatherFront
{
    internal const string SuperstormId = "MillerTideSuperstorm";
    internal const string FogId = "MillerTideOceanFog";
    internal const string CalmId = "MillerTideDeadCalm";
    internal const int CycleSeconds = 90 * 60;
    internal const int StormDuration = 120;
    internal const int FogDuration = 180;
    internal const int StormWarning = 90;
    internal const int FogWarning = 45;
    internal const int CalmWarning = 60;
    internal const int MinCalm = 120;
    internal const int MaxCalm = 300;

    // Publish wind and solar restrictions as a single value to power and physics workers.
    private static TideWeatherFront current;
    private enum StillAir { None, Fog, DeadCalm }
    private static volatile StillAir stillAir;
    internal static bool FogCalm => stillAir == StillAir.Fog;
    internal static bool WindStopped => stillAir != StillAir.None;
    internal static TideWeatherFront Current
    {
        get => current;
        set
        {
            current = value;
            stillAir = value.FogActive ? StillAir.Fog : value.CalmActive ? StillAir.DeadCalm : StillAir.None;
        }
    }
    internal readonly string Id;
    internal readonly int Seed;
    internal readonly double Seconds;
    internal readonly double Start;
    internal readonly int CalmDuration;
    internal bool Electrical => Id == SuperstormId && Seconds <= 0d;
    internal bool FogActive => Id == FogId && Seconds <= 0d;
    internal bool CalmActive => Id == CalmId && Seconds <= 0d;

    private TideWeatherFront(string id, int seed, double start, double seconds, int calmDuration = 0)
    {
        Id = id;
        Seed = seed;
        Start = start;
        Seconds = seconds;
        CalmDuration = calmDuration;
    }

    internal static TideWeatherFront At(double worldSeconds, int worldSeed, double secondsSinceDawn,
        double secondsUntilSunset, double sunsetInterval = 1200d, bool galeDawn = false)
    {
        if (!(worldSeconds >= 0d) || !double.IsFinite(worldSeconds)) return default;
        long cycle = (long)(worldSeconds / CycleSeconds);
        double origin = cycle * (double)CycleSeconds;
        double offset = worldSeconds - origin;
        // Keep the existing three windows and the exact electrical storm clock.
        int slot = offset < 30 * 60 ? 0 : offset < 63 * 60 ? 1 : 2;
        int seed = Mix(worldSeed, unchecked(cycle * 3 + slot));
        if (slot == 1)
        {
            double storm = origin + 44 * 60 + seed % (16 * 60);
            double untilStorm = storm - worldSeconds;
            if (untilStorm <= StormWarning && untilStorm > -StormDuration)
                return new TideWeatherFront(SuperstormId, seed, storm, untilStorm);
            return DeadCalm(worldSeconds, seed, origin + 32 * 60, storm - StormWarning - 60,
                secondsSinceDawn, secondsUntilSunset, sunsetInterval, galeDawn);
        }

        if (!(secondsSinceDawn >= 0d && secondsUntilSunset > 0d && sunsetInterval > 0d) ||
            !double.IsFinite(secondsSinceDawn + secondsUntilSunset + sunsetInterval)) return default;

        double begin = origin + (slot == 0 ? 0 : 63 * 60);
        double end = origin + (slot == 0 ? 30 * 60 : CycleSeconds);
        double dawn = worldSeconds - secondsSinceDawn;
        double sunset = worldSeconds + secondsUntilSunset;
        // Choose one sunset-to-sunset day for each bank. The quarter point
        // leaves room for a night followed by a dawn gale on a normal day.
        // An overlap test alone can spawn two banks in one window after dawn.
        double anchor = begin + (end - begin) * 0.25d;
        if (sunset <= anchor || sunset - sunsetInterval > anchor) return default;

        // Fit the warning and the entire bank inside daylight. On a gale day
        // reserve four minutes plus the scheduler's five-second grace period.
        double first = Math.Max(begin, dawn + (galeDawn ? 245d : 0d)) + FogWarning;
        double last = Math.Min(end, sunset) - FogDuration;
        if (first > last) return default;
        double start = Math.Clamp(Math.Round(first + (last - first) * (seed / 2147483648d)), first, last);
        double seconds = start - worldSeconds;
        return seconds <= FogWarning && seconds > -FogDuration
            ? new TideWeatherFront(FogId, seed, start, seconds) : default;
    }

    // One opportunity between the first fog window and the electrical warning.
    // Use the day containing the midpoint so rejoining across sunset cannot roll
    // a second calm. Leave the whole warning and outage clear of the wave and gale.
    private static TideWeatherFront DeadCalm(double time, int seed, double begin, double end,
        double sinceDawn, double untilSunset, double period, bool galeDawn)
    {
        if (time < begin || time >= end || !(period > 0d && untilSunset > 0d) ||
            !double.IsFinite(period + untilSunset + sinceDawn)) return default;
        double sunset = Math.Round(time + untilSunset);
        double lastSunset = Math.Round(time + untilSunset - period);
        double middle = (begin + end) * 0.5d;
        if (middle < lastSunset || middle >= sunset) return default;

        // Cover the entire map, from the first local station warning to the last wake.
        double first = Math.Max(begin, lastSunset + 80d);
        double last = Math.Min(end, sunset - 100d);
        if (galeDawn)
        {
            double dawn = Math.Round(time - sinceDawn);
            double before = Math.Min(last, dawn - 120d);
            double after = Math.Max(first, dawn + 245d);
            if (before - first >= last - after) last = before;
            else first = after;
        }
        int maximum = (int)Math.Min(MaxCalm, last - first - CalmWarning);
        if (maximum < MinCalm) return default;
        int duration = MinCalm + Mix(seed, 0) % (maximum - MinCalm + 1);
        int calmSeed = Mix(seed, 1);
        double start = first + CalmWarning + calmSeed % ((int)(last - first) - CalmWarning - duration + 1);
        double seconds = start - time;
        return seconds <= CalmWarning && seconds > -duration
            ? new TideWeatherFront(CalmId, calmSeed, start, seconds, duration) : default;
    }

    private static int Mix(int worldSeed, long slot)
    {
        unchecked
        {
            uint value = (uint)worldSeed ^ ((uint)slot + 1u) * 0x9e3779b9u ^ (uint)(slot >> 32) * 0x85ebca6bu;
            value = (value ^ (value >> 16)) * 0x7feb352du;
            value = (value ^ (value >> 15)) * 0x846ca68bu;
            return (int)((value ^ (value >> 16)) & 0x7fffffffu);
        }
    }

    // One opportunity per four-second interval, two seconds into the slot.
    // Cloud channels and nearby strikes use different random streams.
    internal int Discharge => Electrical ? (int)Math.Floor((-Seconds - 2d) / 4d) : -1;
    internal int DischargeSeed => Mix(Seed, Discharge);

    internal float FogDensity(float heightAboveSea)
    {
        if (!FogActive || !float.IsFinite(heightAboveSea)) return 0f;
        double ramp = Math.Min(-Seconds, FogDuration + Seconds) / 22d;
        return Ease(ramp) * Ease((64f - heightAboveSea) / 46f);
    }

    private static float Ease(double fraction)
    {
        double t = Math.Max(0d, Math.Min(1d, fraction));
        return (float)(t * t * (3d - 2d * t));
    }

    internal string Advisory() => Id switch
    {
        SuperstormId when Electrical => $"ELECTRICAL SUPERSTORM  •  Shelter exposed devices  •  {Math.Ceiling(StormDuration + Seconds):0} s left",
        SuperstormId => $"Electrical superstorm in {Math.Ceiling(Seconds):0} s  •  Check lightning rods",
        FogId when FogActive => $"DENSE OCEAN FOG  •  No wind  •  10% solar  •  {Math.Ceiling(FogDuration + Seconds):0} s left",
        FogId => $"Dense ocean fog in {Math.Ceiling(Seconds):0} s  •  Prepare backup power",
        CalmId when CalmActive => $"DEAD CALM  •  No wind  •  {Math.Ceiling(CalmDuration + Seconds):0} s left",
        CalmId => $"Dead calm in {Math.Ceiling(Seconds):0} s  •  Plan for {CalmDuration} s without wind",
        _ => null
    };
}
