using UnityEngine;

namespace MillersTide;

// Substitute only scene state. The adjacent drill tests decode the shipping octrees.
internal static class VoxelConstants
{
    internal static int Size = 4096;
    internal static readonly Vector3 TerrainMeshOffset = Vector3.one * 0.499f;
}

internal sealed class Obstacle(Vector3 center, Vector3 size)
{
    public Bounds Bounds = new(Vector3.zero, size);
    public Quaternion Rotation = Quaternion.identity;
    public Vector3 CenterPosition = center;
    public bool IsBeingDestroyed { get; set; }
    public bool IsCursor { get; set; }
    public static implicit operator bool(Obstacle value) => value != null;
}

internal static class OcclusionManager
{
    internal static readonly Registry AllThings = new();
    internal class Registry : List<Obstacle>
    {
        internal IEnumerable<Obstacle> Active() => this;
    }
}

internal sealed class GridController
{
    internal static GridController World = new();
    internal RoomController RoomController = new();
}

internal sealed class RoomController
{
    internal bool Enclosed;
    internal bool GetRoom(Vector3 position) => Enclosed;
    internal static bool IsRoomValid(bool room) => room;
}

internal static class Physics
{
    internal const int AllLayers = -1;
    internal static readonly List<Bounds> Queries = new();
    internal static readonly List<Bounds> Blockers = new();
    internal static bool CheckBox(Vector3 center, Vector3 halfExtents, Quaternion rotation,
        int mask, QueryTriggerInteraction triggers)
    {
        if (mask != AllLayers || triggers != QueryTriggerInteraction.Ignore)
            throw new InvalidOperationException("Unexpected collision filter.");
        var query = new Bounds(center, 2 * halfExtents);
        Queries.Add(query);
        return Blockers.Any(query.Intersects);
    }
}
