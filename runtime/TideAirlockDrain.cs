using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Motherboards;
using HarmonyLib;

namespace MillersTide;

// Floor inlets equalize pipe gas even on a dry floor. A shared line can keep
// refilling an airlock faster than its controller can verify a vacuum.
internal static class TideAirlockDrain
{
    private sealed class Cycle
    {
        internal long LastSample;
    }

    private static readonly ConditionalWeakTable<Room, Cycle> Chambers = new();
    private static readonly ConditionalWeakTable<Room, Cycle>.CreateValueCallback NewCycle = _ => new Cycle();
    private static readonly long Timeout = 2 * Stopwatch.Frequency;

    internal static void Register(Harmony patches)
    {
        try
        {
            var sample = AccessTools.DeclaredMethod(typeof(AirlockControlBase),
                nameof(AirlockControlBase.OnThreadUpdate), Type.EmptyTypes);
            if (sample == null || AccessTools.DeclaredField(typeof(AirlockControlBase), "_lockGasSensors") == null)
                throw new MissingMemberException("Airlock pressure sampling changed.");
            patches.Patch(sample, postfix: new HarmonyMethod(typeof(TideAirlockDrain), nameof(Observe)));
        }
        catch (Exception ex)
        {
            // Keep the normal pressure limits and ocean intake patches in service.
            UnityEngine.Debug.LogWarning($"Miller's Tide could not isolate airlock floor drains. {ex.Message}");
        }
    }

    // The controller just sampled these sensors under this same lock. Use the
    // room object, so different cells of the chamber share a seal and a
    // replacement room at the same coordinates cannot inherit an old seal.
    internal static void Observe(AirlockControlBase __instance, object ____lockGasSensors)
    {
        if (!GameManager.RunSimulation || GameManager.GameState != GameState.Running ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId || __instance.MasterMotherboard is not null)
            return;
        bool cycling = __instance switch
        {
            AirlockControl standard => standard.AirlockControlState is
                AirlockControlState.Depressurizing or AirlockControlState.Pressurizing,
            AdvancedAirlockControl advanced => advanced.AirlockControlState is
                AdvancedAirlockState.DepressurizingInternal or AdvancedAirlockState.DepressurizingExternal or
                AdvancedAirlockState.PressurizingInternal or AdvancedAirlockState.PressurizingExternal,
            _ => false
        };
        // Warnings can begin while the chamber is still open to the habitat.
        if (!cycling || __instance.InteriorAirlock is not { IsOpen: false } ||
            __instance.ExteriorAirlock is not { IsOpen: false }) return;

        lock (____lockGasSensors)
        {
            foreach (var sensor in __instance.GasSensors)
            {
                var cell = sensor?.WorldAtmosphere;
                var room = cell?.Room;
                if (!RoomController.IsRoomValid(room) || cell.BeingDestroyed ||
                    cell.Mode != AtmosphereHelper.AtmosphereMode.World ||
                    cell.ParentGridController != GridController.World)
                    continue;
                var cycle = Chambers.GetValue(room, NewCycle);
                Volatile.Write(ref cycle.LastSample, Stopwatch.GetTimestamp());
            }
        }
    }

    // Pressure sampling renews this short hold. A lost controller, unlinked
    // sensor or cancelled cycle cannot leave a closed chamber isolated forever.
    internal static bool Isolated(Room room, long now) =>
        RoomController.IsRoomValid(room) && Chambers.TryGetValue(room, out var cycle) &&
        now - Volatile.Read(ref cycle.LastSample) < Timeout;
}
