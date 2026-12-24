using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.UI;
using HarmonyLib;
using Objects.Rockets;
using Objects.Rockets.UI;
using UI.Tooltips;
using UnityEngine;

namespace MillersTide;

internal sealed partial class TideMannedRoutes
{
    private static float nextReport;

    private void InstallTargetChecks()
    {
        // Keep these optional UI hooks separate from the crew safety rules.
        try
        {
            patches.Patch(AccessTools.DeclaredMethod(typeof(SetRocketTargetDestinationMessage),
                    nameof(SetRocketTargetDestinationMessage.Process), new[] { typeof(long) }),
                prefix: new HarmonyMethod(typeof(TideMannedRoutes), nameof(ReceiveTarget)));
            if (Application.isBatchMode || GameManager.IsBatchMode) return;
            patches.Patch(AccessTools.DeclaredMethod(typeof(MapView), nameof(MapView.SetTargetDestination),
                    new[] { typeof(SpaceMapNode) }),
                prefix: new HarmonyMethod(typeof(TideMannedRoutes), nameof(SelectTarget)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(MapLocation), "Update", Type.EmptyTypes),
                postfix: new HarmonyMethod(typeof(TideMannedRoutes), nameof(HoverMount)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(SelectedDestinationPanel), "Update", Type.EmptyTypes),
                postfix: new HarmonyMethod(typeof(TideMannedRoutes), nameof(HoverTarget)));
            var guard = new HarmonyMethod(typeof(TideMannedRoutes), nameof(GuardIconRead));
            patches.Patch(AccessTools.DeclaredMethod(typeof(MapView), "InitializeRocketIcons"), transpiler: guard);
            patches.Patch(AccessTools.DeclaredMethod(typeof(MapView), "RocketIsConnected"), transpiler: guard);
        }
        catch (Exception error)
        {
            Debug.LogWarning($"Miller's Tide rocket chart checks unavailable. {error.Message}");
        }
    }

    private static bool OnChart => WorldManager.CurrentWorldId == TidePlugin.WorldId &&
        SpaceMap.Current?.Data?.Id == SpaceMapId;

    // ConnectedRocketInfo.Create resolves avionics with Thing.Find, which can
    // return null. Skip only that icon and keep the exact server list indices.
    private static bool CanShowIcon(RocketAvionicsDevice device) =>
        (!OnChart || device && !device.IsBeingDestroyed) && device.GetIsOperable();

    private static Rocket LinkedRocket(RocketAvionicsDevice device) =>
        OnChart && (!device || device.IsBeingDestroyed) ? null : device.Rocket;

    internal static IEnumerable<CodeInstruction> GuardIconRead(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        bool icons = original.Name == "InitializeRocketIcons";
        var read = AccessTools.DeclaredMethod(typeof(RocketAvionicsDevice),
            icons ? nameof(RocketAvionicsDevice.GetIsOperable) : "get_Rocket", Type.EmptyTypes);
        var safe = AccessTools.DeclaredMethod(typeof(TideMannedRoutes), icons ? nameof(CanShowIcon) : nameof(LinkedRocket));
        var body = new List<CodeInstruction>(instructions);
        bool Match(CodeInstruction i) => i.opcode == OpCodes.Callvirt && Equals(i.operand, read);
        int index = body.FindIndex(Match);
        if (read == null || safe == null || index < 0 || body.FindLastIndex(Match) != index)
            throw new InvalidOperationException($"Unexpected rocket map icon lookup in {original.Name}.");
        body[index].opcode = OpCodes.Call;
        body[index].operand = safe;
        return body;
    }

    // A stale nonzero node ID must never be interpreted as "clear destination".
    internal static bool CurrentTarget(SpaceMap map, SpaceMapNode node, long id) =>
        map is { BeingDestroyed: false, Nodes: not null } &&
        (id == 0 ? node == null : id > 0 && node is { BeingDestroyed: false, IsCharted: true } &&
            node.ReferenceId == id && map.Nodes.Contains(node) &&
            ReferenceEquals(Referencable.Find<SpaceMapNode>(id), node));

    private static bool CurrentDevice(RocketAvionicsDevice device) =>
        device && !device.IsBeingDestroyed && device.ReferenceId > 0 &&
        ReferenceEquals(Referencable.Find<RocketAvionicsDevice>(device.ReferenceId), device);

