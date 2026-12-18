using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Util;
using UnityEngine;

namespace MillersTide;

internal sealed class TideWindAirflow
{
    private readonly HashSet<Grid3> visited;
    private readonly Grid3[] pending;

    internal TideWindAirflow(int maximumVisitedCells = 192)
    {
        visited = new(maximumVisitedCells);
        pending = new Grid3[maximumVisitedCells];
    }

    // A single opening can expose a bay to the wave. Turbine generation uses directional airflow separately.
    internal bool HasOutdoorAir(GridController world, Vector3 position)
    {
        RoomController rooms = world?.RoomController;
        if (rooms == null || !world.IsWorld)
            return false;

        Grid3 start = new WorldGrid(position).Value;
        if (!CanCarryOutdoorAir(world, start, world.GetCell(start)))
            return false;
        if (!RoomController.IsRoomValid(rooms.GetRoom(start)))
            return true;

        visited.Clear();
        visited.Add(start);
        pending[0] = start;
        int pendingCount = 1;
        Span<Grid3> neighbors = stackalloc Grid3[GridController.CARDINAL_NEIGHBOUR_COUNT];
        Span<Vector3> faceVoxels = stackalloc Vector3[4];
        for (int index = 0; index < pendingCount; index++)
        {
            Grid3 from = pending[index];
            Cell fromCell = world.GetCell(from);
            int neighborCount = 0;
            world.GetNeighborCells(from, neighbors, ref neighborCount);
            for (int i = 0; i < neighborCount; i++)
            {
                Grid3 to = neighbors[i];
                if (visited.Contains(to))
                    continue;

                Grid3 face = from.Middle(to);
                Cell toCell = world.GetCell(to);
                if (fromCell?.IsOpenAir(face, allowCrewModules: false) == false ||
                    toCell?.IsOpenAir(face, allowCrewModules: false) == false ||
                    !world.IsVoxelFaceOpen(from, to, face, faceVoxels) ||
                    !CanCarryOutdoorAir(world, to, toCell))
                    continue;

                if (!RoomController.IsRoomValid(rooms.GetRoom(to)))
                    return true;
                if (pendingCount == pending.Length)
                    continue;

                visited.Add(to);
                pending[pendingCount++] = to;
            }
        }

        return false;
    }

    private static bool CanCarryOutdoorAir(GridController world, Grid3 grid, Cell cell) =>
        !Cell.IsInCrewModule(cell, out _) && world.CanContainAtmos(grid, allowCrewModules: false) &&
        AtmosphereHelper.CanContainAtmos(grid);
}
