using System;
using System.Collections.Generic;
using System.Threading;
using Assets.Scripts;
using Assets.Scripts.GridSystem;

namespace MillersTide;

// Mixing completes before the parallel reaction jobs. During those jobs the
// supply sets are read-only. The gate protects the ice budget, mining requests
// and puddle snapshots shared with the main thread.
internal sealed class TideStillWaterBudget
{
    internal const int StacksPerMix = 2;
    internal const int LooseStackLimit = 30;
    internal static volatile bool MiningEnabled;
    private const int MaxPatches = 1024;
    private Dictionary<WorldGrid, float> growing = new(), visible = new();
    private HashSet<WorldGrid> requests = new(), mining = new();
    internal GridController World { get; private set; }
    internal readonly HashSet<WorldGrid> Leaks = new();
    internal readonly HashSet<WorldGrid> Groundwater = new();
    private HashSet<WorldGrid> wave, sea;
    private int remaining, headroom;
    private readonly object gate = new();
    private bool reserved;

    internal void BeginMix(GridController world, HashSet<WorldGrid> held, HashSet<WorldGrid> seaFed)
    {
        World = world;
        Groundwater.Clear();
        wave = held;
        sea = seaFed;
        remaining = StacksPerMix;
        lock (gate)
        {
            // Reactions for the last mix have all finished. Publish just the
            // surface heights, never a second inventory of the water.
            (visible, growing) = (growing, visible);
            growing.Clear();
            (requests, mining) = (mining, requests);
            requests.Clear();
        }
    }

    internal bool Supplied(WorldGrid grid) =>
        wave?.Contains(grid) == true || sea.Contains(grid) || Leaks.Contains(grid) || Groundwater.Contains(grid);

    // An address is valid for one reaction pass. Water moved, drained or
    // warmed before then cannot yield an item, even on a busy server.
    internal bool Request(WorldGrid grid, float height)
    {
        lock (gate)
            return requests.Count < StacksPerMix && headroom > requests.Count + mining.Count &&
                visible.TryGetValue(grid, out float actual) &&
                Math.Abs(actual - height) < .035f && !mining.Contains(grid) && requests.Add(grid);
    }

    internal bool Snapshot(List<KeyValuePair<WorldGrid, float>> output)
    {
        output.Clear();
        lock (gate)
        {
            foreach (var pair in visible) output.Add(pair);
            return headroom > 0;
        }
    }

    internal bool Patch(WorldGrid grid, float height, out bool harvest)
    {
        lock (gate)
        {
            harvest = mining.Remove(grid) && visible.TryGetValue(grid, out float prior) &&
                Math.Abs(prior - height) < .035f && ReserveSlot();
            if (harvest)
            {
                visible.Remove(grid);
                return true;
            }
            if (growing.Count >= MaxPatches) return false;
            growing[grid] = height;
            return true;
        }
    }

    // Native ice creation is deferred to a later physics update. A survey can
    // run between reserving the last slot and the new item appearing. Only
    // reopen slots after a survey interval without a reservation.
    internal void Survey(int loose)
    {
        lock (gate)
        {
            int free = Math.Max(0, LooseStackLimit - loose);
            headroom = reserved ? Math.Min(headroom, free) : free;
            reserved = false;
        }
    }

    internal bool TryReserve()
    {
        if (Volatile.Read(ref remaining) <= 0 || Volatile.Read(ref headroom) <= 0) return false;
        lock (gate)
            // Automatic freezing must not spend slots promised to miners.
            return remaining > mining.Count && headroom > requests.Count + mining.Count && ReserveSlot();
    }

    private bool ReserveSlot()
    {
        if (remaining <= 0 || headroom <= 0) return false;
        remaining--;
        headroom--;
        reserved = true;
        return true;
    }
}
