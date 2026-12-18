using System;

namespace MillersTide;

// The persisted surface clock is common to a host and its joining clients.
// No rolled event state, local frame counter or pending timer needs saving.
internal readonly struct TideWeatherFront
{
    internal const string SuperstormId = "MillerTideSuperstorm";
    internal const string FogId = "MillerTideOceanFog";
    internal const int CycleSeconds = 90 * 60;
    internal const int StormDuration = 120;
    internal const int FogDuration = 180;
    internal const int StormWarning = 90;
    internal const int FogWarning = 45;

    // Only touched on the main thread. IC10 uses a copy in PublishedFrame.
    internal static TideWeatherFront Current { get; set; }
    internal readonly string Id;
    internal readonly int Seed;
    internal readonly double Seconds;
    internal readonly double Start;
    internal bool Electrical => Id == SuperstormId && Seconds <= 0d;
    internal bool FogActive => Id == FogId && Seconds <= 0d;

    private TideWeatherFront(string id, int seed, double start, double seconds)
    {
        Id = id;
        Seed = seed;
        Start = start;
        Seconds = seconds;
    }

    internal static TideWeatherFront At(double worldSeconds, int worldSeed)
    {
        if (!(worldSeconds >= 0d) || !double.IsFinite(worldSeconds)) return default;
        long cycle = (long)(worldSeconds / CycleSeconds);
        double origin = cycle * (double)CycleSeconds;
        double offset = worldSeconds - origin;
        // Independent onset jitter in three disjoint windows leaves ample
        // clear weather even when both adjacent banks arrive near an edge.
        int slot = offset < 30 * 60 ? 0 : offset < 63 * 60 ? 1 : 2;
        bool storm = slot == 1;
        int seed = Mix(worldSeed, unchecked(cycle * 3 + slot));
        int minute = slot == 0 ? 10 : storm ? 44 : 66;
        int jitter = seed % ((slot == 0 ? 10 : storm ? 16 : 14) * 60);
        double start = origin + minute * 60 + jitter;
        double seconds = start - worldSeconds;
        return seconds <= (storm ? StormWarning : FogWarning) && seconds > -(storm ? StormDuration : FogDuration)
            ? new TideWeatherFront(storm ? SuperstormId : FogId, seed, start, seconds) : default;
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
        FogId when FogActive => $"DENSE OCEAN FOG  •  Low visibility  •  {Math.Ceiling(FogDuration + Seconds):0} s left",
        FogId => $"Dense ocean fog in {Math.Ceiling(Seconds):0} s  •  Mark your route home",
        _ => null
    };
}
