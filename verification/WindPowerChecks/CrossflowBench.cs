using System.Diagnostics;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using MillersTide;
using UnityEngine;

internal static class CrossflowBench
{
    internal static void Run()
    {
        var flow = new TideWindCrossflow();
        var grid = new GridController();
        var room = Box(12, 3, 12);
        var heads = room.Where(p => p.Y == 25 && p.X % 4 == 1 && p.Z % 4 == 1).ToArray();
        grid.Enclose(room);
        void Bank(bool turning)
        {
            flow.BeginSample();
            grid.NeighborQueries = 0;
            foreach (var head in heads)
            {
                float speed = flow.Measure(grid, head.ToVector3(), Vector3.right, out bool covered);
                if (!covered || (turning ? speed <= 0f : speed != 0f))
                    throw new InvalidOperationException($"Unexpected flow at {head}, speed {speed}, covered {covered}");
            }
            if (!turning && grid.NeighborQueries != room.Count)
                throw new InvalidOperationException("A closed or single-sided room was not surveyed exactly once");
            if (turning && (grid.NeighborQueries == 0 || grid.NeighborQueries > room.Count))
                throw new InvalidOperationException("A through-flow survey repeated neighbor queries");
        }

        Bank(false);
        long start = Stopwatch.GetTimestamp();
        const int passes = 16;
        for (int i = 0; i < passes; i++) Bank(false);
        Console.WriteLine($"Sealed {heads.Length}-rotor bank: {grid.NeighborQueries} neighbor queries per sample, " +
            $"{Stopwatch.GetElapsedTime(start).TotalMilliseconds / passes:F3} ms/sample (offline CPU)");

        foreach (var p in room.Where(p => p.X == 1)) grid.Open(p, p + Grid3.West, true);
        Bank(false);
        foreach (var p in room.Where(p => p.X == 23)) grid.Open(p, p + Grid3.East, true);
        Bank(true);
        start = Stopwatch.GetTimestamp();
        for (int i = 0; i < passes; i++) Bank(true);
        Console.WriteLine($"Opposing doors, {heads.Length} rotors: {grid.NeighborQueries} neighbor queries per sample, " +
            $"{Stopwatch.GetElapsedTime(start).TotalMilliseconds / passes:F3} ms/sample (offline CPU)");

        // A shared physical survey must preserve each independent path,
        // including a different wind heading and discovery order.
        var expected = new float[heads.Length];
        var wind = new Vector3[heads.Length];
        for (int i = 0; i < heads.Length; i++)
        {
            wind[i] = new Vector3(MathF.Cos(i), 0f, MathF.Sin(i));
            flow.BeginSample();
            expected[i] = flow.Measure(grid, heads[i].ToVector3(), wind[i], out _);
        }
        flow.BeginSample();
        grid.NeighborQueries = 0;
        for (int i = heads.Length - 1; i >= 0; i--)
        {
            float speed = flow.Measure(grid, heads[i].ToVector3(), wind[i], out bool covered);
            if (speed != expected[i] || !covered)
                throw new InvalidOperationException($"Shared paths changed wind at rotor {i}");
        }
        if (grid.NeighborQueries > room.Count)
            throw new InvalidOperationException("Changing the heading repeated neighbor queries");
        foreach (var p in room.Where(p => p.X == 23)) AtmosphereHelper.Water[p + Grid3.East] = 29;
        Bank(false);
        AtmosphereHelper.Water.Clear();
        Bank(true);

        // The first rotor cannot see both exits within its search limits.
        // A second rotor in the explored area can reach both in this sample.
        void CheckCap(HashSet<Grid3> area, Grid3 first, Grid3 second, Grid3 left, Grid3 a, Grid3 right, Grid3 b)
        {
            var world = new GridController();
            world.Enclose(area);
            world.Open(left, left + a);
            world.Open(right, right + b);
            flow.BeginSample();
            if (flow.Measure(world, first.ToVector3(), Vector3.forward, out _) != 0f ||
                flow.Measure(world, second.ToVector3(), Vector3.forward, out _) <= 0f)
                throw new InvalidOperationException("Incomplete search incorrectly suppressed another rotor");
        }
        CheckCap(Box(25, 1, 1), Grid3.Metres(1, 23, 1), Grid3.Metres(49, 23, 1),
            Grid3.Metres(49, 23, 1), Grid3.North, Grid3.Metres(49, 23, 1), Grid3.South);
        CheckCap(Box(14, 4, 14), Grid3.Metres(13, 25, 13), Grid3.Metres(5, 23, 5),
            Grid3.Metres(1, 23, 3), Grid3.West, Grid3.Metres(3, 23, 1), Grid3.South);
        Console.WriteLine("PASS independent headings, reverse rotor order and neighbor reuse");
        Console.WriteLine("PASS sealed, single-sided, opened, flooded, drained and capped wind surveys");
    }

    private static HashSet<Grid3> Box(int width, int height, int length) =>
        (from x in Enumerable.Range(0, width)
         from y in Enumerable.Range(0, height)
         from z in Enumerable.Range(0, length)
         select Grid3.Metres(1 + x * 2, 23 + y * 2, 1 + z * 2)).ToHashSet();
}
