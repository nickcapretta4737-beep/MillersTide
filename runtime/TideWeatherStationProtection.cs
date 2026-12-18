using System;
using Assets.Scripts.Objects;
using HarmonyLib;

namespace MillersTide;

internal static class TideWeatherStationProtection
{
    internal static void Register(Harmony patches)
    {
        var damage = AccessTools.DeclaredMethod(typeof(IndestructableDamageState), nameof(IndestructableDamageState.Damage),
            new[] { typeof(ChangeDamageType), typeof(float), typeof(DamageUpdateType) });
        var load = AccessTools.DeclaredMethod(typeof(IndestructableDamageState), nameof(IndestructableDamageState.Copy),
            new[] { typeof(DamageUpdate) });
        var burnable = AccessTools.DeclaredPropertyGetter(typeof(SmallGrid), nameof(SmallGrid.IsBurnable));
        if (damage == null || load == null || burnable == null)
            throw new MissingMethodException("Weather Station damage or fire methods missing.");

        patches.Patch(damage, prefix: new HarmonyMethod(typeof(TideWeatherStationProtection), nameof(AllowChange)));
        patches.Patch(load, prefix: new HarmonyMethod(typeof(TideWeatherStationProtection), nameof(ClearSavedDamage)));
        patches.Patch(burnable, postfix: new HarmonyMethod(typeof(TideWeatherStationProtection), nameof(PreventIgnition)));
    }

    private static bool Protects(Thing thing) =>
        thing is WeatherStation station && !station.IsCursor && TideWaveSignal.IsMillerStation(station);

    // Setting Thing.Indestructable would also disable normal tool deconstruction.
    private static bool AllowChange(IndestructableDamageState __instance, ChangeDamageType __0, float __1, DamageUpdateType __2)
    {
        if (!Protects(__instance.Parent))
            return true;
        return __0 switch
        {
            ChangeDamageType.Increment => __1 <= 0f,
            ChangeDamageType.Decrement => __1 >= 0f,
            ChangeDamageType.Set when __2 == DamageUpdateType.Burn => __1 <= __instance.Burn,
            ChangeDamageType.Set when __2 == DamageUpdateType.Brute => __1 <= __instance.Brute,
            _ => false
        };
    }

    // Loading copies a value type directly before the game checks for destruction.
    // Clear that copy without changing the save record or the multiplayer packet.
    private static void ClearSavedDamage(IndestructableDamageState __instance, ref DamageUpdate __0)
    {
        if (Protects(__instance.Parent))
            __0 = default;
    }

    // Both lightning and the native fire tick test this before starting a fire.
    private static void PreventIgnition(SmallGrid __instance, ref bool __result)
    {
        if (__result && Protects(__instance))
            __result = false;
    }
}
