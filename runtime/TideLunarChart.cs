using System;
using Assets.Scripts.Networking;
using HarmonyLib;
using Objects.Rockets;
using Objects.Rockets.UI;
using UnityEngine;

namespace MillersTide;

internal static class TideLunarChart
{
    internal static void Install(Harmony patches)
    {
        try
        {
            patches.Patch(AccessTools.DeclaredConstructor(typeof(SpaceMap), new[] { typeof(RocketBinaryReader) }),
                postfix: new HarmonyMethod(typeof(TideLunarChart), nameof(AfterJoin)));
        }
        catch (Exception error)
        {
            Debug.LogWarning($"Miller's Tide could not verify the orbital hub on join. {error.Message}");
        }
        try
        {
            patches.Patch(AccessTools.DeclaredMethod(typeof(MapLocation), "GetSpaceMapSprite", new[] { typeof(SpaceMapNode) }),
                prefix: new HarmonyMethod(typeof(TideLunarChart), nameof(ChooseIcon)));
        }
        catch (Exception error)
        {
            Debug.LogWarning($"Miller's Tide lunar mount icons unavailable. {error.Message}");
        }
    }

    // The network reader reconstructs every edge, but unlike GenerateMap it
    // leaves the hub field unset. Native SpaceMapNode.IsValid checks that field.
    // Cache only the original, unambiguous hub in this client's active graph.
    internal static void AfterJoin(SpaceMap __instance)
    {
        var map = __instance;
        if (map != SpaceMap.Current || map?.Data?.Id != "MillerTideSpaceMap" ||
            map.BeingDestroyed || map.LowOrbitHubNode != null ||
            map.EntryNode is not { NodeType: NodeType.Entry, BeingDestroyed: false } entry ||
            entry.Id != "MillerTideCloseOrbit" || !map.Nodes.Contains(entry)) return;
        SpaceMapNode hub = null;
        foreach (var edge in entry.ChildConnections)
        {
            if (edge?.Child is not { NodeType: NodeType.LowOrbitHub } candidate) continue;
            if (hub != null || candidate.BeingDestroyed || candidate.Id != "MillerTideLowOrbit" ||
                edge.Parent != entry || candidate.ParentConnection != edge || !map.Nodes.Contains(candidate)) return;
            hub = candidate;
        }
        if (hub != null) map.LowOrbitHubNode = hub;
    }

    internal static LaunchMount LunarMount(SpaceMapNode node)
    {
        if (node?.NodeType is not (NodeType.LowOrbitLaunchPad or NodeType.LaunchPad) ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId || SpaceMap.Current?.Data?.Id != "MillerTideSpaceMap" ||
            !node.IsCharted || node.BeingDestroyed || node.Owner is not LaunchMount pad ||
            !pad || pad.IsBeingDestroyed || pad.IsBroken || pad.SpaceMapNode != node) return null;
        return TideLunarRoute.Inside(pad.Position) ? pad : null;
    }

    // Select the engine's existing Moon sprite for this map location only.
    // The underlying mount, its name, destination code and permission checks
    // are untouched. A dismantled pad cannot leave a false destination.
    private static bool ChooseIcon(SpaceMapNode __0, ref Sprite __result)
    {
        if (LunarMount(__0) is null || NodeIcon.Find("StatMoon")?.IconSprite is not { } moon || !moon)
            return true;
        __result = moon;
        return false;
    }
}
