using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using UnityEngine;

namespace MillersTide;

internal sealed class TideRainShelter
{
    private const float RefreshInterval = 0.2f;
    private const float MetresPerGridUnit = 0.1f;
    private const float CellHalfSize = 1f;
    private const int CellStep = 20;
    private const int CacheStep = 80;
    private const int CacheHalfWidth = 280;
    private const float StreakHalfWidth = 0.025f;

    private Dictionary<Vector2Int, float> ceilings = new();
    private Dictionary<Vector2Int, float> nextCeilings = new();
    private RoomController currentRooms;
    private Vector2Int cachedCenter;
    private float lastRefresh = float.NegativeInfinity;

    internal bool Refresh(RoomController rooms, Vector3 observer, float time)
    {
        var center = new Vector2Int(
            CacheStep * Mathf.FloorToInt(observer.x / (CacheStep * MetresPerGridUnit) + 0.5f),
            CacheStep * Mathf.FloorToInt(observer.z / (CacheStep * MetresPerGridUnit) + 0.5f));
        if (ReferenceEquals(currentRooms, rooms) && center.Equals(cachedCenter) &&
            time >= lastRefresh && time - lastRefresh < RefreshInterval)
            return false;

        currentRooms = rooms;
        cachedCenter = center;
        lastRefresh = time;
        nextCeilings.Clear();
        var lookup = rooms?.RoomLookup;
        if (lookup != null)
        {
            foreach (var entry in lookup)
            {
                Grid3 grid = entry.Key;
                // Cover the local emitter footprint plus enough margin to finish existing vertical streaks.
                if (System.Math.Abs(grid.x - center.x) > CacheHalfWidth || System.Math.Abs(grid.z - center.y) > CacheHalfWidth ||
                    !RoomController.IsRoomValid(entry.Value))
                    continue;
                var column = new Vector2Int(grid.x, grid.z);
                float top = grid.y * MetresPerGridUnit + CellHalfSize;
                if (!nextCeilings.TryGetValue(column, out float known) || top > known)
                    nextCeilings[column] = top;
            }
        }

        if (SameCeilings())
            return false;

        (ceilings, nextCeilings) = (nextCeilings, ceilings);
        return true;
    }

    internal float CeilingAt(Vector3 position)
    {
        Grid3 grid = new WorldGrid(position).Value;
        float top = ColumnCeiling(grid.x, grid.z);
        int adjacentX = AdjacentColumn(grid.x, position.x);
        int adjacentZ = AdjacentColumn(grid.z, position.z);
        if (adjacentX != grid.x)
            top = Mathf.Max(top, ColumnCeiling(adjacentX, grid.z));
        if (adjacentZ != grid.z)
        {
            top = Mathf.Max(top, ColumnCeiling(grid.x, adjacentZ));
            if (adjacentX != grid.x)
                top = Mathf.Max(top, ColumnCeiling(adjacentX, adjacentZ));
        }
        return top;
    }

    private float ColumnCeiling(int x, int z) =>
        ceilings.TryGetValue(new Vector2Int(x, z), out float top) ? top : float.NegativeInfinity;

    private static int AdjacentColumn(int grid, float coordinate)
    {
        float offset = coordinate - grid * MetresPerGridUnit;
        return Mathf.Abs(offset) + StreakHalfWidth > CellHalfSize
            ? grid + (offset >= 0f ? CellStep : -CellStep)
            : grid;
    }

    internal void Reset()
    {
        currentRooms = null;
        lastRefresh = float.NegativeInfinity;
        ceilings.Clear();
        nextCeilings.Clear();
    }

    private bool SameCeilings()
    {
        if (ceilings.Count != nextCeilings.Count)
            return false;
        foreach (var entry in nextCeilings)
        {
            if (!ceilings.TryGetValue(entry.Key, out float top) || top != entry.Value)
                return false;
        }
        return true;
    }
}
