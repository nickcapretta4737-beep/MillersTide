using System;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Clothing;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Items;
using HarmonyLib;

namespace MillersTide;

internal static class TideSuitLeakEffects
{
    internal static void Register(Harmony patches)
    {
        // Legacy and newer suits implement this visual effect separately.
        foreach (var type in new[] { typeof(Suit), typeof(SuitBase) })
        {
            var enable = AccessTools.DeclaredMethod(type, nameof(AtmosphericItem.EnableLeak), new[] { typeof(int) })
                ?? throw new MissingMethodException(type.FullName, nameof(AtmosphericItem.EnableLeak));
            patches.Patch(enable, prefix: new HarmonyMethod(typeof(TideSuitLeakEffects), nameof(CanShowLeak)));
        }
    }

    // Join and rendering can request effects for an unworn suit. The native fallback
    // waits 20 seconds and throws if it still has no wearer. SetWearableVisibility
    // binds the wearer's effects and calls EnableLeak again for an existing leak.
    private static bool CanShowLeak(AtmosphericItem __instance, int __0)
    {
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId)
            return true;

        if (!__instance || __instance.ParentSlot is not { Type: Slot.Class.Suit, Parent: Human wearer } || !wearer)
            return false;

        var effects = __instance.LeakReferences;
        if (effects == null || !ReferenceEquals(effects, wearer.LeakReferences) || (uint)__0 >= (uint)effects.Count)
            return false;

        var effect = effects[__0];
        return effect != null && effect.Visualizer && effect.Transform;
    }
}
