using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects.Pipes;
using MillersTide;

internal static class DrainSweepChecks
{
    private delegate void Search(Atmosphere local, ref VolumeLitres remaining);
    private delegate void SetLinks(Grid3Buffer buffer, ReadOnlySpan<Grid3> links);
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static T Empty<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    internal static FloorDrain Inlet()
    {
        var drain = Empty<FloorDrain>();
        drain.WorldGrid = new WorldGrid(10, 10, 10);
        drain.StructureNetwork = Empty<PipeNetwork>();
        return drain;
    }

    // TIDE_DRAIN_BENCH=1 compares only the liquid search in a dry 13x13 room.
    // Both paths call the installed game's own unpatched search whenever allowed.
    internal static void Measure(FloorDrain drain, Atmosphere full, Atmosphere blocked, Atmosphere available)
    {
        GridController.World = Empty<GridController>();
        GridController.World.GridCells = new();
        AtmosphericsController.World = Empty<AtmosphericsController>();
        var cells = (ConcurrentDictionary<WorldGrid, Atmosphere>)typeof(AtmosphericsManager)
            .GetField("AllWorldAtmospheresLookUp", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        var position = typeof(Atmosphere).GetField("_wGrid", Hidden);
        var setLinks = typeof(Grid3Buffer).GetMethod("CopyFrom").CreateDelegate<SetLinks>();
        for (int x = -110; x <= 130; x += 20)
        for (int z = -110; z <= 130; z += 20)
        {
            var grid = new WorldGrid(x, 10, z);
            var cell = new Atmosphere { Mode = AtmosphereHelper.AtmosphereMode.World, Volume = new(7738),
                ParentGridController = GridController.World, IsCachable = false };
            position.SetValue(cell, grid);
            setLinks(cell.OpenNeighbors, [new(x - 20, 10, z), new(x + 20, 10, z),
                new(x, 10, z - 20), new(x, 10, z + 20)]);
            cells[grid] = cell;
        }
        var origin = cells[drain.WorldGrid];
        typeof(FloorDrain).GetField("gridMixingDepth", Hidden).SetValue(drain, 6);
        var search = typeof(FloorDrain).GetMethod("DrainFlatNeighborsToPipe", Hidden).CreateDelegate<Search>(drain);
        var budget = new VolumeLitres(20d);
        drain.PipeNetwork.AssignAtmosphere(available);
        search(origin, ref budget);
        var outer = (HashSet<Atmosphere>)typeof(FloorDrain).GetField("NextShell",
            BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        if (outer.Count != 24 || budget.ToDouble() != 20d)
            throw new InvalidOperationException("The dry benchmark must reach all 24 cells on its sixth ring.");
        const int samples = 16;
        double Time(bool gate)
        {
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < samples; i++)
            {
                var remaining = new VolumeLitres(20d);
                if (!gate || OceanIntakes.BeforeSweep(drain, out _)) search(origin, ref remaining);
            }
            return Stopwatch.GetElapsedTime(start).TotalMicroseconds / samples;
        }
        foreach (var (state, pipe) in new[] { ("full", full), ("pressure", blocked), ("available", available) })
        {
            drain.PipeNetwork.AssignAtmosphere(pipe);
            Time(false);
            Time(true);
            // Short paired batches alternate order to reduce scheduling and clock drift.
            double[] baseline = new double[225], gated = new double[225];
            for (int i = 0; i < baseline.Length; i++)
            {
                if ((i & 1) != 0) gated[i] = Time(true);
                baseline[i] = Time(false);
                if ((i & 1) == 0) gated[i] = Time(true);
            }
            Array.Sort(baseline);
            Array.Sort(gated);
            int mid = baseline.Length / 2;
            Console.WriteLine($"Dry inlet search {state}, median microseconds before {baseline[mid]:0.###}, after {gated[mid]:0.###}");
        }
    }
}
