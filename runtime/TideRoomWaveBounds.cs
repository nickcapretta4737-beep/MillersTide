using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using UnityEngine;

namespace MillersTide;

internal sealed class TideRoomWaveBounds
{
    private const float CellPadding = 2.1f;
    private const float MaximumCacheAge = 0.20f;
    private const int NearbyMetres = 96;

    private readonly List<Bounds> volumes = new();
    private readonly List<Grid3> scanned = new();
    private readonly List<(int x, int y, int z)> ordered = new();
    private readonly HashSet<(int x, int y, int z)> remaining = new();
    internal IReadOnlyList<Bounds> Volumes => volumes;

    private Room cachedRoom;
    private List<WorldGrid> cachedGrids;
    private Bounds cachedBounds;
    private Grid3 cachedCell;
    private int cachedCount;
    private float lastScan;

    internal Bounds At(Room room, Vector3 observer, float now)
    {
        Grid3 occupied = new WorldGrid(observer).Value;
        Vector3 center = occupied.ToVector3();
        List<WorldGrid> grids = room.Grids;
        int count = grids?.Count ?? 0;
        bool sameRoom = ReferenceEquals(room, cachedRoom);
        if (sameRoom && ReferenceEquals(grids, cachedGrids) && count == cachedCount &&
            now >= lastScan && now - lastScan < MaximumCacheAge && (occupied == cachedCell || Contains(center)))
        {
            cachedCell = occupied;
            return cachedBounds;
        }

        // Treat connected compartments as one dry space, including rooms
        // seen through interior glass. Preserve gaps such as open courtyards.
        // The two sources overlap. Compare their exact sequence in a flat
        // buffer before rebuilding and hashing thousands of duplicate cells.
        // Even a same-count move or lookup reorder triggers revalidation.
        int index = 0;
        bool unchanged = true;
        bool foundObserver = false;
        bool retry = false;
        try
        {
            for (int i = 0; i < count; i++)
            {
                Grid3 cell = grids[i].Value;
                if (!foundObserver && cell == occupied) foundObserver = true;
                Observe(cell);
            }
        }
        catch (ArgumentOutOfRangeException)
        {
            // Fall back to the concurrent lookup during a topology change.
            retry = true;
        }

        // Keep a fallback during room edits, but avoid making a walk across
        // unchanged cells look like a topology change on every rescan.
        if (!foundObserver) Observe(occupied);
        var lookup = RoomController.World?.RoomLookup;
        if (lookup != null)
        {
            foreach (var entry in lookup)
            {
                Grid3 cell = entry.Key;
                if ((ReferenceEquals(entry.Value, room) ||
                    (Math.Abs(cell.x - occupied.x) <= NearbyMetres * 10 &&
                     Math.Abs(cell.y - occupied.y) <= NearbyMetres * 10 &&
                     Math.Abs(cell.z - occupied.z) <= NearbyMetres * 10)) && RoomController.IsRoomValid(entry.Value))
                    Observe(cell);
            }
        }

        if (index < scanned.Count)
        {
            scanned.RemoveRange(index, scanned.Count - index);
            unchanged = false;
        }
        cachedCell = occupied;
        cachedRoom = retry ? null : room;
        cachedGrids = grids;
        cachedCount = count;
        lastScan = now;
        if (unchanged) return cachedBounds;

        remaining.Clear();
        foreach (Grid3 grid in scanned)
            remaining.Add((grid.x / 10, grid.y / 10, grid.z / 10));
        // Revalidate membership even if the room count is unchanged. An
        // unaltered set has the same clipping boxes regardless of scan order.
        if (SameCells()) return cachedBounds;
        var bounds = new Bounds(center, Vector3.zero);
        volumes.Clear();
        ordered.Clear();
        foreach (var cell in remaining) ordered.Add(cell);
        ordered.Sort();
        foreach (var cell in ordered)
        {
            if (!remaining.Contains(cell)) continue;
            // Merge full 2 m cells into rectangular runs. A large rectangular
            // base still needs just one clipping box, regardless of wall count.
            var (x, y, z) = cell;
            int right = x, back = z, top = y;
            while (remaining.Contains((right + 2, y, z))) right += 2;
            while (FullRow(x, right, y, back + 2)) back += 2;
            while (FullLayer(x, right, top + 2, z, back)) top += 2;
            for (int j = y; j <= top; j += 2)
            for (int k = z; k <= back; k += 2)
            for (int i = x; i <= right; i += 2)
                remaining.Remove((i, j, k));

            var box = new Bounds(new Vector3(x, y, z), Vector3.zero);
            box.Encapsulate(new Vector3(right, top, back));
            box.Expand(CellPadding);
            volumes.Add(box);
            bounds.Encapsulate(box.min);
            bounds.Encapsulate(box.max);
        }
        cachedBounds = bounds;
        return bounds;

        void Observe(Grid3 cell)
        {
            if (index == scanned.Count)
            {
                scanned.Add(cell);
                unchanged = false;
            }
            else if (scanned[index] != cell)
            {
                scanned[index] = cell;
                unchanged = false;
            }
            index++;
        }
    }

    private bool SameCells()
    {
        if (remaining.Count != ordered.Count) return false;
        foreach (var cell in ordered)
            if (!remaining.Contains(cell)) return false;
        return true;
    }

    private bool FullRow(int left, int right, int y, int z)
    {
        for (int x = left; x <= right; x += 2)
            if (!remaining.Contains((x, y, z))) return false;
        return true;
    }

    private bool FullLayer(int left, int right, int y, int front, int back)
    {
        for (int z = front; z <= back; z += 2)
            if (!FullRow(left, right, y, z)) return false;
        return true;
    }

    private bool Contains(Vector3 point)
    {
        foreach (Bounds box in volumes)
            if (box.Contains(point)) return true;
        return false;
    }

    internal void Reset()
    {
        cachedRoom = null;
        cachedGrids = null;
        scanned.Clear();
        volumes.Clear();
        ordered.Clear();
        remaining.Clear();
    }
}
