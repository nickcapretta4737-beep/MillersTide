using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Util;
using UnityEngine;

namespace MillersTide;

internal sealed partial class TideLiquidSurface
{
    // Only the matrices actually submitted this frame include both the wet
    // footprint of the advancing front and the eased height of each column.
    internal bool WakeHeight(GridController world, int frame, Grid3 key, float x, float z, out float height)
    {
        height = 0f;
        if (!ReferenceEquals(lastWorld, world) || lastFrame != frame || !visible.TryGetValue(key, out int index))
            return false;
        ref readonly var m = ref draw[index];
        if (m.m11 < .002f || !Contains(in m, x, z)) return false;
        height = m.m13 + .5f * m.m11;
        if (!visible.TryGetValue(key + Grid3.Up, out int above)) return true;
        ref readonly var next = ref draw[above];
        return next.m11 < .002f || next.m13 - .5f * next.m11 > height + Tolerance || !Contains(in next, x, z);
    }

    private static bool Contains(in Matrix4x4 m, float x, float z) =>
        Mathf.Abs(x - m.m03) <= .5f * m.m00 && Mathf.Abs(z - m.m23) <= .5f * m.m22;

    internal bool ConnectedWakeCells(GridController world, Grid3 a, Grid3 b)
    {
        if (!visible.TryGetValue(a, out int i) || !visible.TryGetValue(b, out int j)) return false;
        ref readonly var left = ref draw[i];
        ref readonly var right = ref draw[j];
        float gap = a.x != b.x ? Mathf.Abs(left.m03 - right.m03) - .5f * (left.m00 + right.m00)
            : Mathf.Abs(left.m23 - right.m23) - .5f * (left.m22 + right.m22);
        return Mathf.Abs(gap) < Tolerance &&
            Mathf.Abs(left.m13 - right.m13 + .5f * (left.m11 - right.m11)) < .045f &&
            IsOpenPassage(world, a, b, false);
    }

    internal static bool OpenWakeEdge(GridController world, Grid3 a, Grid3 b) =>
        world.GetCell(a) == null && world.GetCell(b) == null && world.GetFaceStructures(a.Middle(b)).Count == 0 ||
        IsOpenPassage(world, a, b, false);
}

// A ripple is smaller than a two-metre grid cell. Check each crossed
// boundary once per ripple. Both sides of a corner have to pass water.
internal struct TideSwimWakeSurface
{
    private readonly GridController world;
    private readonly TideVisuals ocean;
    private readonly TideLiquidSurface liquid;
    private readonly int frame;
    private readonly Grid3 origin;
    private readonly Vector3 center;
    private readonly Dictionary<Grid3, bool> wetEdges;
    internal readonly float Level;
    private int checkedCells, connected;

    internal TideSwimWakeSurface(GridController world, TideVisuals ocean, TideLiquidSurface liquid,
        int frame, Grid3 origin, float level, Dictionary<Grid3, bool> wetEdges)
    {
        this.world = world;
        this.ocean = ocean;
        this.liquid = liquid;
        this.frame = frame;
        this.origin = origin;
        Level = level;
        this.wetEdges = wetEdges;
        center = origin.ToVector3();
        checkedCells = connected = 0;
    }

    // Approximate the leading boot even when the first-person rig is
    // hidden. Fall back to the body at a wall or the edge of a puddle.
    internal Vector3 Footfall(Vector3 body, Vector3 direction, bool left)
    {
        float stride = left ? -.115f : .115f;
        float x = body.x + direction.x * .26f + direction.z * stride;
        float z = body.z + direction.z * .26f - direction.x * stride;
        return Sample(x, z, out float y) ? new Vector3(x, y, z) : body;
    }

    internal bool Sample(float x, float z, out float height)
    {
        height = 0f;
        int dx = x < center.x - 1f ? -1 : x > center.x + 1f ? 1 : 0;
        int dz = z < center.z - 1f ? -1 : z > center.z + 1f ? 1 : 0;
        Grid3 key = origin;
        if (dx != 0 || dz != 0)
        {
            Grid3 across = dx < 0 ? origin - Grid3.East : dx > 0 ? origin + Grid3.East : origin;
            key = dz < 0 ? across - Grid3.North : dz > 0 ? across + Grid3.North : across;
            int bit = 1 << (4 + dx + 3 * dz);
            if ((checkedCells & bit) == 0)
            {
                checkedCells |= bit;
                Grid3 along = dz < 0 ? origin - Grid3.North : origin + Grid3.North;
                bool open = dx == 0 || dz == 0 ? Passes(origin, key) :
                    Passes(origin, across) && Passes(across, key) && Passes(origin, along) && Passes(along, key);
                if (open) connected |= bit;
            }
            if ((connected & bit) == 0) return false;
        }
        if (liquid != null)
            return liquid.WakeHeight(world, frame, key, x, z, out height) && Mathf.Abs(height - Level) < .045f;
        return ocean.TryRainSurface(x, z, out height, out _);
    }

    private bool Passes(Grid3 a, Grid3 b)
    {
        if (liquid == null)
            return !RoomController.IsRoomValid(world.RoomController.GetRoom(b)) && TideLiquidSurface.OpenWakeEdge(world, a, b);
        // Several concentric rings often share a doorway. Limit the more
        // expensive terrain and sealed-face tests to one per edge per frame.
        Grid3 face = a.Middle(b);
        if (wetEdges.TryGetValue(face, out bool open)) return open;
        if (wetEdges.Count >= 128) return false;
        return wetEdges[face] = liquid.ConnectedWakeCells(world, a, b);
    }
}
