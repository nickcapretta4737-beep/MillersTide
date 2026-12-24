using System;
using System.Collections.Generic;
using System.Threading;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;

namespace MillersTide;

internal sealed partial class TideRoomWater
{
    // The console posts a request. Only the atmosphere worker changes the
    // water. A session reset drops the request and any late reply with it.
    private sealed class RoomClearRequest
    {
        internal readonly GridController World = GridController.World;
        internal string Report;
    }

    private RoomClearRequest roomClear;

    internal bool QueueRoomClear() =>
        Interlocked.CompareExchange(ref roomClear, new RoomClearRequest(), null) == null;

    internal void ResetRoomClear() => Interlocked.Exchange(ref roomClear, null);

    internal bool TryTakeClearReport(out string report)
    {
        var request = Volatile.Read(ref roomClear);
        report = request == null ? null : Volatile.Read(ref request.Report);
        return report != null && Interlocked.CompareExchange(ref roomClear, null, request) == request;
    }

    // Called once per authoritative mix, after all normal sources have run.
    internal void ApplyRoomClear(AtmosphericsController air, GridController world)
    {
        var request = Volatile.Read(ref roomClear);
        if (request == null || Volatile.Read(ref request.Report) != null) return;
        if (request.World != world)
        {
            Volatile.Write(ref request.Report, "Room cleanup cancelled because the world changed.");
            return;
        }

        var rooms = new HashSet<Room>();
        int cells = 0;
        try
        {
            // The submerged index misses upper floors. Use live membership at
            // every height and never create an atmosphere or enter a vehicle.
            foreach (var entry in world.RoomController.RoomLookup)
            {
                if (!RoomController.IsRoomValid(entry.Value)) continue;
                var grid = Center(entry.Key);
                var cell = air.GetAtmosphereLocal(grid, allowCrewModules: false);
                if (cell == null || cell.BeingDestroyed || cell.AtmosLifeState == AtmosLifeState.MarkedForRemoval ||
                    cell.Mode != AtmosphereHelper.AtmosphereMode.World || cell.ParentGridController != world ||
                    cell.WorldGrid != grid ||
                    !(cell.GasMixture.Water.Quantity > MoleQuantity.Zero ||
                      cell.GasMixture.PollutedWater.Quantity > MoleQuantity.Zero) ||
                    Cell.IsInCrewModule(grid, out _)) continue;

                TideSoil.ClearWater(ref cell.GasMixture);
                cell.UpdateCache();
                rooms.Add(entry.Value);
                cells++;
            }
            Volatile.Write(ref request.Report, cells == 0 ? "No loose water found in rooms." :
                $"Cleared loose water from {rooms.Count} {(rooms.Count == 1 ? "room" : "rooms")} " +
                $"({cells} {(cells == 1 ? "cell" : "cells")}).");
        }
        catch (Exception ex)
        {
            Volatile.Write(ref request.Report, $"Room cleanup stopped after clearing {cells} cells. See the log for details.");
            LogFailure(ex);
        }
    }
}
