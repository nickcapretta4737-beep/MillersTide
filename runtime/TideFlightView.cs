using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using HarmonyLib;
using UnityEngine;

namespace MillersTide;

// Native ships travel on the chart while the cabin grid is held on a rack
// at Y=1001, the start of the game's atmosphere transition. Only override
// the local orbital renderer's height sample. Never move the world camera,
// the ship's cells, another player, or the simulation's gravity boundary.
internal static class TideFlightView
{
    internal static void Register(Harmony patches)
    {
        var update = AccessTools.DeclaredMethod(typeof(OrbitalViewController), "UpdateInternal", Type.EmptyTypes);
        patches.Patch(update, transpiler: new HarmonyMethod(typeof(TideFlightView), nameof(HeightSample)));
    }

    internal static IEnumerable<CodeInstruction> HeightSample(IEnumerable<CodeInstruction> instructions)
    {
        var code = new List<CodeInstruction>(instructions);
        var height = typeof(Vector3).GetField(nameof(Vector3.y));
        int read = code.FindIndex(c => c.opcode == OpCodes.Ldfld && Equals(c.operand, height));
        if (read < 0 || read + 5 >= code.Count || !code[read + 4].LoadsConstant(1000f) ||
            !code[read + 5].LoadsConstant(1500f))
            throw new InvalidOperationException("Unrecognized Stationeers space blend.");
        code.Insert(read + 1, new CodeInstruction(OpCodes.Call,
            typeof(TideFlightView).GetMethod(nameof(Height), BindingFlags.Static | BindingFlags.NonPublic)));
        return code;
    }

    private static float Height(float original)
    {
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId ||
            GameManager.GameState != GameState.Running) return original;
        if (TideDestinationView.Seated && !WorldManager.IsGamePaused) TideDestinationView.Tick();
        return TideDestinationView.Flying ? 1800f : TideDestinationView.Vertical.SkyHeight(original);
    }
}
