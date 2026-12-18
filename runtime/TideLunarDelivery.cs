using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Localization2;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using HarmonyLib;
using Objects.Rockets.Scanning;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

// Both stock delivery bays address X/Z only. An explicit bay label disambiguates
// the two surfaces without taking any existing Miller coordinates away.
internal sealed class TideLunarDelivery : IDisposable
{
    private const float DropHeight = 8f;
    private const float Solid = 127f / 255f;
    private readonly Harmony patches = new(TidePlugin.ModId + ".lunarDelivery");

    internal TideLunarDelivery()
    {
        try
        {
            patches.Patch(AccessTools.DeclaredMethod(typeof(DeliveryPayload), nameof(DeliveryPayload.OnDeploy)),
                transpiler: new HarmonyMethod(typeof(TideLunarDelivery), nameof(RouteDrop)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(DeliveryPayload), nameof(DeliveryPayload.CanDeploy)),
                postfix: new HarmonyMethod(typeof(TideLunarDelivery), nameof(CheckRocket)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(StructureLargePayloadBay), "HasDeployError"),
                postfix: new HarmonyMethod(typeof(TideLunarDelivery), nameof(CheckStation)));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal static bool Selected(string world, string label) =>
        world == TidePlugin.WorldId && label?.IndexOf("[Moon]", StringComparison.OrdinalIgnoreCase) >= 0;

    private static bool LunarBay(Thing bay) =>
        bay is RocketPayloadBay or StructureLargePayloadBay && Selected(WorldManager.CurrentWorldId, bay.CustomName);

    private static bool ToMoon(DeliveryPayload payload) => LunarBay(payload.ParentSlot?.Parent);

    internal static bool InRange(float x, float z)
    {
        float dx = x - TideLunarSite.Center.x, dz = z - TideLunarSite.Center.z;
        const float radius = TideLunarSite.Radius - 3f;
        return dx * dx + dz * dz <= radius * radius;
    }

    private static bool Ready(IPayloadMount bay) =>
        InRange(bay.PositionX, bay.PositionZ) && TideAsteroidTerrain.LunarTerrainLoaded();

    // These checks also run during progress and UI updates. Do the terrain
    // and collision queries only when the host is actually releasing a box.
    private static void CheckRocket(DeliveryPayload __instance, ref RocketActionResult __result)
    {
        if (__result.IsSuccess && ToMoon(__instance) && !Ready((IPayloadMount)__instance.ParentSlot.Parent))
            __result = RocketActionResult.Failure(GameStrings.RocketDeployFailNoFreePosition, __instance);
    }

    private static void CheckStation(StructureLargePayloadBay __instance, ref bool __result)
    {
        if (!__result && LunarBay(__instance) && !Ready(__instance)) __result = true;
    }

    // Keep the native release, rotation, tracking, sounds and deployment log.
    // Branch around only GetSafePoint(X, 0, Z) + up * 200. A failed lunar
    // check must return before either the deploy report or the inventory move.
    private static IEnumerable<CodeInstruction> RouteDrop(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var code = new List<CodeInstruction>(instructions);
        var safe = typeof(SpawnPoint).GetMethod(nameof(SpawnPoint.GetSafePoint), new[] { typeof(Vector3) });
        int start = code.FindIndex(i => i.Calls(safe));
        int end = start + 5;
        if (start < 0 || end >= code.Count || !code[start + 2].LoadsConstant(200f) ||
            !code[start + 4].Calls(typeof(Vector3).GetMethod("op_Addition")) || !code[end].IsStloc())
            throw new InvalidOperationException("Stationeers changed the delivery payload release point.");

        var target = generator.DeclareLocal(typeof(Vector3));
        var native = generator.DefineLabel();
        var store = generator.DefineLabel();
        var blocked = generator.DefineLabel();
        code[start].labels.Add(native);
        code[end].labels.Add(store);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        code.InsertRange(start, new[]
        {
            new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(OpCodes.Call, typeof(TideLunarDelivery).GetMethod(nameof(ToMoon), flags)),
            new CodeInstruction(OpCodes.Brfalse, native),
            new CodeInstruction(OpCodes.Ldloca, target),
            new CodeInstruction(OpCodes.Call, typeof(TideLunarDelivery).GetMethod(nameof(TryDrop), flags)),
            new CodeInstruction(OpCodes.Brfalse, blocked),
            new CodeInstruction(OpCodes.Ldloc, target),
            new CodeInstruction(OpCodes.Br, store),
            new CodeInstruction(OpCodes.Ret).WithLabels(blocked)
        });
        return code;
    }

    private static bool TryDrop(Vector3 request, out Vector3 drop)
    {
        drop = default;
        if (!GameManager.RunSimulation || NetworkManager.IsClient || VoxelTerrain.Octree == null ||
            !TideAsteroidTerrain.LunarTerrainLoaded() || !InRange(request.x, request.z) ||
            GridController.World?.RoomController == null) return false;

        float ground = TideLunarSite.SurfaceY(request.x, request.z);
        if (TryColumn(request, ground, VoxelTerrain.GetDensityWorldSpace, out drop, out var path) &&
            !RoomController.IsRoomValid(GridController.World.RoomController.GetRoom(path.center)) &&
            !Physics.CheckBox(path.center, path.extents, Quaternion.identity, Physics.AllLayers, QueryTriggerInteraction.Ignore))
        {
            // Remote structures and players can have inactive colliders.
            foreach (var thing in OcclusionManager.AllThings.Active())
            {
                if (!thing || thing.IsBeingDestroyed || thing.IsCursor || thing is DynamicThing { ParentSlot: not null }) continue;
                float size = Mathf.Max(1.2f, thing.Bounds.size.magnitude);
                if (path.Intersects(new Bounds(thing.CenterPosition, Vector3.one * size)))
                    return Blocked(request);
            }
            return true;
        }
        return Blocked(request);
    }

    private static bool Blocked(Vector3 request)
    {
        Debug.LogWarning($"Miller's Tide kept the delivery in its bay. Check the lunar drop zone at X {request.x}, Z {request.z} for clear, level ground.");
        return false;
    }

    internal static bool TryColumn(Vector3 request, float groundY, Func<Vector3Int, float> density,
        out Vector3 drop, out Bounds path)
    {
        drop = default;
        path = default;
        if (!InRange(request.x, request.z) || !float.IsFinite(groundY)) return false;
        var ground = new Vector3(request.x, groundY, request.z);
        var release = ground + Vector3.up * DropHeight;
        // Do not leave a box floating in vacuum or drifting down the curved rim.
        if (!TideLunarSite.Contains(ground) || TideLunarSite.Gravity(ground).y > -1.5f ||
            TideLunarSite.Gravity(release).y > -1.5f) return false;

        int y = Mathf.FloorToInt(groundY);
        for (int x = Mathf.FloorToInt(request.x - 2); x <= Mathf.CeilToInt(request.x + 2); ++x)
        for (int z = Mathf.FloorToInt(request.z - 2); z <= Mathf.CeilToInt(request.z + 2); ++z)
        {
            if (density(new Vector3Int(x, y - 2, z)) < Solid ||
                density(new Vector3Int(x, y - 1, z)) < Solid) return false;
            for (int h = 0; h <= DropHeight + 2; ++h)
                if (density(new Vector3Int(x, y + h, z)) >= Solid) return false;
        }
        drop = release;
        path = new Bounds(ground + Vector3.up * 5.1f, new Vector3(4f, 10f, 4f));
        return true;
    }

    public void Dispose() => patches.UnpatchSelf();
}