    // The native UI checks for a local Rocket and power *before* sending.
    // During client synchronization the selected avionics can already exist
    // while its RocketNetwork is pending. Send the same request once, leaving
    // all operability, crew and departure decisions to the authoritative host.
    private static bool SelectTarget(MapPanel ____mapPanel, SpaceMapNode __0)
    {
        if (!OnChart || !NetworkManager.IsClient || GameManager.RunSimulation) return true;
        var device = ____mapPanel?.Motherboard?.SelectedRocket()?.Avionics;
        long id = __0?.ReferenceId ?? 0L;
        if (GameManager.GameState != GameState.Running || !CurrentDevice(device) ||
            !CurrentTarget(SpaceMap.Current, __0, id))
            return Reject(device?.ReferenceId ?? 0, id, "Chart or avionics changed. Reopen the rocket map.");
        if (device.GetIsOperable()) return true;
        NetworkClient.SendToServer(new SetRocketTargetDestinationMessage
        {
            AvionicsId = device.ReferenceId,
            SpaceMapNodeId = id
        });
        return false;
    }

    // Process normally resolves both IDs and calls SetTargetDestination.
    // A removed device throws there and a removed destination cancels the
    // previous route. Drop those stale clicks before either can happen.
    private static bool ReceiveTarget(SetRocketTargetDestinationMessage __instance)
    {
        if (!OnChart) return true;
        long avionics = __instance.AvionicsId, id = __instance.SpaceMapNodeId;
        var device = Referencable.Find<RocketAvionicsDevice>(avionics);
        var node = Referencable.Find<SpaceMapNode>(id);
        if (!NetworkManager.IsServer || !GameManager.RunSimulation || !CurrentDevice(device) ||
            !CurrentTarget(SpaceMap.Current, node, id))
            return Reject(avionics, id, "Chart or avionics changed. Reopen the rocket map.");
        if (device.Rocket is not { BeingDestroyed: false, CurrentNode: not null } ship)
            return Reject(avionics, id, "Avionics have no active rocket or departure point.");
        if (!device.GetIsOperable())
            return Reject(avionics, id, "Check avionics construction, switch and power.");
        if (ship.CurrentNode.IsDestroyedLaunchPadNode)
            return Reject(avionics, id, "Departure mount is missing or broken.");
        if (node != null && ship.IsManned && node.NodeType is NodeType.LaunchPad or NodeType.LowOrbitLaunchPad &&
            MountProblem(SpaceMap.Current, node) is string reason)
            return Reject(avionics, id, reason);
        return true;
    }

    private static bool Reject(long device, long target, string reason)
    {
        float now = Time.realtimeSinceStartup;
        if (now >= nextReport)
        {
            nextReport = now + 5f;
            Debug.Log($"Miller's Tide rocket route rejected (avionics {device}, destination {target}). {reason}");
        }
        return false;
    }

    private static void HoverMount(MapLocation __instance, bool ____hovered)
    {
        if (____hovered) ShowMountProblem(__instance.Node);
    }

    private static void ShowMountProblem(SpaceMapNode node)
    {
        if (node?.NodeType is NodeType.LaunchPad or NodeType.LowOrbitLaunchPad && OnChart &&
            MountProblem(SpaceMap.Current, node) is string reason)
            UITooltipManager.SetTooltip(reason);
    }

    private static void HoverTarget(SelectedDestinationPanel __instance, BasicButton ____setDestinationButton,
        MapLocation ____location, MapPanel ____mapPanel)
    {
        if (!__instance.IsVisible || !____setDestinationButton || !____setDestinationButton.Hovered ||
            !____location || !OnChart) return;
        var device = ____mapPanel?.Motherboard?.SelectedRocket()?.Avionics;
        if (!device || device.IsBeingDestroyed)
            UITooltipManager.SetTooltip("Select a connected rocket with avionics.");
        else if (!device.GetIsOperable())
            UITooltipManager.SetTooltip("Waiting for live avionics. Check the rocket link, power and switch.");
        else if (device.Rocket.CurrentNode?.Owner is LaunchMount origin && origin &&
                 !origin.IsOrbital && TideFirstLanding.IsUnfinishedStarter(origin))
            UITooltipManager.SetTooltip("Finish the first landing mount under this rocket before departing.");
        else if (device.Rocket.IsManned)
            ShowMountProblem(____location.Node);
    }
}
