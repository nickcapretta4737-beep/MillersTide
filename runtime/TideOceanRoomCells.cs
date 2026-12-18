using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using UnityEngine;

namespace MillersTide;

internal sealed class TideOceanRoomCells
{
    private const float RefreshInterval = 0.25f;
    private const float WaterSurfaceInset = 0.01f;
    private const int GridUnitsPerMetre = 10;

    private List<Vector2Int> cells = new();
    private List<Vector2Int> nextCells = new();
    private List<Vector2Int> cellsAbove = new();
    private List<Vector2Int> nextCellsAbove = new();
    private List<Vector2Int> cellsBelow = new();
    private List<Vector2Int> nextCellsBelow = new();
    private readonly List<Vector2Int> previous = new();
    private readonly List<Vector2Int> previousAbove = new();
    private readonly List<Vector2Int> previousBelow = new();
    private RoomController currentRooms;
    private int currentLayer = int.MinValue;
    private int currentUpperLayer = int.MinValue;
    private int currentLowerLayer = int.MinValue;
    private float lastRefreshTime = float.NegativeInfinity;
    private int revision;

    // Read the cells on the render thread before refreshing again. X and Y are world X and Z in metres.
    internal IReadOnlyList<Vector2Int> Cells => cells;
    internal IReadOnlyList<Vector2Int> CellsAbove => cellsAbove;
    internal IReadOnlyList<Vector2Int> CellsBelow => cellsBelow;

    internal int Refresh(RoomController rooms, float seaLevel, float unscaledTime, float crestHeight = 0f)
    {
        // At an exact cell boundary the water occupies the lower cell, not the room that starts above it.
        int layer = new WorldGrid(new Vector3(0f, seaLevel - WaterSurfaceInset, 0f)).Value.y;
        int upperLayer = crestHeight > 0f ? new WorldGrid(new Vector3(0f, seaLevel + crestHeight, 0f)).Value.y : layer;
        // During tidal withdrawal the mean surface can sit just above a roof.
        // The trough then reaches a lower cell than either the datum or crest.
        int lowerLayer = crestHeight > 0f ? new WorldGrid(new Vector3(0f, seaLevel - crestHeight, 0f)).Value.y : layer;
        if (ReferenceEquals(currentRooms, rooms) && currentLayer == layer && currentUpperLayer == upperLayer &&
            currentLowerLayer == lowerLayer && unscaledTime >= lastRefreshTime && unscaledTime - lastRefreshTime < RefreshInterval)
            return revision;

        currentRooms = rooms;
        currentLayer = layer;
        currentUpperLayer = upperLayer;
        currentLowerLayer = lowerLayer;
        lastRefreshTime = unscaledTime;
        nextCells.Clear();
        nextCellsAbove.Clear();
        nextCellsBelow.Clear();

        // RoomLookup is concurrent. Native room lists and their cell lists can change during topology updates.
        var lookup = rooms?.RoomLookup;
        if (lookup != null)
        {
            foreach (var entry in lookup)
            {
                Grid3 position = entry.Key;
                if ((position.y != layer && position.y != upperLayer && position.y != lowerLayer) ||
                    !RoomController.IsRoomValid(entry.Value))
                    continue;

                var column = new Vector2Int(position.x / GridUnitsPerMetre, position.z / GridUnitsPerMetre);
                if (position.y == layer)
                    nextCells.Add(column);
                else if (position.y == upperLayer)
                    nextCellsAbove.Add(column);
                else
                    nextCellsBelow.Add(column);
            }
        }
        // Concurrent lookup order is usually stable. Compare the unsorted
        // columns exactly before paying for a sort on every quarter-second scan.
        if (SameCells(previous, nextCells) && SameCells(previousAbove, nextCellsAbove) &&
            SameCells(previousBelow, nextCellsBelow))
            return revision;
        previous.Clear();
        previous.AddRange(nextCells);
        previousAbove.Clear();
        previousAbove.AddRange(nextCellsAbove);
        previousBelow.Clear();
        previousBelow.AddRange(nextCellsBelow);
        nextCells.Sort(CompareColumns);
        nextCellsAbove.Sort(CompareColumns);
        nextCellsBelow.Sort(CompareColumns);
        if (SameCells(cells, nextCells) && SameCells(cellsAbove, nextCellsAbove) && SameCells(cellsBelow, nextCellsBelow))
            return revision;

        (cells, nextCells) = (nextCells, cells);
        (cellsAbove, nextCellsAbove) = (nextCellsAbove, cellsAbove);
        (cellsBelow, nextCellsBelow) = (nextCellsBelow, cellsBelow);
        return ++revision;
    }

    private static int CompareColumns(Vector2Int a, Vector2Int b) => a.y != b.y ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x);

    private static bool SameCells(List<Vector2Int> oldCells, List<Vector2Int> newCells)
    {
        if (oldCells.Count != newCells.Count)
            return false;
        for (int i = 0; i < oldCells.Count; i++)
        {
            if (!oldCells[i].Equals(newCells[i]))
                return false;
        }
        return true;
    }
}
