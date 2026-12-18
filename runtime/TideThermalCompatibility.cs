using System;
using System.Reflection;
using System.Threading;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using HarmonyLib;
using UnityEngine;

namespace MillersTide;

// Optional support for Structure Thermodynamics. Leave its heat solver, material
// definitions, debug readout and configuration in charge of heat transfer.
internal sealed class TideThermalCompatibility : IDisposable
{
    private const string NetworkName = "StructureThermodynamicsOverhaul.scripts.ConductionNetwork";
    private readonly Harmony patches = new(TidePlugin.ModId + ".structureThermodynamics");
    private static object building;
    private static int reported;

    internal TideThermalCompatibility()
    {
        try
        {
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type network = assembly.GetType(NetworkName, false);
                if (network == null) continue;
                MethodInfo Method(string name, params Type[] args) => network.GetMethod(name,
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly,
                    null, args, null);
                var solve = Method("ThermalUpdateSimulation", typeof(float), typeof(bool));
                var rebuild = Method("ThermalResistancesUpdate");
                var worker = Method("UpdateNodes");
                if (solve?.ReturnType != typeof(string) || rebuild?.ReturnType != typeof(void) ||
                    worker?.ReturnType != typeof(void))
                {
                    Debug.LogWarning("Miller's Tide found a different Structure Thermodynamics API. Skipping thermal hooks.");
                    return;
                }
                HarmonyMethod Hook(string name) => new(typeof(TideThermalCompatibility), name);
                patches.Patch(solve, prefix: Hook(nameof(BeforeHeat)));
                patches.Patch(worker, finalizer: Hook(nameof(AfterWorker)));
                patches.Patch(rebuild, prefix: Hook(nameof(BeforeRebuild)), finalizer: Hook(nameof(AfterRebuild)));
                Debug.Log("Miller's Tide enabled Structure Thermodynamics compatibility.");
                return;
            }
        }
        catch (Exception error)
        {
            Dispose();
            Debug.LogWarning($"Miller's Tide could not enable optional thermal hooks. {error}");
        }
    }

    private static bool BeforeHeat(object __instance, bool __1, ref string __result)
    {
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId) return true;
        // A joining client also receives atmosphere ticks. Only the host writes
        // room energy. The read-only F8 call passes updateRooms=false.
        if (!ReferenceEquals(Volatile.Read(ref building), __instance) &&
            (!__1 || (GameManager.RunSimulation && GameManager.GameState == GameState.Running)))
            return true;
        __result = string.Empty;
        return false;
    }

    private static bool BeforeRebuild(object __instance, out bool __state)
    {
        __state = false;
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId) return true;
        // The original clears shared collections, starts a worker and immediately
        // returns. A breach or a second construction event can queue another rebuild.
        if (GameManager.GameState != GameState.Running ||
            Interlocked.CompareExchange(ref building, __instance, null) != null)
            return false;
        __state = true;
        return true;
    }

    private static void AfterRebuild(object __instance, bool __state, Exception __exception)
    {
        if (__state && __exception != null)
            Interlocked.CompareExchange(ref building, null, __instance);
    }

    private static Exception AfterWorker(object __instance, Exception __exception)
    {
        if (!ReferenceEquals(Interlocked.CompareExchange(ref building, null, __instance), __instance))
            return __exception;
        // The solver publishes its ready flag only after the full walk succeeds.
        // Leave it unready for its normal periodic retry if a room changed mid-walk.
        if (__exception is InvalidOperationException or ArgumentException or
            System.Collections.Generic.KeyNotFoundException or NullReferenceException)
        {
            if (Interlocked.Exchange(ref reported, 1) == 0)
                Debug.LogWarning($"Miller's Tide deferred a thermal room scan until the next rebuild. {__exception}");
            return null;
        }
        return __exception;
    }

    public void Dispose()
    {
        patches.UnpatchSelf();
        Volatile.Write(ref building, null);
        reported = 0;
    }
}
