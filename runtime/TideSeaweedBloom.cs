using System;
using System.IO;

namespace MillersTide;

// One bit per clump. The two banks hold the first and last three islands.
// This is the whole harvest budget, shared by everyone on this save.
internal readonly struct TideSeaweedBloom
{
    internal const int Yield = 10;
    internal const int Count = TideSeaweedSites.IslandCount * TideSeaweedSites.PerIsland;
    private const int Bank = Count / 2;
    internal readonly long Number, Low, High;

    internal TideSeaweedBloom(long number, long low = 0, long high = 0) =>
        (Number, Low, High) = (number, low, high);

    internal bool Valid => Number > 0 && (Low >> Bank) == 0 && (High >> Bank) == 0;

    internal static long EventAt(long dawn, double untilDawn)
    {
        // Dawn zero is the first sunrise. At sunset the clock already points
        // to tomorrow's dawn, but today's bloom continues through the night.
        if (dawn < 0 || !TideSchedule.IsFinite(untilDawn)) return 0;
        long day = untilDawn > 0d ? dawn - 1 : dawn;
        return day % 10 == 9 ? day / 10 + 1 : 0;
    }

    internal bool Available(int id) => Valid && (uint)id < Count &&
        ((id < Bank ? Low : High) & (1L << (id % Bank))) == 0;

    internal int Remaining(int island)
    {
        if ((uint)island >= TideSeaweedSites.IslandCount) return 0;
        int count = 0;
        int first = island * TideSeaweedSites.PerIsland;
        for (int id = first; id < first + TideSeaweedSites.PerIsland; id++)
            if (Available(id)) count += Yield;
        return count;
    }

    internal TideSeaweedBloom Cut(int id)
    {
        if (!Available(id)) return this;
        return id < Bank ? new(Number, Low | (1L << id), High) : new(Number, Low, High | (1L << (id - Bank)));
    }

    internal string Save()
    {
        using var stream = new MemoryStream(24);
        using var writer = new BinaryWriter(stream);
        writer.Write(Number);
        writer.Write(Low);
        writer.Write(High);
        return Convert.ToBase64String(stream.ToArray());
    }

    internal static TideSeaweedBloom Start(long number, string saved)
    {
        if (number <= 0) return default;
        if (string.IsNullOrEmpty(saved)) return new(number);
        if (saved.Length == 32)
        {
            try
            {
                using var stream = new MemoryStream(Convert.FromBase64String(saved));
                if (stream.Length == 24)
                {
                    using var reader = new BinaryReader(stream);
                    var state = new TideSeaweedBloom(reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt64());
                    if (state.Valid && state.Number == number) return state;
                    if (state.Valid && state.Number < number) return new(number);
                }
            }
            catch (FormatException) { }
        }
        // A damaged marker or a rewind must not recreate a budget already spent.
        return default;
    }
}
