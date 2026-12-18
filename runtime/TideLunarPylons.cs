using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using Objects.Electrical;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

// Use the native ground ↔ orbital cable bridge, including pairing, switching,
// saving and power/data sharing. Each surface needs its own clear sky.
internal sealed class TideLunarPylons : IDisposable
{
    private readonly Harmony patches = new(TidePlugin.ModId + ".lunarPylons");

    internal TideLunarPylons()
    {
        try
        {
            var placement = AccessTools.DeclaredMethod(typeof(MicrowavePylon), nameof(MicrowavePylon.CanConstruct), Type.EmptyTypes);
            var clearance = AccessTools.DeclaredMethod(typeof(MicrowavePylon), "IsClearancePathBlocked",
                new[] { typeof(long).MakeByRefType() });
            patches.Patch(placement, transpiler: new HarmonyMethod(typeof(TideLunarPylons), nameof(AdjustPlacement)));
            patches.Patch(clearance, transpiler: new HarmonyMethod(typeof(TideLunarPylons), nameof(AdjustClearance)));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // Change the result of just this location test. Expanding the global
    // bounds would also move the game's randomly deployed orbital mounts.
    private static IEnumerable<CodeInstruction> AdjustPlacement(IEnumerable<CodeInstruction> instructions)
    {
        var contains = AccessTools.DeclaredMethod(typeof(Bounds), nameof(Bounds.Contains), new[] { typeof(Vector3) });
        int hits = 0;
        foreach (var op in instructions)
        {
            yield return op;
            if (!op.Calls(contains)) continue;
            ++hits;
            yield return new CodeInstruction(OpCodes.Ldarg_0);
            yield return new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(TideLunarPylons), nameof(InOrbit)));
        }
        if (hits != 1) throw new InvalidOperationException("Microwave pylon placement check changed.");
    }

    // The game uses IsOrbital twice here, to choose the vertical ray and
    // to skip terrain for downward-facing pylons. A lunar base needs both
    // the upward structure check and the voxel check, just like a ground base.
    private static IEnumerable<CodeInstruction> AdjustClearance(IEnumerable<CodeInstruction> instructions)
    {
        var orbital = AccessTools.DeclaredPropertyGetter(typeof(MicrowavePylon), "IsOrbital");
        var raycast = AccessTools.DeclaredMethod(typeof(VoxelTerrain), nameof(VoxelTerrain.OctreeRaycast),
            new[] { typeof(Vector3), typeof(Vector3) });
        int hits = 0, terrainChecks = 0;
        foreach (var op in instructions)
        {
            if (op.Calls(raycast))
            {
                ++terrainChecks;
                op.opcode = OpCodes.Call;
                op.operand = AccessTools.DeclaredMethod(typeof(TideLunarPylons), nameof(TerrainBlocksSky));
            }
            yield return op;
            if (!op.Calls(orbital)) continue;
            ++hits;
            yield return new CodeInstruction(OpCodes.Ldarg_0);
            yield return new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(TideLunarPylons), nameof(LookDown)));
        }
        if (hits != 2 || terrainChecks != 1) throw new InvalidOperationException("Microwave pylon clearance check changed.");
    }

    // Low Orbit checks structures within 1 km, but its voxel ray can reach
    // the underside of the lunar layer through clear sky on Miller.
    private static bool TerrainBlocksSky(VoxelTerrain terrain, Vector3 origin, Vector3 direction)
    {
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId || direction.y <= 0f)
            return terrain.OctreeRaycast(origin, direction);
        return terrain.OctreeRaycast(origin, direction, out Vector3? hit) &&
               (!hit.HasValue || hit.Value.y - origin.y <= 1000f);
    }

    internal static bool LunarEnd(Vector3 position) =>
        WorldManager.CurrentWorldId == TidePlugin.WorldId && TideLunarSite.Contains(position);

    private static bool InOrbit(bool native, MicrowavePylon pylon) => native || LunarEnd(pylon.ThingTransformPosition);
    private static bool LookDown(bool orbital, MicrowavePylon pylon) => orbital && !LunarEnd(pylon.CenterPosition);

    public void Dispose() => patches.UnpatchSelf();
}
