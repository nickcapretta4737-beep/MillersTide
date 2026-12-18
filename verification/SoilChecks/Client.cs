using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using HarmonyLib;
using MillersTide;
using TerrainSystem;
using UnityEngine;
using static TerrainSystem.VoxelTerrain;

internal static class ClientChecks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal static void ClientColors()
    {
        var hooks = new Harmony();
        TideSoilClient.Register(hooks);
        Check(hooks.BeforeEdit != null && hooks.AfterJoin != null, "Missing live or join soil patch");
        TideSoilClient.Reset();
        Octree = new VoxelOctree();
        Writes.Clear();
        GridController.World = new GridController();
        NetworkManager.IsClient = true;
        NetworkManager.IsServer = false;
        GameManager.GameState = GameState.Running;
        WorldManager.CurrentWorldId = TidePlugin.WorldId;
        Debug.Warnings.Clear();
        WorldSetting.Current.StartConditionData = new();
        LiveChanges(hooks.BeforeEdit);
        RemoteWithoutStart(hooks.BeforeEdit);
        JoinSnapshot(hooks.AfterJoin);
        Check(Debug.Warnings.Count == 0, string.Join(Environment.NewLine, Debug.Warnings));
    }

    private static void LiveChanges(Func<Vector3Int, byte, bool> prefix)
    {
        // The native packet contains octree coordinates and one density byte, no soil type.
        bool UseNative(Vector3Int p, byte density) => prefix(p + VoxelConstants.OriginOffsetInt, density);
        Vector3Int empty = new(-43, 18, 95), partial = new(55, 19, -72), edge = new(-44, 21, -83);
        Edit(empty);
        Edit(partial, 36, Original(partial).NodeType);
        Edit(edge, 9); // Missing material after a density-only packet.
        foreach (var p in new[] { empty, partial, edge })
        {
            var target = Original(p);
            Check(!UseNative(p, target.Density), $"Native removal ran after restoring {p}");
            Check(GetNodeInfoWorldSpace(p) == target, $"Wrong live material or density at {p}");
            Check(UseNative(p, target.Density), "Duplicate edit was reapplied");
        }

        Vector3Int hole = new(28, 15, 4), custom = new(64, 15, 24), bedrock = new(8, 1, 8);
        Edit(hole);
        Edit(custom, 64, VoxelNodeType.Dirt);
        Edit(bedrock);
        Check(UseNative(hole, 0) && UseNative(hole, 240), "Intercepted removal or non-native fill");
        Check(UseNative(partial, 1) && UseNative(custom, 255), "Intercepted mining or custom material");
        Check(UseNative(bedrock, 255) && UseNative(new(0, 1990, 0), 255), "Restored outside the surface layer");
        Check(UseNative(new(812, 18, 641), 255), "Intercepted an unmodified sample");
        Check(prefix(new(-1, 18, 1), 255) && prefix(new(1, 18, 4096), 255), "Accepted invalid octree coordinates");
        NetworkManager.IsServer = true;
        Check(UseNative(hole, 255), "Intercepted host edit");
        NetworkManager.IsServer = false;
        NetworkManager.IsClient = false;
        Check(UseNative(hole, 255), "Intercepted offline edit");
        NetworkManager.IsClient = true;
        WorldManager.CurrentWorldId = "Mars";
        Check(UseNative(hole, 255), "Intercepted another world's edit");
        WorldManager.CurrentWorldId = TidePlugin.WorldId;
        Check(Writes.SequenceEqual(new[] { empty, partial, edge }), "Extra client density writes");
    }

    private static void RemoteWithoutStart(Func<Vector3Int, byte, bool> prefix)
    {
        // The join packet supplies the world ID but no starting loadout.
        WorldSetting.Current.StartConditionData = null;
        Vector3Int point = new(-55, 19, 78);
        var target = Original(point);
        Edit(point);
        int before = Writes.Count;
        ClientEffects.Clear();
        Check(!prefix(point + VoxelConstants.OriginOffsetInt, target.Density),
            "A missing start condition fell back to the native mining event after a server refill.");
        Check(Writes.Count == before + 1 && Writes[^1] == point && GetNodeInfoWorldSpace(point) == target,
            "Remote refill changed the wrong voxel or applied the same edit twice.");
        Check(ClientEffects.SequenceEqual(new[] { ("air", point), ("mesh", point), ("add", point) }),
            "Missing or repeated client air, mesh or room update.");
        Check(Debug.Warnings.Count == 0 && WorldSetting.Current.StartConditionData == null,
            "Client refill issued a warning or changed the world preset.");
    }

    private static void JoinSnapshot(Action postfix)
    {
        // Simulate a rejoin after the preceding live edits. WriteNode and ReadNode
        // preserve shape, flags and densities while dropping all material bytes.
        Vector3Int compressed = new(-40, 12, -64), dug = new(102, 18, 81), mound = new(30, 24, 68);
        Vector3Int left = new(-120, 20, 18), orbital = new(120, 1990, 18);
        Edit(compressed, 255, Original(compressed).NodeType, size: 4);
        Vector3Int deep = new(-88, 0, -88), bedrock = new(11, 1, 91);
        Edit(deep, 255, Original(deep).NodeType, size: 8);
        Edit(bedrock, 255, Original(bedrock).NodeType);
        Edit(dug);
        Edit(mound, 255, VoxelNodeType.Dirt);
        Edit(left, 32, Original(left).NodeType);
        Edit(orbital, 255, Original(orbital).NodeType);
        var restored = Writes.ToArray();
        var source = Octree;
        Octree = new VoxelOctree();
        CopyDensityOnly(source.Root, Octree.Root);
        Writes.Clear();
        Vector3Int custom = new(91, 17, 30);
        Edit(custom, 255, VoxelNodeType.Dirt); // Already has an explicit material.

        // Joining clients receive the octree before normal simulation starts.
        GameManager.GameState = GameState.Loading;
        GridController.World = null;
        WorldManager.CurrentWorldId = "Mars";
        postfix();
        Check(Octree.Locate(compressed).NodeType == VoxelNodeType.None, "Recolored a different world");
        WorldManager.CurrentWorldId = TidePlugin.WorldId;
        NetworkManager.IsServer = true;
        postfix();
        Check(Octree.Locate(compressed).NodeType == VoxelNodeType.None, "Recolored a server snapshot");
        NetworkManager.IsServer = false;
        postfix();
        postfix();
        foreach (var p in restored)
            Check(GetNodeInfoWorldSpace(p) == Original(p), $"Rejoin lost the original soil at {p}");
        var block = Octree.Locate(compressed);
        Check(block.Depth == 10 && block.IsLeaf && block.Density == 255 &&
            block.NodeType == Original(compressed).NodeType, "Compressed soil was split or recolored incorrectly");
        Check(GetNodeInfoWorldSpace(dug) == default && GetNodeInfoWorldSpace(mound) == new NodeInfo(255, VoxelNodeType.None),
            "Join filled an empty hole or recolored a raised mound");
        Check(GetNodeInfoWorldSpace(left) == new NodeInfo(32, Original(left).NodeType) &&
            GetNodeInfoWorldSpace(orbital) == new NodeInfo(255, VoxelNodeType.None), "Wrong partial edge or orbital material");
        Check(GetNodeInfoWorldSpace(deep + new Vector3Int(0, 7, 0)) == Original(deep) &&
            GetNodeInfoWorldSpace(bedrock).NodeType == VoxelNodeType.None, "Wrong compressed or bedrock material");
        Check(GetNodeInfoWorldSpace(custom) == new NodeInfo(255, VoxelNodeType.Dirt) && Writes.Count == 0,
            "Join replaced custom material or wrote terrain density");
    }

    private static void CopyDensityOnly(Node source, Node target)
    {
        target.Depth = source.Depth;
        target.IsModified = source.IsModified;
        if (source.IsLeaf) { target.Density = source.Density; return; }
        target.Children = new Node[8];
        for (int i = 0; i < 8; i++)
            CopyDensityOnly(source.Children[i], target.Children[i] = new Node { Parent = target });
    }
}

