using System.Diagnostics;
using MillersTide;
using Objects.Rockets;
using UnityEngine;

internal static class SweepCostChecks
{
    internal static void Run(Action<bool, string> check, bool benchmark)
    {
        var pool = OcclusionManager.AllThings.Items;
        var wave = new WaveImpact();
        const int groups = 4096;
        var locker = new Container();
        for (int i = 0; i < groups; i++)
        {
            var point = new Vector3(200f + i % 64, 21f, i / 64);
            pool.Add(new Cable { CenterPosition = point });
            pool.Add(new Cable { CenterPosition = point, IsStraight = true, StraightUnitLength = 10 });
            pool.Add(new Fitting { CenterPosition = point, PrefabName = "StructurePipe" });
            var stored = new Item();
            new Slot(locker).Insert(stored);
            pool.Add(stored);
        }

        void Step() => wave.Apply(Vector3.right, 0, 2, 18, 210, 360, 1);
        TideArrivalProtection.Checks = 0;
        Step();
        int checks = TideArrivalProtection.Checks;
        if (benchmark)
        {
            for (int i = 0; i < 16; i++) Step();
            var times = new double[7];
            for (int r = 0; r < times.Length; r++)
            {
                long start = Stopwatch.GetTimestamp();
                for (int i = 0; i < 64; i++) Step();
                times[r] = Stopwatch.GetElapsedTime(start).TotalMilliseconds / 64;
            }
            Array.Sort(times);
            Console.WriteLine($"Distant sweep, {pool.Count} objects, {checks} protection checks, median {times[3]:F3} ms");
        }
        check(checks == 0 && pool.Count == groups * 4, "distant cables, pipes and stored items skip target checks");

        var tool = new Item();
        new Slot(new Structure()).Insert(tool);
        pool.Add(tool);
        TideArrivalProtection.Checks = 0;
        Step();
        check(TideArrivalProtection.Checks == 0, "ordinary tools inside a structure are not direct wave targets");

        // Live changes between consecutive sweeps must be observed without a rescan delay.
        var cable = (Cable)pool[1];
        cable.CenterPosition = new Vector3(4f, 21f, 1f);
        cable.GridBounds = new() { _gridsSmall = [new Grid3(10, 210, 10), new Grid3(40, 210, 10)] };
        var item = (Item)pool[3];
        OnServer.MoveToWorld(item, 0f);
        item.CenterPosition = new Vector3(1f, 21f, 1f);
        Step();
        check(cable.Breaks == 1 && item.IsBeingDestroyed,
            "the next sweep reaches the end of a long cable and newly dropped inventory");
        pool.Clear();
        OnServer.Destroyed.Clear();
    }
}
