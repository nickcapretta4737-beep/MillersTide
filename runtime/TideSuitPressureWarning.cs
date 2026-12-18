using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.UI;
using Assets.Scripts.Util;
using HarmonyLib;
using UnityEngine;

namespace MillersTide;

internal static class TideSuitPressureWarning
{
    private const float DisplaySeconds = 4f;
    private const double KilopascalsPerPsi = 6.894757293168d;

    private static Human owner;
    private static PressurekPa load;
    private static float expiresAt;

    internal static void Register(Harmony harmony)
    {
        var hud = AccessTools.DeclaredMethod(typeof(PlayerStateWindow), "Update", Type.EmptyTypes);
        var critical = AccessTools.DeclaredMethod(typeof(StatusUpdates), nameof(StatusUpdates.IsPressureHighCritical), Type.EmptyTypes);
        var caution = AccessTools.DeclaredMethod(typeof(StatusUpdates), nameof(StatusUpdates.IsPressureHighCaution), Type.EmptyTypes);
        var tooltip = AccessTools.DeclaredMethod(typeof(StatusUpdates), nameof(StatusUpdates.DefaultToolTip), new[] { typeof(StatusUpdate) });
        if (hud == null || critical == null || caution == null || tooltip == null)
            throw new MissingMethodException("Stationeers' external pressure HUD or pressure alerts could not be found.");

        harmony.Patch(hud, transpiler: new HarmonyMethod(typeof(TideSuitPressureWarning), nameof(UseTidalExternalPressure)));
        harmony.Patch(critical, postfix: new HarmonyMethod(typeof(TideSuitPressureWarning), nameof(ShowHighCritical)));
        harmony.Patch(caution, postfix: new HarmonyMethod(typeof(TideSuitPressureWarning), nameof(ShowHighCaution)));
        harmony.Patch(tooltip, postfix: new HarmonyMethod(typeof(TideSuitPressureWarning), nameof(DescribeExternalPressure)));
    }

    internal static void Update(Human player, float pressurePsi)
    {
        if (!player || !player.IsLocalPlayer || player.IsDead || player.IsBeingDestroyed ||
            !(pressurePsi > 0f) || !TideSchedule.IsFinite(pressurePsi) || !IsRunningOnMiller())
            return;

        owner = player;
        load = new PressurekPa(pressurePsi * KilopascalsPerPsi);
        expiresAt = Time.time + DisplaySeconds;
    }

    internal static void Clear()
    {
        owner = null;
        load = PressurekPa.Zero;
        expiresAt = 0f;
    }

    private static bool HasCurrentContact(Human player) => player && player == owner && player.IsLocalPlayer &&
        !player.IsDead && !player.IsBeingDestroyed && Time.time < expiresAt && IsRunningOnMiller();

    private static bool IsRunningOnMiller() => GameManager.GameState == GameState.Running &&
        !WorldManager.IsGamePaused && WorldManager.CurrentWorldId == TidePlugin.WorldId;

    private static IEnumerable<CodeInstruction> UseTidalExternalPressure(IEnumerable<CodeInstruction> instructions)
    {
        var field = AccessTools.DeclaredField(typeof(PlayerStateWindow), nameof(PlayerStateWindow._pressureExternal));
        var lerp = AccessTools.DeclaredMethod(typeof(RocketMath), nameof(RocketMath.Lerp),
            new[] { typeof(PressurekPa), typeof(PressurekPa), typeof(double) });
        var replacement = AccessTools.DeclaredMethod(typeof(TideSuitPressureWarning), nameof(BlendExternalPressure));
        if (field == null || lerp == null || replacement == null)
            throw new MissingMethodException("Stationeers' external pressure calculation could not be found.");

        var result = new List<CodeInstruction>(instructions);
        int storeIndex = result.FindIndex(instruction => instruction.StoresField(field));
        if (storeIndex <= 0 || !result[storeIndex - 1].Calls(lerp))
            throw new InvalidOperationException("Stationeers changed its external pressure HUD calculation.");

        // Change the exterior HUD readout and icon, leaving breathing pressure and controls on the native values.
        CodeInstruction interpolation = result[storeIndex - 1];
        var window = new CodeInstruction(OpCodes.Ldarg_0);
        window.labels.AddRange(interpolation.labels);
        interpolation.labels.Clear();
        result.Insert(storeIndex - 1, window);
        interpolation.operand = replacement;
        return result;
    }

    private static PressurekPa BlendExternalPressure(PressurekPa previous, PressurekPa ambient, double blend, PlayerStateWindow window) =>
        RocketMath.Lerp(previous, HasCurrentContact(window.Parent) ? ambient + load : ambient, blend);

    private static bool TryGetExternalPressure(out PressurekPa pressure)
    {
        Human player = StatusUpdates.Parent?.AsHuman;
        pressure = PressurekPa.Zero;
        if (!HasCurrentContact(player))
            return false;

        var atmosphere = player.WorldAtmosphere;
        pressure = atmosphere != null && atmosphere.IsValid() ? atmosphere.PressureGassesAndLiquids + load : load;
        return true;
    }

    private static void ShowHighCritical(ref bool __result)
    {
        if (!__result && TryGetExternalPressure(out PressurekPa pressure))
            __result = pressure > Chemistry.Limits.PressureMaximumSafe;
    }

    private static void ShowHighCaution(StatusUpdates __instance, ref bool __result)
    {
        // A glancing hit still warns, while the critical tier follows the stock pressure threshold.
        if (HasCurrentContact(StatusUpdates.Parent?.AsHuman))
            __result = !__instance.IsPressureHighCritical();
    }

    private static void DescribeExternalPressure(StatusUpdates __instance, StatusUpdate __0, ref string __result)
    {
        if ((__0 == __instance.PressureHighWarning || __0 == __instance.PressureHighCritical) &&
            TryGetExternalPressure(out PressurekPa pressure))
            __result += $"\nExternal pressure during wave {pressure.ToFloat():N0} kPa";
    }
}
