using System;
using HarmonyLib;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

internal sealed class OreGeneration : IDisposable
{
    private readonly Harmony patches = new Harmony(TidePlugin.ModId + ".ore");

    internal OreGeneration()
    {
        var generate = AccessTools.DeclaredMethod(typeof(VeinCluster), nameof(VeinCluster.Generate),
            new[] { typeof(Vector3Int) });
        if (generate == null)
            throw new MissingMethodException("Stationeers' vein cluster generator could not be found.");

        try
        {
            patches.Patch(generate, prefix: new HarmonyMethod(typeof(OreGeneration), nameof(SkipOutsideTerrain)));
        }
        catch
        {
            patches.UnpatchSelf();
            throw;
        }
    }

    private static bool SkipOutsideTerrain(Vector3Int __0)
    {
        if (WorldSetting.Current?.Data?.Id != TidePlugin.WorldId)
            return true;

        // A request below Y=0 claims the same native cluster key as the first 32 m of real rock.
        // Check the unclamped coordinates before the native generator registers the cluster.
        Vector3Int position = VoxelTerrain.WorldToOctreeSpace(__0);
        int size = VoxelConstants.Size;
        return IsInside(position.x, size) && IsInside(position.y, size) && IsInside(position.z, size);
    }

    private static bool IsInside(int coordinate, int size) => coordinate >= 0 && coordinate < size;

    public void Dispose() => patches.UnpatchSelf();
}
