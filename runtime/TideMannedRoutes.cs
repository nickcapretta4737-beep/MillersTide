using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Entities;
using HarmonyLib;
using Objects.Rockets;
using UnityEngine;

namespace MillersTide;

internal sealed partial class TideMannedRoutes : IDisposable
{
    private const string SpaceMapId = "MillerTideSpaceMap";

    private static readonly string[] Destinations =
    {
        "MillerTideCloseOrbit",
        "MillerTideEndurance",
        "MillerTideMannOrbit",
        "MillerTideGargantuaTransfer",
        "MillerTideEdmundsOrbit",
        "MillerTideAccretionDebris",
        "MillerTideGargantuaWormhole",
        "MillerTideSaturnWormhole",
        "MillerTideSaturnRings",
        "MillerTideCooperApproach"
    };

    private readonly Harmony patches = new(TidePlugin.ModId + ".mannedRoutes");

    internal TideMannedRoutes()
    {
        var canTarget = AccessTools.DeclaredMethod(typeof(Rocket), nameof(Rocket.IsValidMannedTarget),
            new[] { typeof(SpaceMapNode) }) ??
            throw new MissingMethodException("Stationeers' manned rocket destination check could not be found.");
        var transition = AccessTools.DeclaredMethod(typeof(Rocket), "OnRocketStateUpdated", new[] { typeof(RocketState) });
        var motion = AccessTools.DeclaredMethod(typeof(Rocket), "MoveToTarget", Type.EmptyTypes);
        try
        {
            patches.Patch(canTarget, postfix: new HarmonyMethod(typeof(TideMannedRoutes), nameof(CheckCrewDestination)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(Rocket), nameof(Rocket.PhysicsUpdate), Type.EmptyTypes),
                prefix: new HarmonyMethod(typeof(TideMannedRoutes), nameof(CheckQueuedDeparture)));
            var adjust = new HarmonyMethod(typeof(TideMannedRoutes), nameof(AdjustPhysicalHeight));
            patches.Patch(transition, transpiler: adjust);
            patches.Patch(motion, transpiler: adjust);
        }
        catch
        {
            Dispose();
            throw;
        }
        InstallTargetChecks();
    }

    // Both map panels, the host avionics and boarding checks use this method
    // for crewed rockets only. Null cancels a route, including emergency returns.
    private static void CheckCrewDestination(SpaceMapNode __0, ref bool __result)
    {
        if (__0 == null || WorldManager.CurrentWorldId != TidePlugin.WorldId) return;

        SpaceMap map = SpaceMap.Current;
        if (map?.Data?.Id != SpaceMapId) return;
        __result = false;
        if (map.BeingDestroyed || map.Nodes == null || !__0.IsCharted || __0.BeingDestroyed ||
            (map.EntryNode != __0 && !map.Nodes.Contains(__0)))
            return;

        // Native pad nodes exist from the first construction step and have
        // no Data. Validate the selected pad itself, never a pad elsewhere.
        if (__0.NodeType is NodeType.LaunchPad or NodeType.LowOrbitLaunchPad)
        {
            __result = UsableMount(map, __0);
            return;
        }

        if (!WorldManager.IsCreative() || __0.Owner != null || !IsExpeditionStop(__0.NodeType, __0.Data?.Id))
            return;

        // Creative can still visit chart locations if there is a route home.
        foreach (SpaceMapNode candidate in map.Nodes)
        {
            if (UsableMount(map, candidate) && SpaceMapPathFinder.GetNextConnection(__0, candidate, out _, out _))
            {
                __result = true;
                return;
            }
        }
    }

    private static bool UsableMount(SpaceMap map, SpaceMapNode node) => MountProblem(map, node) == null;

    // Use the same validation for the map hint and for host permission.
    internal static string MountProblem(SpaceMap map, SpaceMapNode node)
    {
        const string unavailable = "Launch mount unavailable. Reopen the chart after the mount syncs.";
        if (node?.NodeType is not (NodeType.LaunchPad or NodeType.LowOrbitLaunchPad) ||
            node.BeingDestroyed || !node.IsCharted || node.Owner is not LaunchMount mount || !mount ||
            mount.IsBeingDestroyed || mount.SpaceMapNode != node ||
            mount.BuildStates is not { Count: > 0 }) return unavailable;
        if (mount.IsBroken || mount.CurrentBuildStateIndex < 0)
            return "Repair the launch mount before a crewed landing.";

        // The mount prefab determines its chart link. A regular pad built
        // on an asteroid still goes through Entry, regardless of altitude.
        // Joining clients deserialize the graph without caching LowOrbitHubNode.
        bool orbital = node.NodeType == NodeType.LowOrbitLaunchPad;
        var parent = node.ParentConnection?.Parent;
        if (mount.IsOrbital != orbital || parent == null || parent.BeingDestroyed ||
            map.EntryNode is not { BeingDestroyed: false }) return unavailable;
        if (orbital)
        {
            if (parent.NodeType != NodeType.LowOrbitHub || parent.ParentConnection?.Parent != map.EntryNode ||
                !map.Nodes.Contains(parent)) return unavailable;
        }
        else if (parent != map.EntryNode) return unavailable;

        // IsStructureCompleted also accepts intermediate manufacturing stages.
        // The designated first Moon landing alone allows an unfinished pad.
        int last = mount.BuildStates.Count - 1;
        if (mount.CurrentBuildStateIndex == last) return mount.IsStructureCompleted ? null : unavailable;
        if (mount.CurrentBuildStateIndex > last) return unavailable;
        if (orbital && TideFirstLanding.IsUnfinishedStarter(mount)) return null;
        return orbital
            ? "Crewed landing requires a finished orbital mount. Weld this fitting or deploy a new payload."
            : "Finish building this launch mount before a crewed landing.";
    }

