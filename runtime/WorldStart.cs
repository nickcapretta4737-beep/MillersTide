using System;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using HarmonyLib;
using UnityEngine;

namespace MillersTide;

internal sealed class WorldStart : IDisposable
{
    private const string LandingShelf = "MillerTideLandingShelf";
    private const string RoundRobin = "MillerTideRoundRobin";
    private const string HighBench = "MillerTideHighBench";
    private const string OuterRidge = "MillerTideOuterRidge";
    private const string StarterAutolathe = "MillerTideStarterAutolathe";

    private readonly Harmony patches = new Harmony(TidePlugin.ModId + ".start");

    internal WorldStart()
    {
        try
        {
            patches.Patch(AccessTools.DeclaredMethod(typeof(WorldSetting), nameof(WorldSetting.SpawnOnNewWorld)),
                prefix: new HarmonyMethod(typeof(WorldStart), nameof(ResetNewWorldClock)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(WorldSettingData), nameof(WorldSettingData.SelectStartLocation)),
                prefix: new HarmonyMethod(typeof(WorldStart), nameof(ChooseDefaultLandingShelf)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(RoundRobinStartLocationData), nameof(RoundRobinStartLocationData.Get)),
                prefix: new HarmonyMethod(typeof(WorldStart), nameof(ChooseNextIsland)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(RoundRobinStartLocationData), nameof(RoundRobinStartLocationData.WorldPosition)),
                prefix: new HarmonyMethod(typeof(WorldStart), nameof(SharedLandingPosition)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(SpawnData), nameof(SpawnData.Execute), new[] { typeof(Thing), typeof(Human) }),
                prefix: new HarmonyMethod(typeof(WorldStart), nameof(PlaceStarterAutolathe)),
                finalizer: new HarmonyMethod(typeof(WorldStart), nameof(RestoreAutolathePlacement)));
            if (!Application.isBatchMode)
                patches.Patch(AccessTools.DeclaredMethod(typeof(UI.MainMenuPage), nameof(UI.MainMenuPage.Show)),
                    postfix: new HarmonyMethod(typeof(TideCorrosionChoice), nameof(TideCorrosionChoice.Show)));

            // LaunchPad loads active assemblies before invoking their entrypoints.
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type rules = assembly.GetType("EmergencyLanding.EmergencyStartRules", throwOnError: false);
                if (rules == null)
                    continue;

                var select = AccessTools.DeclaredMethod(rules, "Select", new[] { typeof(WorldSetting) });
                if (select != null)
                    patches.Patch(select, prefix: new HarmonyMethod(typeof(WorldStart), nameof(AllowShuttleReplacement)));
                break;
            }
        }
        catch
        {
            patches.UnpatchSelf();
            throw;
        }
    }

    private static void ResetNewWorldClock(WorldSetting __instance)
    {
        if (__instance.Id != TidePlugin.WorldId)
            return;

        var options = TideCorrosionChoice.Take();
        TidePersistence.CorrosionEnabled = options.Corrosion;
        TidePersistence.SeasonsEnabled = options.Seasons;
        TidePersistence.SetSeepage(options.Seepage);
        // Only the new-world spawn path runs here. Keep world age at zero and
        // leave the XML clock reference intact for old saves and the dawn calendar.
        OrbitalSimulation.System.TotalRealTimeSeconds = 0d;
        var sky = new SolarTides(__instance);
        if (sky.TryGetNightStart(out double phase))
            OrbitalSimulation.SetSimulationTime(phase);
        else
            Debug.LogWarning("Miller's Tide could not locate the opening night. Keeping the native start time.");
    }

    private static bool ChooseDefaultLandingShelf(WorldSettingData __instance, ref StartLocationData __result)
    {
        if (__instance.Id != TidePlugin.WorldId || DataCollection.Get<StartLocationData>(LandingShelf) is not { } shelf)
            return true;

        __result = shelf;
        return false;
    }

    // The game records the concrete location hash for each new client. Read that
    // saved assignment list so previews, retries and reloads cannot advance a counter.
    private static bool ChooseNextIsland(RoundRobinStartLocationData __instance, ref StartLocationData __result)
    {
        if (__instance.Id != RoundRobin || WorldSetting.Current?.Id != TidePlugin.WorldId)
            return true;

        StartLocationData best = null;
        int lowest = int.MaxValue;
        foreach (var reference in __instance.Locations)
        {
            var site = DataCollection.Get<StartLocationData>(reference.Id);
            if (site == null || site is RoundRobinStartLocationData)
                continue;

            int count = 0;
            foreach (var client in GameManager.ClientInfo.Values)
                if (client.StartLocationHash == site.IdHash)
                    count++;
            if (count >= lowest)
                continue;
            best = site;
            lowest = count;
            if (count == 0)
                break;
        }
        __result = best ?? DataCollection.Get<StartLocationData>(LandingShelf);
        return __result == null;
    }

    // Local games can spawn the shared supplies after registering player one.
    // The shared lander, crate and printer always belong to the first island.
    private static bool SharedLandingPosition(RoundRobinStartLocationData __instance, ref Vector3 __result)
    {
        if (__instance.Id != RoundRobin || WorldSetting.Current?.Id != TidePlugin.WorldId ||
            DataCollection.Get<StartLocationData>(LandingShelf) is not { } shelf)
            return true;
        __result = shelf.WorldPosition();
        return false;
    }

    private static void PlaceStarterAutolathe(SpawnData __instance, Thing __0, Human __1,
        out (SpawnPositionData Position, Vector3Reference Offset) __state)
    {
        __state = default;
        var world = WorldSetting.Current;
        if (world?.Id != TidePlugin.WorldId || __0 != null || __instance.Id != StarterAutolathe ||
            __instance.Structures.Count != 1 ||
            __instance.Structures[0].SpawnPositionData is not { SpawnPositionRule: SpawnPositionRule.Explicit, Offset: { } offset } position)
            return;

        var location = __1?.StartLocation ?? world.StartLocationData;
        // These are the authored ground heights at the autolathe's offset on each bench.
        float height = location?.Id switch
        {
            HighBench => 70f,
            OuterRidge => 55.65f,
            "MillerTideFarWatch" => 21.9f,
            "MillerTideLastLight" => 26.75f,
            _ => float.NaN
        };
        if (float.IsNaN(height))
            return;

        Vector3 center = location.WorldPosition();
        Vector3 relative = offset.ToVector3();
        __state = (position, offset);
        position.Offset = new Vector3Reference(new Vector3(center.x + relative.x, height, center.z + relative.z));
    }

    private static void RestoreAutolathePlacement((SpawnPositionData Position, Vector3Reference Offset) __state)
    {
        if (__state.Position != null)
            __state.Position.Offset = __state.Offset;
    }

    private static bool AllowShuttleReplacement(WorldSetting __0) => __0?.Id != TidePlugin.WorldId ||
        (__0.StartConditionData?.Id is string id && id != "VulcanDefault" &&
            id != "MillerTideStandard" && id != "MillerTideStandardCommunity");

    public void Dispose()
    {
        patches.UnpatchSelf();
        TideCorrosionChoice.Clear();
    }
}
