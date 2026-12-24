using System;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using HarmonyLib;
using UnityEngine;

namespace MillersTide;

internal sealed class Shallows : IDisposable
{
    private readonly Harmony patches = new Harmony(TidePlugin.ModId + ".shallows");

    internal Shallows()
    {
        Type target = typeof(GlobalAtmosphereLiquid);
        var submersion = AccessTools.DeclaredMethod(target, nameof(GlobalAtmosphereLiquid.IsUnderGlobalLiquid),
            new[] { typeof(Vector3) });
        var volume = AccessTools.DeclaredMethod(target, nameof(GlobalAtmosphereLiquid.GetWorldGridLiquidVolumeRatio),
            new[] { typeof(WorldGrid) });
        var renderParameters = new[] { typeof(Vector3) };
        var distantSurface = AccessTools.DeclaredMethod(typeof(LiquidSolver), "BuildDistantGlobalWater", renderParameters);
        var nearbySurface = AccessTools.DeclaredMethod(typeof(LiquidSolver), "BuildGlobalRenderBatches", renderParameters);
        if (submersion == null || volume == null || distantSurface == null || nearbySurface == null)
            throw new MissingMethodException("Stationeers global liquid queries or rendering could not be found.");

        try
        {
            patches.Patch(submersion, postfix: new HarmonyMethod(typeof(Shallows), nameof(AddShallowSubmersion)));
            patches.Patch(volume, postfix: new HarmonyMethod(typeof(Shallows), nameof(AddShallowVolume)));
            var nativeSurface = new HarmonyMethod(typeof(Shallows), nameof(UseNativeGlobalSurface));
            patches.Patch(distantSurface, prefix: nativeSurface);
            patches.Patch(nearbySurface, prefix: nativeSurface);
        }
        catch
        {
            patches.UnpatchSelf();
            throw;
        }
    }

    // Miller renders its ocean at the same height as its intakes. Keep native local liquid batches and simulation.
    private static bool UseNativeGlobalSurface() => WorldManager.CurrentWorldId != TidePlugin.WorldId;

    private static void AddShallowSubmersion(Vector3 __0, ref bool __result)
    {
        if (__0.y < TideSchedule.SeaLevelAt(__0.x) && TryGetMillerRooms(out RoomController rooms))
            __result = rooms.GetRoom(__0) == null && TideOpenOcean.Connected(GridController.World, new WorldGrid(__0));
    }

    private static void AddShallowVolume(WorldGrid __0, ref float __result)
    {
        Vector3 center = __0.Value.ToVector3();
        float depth = TideSchedule.SeaLevelAt(center.x) - (center.y - 1f);
        if (depth <= 0f || !TryGetMillerRooms(out RoomController rooms) || rooms.GetRoom(__0) != null)
            return;

        // Buoyancy chooses the global ratio while submerged. Preserve any deeper real water in this cell.
        bool connected = TideOpenOcean.Connected(GridController.World, __0);
        float shallowRatio = connected ? Mathf.Clamp01(depth / 2f) : 0f;
        var localAtmosphere = AtmosphericsController.World?.GetAtmosphereLocal(__0, allowCrewModules: false);
        float actualRatio = localAtmosphere?.LiquidVolumeRatio ?? 0f;
        if (!float.IsNaN(actualRatio) && !float.IsInfinity(actualRatio))
            shallowRatio = Mathf.Max(shallowRatio, actualRatio);

        __result = connected ? Mathf.Max(__result, shallowRatio) : shallowRatio;
    }

    private static bool TryGetMillerRooms(out RoomController rooms)
    {
        rooms = RoomController.World;
        GameState state = GameManager.GameState;
        return rooms != null && (state == GameState.Running || state == GameState.Paused) &&
               WorldManager.CurrentWorldId == TidePlugin.WorldId;
    }

    public void Dispose() => patches.UnpatchSelf();
}
