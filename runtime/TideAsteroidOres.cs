using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Assets.Scripts;
using HarmonyLib;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

internal sealed class TideAsteroidOres : IDisposable
{
    private const int ClusterSize = 32;
    private const int MinimumOrbitalHeight = 1500;
    private const byte SolidDensity = 128;
    private const int VeinDirectionSlots = 27;
    private static readonly Dictionary<Vector3Int, (Vector3Int Position, string VeinId)[]> LegacyDeposits =
        TideAsteroidLayout.LegacyDeposits.GroupBy(deposit => ClusterOrigin(deposit.Position))
            .ToDictionary(group => group.Key, group => group.ToArray());
    private static readonly Dictionary<Vector3Int, (Vector3Int Root, string VeinId, string PackedOffsets)[]> OrePatches =
        TideAsteroidLayout.OrePatches.Concat(TideLunarLayout.OrePatches).GroupBy(patch => ClusterOrigin(patch.Root))
            .ToDictionary(group => group.Key, group => group.ToArray());

    private static ConstructorInfo createVein;
    private static AccessTools.FieldRef<Vein, Minable[]> nativeMinables;
    private static Action<Vein> calculateBounds;
    private static Action<Vein> indexMinables;
    private readonly Harmony patches = new Harmony(TidePlugin.ModId + ".asteroid-ores");

    internal TideAsteroidOres()
    {
        var generate = AccessTools.DeclaredMethod(typeof(VeinCluster), nameof(VeinCluster.Generate), new[] { typeof(Vector3Int) })
            ?? throw new MissingMethodException("Stationeers' asteroid ore seeding hook could not be found.");
        createVein = AccessTools.DeclaredConstructor(typeof(Vein), new[] { typeof(VeinTemplate) })
            ?? throw new MissingMethodException("Stationeers' vein constructor could not be found.");
        nativeMinables = AccessTools.FieldRefAccess<Vein, Minable[]>("_minables");
        calculateBounds = BindVeinMethod("GenerateBounds");
        indexMinables = BindVeinMethod("PopulateLookup");
        try
        {
            TideAsteroidIce.Register(patches);
            patches.Patch(generate, prefix: new HarmonyMethod(typeof(TideAsteroidOres), nameof(SeedAsteroidCluster)));
        }
        catch
        {
            patches.UnpatchSelf();
            throw;
        }
    }

    private static bool SeedAsteroidCluster(Vector3Int __0)
    {
        if (__0.y < MinimumOrbitalHeight || WorldManager.CurrentWorldId != TidePlugin.WorldId || !IsAsteroidCluster(__0))
            return true;

        if (VoxelTerrain.ReadOnlyOctree == null)
            return false;

        if (VeinCluster.GetCluster(__0, out VeinCluster cluster))
        {
            if (cluster.Status != VeinClusterStatus.Partial)
                return false;
        }
        else
        {
            cluster = new VeinCluster(__0);
            if (!VeinCluster.Register(cluster))
                return false;
        }

        // Let the same native deduplication pass finish loaded and newly generated veins.
        cluster.Status = VeinClusterStatus.Generating;
        SeedLegacyRoots(__0);
        if (OrePatches.TryGetValue(TideLunarSite.LayoutRoot(__0), out var patchesInCluster))
        {
            foreach (var patch in patchesInCluster)
                SeedOrePatch(TideLunarSite.WorldRoot(patch.Root), patch.VeinId, patch.PackedOffsets);
        }
        return false;
    }

    private static void SeedLegacyRoots(Vector3Int clusterOrigin)
    {
        if (!LegacyDeposits.TryGetValue(clusterOrigin, out var deposits))
            return;
        float[] weights = null;
        foreach (var deposit in deposits)
        {
            Vector3Int position = deposit.Position;
            if (VoxelTerrain.GetReadonlyDensityWorldSpace(position) < SolidDensity || HasRoot(position))
                continue;

            VeinGenerationData data = DataCollection.Get<VeinGenerationData>(deposit.VeinId);
            if (data == null)
                continue;

            weights ??= new float[VeinDirectionSlots];
            var template = new VeinTemplate(data, position, clusterOrigin);
            Vein.Generate(template, new System.Random(template.GetSeed(WorldManager.Seed)), weights);
        }
    }

    private static void SeedOrePatch(Vector3Int root, string veinId, string packedOffsets)
    {
        if (HasRoot(root))
            return;

        VeinGenerationData data = DataCollection.Get<VeinGenerationData>(veinId);
        if (data == null)
            return;

        // These seams use authored native Minable coordinates so every root exposes several
        // nodes. Register them the same way as stock generated veins so mining and saves own them.
        byte[] offsets = Convert.FromBase64String(packedOffsets);
        var minables = new Minable[offsets.Length / 3];
        // The native lookup maps surface density 128 to exactly 0.5f.
        float solid = VoxelTerrain.DensityToFloat(SolidDensity);
        bool hasOre = false;
        for (int i = 0; i < minables.Length; i++)
        {
            byte x = offsets[3 * i];
            byte y = offsets[3 * i + 1];
            byte z = offsets[3 * i + 2];
            Vector3Int position = Minable.WorldPositionInt(x, y, z, root);
            // Consult the live octree so an existing mine or dug-out base never regains ore in air.
            bool intact = VoxelTerrain.GetDensityWorldSpace(position) >= solid;
            minables[i] = new Minable(x, y, z, 0, intact);
            hasOre |= intact;
        }
        if (!hasOre)
            return;

        Vein.Register(CreateVein(data, root, minables));
    }

    internal static Vein CreateVein(VeinGenerationData data, Vector3Int root, Minable[] minables)
    {
        var vein = (Vein)createVein.Invoke(new object[] { new VeinTemplate(data, root, ClusterOrigin(root)) });
        nativeMinables(vein) = minables;
        calculateBounds(vein);
        indexMinables(vein);
        return vein;
    }

    private static Action<Vein> BindVeinMethod(string name) =>
        (Action<Vein>)(AccessTools.DeclaredMethod(typeof(Vein), name) ??
            throw new MissingMethodException(typeof(Vein).FullName, name)).CreateDelegate(typeof(Action<Vein>));

    private static bool HasRoot(Vector3Int position)
    {
        if (!Vein.TryGetVeinsAtPosition(position, out var veins))
            return false;

        // The native save restores even fully mined roots. Never replace them with new ore.
        lock (veins)
        {
            foreach (Vein vein in veins)
            {
                if (vein.VeinWorldPosition == position)
                    return true;
            }
        }

        return false;
    }

    private static Vector3Int ClusterOrigin(Vector3Int position)
    {
        const int clusterMask = ~(ClusterSize - 1);
        return new Vector3Int(position.x & clusterMask, position.y & clusterMask, position.z & clusterMask);
    }

    private static bool IsAsteroidCluster(Vector3Int origin)
    {
        if (!TideAsteroidTerrain.TryGetField(origin, out Bounds field))
            return false;
        var bounds = new Bounds((Vector3)origin + Vector3.one * (ClusterSize / 2f), Vector3.one * ClusterSize);
        return field.Intersects(bounds);
    }

    public void Dispose() => patches.UnpatchSelf();
}
