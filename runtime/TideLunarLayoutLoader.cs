using System;
using System.IO;
using Assets.Scripts.Networking;
using Assets.Scripts.Serialization;
using HarmonyLib;
using LaunchPadBooster.Networking;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

// Select the base terrain before native delta loading. Old worlds retain their
// existing coordinates for tunnels, mined veins, buildings and landing pads.
internal sealed class TideLunarLayoutLoader : IDisposable, IJoinPrefixSerializer
{
    // Both 0.2.0 and 0.2.1 shipped this exact set of 64 base tile checksums.
    // Player edits are in terrain.dat and do not change this header.
    private static readonly int[] LegacyHeader =
    {
        -1334286336, -535766018, 1984503735, -1333180225, -346627066, 1890263295, -91671185, 695515217,
        -1963384071, 699395590, 464997100, -1614718013, 834759423, 1341320702, -2036730454, -1666650560,
        1956274462, -1437841229, 0, 0, -711521627, 1426920047, 0, 0,
        -850488666, 0, 0, 0, 1556799113, 0, 0, 0,
        -1432414216, 1353562106, -1394261361, 1372472064, 964808967, -1477155848, 531469776, -1482869585,
        1107840261, -293456392, -1013235780, 405858401, -1270914305, -936369409, 334788482, -1932767841,
        -1329384066, 835402809, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0
    };

    private static IModNetworking network;
    private static volatile bool legacySave;
    private static volatile bool legacyJoin;
    private readonly Harmony patches = new(TidePlugin.ModId + ".lunarLayout");

    internal TideLunarLayoutLoader()
    {
        try
        {
            patches.Patch(AccessTools.DeclaredMethod(typeof(VoxelTerrain), nameof(VoxelTerrain.LoadTerrain),
                    new[] { typeof(TerrainSettings), typeof(bool) }),
                prefix: new HarmonyMethod(typeof(TideLunarLayoutLoader), nameof(BeginLoad)));
            // The native job constructor replaces absent paths with null and
            // schedules the workers by file size. Redirect before both steps.
            patches.Patch(AccessTools.DeclaredConstructor(typeof(LoadTerrainJob),
                    new[] { typeof(string), typeof(ReadonlyVoxelOctree) }),
                prefix: new HarmonyMethod(typeof(TideLunarLayoutLoader), nameof(SelectTile)));
            network ??= new LaunchPadBooster.Mod(TidePlugin.ModId + ".lunarLayout", "1").Networking;
            network.JoinPrefixSerializer = this;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal static void OnRead(XmlSaveLoad.WorldData world, string landing = null) =>
        legacySave = world?.WorldSetting?.Id == TidePlugin.WorldId &&
            (world.TerrainChunkChecksums.AsSpan().SequenceEqual(LegacyHeader) || MissingLegacyMoon(world, landing));

    // 0.2.2 could save the empty, pre-lunar header after loading a lower Moon.
    // Recover only when the validated landing receipt matches the original
    // orbital mount in this exact save. Ordinary pre-lunar maps stay raised.
    private static bool MissingLegacyMoon(XmlSaveLoad.WorldData world, string landing)
    {
        int[] saved = world.TerrainChunkChecksums;
        if (saved == null || saved.Length != LegacyHeader.Length || landing?.Length != 32 ||
            !long.TryParse(landing.Substring(0, 16), System.Globalization.NumberStyles.HexNumber, null, out long id) ||
            id <= 0) return false;
        for (int i = 0; i < saved.Length; ++i)
            if (saved[i] != (Array.IndexOf(TideLunarLayout.Tiles, i + 2) >= 0 ? 0 : LegacyHeader[i]))
                return false;
        var pad = world.GetThings()?.Find(t => t != null && t.ReferenceId == id &&
            t.PrefabName == "StructureLaunchMountOrbital");
        if (pad == null) return false;
        Vector3 offset = pad.WorldPosition - new Vector3(-767f, 2361f, -767f);
        static bool Arm(float v) => Mathf.Abs(v - 52f) < 0.1f || Mathf.Abs(v + 54f) < 0.1f;
        return Mathf.Abs(offset.y) < 0.1f && ((Mathf.Abs(offset.x) < 0.1f && Arm(offset.z)) ||
            (Mathf.Abs(offset.z) < 0.1f && Arm(offset.x)));
    }

    // LaunchPad reads this length-delimited mod section before the client's
    // LoadTerrain call. Native world, seed and game mode fields are untouched.
    public void SerializeJoinPrefix(RocketBinaryWriter writer) =>
        writer.WriteBoolean(WorldSetting.Current?.Id == TidePlugin.WorldId && TideLunarSite.Legacy);

    public void DeserializeJoinPrefix(RocketBinaryReader reader) => legacyJoin = reader.ReadBoolean();

    private static void BeginLoad(TerrainSettings __0, bool __1)
    {
        bool legacy = NetworkManager.IsClient ? legacyJoin : legacySave;
        legacySave = legacyJoin = false;
        TideLunarSite.SelectLayout(!__1 && legacy && __0?.Size == 4096 && WorldSetting.Current?.Id == TidePlugin.WorldId);
    }

    // The vertical 1024 m step toggles bit 1 of the tile index. Swap file
    // paths only, so each native tree keeps its own index and partner links.
    // The absent lower files give the upper layer native empty chunks.
    private static void SelectTile(ref string __0, ReadonlyVoxelOctree __1)
    {
        if (!TideLunarSite.Legacy || __1 == null || string.IsNullOrEmpty(__0)) return;
        int index = __1.Index;
        var tiles = VoxelTerrain.ReadOnlyOctree?.Octrees;
        if (tiles == null || (uint)index >= tiles.Length || !ReferenceEquals(tiles[index], __1) ||
            Array.IndexOf(TideLunarLayout.Tiles, index | 2) < 0) return;

        string file = Path.GetFileName(__0);
        if (string.Equals(file, $"Terrain{index}.dat", StringComparison.OrdinalIgnoreCase))
            __0 = __0.Substring(0, __0.Length - file.Length) + $"Terrain{index ^ 2}.dat";
    }

    public void Dispose()
    {
        if (network?.JoinPrefixSerializer == this) network.JoinPrefixSerializer = null;
        patches.UnpatchSelf();
        legacySave = legacyJoin = false;
        TideLunarSite.SelectLayout(false);
    }
}
