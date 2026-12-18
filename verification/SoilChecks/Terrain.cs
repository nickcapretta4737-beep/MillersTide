using Assets.Scripts;
using UnityEngine;

namespace TerrainSystem;

[Flags]
internal enum VoxelNodeType : byte { None = 0, Crust = 1, Dirt = 2, Macro = 4, Bedrock = 8 }
internal readonly record struct NodeInfo(byte Density, VoxelNodeType NodeType);

internal static class VoxelConstants
{
    public const int Size = 4096;
    public const int Offset = Size / 2;
    public static readonly Vector3Int OriginOffsetInt = new(Offset, 0, Offset);
    public static readonly Vector3 TerrainMeshOffset = new(0.499f, 0.499f, 0.499f);
}

internal class Node
{
    private byte density;
    private VoxelNodeType material;
    public Node Parent;
    public byte Depth;
    public Node[] Children;
    public bool IsLeaf => Children == null;
    public bool IsModified;
    public byte Density
    {
        get => IsLeaf ? density : (byte)(Children.Sum(n => n.Density) / 8);
        set => density = value;
    }
    public VoxelNodeType NodeType
    {
        get => IsLeaf ? material : Children.Aggregate(VoxelNodeType.None, (v, n) => v | n.NodeType);
        set => material = value;
    }
}

// Model only the saved edits. Unmodified siblings read from the original terrain.
// Splitting a saved uniform leaf must retain all eight children's current values.
internal sealed class VoxelOctree
{
    public int MaxDepth => 12;
    public readonly Node Root = new();

    public void SetDensity(Vector3 oct, byte density, bool setType, VoxelNodeType type)
    {
        var pos = VoxelTerrain.OctreeToWorldSpace(Vector3Int.FloorToInt(oct));
        if (!setType || new NodeInfo(density, type) != VoxelTerrain.Original(pos))
            throw new InvalidOperationException("Unexpected client material or density.");
        VoxelTerrain.Writes.Add(pos);
        VoxelTerrain.Edit(pos, density, type);
    }

    public NodeInfo Get(Vector3Int oct, out Node foundNode, int desiredDepth)
    {
        foundNode = Locate(VoxelTerrain.OctreeToWorldSpace(oct), size: 1 << (MaxDepth - desiredDepth));
        return new NodeInfo(foundNode.Density, foundNode.NodeType);
    }

    public Node Locate(Vector3Int pos, bool edit = false, int size = 1)
    {
        var p = pos + VoxelConstants.OriginOffsetInt;
        var node = Root;
        for (int half = VoxelConstants.Size / 2; half >= size; half >>= 1)
        {
            if (node.IsLeaf)
            {
                if (!edit)
                    break;
                var density = node.Density;
                var material = node.NodeType;
                node.Children = new Node[8];
                for (int i = 0; i < 8; i++)
                    node.Children[i] = new Node
                    {
                        Parent = node, Depth = (byte)(node.Depth + 1),
                        IsModified = node.IsModified, Density = density, NodeType = material
                    };
            }
            if (edit)
                node.IsModified = true;
            int index = ((p.x & half) == 0 ? 0 : 1) | ((p.y & half) == 0 ? 0 : 2) | ((p.z & half) == 0 ? 0 : 4);
            node = node.Children[index];
        }
        return node;
    }
}

internal sealed class OctTreeCluster
{
    public NodeInfo Get(Vector3Int oct, sbyte depth)
    {
        if (depth is < 1 or > 12 || (uint)oct.x >= 4096 || (uint)oct.y >= 4096 || (uint)oct.z >= 4096)
            throw new InvalidOperationException("Out-of-bounds read or incorrect sample depth.");
        if (depth < 12)
        {
            // Aligned branches in this flat fixture differ only between the two Y halves.
            var lower = Get(oct, (sbyte)(depth + 1));
            var upper = Get(oct + new Vector3Int(0, 1 << (11 - depth), 0), (sbyte)(depth + 1));
            return new NodeInfo((byte)((lower.Density + upper.Density) / 2), lower.NodeType | upper.NodeType);
        }
        // BuildWorld.mjs density ramp for a flat 20.5 m shore, with adjacent silt and shale.
        int y = oct.y;
        if (y == 1990)
            return new NodeInfo(255, VoxelNodeType.Macro | VoxelNodeType.Crust);
        int density = Math.Clamp((int)((0.5 + (20.5 - y - 0.5) * 0.25) * 255), 0, 255);
        var material = oct.x < VoxelConstants.Offset ? VoxelNodeType.Dirt : VoxelNodeType.Crust;
        return new NodeInfo((byte)density, density == 0 ? VoxelNodeType.None : material | VoxelNodeType.Macro);
    }
}

internal static class VoxelTerrain
{
    // Harmony targets, invoked through the captured patches in ClientChecks.
    public readonly struct VoxelChangeEvent { private void Execute() { } }
    public static void DeSerializeOnJoin() { }
    public static VoxelOctree Octree;
    public static readonly OctTreeCluster ReadOnlyOctree = new();
    public static readonly List<Vector3Int> Writes = new();
    public static readonly List<(string, Vector3Int)> ClientEffects = new();
    public static void UpdateCanAirPass(Vector3 point) => ClientEffects.Add(("air", Vector3Int.FloorToInt(point)));
    public static void ApplyVoxelWorldEffects(Vector3 point, RoomChangeSource source) =>
        ClientEffects.Add((source == RoomChangeSource.VoxelAdd ? "add" : "remove", Vector3Int.FloorToInt(point)));
    public static Vector3Int OctreeToWorldSpace(Vector3Int pos) => pos - VoxelConstants.OriginOffsetInt;

    public static NodeInfo Original(Vector3Int p) => ReadOnlyOctree.Get(p + VoxelConstants.OriginOffsetInt, 12);

    public static void Edit(Vector3Int p, byte density = 0, VoxelNodeType type = VoxelNodeType.None, int size = 1)
    {
        var node = Octree.Locate(p, true, size);
        node.IsModified = true;
        node.Density = density;
        node.NodeType = type;
    }

    public static NodeInfo GetNodeInfoWorldSpace(Vector3 pos)
    {
        var p = Vector3Int.FloorToInt(pos);
        var node = Octree.Locate(p);
        return node.IsModified ? new NodeInfo(node.Density, node.NodeType) : Original(p);
    }

    public static void SetDensityWorldSpace(Vector3 worldPosition, float density, RoomChangeSource source,
        bool dirtyLods = true, bool setNodeType = false, VoxelNodeType voxelType = VoxelNodeType.None)
    {
        var p = Vector3Int.FloorToInt(worldPosition);
        var target = new NodeInfo((byte)(density * 255f), voxelType);
        if (source != RoomChangeSource.VoxelAdd || !dirtyLods || !setNodeType ||
            target != Original(p) || target.Density <= GetNodeInfoWorldSpace(p).Density)
            throw new InvalidOperationException($"Unexpected terrain write at {p} to {target}.");
        Writes.Add(p);
        Edit(p, target.Density, target.NodeType);
        // The game checks StartConditionData.IdHash after writing the voxel.
        if (Assets.Scripts.Networking.NetworkManager.IsClient && WorldSetting.Current.StartConditionData == null)
            throw new NullReferenceException("No start condition on the joining client.");
    }
}

// The native vein data persists separately. Deliberately expose no reseed or mining API.
internal sealed class Vein
{
    public static readonly Dictionary<Vector3Int, Vein> Active = new();
    public static Vein GetVeinAtPosition(Vector3 p) => Active.GetValueOrDefault(Vector3Int.FloorToInt(p));
}
