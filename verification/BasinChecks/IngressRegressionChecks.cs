using System.Diagnostics;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Util;
using MillersTide;
using UnityEngine;

internal static class IngressRegressionChecks
{
    private static double Litres(WorldGrid grid) =>
        AtmosphericsController.World.GetAtmosphereLocal(grid, false)?.TotalVolumeLiquids.ToDouble() ?? 0;

    internal static void Run(Action<bool,string> check)
    {
        GameManager.GameTickSpeedSeconds = .5f;
        if (Environment.GetEnvironmentVariable("TIDE_INGRESS_BENCH") == "1")
            Benchmark();

        // An exterior door can already be open on the game thread while
        // the registered room still has the neighbour list from last tick.
        foreach (int sign in new[] { -1, 1 })
        {
            var basin = new Basin(x: 11, z: -13, width: 7, length: 2, depth: 1, roof: true, panels: true);
            SealedRoomChecks.RegisterConnectedRoom(basin);
            var entry = basin.At(sign > 0 ? 0 : 6, 0, 0);
            var outside = entry + (sign > 0 ? -Grid3.East : Grid3.East);
            var door = basin.World.AddDoor(entry.Middle(outside));
            float front = sign > 0 ? 10.1f : -23.9f;
            basin.Wave.SweepSupports([door], Vector3.right * sign, front, 228f);
            check(basin.Wave.Held.SetEquals(basin.Volume), $"door {sign} has an exposed exterior face and a bounded room");

            AtmosphericEventInstance.Pending.Add(new WorldGrid(entry));
            try { Basin.Mix(); }
            finally { AtmosphericEventInstance.Pending.Clear(); }
            check(basin.Volume.All(g => Litres(g)==0), "a pending edit cannot force an unlinked door open");
            door.IsOpen = false;
            AtmosphericsController.World.LocalLookups = 0;
            RoomController.World.RoomReads = 0;
            Basin.Mix();
            check(AtmosphericsController.World.LocalLookups <= 2 && RoomController.World.RoomReads <= 3 &&
                basin.Volume.All(g => Litres(g)==0), "a shut inlet rechecks only its threshold while the held room is dry");
            door.IsOpen = true;
            basin.World.TerrainFaces.Add(entry.Middle(outside));
            Basin.Mix();
            check(basin.Volume.All(g => Litres(g)==0), "actual terrain still blocks a confirmed door");
            basin.World.TerrainFaces.Clear();
            Basin.Mix();
            var surge = TideRoomWater.TakeSurges(basin.World);
            check(surge?.Length==basin.Volume.Count && surge[0].Grid == entry &&
                surge[0].Direction == entry-outside && surge[0].Delay==0f &&
                basin.Volume.All(g => TideRoomWater.IsFlooded(basin.World,g)),
                $"open door {sign} admits the crest even before native open links refresh");
            door.IsOpen = false;
            double volume = basin.Volume.Sum(Litres);
            Basin.Mix();
            basin.Wave.SweepSupports([door], Vector3.right * sign, front+TideSchedule.WaveTailReach+20f, 228f);
            Basin.Mix();
            check(basin.Dry && Math.Abs(basin.Volume.Sum(Litres)-volume)<1e-5,
                "sealing after entry retains the same water after the wake");
        }
    }

    // Opt-in, repeatable workload. Measure the actual water hooks against
    // the same synthetic scene before and after changes, never client FPS.
    private static void Benchmark()
    {
        var basin = new Basin(width:16,length:16,depth:8,roof:true,panels:true);
        SealedRoomChecks.RegisterConnectedRoom(basin);
        var entry = basin.At(0,0,7);
        var outside = entry - Grid3.East;
        var face = entry.Middle(outside);
        var door = basin.World.AddDoor(face);
        var from = AtmosphericsController.World.GetAtmosphereLocal(new WorldGrid(entry),false);
        from.OpenNeighbors.Add(outside);
        basin.Water.Publish(basin.World, basin.Volume, new() { [face] = 0d });
        door.IsOpen=false;
        Measure("sealed dry");
        door.IsOpen=true;
        Measure("crest");
        door.IsOpen=false;
        basin.Water.Clear();
        Measure("retained");
        FloodFlowChecks.MeasurePuddles();
        void Measure(string name)
        {
            for (int i=0;i<24;i++) Basin.Mix();
            var samples = new double[60];
            AtmosphericsController.World.LocalLookups = 0;
            RoomController.World.RoomReads = 0;
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int i=0;i<samples.Length;i++)
            {
                long start = Stopwatch.GetTimestamp();
                Basin.Mix();
                samples[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            allocated = GC.GetAllocatedBytesForCurrentThread()-allocated;
            Array.Sort(samples);
            Console.WriteLine($"BENCH {name} {basin.Volume.Count} cells, median {samples[30]:F3}ms, p90 {samples[54]:F3}ms, " +
                $"{allocated/samples.Length} B/mix, {AtmosphericsController.World.LocalLookups / samples.Length} atmosphere reads, " +
                $"{RoomController.World.RoomReads / samples.Length} room reads per mix");
        }
    }
}
