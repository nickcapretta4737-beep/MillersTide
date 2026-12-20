using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using HarmonyLib;
using Objects.Rockets;
using UnityEngine;

namespace MillersTide;

internal sealed class TideRocketBerthService : IDisposable
{
    private readonly Harmony patches = new(TidePlugin.ModId + ".rocketBerths");
    private readonly List<Bounds> obstacles = new();
    private float checkAt;

    internal TideRocketBerthService()
    {
        try
        {
            patches.Patch(AccessTools.DeclaredMethod(typeof(Rocket), "MoveToTarget", Type.EmptyTypes),
                prefix: new HarmonyMethod(typeof(TideRocketBerthService), nameof(SyncBerth)));
            patches.Patch(AccessTools.DeclaredPropertySetter(typeof(Rocket), nameof(Rocket.RocketState)),
                prefix: new HarmonyMethod(typeof(TideRocketBerthService), nameof(BeforeLanding)));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void Tick()
    {
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId || GameManager.GameState != GameState.Running ||
            WorldManager.IsGamePaused || !GameManager.RunSimulation || NetworkManager.IsClient ||
            GridController.World?.RoomController == null || Time.unscaledTime < checkAt) return;
        checkAt = Time.unscaledTime + .5f;
        for (int i = Rocket.AllRockets.Count - 1; i >= 0; --i)
        {
            var ship = Rocket.AllRockets[i];
            if (!TideRocketEva.Stopped(ship)) continue;
            string id = ship.CurrentNode.Id;
            if (TideRocketEvaBerths.Matches(id, ship.TargetPosition))
            {
                // Preserve an occupied berth on reload and while the crew is outside.
                SyncBerth(ship);
                continue;
            }
            if (WorldManager.IsCreative()) TryPark(ship, TideRocketEvaBerths.Center(id));
        }
    }

    // Distant bases may not have loaded colliders. Scan once per arrival,
    // then reuse the nearby bounds across all candidate positions.
    private void CollectObstacles(Vector3 center)
    {
        obstacles.Clear();
        const float reach = TideRocketEvaBerths.Reach + 64;
        foreach (Thing thing in OcclusionManager.AllThings.Active())
        {
            if (!thing || thing.IsCursor || thing.IsBeingDestroyed) continue;
            Vector3 d = thing.Position - center;
            if (Math.Abs(d.x) > reach || Math.Abs(d.z) > reach || d.y < -64 || d.y > 160) continue;
            obstacles.Add(new Bounds(thing.CenterPosition, Vector3.one * Mathf.Max(1.2f, thing.Bounds.size.magnitude)));
        }
    }

    internal static Bounds Volume(Vector3 point) =>
        new(point + Vector3.up * 42, new Vector3(30, 112, 30));

    private bool Occupied(Rocket ship, Bounds volume)
    {
        // A simultaneous arrival might not yet have colliders or replicated parts.
        foreach (var other in Rocket.AllRockets)
            if (other != null && other != ship && !other.BeingDestroyed && other.RocketParentTransform &&
                volume.Intersects(Volume(other.RocketParentTransform.position))) return true;
        foreach (Bounds obstacle in obstacles)
            if (volume.Intersects(obstacle)) return true;
        return Physics.CheckBox(volume.center, volume.extents, Quaternion.identity,
            Physics.AllLayers, QueryTriggerInteraction.Ignore);
    }

    // Keep the native off-map rack allocated. Stationeers restores its position
    // at the start of the next leg and replicates TargetPosition to each client.
    private void TryPark(Rocket ship, Vector3 center)
    {
        if (WorldManager.HasGravityAtHeight(center.y)) return;
        var playable = TideLunarFlight.PlayerBounds(Rocket.LowOrbitPlayableBounds);
        CollectObstacles(center);
        for (int i = 0; i < TideRocketEvaBerths.Count; ++i)
        {
            Vector3 point = center + TideRocketEvaBerths.Offset(i);
            Bounds volume = Volume(point);
            if (!TideRocketEvaBerths.ClearSpace(point) ||
                !playable.Contains(volume.min) || !playable.Contains(volume.max) ||
                Occupied(ship, volume)) continue;
            ship.TargetPosition = point;
            SyncBerth(ship);
            return;
        }
    }

    private static bool CanMove(Rocket ship) =>
        ship.RocketState == RocketState.InSpace && !ship.BeingDestroyed &&
        WorldManager.CurrentWorldId == TidePlugin.WorldId && GameManager.GameState == GameState.Running &&
        ship.RocketParentTransform && ship.RocketParkSlot != null && ship.RocketNetwork != null;

    // A client can receive an approach target and the Landing state in the
    // same packet before MoveToTarget sees the intervening rack position.
    // Vacate the berth before native landing moves the hull. Keep that packet's
    // approach target intact so the client follows the server's descent.
    private static void BeforeLanding(Rocket __instance, RocketState __0)
    {
        if (__0 == RocketState.Landing && CanMove(__instance))
            TransferGrid(__instance, __instance.RocketParkSlot.GetWorldPosition());
    }

    private static void SyncBerth(Rocket __instance)
    {
        if (CanMove(__instance)) TransferGrid(__instance, __instance.TargetPosition);
    }

    // The native rack and the active berth both own real grid cells. The
    // transform must still be at the registered position when removing them.
    private static void TransferGrid(Rocket ship, Vector3 next)
    {
        Vector3 old = ship.LastParentedPosition;
        if ((old - next).sqrMagnitude < .01f ||
            !(TideRocketEvaBerths.IsBerth(old) || TideRocketEvaBerths.IsBerth(next))) return;
        var network = ship.RocketNetwork;
        // SetParkSlot can snap the parent ahead of its registered small cells.
        ship.RocketParentTransform.position = old;
        network.DetatchAll();
        try
        {
            ship.RocketParentTransform.position = next;
            ship.LastParentedPosition = next;
        }
        finally
        {
            network.AttachAll();
            network.RebuildAllGridState();
        }
        // Native UpdateStructurePositions also reconnects cabin vents and
        // pipes via Cell.IsInCrewModule, which needs the new cells registered.
        network.UpdateStructurePositions();
    }

    internal void ResetSession()
    {
        checkAt = 0;
        obstacles.Clear();
    }

    public void Dispose()
    {
        patches.UnpatchSelf();
        ResetSession();
    }
}
