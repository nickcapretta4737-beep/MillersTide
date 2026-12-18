using System;
using Assets.Scripts;
using HarmonyLib;
using TerrainSystem;
using TerrainSystem.Lods;
using UnityEngine;

namespace MillersTide;

internal sealed class TideAsteroidTerrain : IDisposable
{
    private const int SurfaceLodCeiling = 1023;
    private const int MillerTerrainSize = 4096;
    private const int EmptyTileChecksum = 0;
    private const int CellShift = 8; // The coarsest terrain mesh spans 256 metres.
    private const int CellsPerSide = MillerTerrainSize >> CellShift;
    private const int CellOffset = CellsPerSide / 2;
    private static readonly int[] FieldIndex = IndexFields();

    private readonly record struct SurfaceTileUpgrade(int Index, int Previous, int Lowered, int? Island = null);

    // Published surfaces in order. Only tiles 0 and 45 gain distant islands.
    private static readonly SurfaceTileUpgrade[] SurfaceUpgrade =
    {
        new(0, -1878660104, -1185000954, -1334286336), new(1, -678906111, -535766018),
        new(4, 978458367, -346627066), new(5, 706754040, 1890263295),
        new(8, -1265126906, -1963384071), new(9, -1455958271, 699395590),
        new(12, 1058709241, 834759423), new(13, 443664121, 1341320702),
        new(32, -1988215047, -1432414216), new(33, -1846711294, 1353562106),
        new(36, 365276166, 964808967), new(37, -1984439039, -1477155848),
        new(40, 58578685, 1107840261), new(41, -1081974009, -293456392),
        new(44, 1055642881, -1270914305), new(45, -1016519168, 1761181696, -936369409)
    };

    private readonly Harmony patches = new Harmony(TidePlugin.ModId + ".asteroidterrain");