    private static void CheckQueuedDeparture(Rocket __instance)
    {
        // A save or queued launch may predate the current rules or a pad
        // deconstruction. Recheck before departure only. Leave native abort,
        // turn-around and landing legs intact. The game checks host and crew.
        if (__instance.TargetNode == null || __instance.TargetNode == __instance.CurrentNode ||
            __instance.BeingDestroyed || __instance.Progress != 0f || __instance.Velocity != 0f ||
            __instance.RocketState is not (RocketState.OnLaunchMount or RocketState.None or RocketState.InSpace) ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId || WorldManager.IsCreative())
            return;
        __instance.EnforceMannedTargetRestriction();
    }

    // The native map already connects both types of pad through Entry and
    // LowOrbitHub. Use the active leg, never a remote final destination,
    // to decide which body's sky and physical approach the crew should see.
    private static LaunchMount ActiveMount(Rocket rocket)
    {
        SpaceMapNode node = rocket.RocketState switch
        {
            RocketState.Landing => rocket.CurrentTransit?.Destination ?? rocket.TargetNode,
            RocketState.Launching => rocket.CurrentTransit?.From ?? rocket.CurrentNode,
            RocketState.OnLaunchMount => rocket.CurrentNode,
            _ => null
        };
        return node?.Owner is LaunchMount mount && mount && !mount.IsBeingDestroyed ? mount : null;
    }

    internal static bool TryCrewView(Human local, out bool onMoon)
    {
        onMoon = false;
        if (!local || local.IsDead || local.IsBeingDestroyed) return false;
        Rocket rocket;
        // Match Rocket.IsManned. Generic IRocketInternals also includes
        // ordinary base equipment unrelated to a crew seat.
        if (local.ParentSlot?.Parent is CrewModuleChair seat && seat)
            rocket = seat.RocketNetwork?.Rocket;
        else if (Cell.IsInCrewModule(local.Cell, out var cabin) && cabin)
            rocket = cabin.RocketNetwork?.Rocket;
        else
            return false;

        var pad = rocket == null || rocket.BeingDestroyed ? null : ActiveMount(rocket);
        onMoon = pad ? TideLunarRoute.Inside(pad.Position) :
            rocket?.RocketState != RocketState.InSpace && TideLunarRoute.Inside(local.Position);
        return true;
    }

    // Low Orbit places the physical rocket up to 1 km over its pad, including
    // on the very first landing frame. At the high lunar site that would put
    // the hull at Y4387 outside the terrain and above the movement ceiling.
    // Leave the virtual altitude, burns, damage and touchdown logic untouched.
    private static IEnumerable<CodeInstruction> AdjustPhysicalHeight(
        IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        int changed = 0;
        var limit = AccessTools.DeclaredMethod(typeof(TideMannedRoutes), nameof(PhysicalHeight));
        var body = new List<CodeInstruction>(instructions);
        bool motion = original.Name == "MoveToTarget";
        for (int i = 0; i < body.Count; ++i)
        {
            var code = body[i];
            yield return code;
            if (code.opcode != OpCodes.Ldc_R4 || code.operand is not 1000f || i == 0 || i + 1 == body.Count)
                continue;
            // Match mount.y + 1000 or Mathf.Min(reentryHeight, 1000).
            if (motion)
            {
                if (body[i - 1].opcode != OpCodes.Ldfld || body[i - 1].operand is not FieldInfo field ||
                    field.DeclaringType != typeof(Vector3) || field.Name != nameof(Vector3.y) ||
                    body[i + 1].opcode != OpCodes.Add) continue;
            }
            else if (body[i + 1].opcode != OpCodes.Call || body[i + 1].operand is not MethodInfo min ||
                     min.DeclaringType != typeof(Mathf) || min.Name != nameof(Mathf.Min)) continue;
            yield return new CodeInstruction(OpCodes.Ldarg_0);
            yield return new CodeInstruction(OpCodes.Call, limit);
            changed++;
        }
        if (changed != (motion ? 2 : 1))
            throw new InvalidOperationException($"Stationeers changed the rocket height cap in {original.Name}.");
    }

    private static float PhysicalHeight(float original, Rocket rocket)
    {
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId) return original;
        var pad = ActiveMount(rocket);
        return pad ? ApproachHeight(original, pad.RocketTransformPosition) : original;
    }

    internal static float ApproachHeight(float original, Vector3 mount)
    {
        // A payload or a hand-built orbital pad may be below the raised
        // Moon, or high enough to hit the flight ceiling even in open space.
        // Limit the visible approach only, preserving native transit distance.
        const float clearance = 128f; // Hull above the engine and chase camera.
        float ceiling = TideLunarFlight.Ceiling;
        if (mount.y + original + clearance > TideLunarSite.Layer &&
            TideLunarRoute.TryLowerBoundary(mount, out float bottom) && mount.y < bottom)
            ceiling = bottom;
        // In a tight hand-built berth, leave some visible motion even if
        // the whole camera margin won't fit above the pad.
        float room = ceiling - mount.y;
        return Mathf.Clamp(room - Mathf.Min(clearance, room * 0.5f), 0f, original);
    }

    // Generated deposits can be removed from the map without rerouting a parked rocket.
    private static bool IsExpeditionStop(NodeType type, string id) =>
        (type is NodeType.Entry or NodeType.Static) && Array.IndexOf(Destinations, id) >= 0;

    public void Dispose() => patches.UnpatchSelf();
}
