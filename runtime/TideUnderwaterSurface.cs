using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Entities;
using UnityEngine;

namespace MillersTide;

internal static class TideUnderwaterSurface
{
    private const float FirstPersonBodyDistanceSquared = 4f;
    private const int MaximumUpperLiquidCells = 4;
    private const float FullCellTolerance = 0.005f;

    // A first-person eye can cross the grid boundary at a wall or ceiling.
    // Use the same occupied cell for the wave cutout and the water sample.
    internal static Room ViewRoom(Vector3 eye, RoomController rooms, out Vector3 occupied)
    {
        occupied = eye;
        if (rooms == null || !float.IsFinite(eye.sqrMagnitude))
            return null;
        Room room = rooms.GetRoom(eye);
        if (RoomController.IsRoomValid(room))
            return room;

        Human player = Human.LocalHuman;
        if (!player || CameraController.IsThirdPerson || player.GridController != GridController.World)
            return null;
        Vector3 body = player.CenterPosition;
        float distanceSquared = (body - eye).sqrMagnitude;
        if (!float.IsFinite(distanceSquared) || distanceSquared > FirstPersonBodyDistanceSquared)
            return null;

        var grid = player.WorldGrid;
        room = rooms.GetRoom(grid);
        if (RoomController.IsRoomValid(room))
        {
            occupied = grid.Value.ToVector3();
            return room;
        }
        room = rooms.GetRoom(body);
        if (!RoomController.IsRoomValid(room))
            room = player.Room;
        if (!RoomController.IsRoomValid(room))
            return null;
        occupied = body;
        return room;
    }

    internal static float DepthAt(Vector3 cameraPosition, Room room, bool cabinClosed, TideVisuals visuals,
        out float waveDepth)
    {
        waveDepth = 0f;
        if (cabinClosed || GridController.World == null || !float.IsFinite(cameraPosition.sqrMagnitude))
            return 0f;

        if (Cell.IsInCrewModule(new WorldGrid(cameraPosition), out var cabin) && !cabin.IsOpen)
            return 0f;

        var rooms = RoomController.World;
        Room viewRoom = ViewRoom(cameraPosition, rooms, out Vector3 occupied);
        if (viewRoom == null && RoomController.IsRoomValid(room))
            viewRoom = room;
        var grid = new WorldGrid(occupied);
        float localDepth = LocalLiquidDepth(grid.Value, cameraPosition.y, rooms, viewRoom);
        if (viewRoom != null || rooms == null || cameraPosition.y >= TideSchedule.SeaLevel +
            (visuals?.WaveVisible == true ? TideSchedule.MaximumCrestHeight : TideSurfProfile.MaximumCrest))
            return localDepth;

        float sea = TideSchedule.SeaLevelAt(cameraPosition.x);
        float seaDepth = sea + (visuals?.SurfaceHeightAt(cameraPosition) ?? 0f) - cameraPosition.y;
        waveDepth = visuals?.WaveDepthAt(cameraPosition) ?? 0f;
        float depth = Mathf.Max(waveDepth, localDepth);
        return seaDepth > depth && TideOpenOcean.HasSurface(GridController.World, grid, sea) ? seaDepth : depth;
    }

    private static float LocalLiquidDepth(Grid3 cell, float cameraHeight, RoomController rooms, Room room)
    {
        var atmospheres = AtmosphericsController.World;
        float surface = TideWaterMotion.LiquidSurface(atmospheres, cell);
        if (surface <= cameraHeight)
            return 0f;

        float cellTop = cell.ToVector3().y + 1f;
        for (int layer = 0; layer < MaximumUpperLiquidCells && surface >= cellTop - FullCellTolerance; layer++)
        {
            cell += Grid3.Up;
            // A pool on the far side of a ceiling cannot deepen this room's flood.
            if (rooms != null && !ReferenceEquals(rooms.GetRoom(cell.ToVector3()), room))
                break;
            float upperSurface = TideWaterMotion.LiquidSurface(atmospheres, cell);
            if (upperSurface <= cellTop)
                break;

            surface = upperSurface;
            cellTop += 2f;
        }
        return surface - cameraHeight;
    }
}