    internal TideAsteroidTerrain()
    {
        try
        {
            patches.Patch(AccessTools.DeclaredMethod(typeof(LodManager), "OutOfBounds",
                    new[] { typeof(Vector3Int), typeof(int) }),
                postfix: new HarmonyMethod(typeof(TideAsteroidTerrain), nameof(AllowAsteroidLod)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(VoxelTerrain), nameof(VoxelTerrain.IsChecksumValid),
                    new[] { typeof(int[]) }),
                postfix: new HarmonyMethod(typeof(TideAsteroidTerrain), nameof(AcceptKnownTerrainUpgrade)));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // The generator guarantees one body at most per cell, including 32 m of
    // overlap for mesh sampling. Use the same lookup for culling and drawing.
    private static int[] IndexFields()
    {
        var index = new int[CellsPerSide * CellsPerSide];
        for (int i = 0; i < TideAsteroidLayout.Fields.Length; i++)
        {
            Bounds field = TideAsteroidLayout.Fields[i];
            int firstX = ((int)Math.Floor(field.min.x - 32) >> CellShift) + CellOffset;
            int lastX = ((int)Math.Floor(field.max.x + 32) >> CellShift) + CellOffset;
            int firstZ = ((int)Math.Floor(field.min.z - 32) >> CellShift) + CellOffset;
            int lastZ = ((int)Math.Floor(field.max.z + 32) >> CellShift) + CellOffset;
            for (int z = firstZ; z <= lastZ; z++)
                for (int x = firstX; x <= lastX; x++)
                    index[z * CellsPerSide + x] = i + 1;
        }
        return index;
    }

    internal static int FieldAt(Vector3Int chunk)
    {
        int x = (chunk.x >> CellShift) + CellOffset;
        int z = (chunk.z >> CellShift) + CellOffset;
        return (uint)x < CellsPerSide && (uint)z < CellsPerSide ? FieldIndex[z * CellsPerSide + x] - 1 : -1;
    }

    internal static bool TryGetField(Vector3Int chunk, out Bounds field)
    {
        if (chunk.y >= 2048)
        {
            field = TideLunarSite.Terrain;
            return chunk.y >= TideLunarSite.Layer && chunk.y < TideLunarSite.Layer + 512 &&
                chunk.x >= -2048 && chunk.x < 512 && chunk.z >= -2048 && chunk.z < 512;
        }
        int index = FieldAt(chunk);
        field = index < 0 ? default : TideAsteroidLayout.Fields[index];
        return index >= 0;
    }

    private static void AllowAsteroidLod(Vector3Int __0, int __1, ref bool __result)
    {
        if (!__result || __0.y <= SurfaceLodCeiling || __0.y >= TideLunarSite.Layer + 512 || __1 <= 0 || __0.y + __1 < 1792 ||
            !IsMillerTerrain() ||
            (!GameManager.IsBatchMode && !TideAsteroidView.IsReady) ||
            __0.y >= VoxelConstants.Size || __0.x < -VoxelConstants.Offset || __0.x >= VoxelConstants.Offset ||
            __0.z < -VoxelConstants.Offset || __0.z >= VoxelConstants.Offset)
            return;

        // Render and collision LOD requests share this check. Let them reach only the upper
        // chunks touching authored rock, while leaving the rest of low orbit empty.
        if (!TryGetField(__0, out Bounds field)) return;
        Vector3 min = field.min;
        Vector3 max = field.max;
        if (__0.x <= max.x && __0.x + __1 >= min.x &&
            __0.y <= max.y && __0.y + __1 >= min.y &&
            __0.z <= max.z && __0.z + __1 >= min.z)
            __result = false;
    }

    // Never advertise a landing site if the actual base tiles failed to load.
    // Mining and building use the separate mutable terrain, leaving these
    // eight base checksums unchanged throughout a session.
    internal static bool LunarTerrainLoaded()
    {
        var tiles = VoxelTerrain.ReadOnlyOctree?.Octrees;
        if (tiles == null || tiles.Length != 64) return false;
        int swap = TideLunarSite.Legacy ? 2 : 0;
        for (int i = 0; i < TideLunarLayout.Tiles.Length; i++)
            if (tiles[TideLunarLayout.Tiles[i] ^ swap]?.CheckSum != TideLunarLayout.Checksums[i])
                return false;
        return true;
    }

    private static void AcceptKnownTerrainUpgrade(int[] __0, ref bool __result)
    {
        if (__result || !IsMillerTerrain())
            return;

        ReadonlyVoxelOctree[] tiles = VoxelTerrain.ReadOnlyOctree?.Octrees;
        if (__0 == null || tiles == null || __0.Length != tiles.Length || !LunarTerrainLoaded())
            return;

        bool publishedSurfaceUpgrade = IsPublishedSurfaceUpgrade(__0, tiles);
        for (int i = 0; i < tiles.Length; i++)
        {
            ReadonlyVoxelOctree tile = tiles[i];
            if (tile == null)
                return;
            if (__0[i] == tile.CheckSum)
                continue;

            // Only this formerly empty tile can acquire the lunar surface.
            int lunar = Array.IndexOf(TideLunarLayout.Tiles, TideLunarSite.Legacy ? i ^ 2 : i);
            if (lunar >= 0 && __0[i] == EmptyTileChecksum && tile.CheckSum == TideLunarLayout.Checksums[lunar])
                continue;

            // Keep native delta loading so edits remain authoritative over the changed base terrain.
            if (publishedSurfaceUpgrade && Array.Exists(SurfaceUpgrade, surface => surface.Index == i))
                continue;

            // Older Miller worlds used either empty orbital tiles or one rock per tile.
            // Accept only the published predecessor for this slot, never arbitrary terrain.
            int asteroidTile = Array.IndexOf(TideAsteroidLayout.Tiles, i);
            if (asteroidTile < 0 ||
                (__0[i] != EmptyTileChecksum && __0[i] != TideAsteroidLayout.PreviousTileChecksums[asteroidTile]) ||
                tile.CheckSum != TideAsteroidLayout.TileChecksums[asteroidTile])
                return;
        }
        __result = true;
    }

    private static bool IsPublishedSurfaceUpgrade(int[] saved, ReadonlyVoxelOctree[] tiles)
    {
        bool original = true, lowered = true;
        foreach (SurfaceTileUpgrade surface in SurfaceUpgrade)
        {
            if (tiles[surface.Index]?.CheckSum != (surface.Island ?? surface.Lowered))
                return false;
            original &= saved[surface.Index] == surface.Previous;
            lowered &= saved[surface.Index] == surface.Lowered;
        }
        return original || lowered;
    }

    private static bool IsMillerTerrain() => VoxelConstants.Size == MillerTerrainSize &&
        WorldSetting.Current?.Id == TidePlugin.WorldId;

    public void Dispose() => patches.UnpatchSelf();
}
