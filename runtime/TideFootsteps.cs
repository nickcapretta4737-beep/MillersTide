using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.Objects.Entities;
using HarmonyLib;
using UnityEngine;

namespace MillersTide;

internal sealed class TideFootsteps : IDisposable
{
    private readonly Harmony patches = new(TidePlugin.ModId + ".footsteps");

    internal TideFootsteps()
    {
        var footstep = AccessTools.DeclaredMethod(typeof(Human), nameof(Human.FootStep), new[] { typeof(AnimationEvent) })
            ?? throw new MissingMethodException("Stationeers' human footstep method could not be found.");

        try
        {
            patches.Patch(footstep, transpiler: new HarmonyMethod(typeof(TideFootsteps), nameof(UseOccupiedRoom)));
        }
        catch
        {
            patches.UnpatchSelf();
            throw;
        }
    }

    private static IEnumerable<CodeInstruction> UseOccupiedRoom(IEnumerable<CodeInstruction> instructions)
    {
        var nativeCheck = AccessTools.DeclaredMethod(typeof(GlobalAtmosphereLiquid),
            nameof(GlobalAtmosphereLiquid.IsUnderGlobalLiquid), new[] { typeof(Vector3) });
        var footstepCheck = AccessTools.DeclaredMethod(typeof(TideFootsteps), nameof(KeepGlobalLiquidAtFootstep));
        if (nativeCheck == null || footstepCheck == null)
            throw new MissingMethodException("Stationeers' footstep liquid check could not be found.");

        var result = new List<CodeInstruction>(instructions);
        int index = result.FindIndex(instruction => instruction.Calls(nativeCheck));
        if (index < 0 || index != result.FindLastIndex(instruction => instruction.Calls(nativeCheck)))
            throw new InvalidOperationException("Stationeers changed the footstep liquid check.");

        result.Insert(index + 1, new CodeInstruction(OpCodes.Ldarg_0));
        result.Insert(index + 2, new CodeInstruction(OpCodes.Call, footstepCheck));
        return result;
    }

    private static bool KeepGlobalLiquidAtFootstep(bool submerged, Human human)
    {
        var rooms = RoomController.World;
        if (!submerged || WorldManager.CurrentWorldId != TidePlugin.WorldId || rooms == null)
            return submerged;

        // Feet on a floor seam can snap to the cell under the floor. The occupied cell is also
        // where the stock footstep checks actual local liquid for deep water and puddles.
        return !RoomController.IsRoomValid(rooms.GetRoom(human.WorldGrid)) &&
               !RoomController.IsRoomValid(rooms.GetRoom(human.CenterPosition));
    }

    public void Dispose() => patches.UnpatchSelf();
}
