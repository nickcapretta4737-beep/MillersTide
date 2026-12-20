using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Inventory;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using UnityEngine;

namespace MillersTide;

internal static class TideOverflowPlacement
{
    private static readonly Vector3[] Faces =
    {
        Vector3.back, Vector3.right, Vector3.forward, Vector3.left, Vector3.down, Vector3.up
    };
    private static FloorDrain lastCursor;
    private static Vector3 lastCell;

    internal static void Reset() => lastCursor = null;

    internal static void ClearInactive()
    {
        if (lastCursor is not null && !ReferenceEquals(lastCursor, InventoryManager.ConstructionCursor))
            Reset();
    }

    // GetWorldGrid runs before the native rotate keys, smart cycle and build
    // click. Only align on entering a cell so manual adjustments stick.
    internal static void Aim(Structure __instance, Vector3 __result)
    {
        if (__instance is not FloorDrain cursor || !ReferenceEquals(cursor, InventoryManager.ConstructionCursor) ||
            !cursor.IsCursor || !TideOverflowBuildable.IsEmitter(cursor) ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId ||
            (ReferenceEquals(cursor, lastCursor) && __result == lastCell)) return;

        GridController world = cursor.GridController;
        if (world == null) return;
        lastCursor = cursor;
        lastCell = __result;

        var pivot = cursor.ThingTransform;
        Vector3 forward = pivot.forward, up = pivot.up;
        if (TryAlign(world, __result, ref forward, ref up))
            InventoryManager.CurrentRotation = pivot.rotation = Quaternion.LookRotation(forward, up);
    }

    internal static bool TryAlign(GridController world, Vector3 cell, ref Vector3 forward, ref Vector3 up)
    {
        Grid3 grid = world.WorldToLocalGrid(cell, SmallGrid.SmallGridSize, SmallGrid.SmallGridOffset);
        Vector3 best = default;
        float score = float.NegativeInfinity;
        foreach (Vector3 face in Faces)
        {
            var pipe = world.GetSmallCell(cell + face * SmallGrid.SmallGridSize)?.Pipe;
            if (!pipe || pipe.IsCursor || pipe.IsBeingDestroyed || pipe.PipeContentType != Pipe.ContentType.Liquid)
                continue;
            foreach (Connection socket in pipe.OpenEnds)
            {
                if (socket == null || (socket.ConnectionType & NetworkType.PipeLiquid) == 0 || socket.GetLocalGrid() != grid)
                    continue;
                // The elbow inlet is local -Z. Keep a matching inlet and
                // prefer an adjacent face that also preserves the cap angle.
                float dot = Vector3.Dot(-forward, face);
                if (dot > .99f) return false;
                float rank = dot - .5f * Mathf.Abs(Vector3.Dot(up, face));
                if (rank > score)
                {
                    best = face;
                    score = rank;
                }
                break;
            }
        }
        if (best == Vector3.zero) return false;
        float tilt = Vector3.Dot(up, best);
        if (Mathf.Abs(tilt) > .5f) up = tilt > 0f ? forward : -forward;
        forward = -best;
        return true;
    }
}
