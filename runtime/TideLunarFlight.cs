using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using Assets.Scripts;
using HarmonyLib;
using Objects.Rockets;
using UnityEngine;

namespace MillersTide;

internal sealed class TideLunarFlight : IDisposable
{
    internal const float Ceiling = 3800f;
    private readonly Harmony patches = new(TidePlugin.ModId + ".lunarFlight");

    internal TideLunarFlight()
    {
        try
        {
            var movement = AccessTools.DeclaredMethod(typeof(MovementController), "HandleLowOrbitPlayableArea",
                Type.EmptyTypes) ?? throw new MissingMethodException(nameof(MovementController), "HandleLowOrbitPlayableArea");
            patches.Patch(movement, transpiler: new HarmonyMethod(typeof(TideLunarFlight), nameof(AdjustFlightBounds)));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // Adjust movement here only. Random launch mount sites keep the native
    // bounds, and lunar microwave pylons have a separate placement check.
    private static IEnumerable<CodeInstruction> AdjustFlightBounds(IEnumerable<CodeInstruction> instructions)
    {
        var getter = AccessTools.DeclaredPropertyGetter(typeof(Rocket), nameof(Rocket.LowOrbitPlayableBounds));
        int count = 0;
        foreach (var instruction in instructions)
        {
            yield return instruction;
            if (!instruction.Calls(getter)) continue;
            count++;
            yield return new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(TideLunarFlight), nameof(PlayerBounds)));
        }
        if (count != 1) throw new InvalidOperationException("Stationeers changed the low-orbit movement check.");
    }

    // Preserve the native floor and sides, and any higher ceiling already
    // provided by a shuttle mod. Bounds is a copy local to the caller.
    internal static Bounds PlayerBounds(Bounds orbit)
    {
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId) return orbit;
        Vector3 top = orbit.max;
        if (top.y < Ceiling)
        {
            top.y = Ceiling;
            orbit.max = top;
        }
        return orbit;
    }

    public void Dispose() => patches.UnpatchSelf();
}
