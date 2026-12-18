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
                    !TideBreachPush.TryGetPlayerCell(player, out Grid3 cell))
                    continue;

                if (!newlyFlooded.TryGetValue(cell, out Grid3 inward))
                {
                    cell = player.WorldGrid.Value;
                    if (!newlyFlooded.TryGetValue(cell, out inward))
                        continue;
                }

                // A vertical drop or an ambiguous path has no safe horizontal push.
                int dx = Math.Sign(inward.x), dz = Math.Sign(inward.z);
                if (!TideBreachPush.IsCardinal(dx, dz))
                    continue;

                bool accepted = player.HasAuthority
                    ? TideBreachPush.ApplyLocal(player, cell, dx, dz)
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
    private const float PushSpeed = 5f;

    internal static bool IsCardinal(int dx, int dz) =>
        (dx is -1 or 1 && dz == 0) || (dz is -1 or 1 && dx == 0);

    internal static bool TryGetPlayerCell(Human player, out Grid3 center)
    {
        center = default;
        if (!player || player.ReferenceId <= 0 || player.IsDead || player.IsBeingDestroyed ||
            player.GridController != GridController.World || player.ParentSlot != null || player.Joint ||
            player.IsBeingDragged || (!player.IsLocalPlayer && player.OrganBrain?.IsOnline != true) ||
            TideArrivalProtection.Protects(player))
            return false;

        MovementController movement = player.MovementController;
        if (movement && movement.ControlMode is not (MovementController.Mode.Animation or
            MovementController.Mode.Jetpack or MovementController.Mode.JetpackGravity))
            return false;

        Vector3 position = player.CenterPosition;
        if (!float.IsFinite(position.sqrMagnitude))
            return false;
        var middle = new WorldGrid(position);
        center = middle.Value;
        return !Cell.IsInCrewModule(middle, out _) && !Cell.IsInCrewModule(player.WorldGrid, out _);
    }

    internal static bool ApplyLocal(Human player, Grid3 cell, int dx, int dz)
    {
        // A packet may arrive after the player has moved behind a closed door.
        if (!IsCardinal(dx, dz) || !player || !player.HasAuthority || !player.IsLocalPlayer ||
            player.IsForceKinematic || !TryGetPlayerCell(player, out Grid3 center) ||
            (cell != center && cell != player.WorldGrid.Value))
            return false;

        Rigidbody body = player.ActiveRigidbody;
        MovementController movement = player.MovementController;
        if (!body || body.isKinematic || !body.detectCollisions || !movement || !movement.enabled ||
            movement.controllingBody != body)
            return false;

        // One physical impulse. Preserve existing vertical and sideways velocity,
        // leave collision response and subsequent water drag to the normal motor.
        Vector3 direction = new(dx, 0f, dz);
        Vector3 velocity = body.velocity;
        float limit = player.MaxMovementSpeed;
        if (!float.IsFinite(velocity.sqrMagnitude) || !float.IsFinite(limit) || limit <= 0f)
            return false;
        float forward = Vector3.Dot(velocity, direction);
        float available = Mathf.Sqrt(Mathf.Max(0f, limit * limit - (velocity - direction * forward).sqrMagnitude));
        float delta = Math.Min(PushSpeed, Math.Min(PushSpeed, available) - forward);
        if (delta > 0f)
            body.AddForce(direction * delta, ForceMode.VelocityChange);
        return true;
    }
}
