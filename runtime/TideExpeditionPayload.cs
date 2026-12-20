using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Localization2;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using HarmonyLib;
using Objects.Rockets;
using Objects.Rockets.Scanning;
using UnityEngine;

namespace MillersTide;

// Keep the stock bay, timed Deploy action and payload item. Only the orbital
// mount payload at one of the nine chart stops gets a local destination.
internal sealed class TideExpeditionPayload : IDisposable
{
    internal const int Endurance = TideExpeditionLayout.Count;
    private const int Limit = 32;
    private const string PrefabId = "StructureLaunchMountOrbital";
    private readonly Harmony patches = new(TidePlugin.ModId + ".expeditionPayload");
    private static readonly string[] Names =
    {
        "Mann", "Edmunds", "Saturn Rings", "Cooper", "Accretion", "Gargantua Transfer",
        "Gargantua Wormhole", "Saturn Wormhole", "Endurance"
    };
    private static readonly Vector3[] Offsets =
    {
        new(180, 0, 0), new(0, 0, 180), new(-180, 0, 0), new(0, 0, -180),
        new(128, 0, 128), new(-128, 0, 128), new(-128, 0, -128), new(128, 0, -128)
    };

    internal TideExpeditionPayload()
    {
        try
        {
            var type = typeof(OrbitalLaunchMountPayload);
            patches.Patch(AccessTools.DeclaredMethod(type, nameof(OrbitalLaunchMountPayload.CanDeploy), Type.EmptyTypes),
                prefix: new HarmonyMethod(typeof(TideExpeditionPayload), nameof(Check)));
            patches.Patch(AccessTools.DeclaredMethod(type, nameof(OrbitalLaunchMountPayload.OnDeploy), Type.EmptyTypes),
                prefix: new HarmonyMethod(typeof(TideExpeditionPayload), nameof(Release)));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose() => patches.UnpatchSelf();

    internal static int Site(string world, string map, NodeType type, string id)
    {
        if (world != TidePlugin.WorldId || map != "MillerTideSpaceMap" || type != NodeType.Static) return -1;
        if (id == "MillerTideEndurance") return Endurance;
        int index = TideExpeditionLayout.Index(id);
        return index >= 0 && TideExpeditionLayout.Id(index) == id ? index : -1;
    }

    private static int Destination(OrbitalLaunchMountPayload payload, out RocketPayloadBay bay, out Rocket ship)
    {
        bay = payload.ParentSlot?.Parent as RocketPayloadBay;
        ship = bay?.RocketNetwork?.Rocket;
        var node = ship?.CurrentNode;
        return node == null ? -1 : Site(WorldManager.CurrentWorldId, SpaceMap.Current?.Data?.Id, node.NodeType, node.Id);
    }

    // Called during progress and by the UI. Expensive clearance checks belong
    // at release time. An empty crew module is fine, an occupied seat is not.
    private static RocketActionResult Eligible(OrbitalLaunchMountPayload payload, RocketPayloadBay bay, Rocket ship)
    {
        if (!bay || bay.IsBeingDestroyed || bay.IsBroken || payload.IsBeingDestroyed ||
            !ReferenceEquals(payload.ParentSlot, bay.PayloadSlot) || !ReferenceEquals(bay.Payload, payload) ||
            ship.GetPayloadBays()?.Contains(bay) != true)
            return RocketActionResult.Failure(GameStrings.DeviceNoPayload, bay);
        if (ship.BeingDestroyed || ship.CurrentNode.BeingDestroyed || !ship.CurrentNode.IsCharted ||
            ship.RocketState != RocketState.InSpace || ship.Progress != 0f || ship.Velocity != 0f ||
            ship.TargetNode != null || ship.CurrentTransit != null)
            return RocketActionResult.Failure(GameStrings.RocketDeployFailNotInLowOrbit, payload);
        if (ship.IsManned) return RocketActionResult.Failure(GameStrings.RocketCrewModuleMannedTravel);
        return RocketActionResult.Success;
    }

    private static bool Check(OrbitalLaunchMountPayload __instance, ref RocketActionResult __result)
    {
        if (Destination(__instance, out var bay, out var ship) < 0) return true;
        __result = Eligible(__instance, bay, ship);
        return false;
    }

    private static bool Release(OrbitalLaunchMountPayload __instance)
    {
        int site = Destination(__instance, out var bay, out var ship);
        if (site < 0) return true;
        // A failed expedition release must never fall back to random low orbit.
        if (!GameManager.RunSimulation || NetworkManager.IsClient || GameManager.GameState != GameState.Running ||
            GridController.World?.RoomController == null || !Eligible(__instance, bay, ship) ||
            !bay.OnOff || !bay.Powered || !bay.IsOpen || !(bay.DeployProgress >= 1f) ||
            ship.RocketMode != RocketMode.Deploy || ship.CurrentAction is not RocketDeploy action ||
            action.SpaceMapNode != ship.CurrentNode) return false;

        LaunchMount pad = null;
        try
        {
            var map = SpaceMap.Current;
            if (map.BeingDestroyed || map.EntryNode == null || map.LowOrbitHubNode is not { BeingDestroyed: false } ||
                map.EntryNode.DynamicNodeCount() >= Limit || map.LowOrbitHubNode.DynamicNodeCount() >= Limit ||
                !TryPosition(site, out Vector3 point))
            {
                ship.Report(RocketActionResult.Failure(GameStrings.RocketDeployFailNoFreePosition, __instance));
                return false;
            }
            var prefab = Prefab.Find<LaunchMount>(PrefabId);
            if (!prefab || !prefab.IsOrbital || prefab.BuildStates is not { Count: >= 2 })
                throw new InvalidOperationException("Missing orbital mount prefab.");
            // OnAssignedReference registers a real, saved low-orbit pad. Do
            // not manufacture a second chart node or alter the drone route.
            pad = Thing.Create<LaunchMount>(prefab.PrefabHash, point, Quaternion.identity, 0L);
            if (!pad || pad.ReferenceId <= 0 || !pad.IsOrbital || pad.IsBroken || pad.IsBeingDestroyed ||
                pad.SpaceMapNode is not { IsCharted: true, BeingDestroyed: false, NodeType: NodeType.LowOrbitLaunchPad } node ||
                !ReferenceEquals(node.Owner, pad) || node.ParentConnection?.Parent != map.LowOrbitHubNode ||
                !map.Nodes.Contains(node) || (pad.RocketTransformPosition - point - Vector3.up * 2f).sqrMagnitude > .01f)
                throw new InvalidOperationException("The delivered mount did not register its landing node.");

            // A purchased payload must be a valid Survival destination before
            // anyone can reach it. Only the first lunar starter needs welding.
            int final = pad.BuildStates.Count - 1;
            if (pad.CurrentBuildStateIndex != final) pad.UpdateBuildStateAndVisualizer(final, 0);
            if (pad.CurrentBuildStateIndex != final || !pad.IsStructureCompleted)
                throw new InvalidOperationException("The delivered mount is incomplete.");
            pad.RenameThing(Names[site] + " • Orbital Mount");
            // Native destruction sets BeingDestroyed immediately, before the
            // deferred removal of the slot occupant and its network update.
            OnServer.Destroy(__instance);
            if (__instance && !__instance.IsBeingDestroyed)
                throw new InvalidOperationException("Could not consume the orbital mount payload.");
        }
        catch (Exception error)
        {
            if (pad && !pad.IsBeingDestroyed && __instance && !__instance.IsBeingDestroyed)
                OnServer.Destroy(pad);
            Debug.LogWarning($"Miller's Tide could not deliver the {Names[site]} orbital mount. {error}");
        }
        return false;
    }

    internal static Vector3 Origin(int site) => site == Endurance ? new Vector3(-43, 2001, 1) :
        TideExpeditionLayout.Landmark(site) - Vector3.up * 16f;

    internal static int Candidates => Offsets.Length;
    internal static Vector3 Candidate(int site, int attempt) => Origin(site) + Offsets[attempt];

    // Native mount separation ignores height, even across the two altitude bands.
    internal static bool Separated(Vector3 point, Vector3 mount)
    {
        float x = point.x - mount.x, z = point.z - mount.z;
        return x * x + z * z >= 250f * 250f;
    }

    internal static bool Corridor(int site, Vector3 point, out Bounds column)
    {
        // Reserve the native 200 m wide approach, including the physical
        // climb and tall hulls above Endurance. In the upper regions reserve
        // 200 m below the pad, clear of the lunar transfer sphere at Y3012.
        float bottom = site == Endurance ? 1500f : TideExpeditionLayout.Height - 200f;
        float top = site == Endurance ? 3131f : TideLunarFlight.Ceiling;
        column = new Bounds(new Vector3(point.x, (bottom + top) * .5f, point.z), new Vector3(200, top - bottom, 200));
        if (Math.Abs(point.x) > 1798 || Math.Abs(point.z) > 1798 ||
            (site != Endurance && TideExpeditionLayout.At(point) != site)) return false;
        bool clear = true;
        TideOrbitalClearance.CheckCandidate(point, column, ref clear);
        return clear;
    }

    private static bool TryPosition(int site, out Vector3 point)
    {
        point = default;
        int total = 0;
        var mounts = new List<Vector3>();
        foreach (var node in SpaceMapNode.AllSpaceMapNodes)
        {
            if (node.Owner is not LaunchMount pad || !pad || pad.IsBeingDestroyed) continue;
            if (++total >= Limit) return false;
            if (pad.IsOrbital) mounts.Add(pad.Position);
        }

        // Saved objects and distant ships may have no live colliders. Gather
        // their bounds once per release, never during routine bay progress.
        Vector3 origin = Origin(site);
        var occupied = new List<Bounds>();
        foreach (Thing thing in OcclusionManager.AllThings.Active())
        {
            if (!thing || thing.IsCursor || thing.IsBeingDestroyed || thing is DynamicThing { ParentSlot: not null }) continue;
            Vector3 center = thing.CenterPosition;
            if (Math.Abs(center.x - origin.x) > 350 || Math.Abs(center.z - origin.z) > 350) continue;
            occupied.Add(new Bounds(center, Vector3.one * Mathf.Max(1.2f, thing.Bounds.size.magnitude)));
        }
        foreach (var other in Rocket.AllRockets)
            if (other != null && !other.BeingDestroyed && other.RocketParentTransform)
                occupied.Add(TideRocketBerthService.Volume(other.RocketParentTransform.position));

        for (int i = 0; i < Candidates; ++i)
        {
            Vector3 p = Candidate(site, i);
            if (WorldManager.HasGravityAtHeight(p.y) || !Corridor(site, p, out var column) ||
                mounts.Exists(m => !Separated(p, m)) || occupied.Exists(b => b.Intersects(column)) ||
                Physics.CheckBox(column.center, column.extents, Quaternion.identity, Physics.AllLayers,
                    QueryTriggerInteraction.Ignore)) continue;
            point = p;
            return true;
        }
        return false;
    }
}
