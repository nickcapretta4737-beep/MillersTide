using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Entities;
using UnityEngine;

namespace MillersTide;

internal sealed partial class WaveImpact
{
    // Main thread only. The simulation supplies the first arrival of the wave
    // in each cell, with the direction water actually entered that cell.
    internal void ApplyBreachPushes(IReadOnlyDictionary<Grid3, Grid3> newlyFlooded, long pass,
        TidePlayerWaveNetwork relay)
    {
        if (newlyFlooded == null || newlyFlooded.Count == 0 || !GameManager.RunSimulation ||
            GameManager.GameState != GameState.Running || WorldManager.IsGamePaused ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId || GridController.World == null)
            return;

        foreach (Human player in Human.AllHumans)
        {
            try
            {
                if (!player || _playersHit.Contains(player.ReferenceId) ||
                    !TideBreachPush.TryGetPlayerCells(player, out Grid3 cell, out Grid3 feet))
                    continue;

                if (!newlyFlooded.TryGetValue(cell, out Grid3 inward))
                {
                    if (feet == cell || !newlyFlooded.TryGetValue(feet, out inward))
                        continue;
                    cell = feet;
                }

                // A vertical drop or an ambiguous path has no safe horizontal push.
                int dx = Math.Sign(inward.x), dz = Math.Sign(inward.z);
                if (!TideBreachPush.IsCardinal(dx, dz))
                    continue;

                bool accepted = player.HasAuthority
                    ? TideBreachPush.ApplyLocal(player, cell, dx, dz, pass)
                    : relay?.SendBreach(player, cell, dx, dz, pass) == true;
                if (accepted)
                    _playersHit.Add(player.ReferenceId);
            }
            catch (Exception exception)
            {
                LogImpactTargetFailure(exception);
            }
        }
    }
}

internal static class TideBreachPush
{
    internal static bool IsCardinal(int dx, int dz) =>
        (dx is -1 or 1 && dz == 0) || (dz is -1 or 1 && dx == 0);

    internal static bool TryGetPlayerCells(Human player, out Grid3 center, out Grid3 feet)
    {
        center = feet = default;
        if (!player || player.ReferenceId <= 0 || player.IsDead || player.IsBeingDestroyed ||
            player.GridController != GridController.World || player.ParentSlot != null || player.Joint ||
            player.IsBeingDragged || (!player.IsLocalPlayer && player.OrganBrain?.IsOnline != true) ||
            TideArrivalProtection.Protects(player))
            return false;

        MovementController movement = player.MovementController;
        if (movement && movement.ControlMode is MovementController.Mode.Seated or
            MovementController.Mode.CryoTube or MovementController.Mode.Grab or MovementController.Mode.Ladder)
            return false;

        Vector3 position = player.CenterPosition;
        if (!float.IsFinite(position.sqrMagnitude))
            return false;
        var middle = new WorldGrid(position);
        var occupied = player.WorldGrid;
        if (Cell.IsInCrewModule(middle, out _) || Cell.IsInCrewModule(occupied, out _))
            return false;
        center = feet = middle.Value;
        // The cached grid can lag the player's body across a doorway. Only
        // count an alternate cell directly below them in the same room.
        var lower = occupied.Value;
        if (lower.x == center.x && lower.z == center.z && lower.y == center.y - 20 &&
            GridController.World?.RoomController is { } rooms &&
            ReferenceEquals(rooms.GetRoom(middle), rooms.GetRoom(occupied)))
            feet = lower;
        return true;
    }

    internal static bool ApplyLocal(Human player, Grid3 cell, int dx, int dz, long pass)
    {
        // A packet may arrive after the player has moved behind a closed door.
        if (!IsCardinal(dx, dz) || !player || !player.HasAuthority || !player.IsLocalPlayer ||
            !TryGetPlayerCells(player, out Grid3 center, out Grid3 feet) ||
            (cell != center && cell != feet))
            return false;

        // Share the owner's movement hook with the outdoor throw. A single
        // pre-physics force can be erased by the native walking motor.
        return TidePlayerWaveMotion.ApplyBreach(player, new Vector3(dx, 0f, dz), pass);
    }
}
