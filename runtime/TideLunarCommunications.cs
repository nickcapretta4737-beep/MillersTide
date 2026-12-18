using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;
using UnityEngine;

namespace MillersTide;

internal sealed class TideLunarCommunications : IDisposable
{
    private readonly Harmony patches = new(TidePlugin.ModId + ".lunarCommunications");

    internal TideLunarCommunications()
    {
        try
        {
            var sync = new HarmonyMethod(typeof(TideLunarCommunications), nameof(SyncPair));
            foreach (string name in new[] { nameof(RocketDataDownLink.AddReceiver), nameof(RocketDataDownLink.RemoveReceiver) })
                patches.Patch(AccessTools.DeclaredMethod(typeof(RocketDataDownLink), name,
                    new[] { typeof(IReceiveDataNetworkDevices) }), postfix: sync);
            if (!GameManager.IsBatchMode && !Application.isBatchMode)
                patches.Patch(AccessTools.DeclaredMethod(typeof(Tracker), nameof(Tracker.OnScreenUpdate)),
                    postfix: new HarmonyMethod(typeof(TideLunarCommunications), nameof(GuideToTransfer)));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // The native data and logic links already span the entire save. Low Orbit
    // writes live receivers in BuildUpdate, but SerializeOnJoin reads only its
    // load-time IDs. Keep that cache current without clearing unresolved IDs.
    private static void SyncPair(RocketDataDownLink __instance, IReceiveDataNetworkDevices __0,
        List<long> ____connectedDeviceIds)
    {
        if (!GameManager.RunSimulation || WorldManager.CurrentWorldId != TidePlugin.WorldId ||
            __0 == null || ____connectedDeviceIds == null || __0.ReferenceId == 0) return;

        long id = __0.ReferenceId;
        if (__instance.ConnectedDataNetReceivers.Contains(__0))
        {
            if (!____connectedDeviceIds.Contains(id)) ____connectedDeviceIds.Add(id);
        }
        else ____connectedDeviceIds.Remove(id);
    }

    // Only the local pilot's handheld arrow needs a waypoint. The beacon,
    // logic coordinates and the rocket navigation computer keep their real positions.
    private static void GuideToTransfer(Tracker __instance)
    {
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId || GameManager.GameState != GameState.Running || GridController.World == null ||
            !__instance.Arrow || !__instance.DistanceText) return;
        Thing target = __instance.CurrentlyTracked;
        if (!target || target is not (FixedBeacon or Beacon) || target.RootParent != target ||
            target.IsBeingDestroyed || (target.HasPowerState && !target.Powered) || Cell.IsInCrewModule(target.Cell, out _)) return;

        var pilot = TideLunarMotion.LocalRoot();
        if (!pilot || !pilot.ThingTransform || __instance.RootParent != pilot) return;
        var origin = pilot.Position;
        if (!float.IsFinite(origin.sqrMagnitude) || !float.IsFinite(target.Position.sqrMagnitude)) return;
        bool leaving = TideLunarRoute.Inside(origin);
        if (leaving == TideLunarRoute.Inside(target.Position) || !TideLunarMotion.CanPilot(pilot) ||
            !TideAsteroidTerrain.LunarTerrainLoaded()) return;
        if (leaving)
        {
            __instance.DistanceText.text = $"Climb {Mathf.CeilToInt(TideLunarRoute.ExitY - origin.y)} m";
            __instance.Arrow.transform.localRotation = Quaternion.identity;
            return;
        }

        Vector3 delta = TideLunarProjection.OrbitalCenter - origin;
        Vector3 forward = pilot is Entity entity ? entity.EntityForward : pilot.ThingTransform.forward;
        float bearing = Mathf.Atan2(delta.z, delta.x) - Mathf.Atan2(forward.z, forward.x);
        __instance.Arrow.transform.localRotation = Quaternion.AngleAxis(bearing * Mathf.Rad2Deg, Vector3.forward);
        __instance.DistanceText.text = $"Moon {Mathf.CeilToInt(TideLunarRoute.Remaining(origin))} m";
    }

    public void Dispose() => patches.UnpatchSelf();
}
