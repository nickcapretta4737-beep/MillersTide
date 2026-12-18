using System;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using HarmonyLib;
using UnityEngine;

namespace MillersTide;

internal static class TideLightningKnockout
{
    private const float StrikeStun = 100f;
    private const float UnconsciousThreshold = 100f;
    private static readonly Harmony Patches = new(TidePlugin.ModId + ".lightningknockout");
    private static bool patchReady;
    private static bool patchUnavailable;

    [ThreadStatic]
    private static Human keepingHeldItems;

    internal static void Apply(Human player)
    {
        if (!GameManager.RunSimulation || GameManager.GameState != GameState.Running || WorldManager.IsGamePaused ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId || ThreadedManager.IsThread ||
            !player || player.IsBeingDestroyed || player.State != EntityState.Alive || player.IsSleeping ||
            player.DamageState is { Defend: true } ||
            (player.IsArtificial && (!player.RobotBattery || player.RobotBattery.IsEmpty)) ||
            player.OrganBrain?.DamageState is not { Indestructable: false, Defend: false } brain || !EnsureDropProtection())
            return;

        // Native stun replicates independently of health, and the ordinary brain tick lowers it until the player wakes.
        brain.Damage(ChangeDamageType.Set, StrikeStun, DamageUpdateType.Stun);
        if (brain.Stun < UnconsciousThreshold)
            return;

        // On the main thread the native state setter calls the unconsciousness handler synchronously.
        Human previous = keepingHeldItems;
        keepingHeldItems = player;
        try
        {
            player.State = EntityState.Unconscious;
        }
        finally
        {
            keepingHeldItems = previous;
        }
    }

    private static bool EnsureDropProtection()
    {
        if (patchReady || patchUnavailable)
            return patchReady;

        try
        {
            var dropHeldItems = AccessTools.DeclaredMethod(typeof(Human), nameof(Human.DropHeldItems)) ??
                throw new MissingMethodException(typeof(Human).FullName, nameof(Human.DropHeldItems));
            Patches.Patch(dropHeldItems, prefix: new HarmonyMethod(typeof(TideLightningKnockout), nameof(AllowItemDrop)));
            patchReady = true;
        }
        catch (Exception exception)
        {
            patchUnavailable = true;
            Debug.LogWarning($"Miller's Tide could not protect held equipment during a lightning knockout. {exception.Message}");
        }
        return patchReady;
    }

    private static bool AllowItemDrop(Human __instance) => !ReferenceEquals(keepingHeldItems, __instance);

    internal static void Unregister()
    {
        if (patchReady)
            Patches.UnpatchSelf();
        patchReady = false;
        patchUnavailable = false;
    }
}
