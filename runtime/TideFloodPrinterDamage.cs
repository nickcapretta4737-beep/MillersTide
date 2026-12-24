using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using UnityEngine;

namespace MillersTide;

internal static class TideFloodPrinterDamage
{
    private const float DamageFraction = 0.25f;
    private const float RepairableDamageLimit = 0.95f;
    private const int RoomCellHalfWidth = 10;

    internal static bool IsPrinter(Structure structure) =>
        structure is Autolathe or ElectronicsPrinter or HydraulicPipeBender or ToolManufactory or
            OrganicsPrinter or SecurityPrinter or RocketManufactory or TerraformingManufactory;

    // Call on the main thread with the active crest's persisted damage set.
    internal static void Apply(Structure printer, GridController world, HashSet<long> damagedIds, bool kingTide)
    {
        if (world == null || world != GridController.World || !GameManager.RunSimulation || NetworkManager.IsClient ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId || damagedIds.Count >= WaveImpact.MaximumFloodDamagedPrinters ||
            !printer || !IsPrinter(printer) || printer.IsCursor || printer.IsBeingDestroyed || printer.IsBroken ||
            printer.GridController != world || printer.Indestructable || printer.BuildStates is not { Count: > 0 } ||
            !printer.IsStructureCompleted || printer.RepairTools?.IsValid() != true ||
            printer.DamageState is not { Indestructable: false, Defend: false, MaxDamage: > 0f } damage ||
            !float.IsFinite(damage.MaxDamage))
            return;

        long id = printer.ReferenceId;
        if (id <= 0 || damagedIds.Contains(id))
            return;

        // Native damage is saved and replicated. Keep the printer in a repairable state instead of producing wreckage.
        float before = damage.Total;
        float fraction = kingTide ? DamageFraction * WaveImpact.KingTideDamageScale : DamageFraction;
        float amount = Mathf.Min(fraction * damage.MaxDamage, RepairableDamageLimit * damage.MaxDamage - before);
        if (!(amount > 0f) || !HasFloodedFootprint(printer, world) ||
            TideRollCover.Contains(printer, printer.CenterPosition))
            return;

        damage.Damage(ChangeDamageType.Increment, amount, DamageUpdateType.Brute);
        if (damage.Total > before)
            damagedIds.Add(id);
    }

    private static bool HasFloodedFootprint(Structure printer, GridController world)
    {
        Grid3[] footprint = printer.GridBounds?._gridsSmall;
        if (footprint == null)
            return false;

        // Walk the native device footprint without allocating the converted array used during registration.
        Vector3 position = printer.RegisteredPosition;
        Quaternion rotation = printer.RegisteredRotation;
        WorldGrid lastCell = WorldGrid.INVALID;
        foreach (Grid3 offset in footprint)
        {
            Grid3 deviceGrid = world.WorldToLocalGrid(rotation * offset.ToVector3() + position,
                SmallGrid.SmallGridSize, SmallGrid.SmallGridOffset);
            var floodedGrid = new WorldGrid(deviceGrid);
            Grid3 relative = deviceGrid - floodedGrid.Value;
            if (lastCell.Equals(floodedGrid) || Mathf.Abs(relative.x) >= RoomCellHalfWidth ||
                Mathf.Abs(relative.y) >= RoomCellHalfWidth || Mathf.Abs(relative.z) >= RoomCellHalfWidth)
                continue;

            SmallCell deviceCell = world.GetSmallCell(deviceGrid);
            if (deviceCell == null || (deviceCell.Device != printer && deviceCell.Other != printer))
                continue;

            lastCell = floodedGrid;
            if (!Cell.IsInCrewModule(floodedGrid, out _) && TideRoomWater.IsFlooded(world, floodedGrid))
                return true;
        }
        return false;
    }
}
