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

internal sealed class TideMannedRoutes : IDisposable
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
            patches.Patch(canTarget, postfix: new HarmonyMethod(typeof(TideMannedRoutes), nameof(AllowExpeditionStop)));
            var adjust = new HarmonyMethod(typeof(TideMannedRoutes), nameof(AdjustPhysicalHeight));
            patches.Patch(transition, transpiler: adjust);
            patches.Patch(motion, transpiler: adjust);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static void AllowExpeditionStop(SpaceMapNode __0, ref bool __result)
    {
        if (__result || WorldSetting.Current?.Id != TidePlugin.WorldId || __0?.Data == null ||
            !__0.IsCharted || __0.BeingDestroyed || __0.Owner != null)
            return;

        SpaceMap map = SpaceMap.Current;
        if (map?.Data?.Id != SpaceMapId || map.BeingDestroyed || (map.EntryNode != __0 && !map.Nodes.Contains(__0)) ||
            !IsExpeditionStop(__0.NodeType, __0.Data.Id))
            return;

        // Crew stay in the same rocket. Game-provided landing physics handle the trip
        // back to a native launch mount, so expose stops only while a return path exists.
        foreach (SpaceMapNode candidate in map.Nodes)
        {
            if (candidate?.NodeType is not (NodeType.LaunchPad or NodeType.LowOrbitLaunchPad) ||
                candidate.BeingDestroyed || candidate.IsDestroyedLaunchPadNode || !candidate.IsCharted ||
                candidate.Owner is not LaunchMount mount || !mount || mount.IsBeingDestroyed || mount.IsBroken)
                continue;

            if (SpaceMapPathFinder.GetNextConnection(__0, candidate, out _, out _))
            {
                __result = true;
                return;
            }
        }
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
