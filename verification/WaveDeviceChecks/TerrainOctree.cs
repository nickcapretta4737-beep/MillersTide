using UnityEngine;

namespace TerrainSystem;

internal readonly record struct NodeInfo(byte Density, int Depth);
internal sealed class Node { public bool IsModified; }

internal sealed class VoxelOctree
{
    public const int FullDepth = 12;
    public int MaxDepth => FullDepth;
    public readonly Node Root = new();
    public Func<Vector3Int, int> Depth = _ => FullDepth;
    public readonly Dictionary<Vector3Int, byte> Edits = [];
    public int Reads;

    public NodeInfo Get(Vector3Int cell, out Node node, out Vector3Int relative)
    {
        Reads++;
        relative = default;
        var p = ToWorld(cell);
        node = new() { IsModified = Edits.TryGetValue(p, out byte current) };
        return new(current, Depth(p));
    }

    public static Vector3Int ToWorld(Vector3Int cell)
    {
        if ((uint)cell.x >= VoxelConstants.Size || (uint)cell.y >= VoxelConstants.Size ||
            (uint)cell.z >= VoxelConstants.Size)
            throw new InvalidOperationException("Terrain probe outside the world");
        return new(cell.x - VoxelConstants.Offset, cell.y, cell.z - VoxelConstants.Offset);
    }
}

internal sealed class OctTreeCluster
{
    public Func<Vector3Int, int> Depth = _ => VoxelOctree.FullDepth;
    public NodeInfo Get(Vector3Int cell, sbyte maxDepth)
    {
        var p = VoxelOctree.ToWorld(cell);
        return new(VoxelTerrain.NaturalDensity(p), Depth(p));
    }
}