internal sealed class WorldSetting
{
    internal static readonly WorldSetting Current = new();
    internal object StartConditionData;
}

namespace Assets.Scripts.Networking
{
    internal static class NetworkManager { public static bool IsClient, IsServer; }
}

namespace Assets.Scripts.GridSystem
{
    internal enum GameState { Loading, Running, Paused }
}

namespace Assets.Scripts
{
    internal static class GameManager { public static GameState GameState; }
    internal static class WorldManager { public static string CurrentWorldId; }
}

namespace MillersTide
{
    internal static class TidePlugin { public const string WorldId = "MillerTide", Version = "test"; }
}

namespace UnityEngine
{
    internal static class Debug
    {
        public static readonly List<string> Warnings = new();
        public static void Log(string _) { }
        public static void LogWarning(string warning) => Warnings.Add(warning);
    }
}

namespace HarmonyLib
{
    // Capture the actual callbacks registered by the production code.
    internal static class AccessTools
    {
        public static MethodInfo DeclaredMethod(Type type, string name, Type[] args = null) =>
            type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static |
                BindingFlags.Instance | BindingFlags.DeclaredOnly, args ?? Type.EmptyTypes);
    }
    internal sealed record HarmonyMethod(Type Type, string Name)
    {
        public T Callback<T>() where T : Delegate =>
            Type.GetMethod(Name, BindingFlags.Static | BindingFlags.NonPublic).CreateDelegate<T>();
    }
    internal sealed class Harmony
    {
        public Func<Vector3Int, byte, bool> BeforeEdit;
        public Action AfterJoin;
        public void Patch(MethodInfo method, HarmonyMethod prefix = null, HarmonyMethod postfix = null)
        {
            if (method.Name == "Execute") BeforeEdit = prefix.Callback<Func<Vector3Int, byte, bool>>();
            if (method.Name == "DeSerializeOnJoin") AfterJoin = postfix.Callback<Action>();
        }
    }
}
