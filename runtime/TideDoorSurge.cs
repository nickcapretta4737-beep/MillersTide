using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Util;
using UnityEngine;

namespace MillersTide;

internal sealed partial class TideLiquidSurface
{
    private static readonly Grid3[] Steps =
    {
        Grid3.East, default(Grid3) - Grid3.East,
        Grid3.North, default(Grid3) - Grid3.North,
        Grid3.Up, default(Grid3) - Grid3.Up
    };
    private readonly HashSet<Grid3> rising = new();
    private readonly List<TideSurgeCell> reached = new();
    private readonly List<TideSurgeCell> ordinary = new();

    // A replicated liquid batch can win the race against the host's arrival
    // message. Resolve a front *before* showing that first full batch. Only
    // consider newly wet tiles downstream of an opening or draining cell.
    // No atmosphere, damage, or character state changes on this path.
    private void RecoverDoorSurge(GridController world, Matrix4x4[] native, Vector4[] flows, TideSchedule.Frame wave,
        double now, bool continuous)
    {
        if (world.RoomController == null || !continuous && flows == null) return;
        rising.Clear();
        reached.Clear();
        ordinary.Clear();
        foreach (var pair in visible)
        {
            Grid3 key = pair.Key;
            float height = native[pair.Value].m11;
            // A single mix can wet three tiles. Keep the shallow leading
            // edge in the path without retriggering ripples on standing water.
            if (height <= Tolerance || !continuous && height < .25f || surges.ContainsKey(key) ||
                continuous && TryPrevious(key, pair.Value, out var before) && height - before.height < .25f)
                continue;
            if (!RoomController.IsRoomValid(world.RoomController.GetRoom(key))) continue;
            rising.Add(key);
        }
        if (rising.Count == 0) return;

        float oldest = 0;
        foreach (Grid3 key in rising)
        {
            foreach (Grid3 direction in Steps)
            {
                Grid3 outside = key - direction;
                if (rising.Contains(outside)) continue;
                // There may have been no previous liquid batch at all. In
                // that case require native inflow toward this cell to avoid
                // replaying a standing flood when a save or camera loads.
                if (!continuous)
                {
                    int index = visible[key];
                    if (index >= flows.Length) continue;
                    var v = flows[index];
                    if ((v.y - v.x) * direction.x + (v.z - v.w) * direction.z <= .2f) continue;
                }
                if (!RoomController.IsRoomValid(world.RoomController.GetRoom(outside)))
                {
                    if (!IsOpenDoor(world, key, outside)) continue;
                    float x = key.Middle(outside).x * .1f;
                    double age = TideSchedule.SecondsSinceCrest(wave, x);
                    if (wave.Active && age >= 0 && age <= TideSchedule.TailSecondsForPass(wave.Pass) &&
                        key.y * .1f - 1f < TideSchedule.SeaLevel + TideSchedule.HeightForPass(wave.Pass))
                    {
                        oldest = Math.Max(oldest, (float)age);
                        reached.Add(new TideSurgeCell(key, direction, (float)age));
                        continue;
                    }
                    // The virtual sea has no native liquid donor to render.
                    if (Math.Max(key.y, outside.y) * .1f - 1f >= TideSchedule.SeaLevelAt(wave, x)) continue;
                }
                else
                {
                    // A transfer between rooms requires a higher, draining
                    // neighbor. A dry or stationary room is never a source.
                    if (!continuous || !TryPrevious(outside, out var donor) ||
                        donor.bottom + donor.height <= key.y * .1f - 1f)
                        continue;
                    bool inView = visible.TryGetValue(outside, out int other);
                    if (inView && native[other].m11 >= donor.height - Tolerance ||
                        !IsOpenPassage(world, key, outside, requireDoor: !inView))
                        continue;
                }
                ordinary.Add(new TideSurgeCell(key, direction, 0));
            }
        }
        if (reached.Count == 0 && ordinary.Count == 0) return;
        if (!ReferenceEquals(world, surgeWorld)) ResetSurges();
        surgeWorld = world;

        // Normalize all apertures to the earliest contact in this batch.
        // Traverse in order of arrival so a later door cannot act as a shortcut.
        for (int i = 0; i < reached.Count; i++)
        {
            var inlet = reached[i];
            reached[i] = inlet with { Delay = Math.Min(oldest - inlet.Delay, 1f) };
        }
        reached.Sort(static (a, b) => a.Delay.CompareTo(b.Delay));
        if (reached.Count > 0) SpreadFromDoors(world, reached, now, Transit);
        if (ordinary.Count > 0) SpreadFromDoors(world, ordinary, now, FlowTransit);
    }

    private void SpreadFromDoors(GridController world, List<TideSurgeCell> reached, double now, float crossing)
    {
        var clock = new SurgeClock { Queued = now, Crossing = crossing };
        int seedCount = reached.Count;
        int seed = 0, next = seedCount;
        while ((seed < seedCount || next < reached.Count) && surges.Count < MaxSurges)
        {
            var candidate = seed < seedCount && (next == reached.Count || reached[seed].Delay <= reached[next].Delay)
                ? reached[seed++] : reached[next++];
            if (!rising.Remove(candidate.Grid)) continue;
            surges.Add(candidate.Grid, new Surge { Cell = candidate, Clock = clock });
            surgeKeys.Add(candidate.Grid);
            float delay = candidate.Delay + crossing;
            if (delay > 1f) continue;
            foreach (Grid3 direction in Steps)
            {
                Grid3 adjacent = candidate.Grid + direction;
                if (rising.Contains(adjacent) && IsOpenPassage(world, candidate.Grid, adjacent, requireDoor: false))
                    reached.Add(new TideSurgeCell(adjacent, direction, delay));
            }
        }
    }
}
