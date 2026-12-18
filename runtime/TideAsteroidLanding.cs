using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

internal static class TideAsteroidLanding
{
    private static readonly int Site = Array.FindIndex(TideAsteroidLayout.DeepSites, site => site.Name == "Nightfall");
    private const float Solid = 127f / 255f;

    internal static bool TryFind(bool needCargo, out Vector3 player, out Vector3 supplies, bool lunar = false)
    {
        player = supplies = default;
        if ((!lunar && Site < 0) || VoxelConstants.Size != 4096 || VoxelTerrain.Octree == null ||
            VoxelTerrain.ReadOnlyOctree == null || GridController.World?.RoomController == null)
            return false;

        // Use the original crown as the reference height. Never follow a mine shaft
        // down to its floor or mistake a player-built overhang for the surface.
        Vector3Int center = lunar ? Vector3Int.FloorToInt(TideLunarSite.Spawn) : TideAsteroidLayout.Centers[Site];
        int y;
        if (lunar)
        {
            // Spawn marks the flat ground surface. Older saves may lack the lunar tile.
            y = center.y - 1;
            if (VoxelTerrain.GetReadonlyDensityWorldSpace(new Vector3Int(center.x, y, center.z)) < 128)
                return false;
        }
        else
        {
            y = (int)TideAsteroidLayout.Fields[Site].max.y;
            while (y > center.y && VoxelTerrain.GetReadonlyDensityWorldSpace(new Vector3Int(center.x, y, center.z)) < 128)
                y--;
            if (y <= center.y)
                return false;
        }

        // A distant base, crate or player may have no active collider on the host.
        var occupied = new List<Bounds>();
        int reach = lunar ? 36 : 12;
        var crown = new Bounds(new Vector3(center.x, y + 8f, center.z),
            new Vector3(2 * reach + 8f, 18f, 2 * reach + 16f));
        foreach (var thing in OcclusionManager.AllThings.Active())
        {
            if (!thing || thing.IsBeingDestroyed || thing.IsCursor)
                continue;
            Vector3 position = thing.CenterPosition;
            Vector3 size = thing.Bounds.size;
            if (crown.Intersects(new Bounds(position, Vector3.one * Mathf.Max(1.2f, size.magnitude))))
                occupied.Add(WorldBounds(position, thing.Rotation, size));
        }

        // Keep the two landers eight metres apart. Return contact heights so
        // each caller can use the correct pivot for its capsule, lander or crate.
        for (int radius = 0; radius <= reach; radius += 3)
        for (int dz = -radius; dz <= radius; dz += 3)
        for (int dx = -radius; dx <= radius; dx += 3)
        {
            if (Math.Abs(dx) != radius && Math.Abs(dz) != radius)
                continue;
            Vector3 cargo = default;
            if (!TryPad(center.x + dx, y, center.z + dz - 4, 4, 10, occupied, out Vector3 capsule) ||
                needCargo && !TryPad(center.x + dx, y, center.z + dz + 4, 5, 14, occupied, out cargo))
                continue;
            player = capsule;
            supplies = cargo;
            return true;
        }
        return false;
    }

    // Project all three local axes. A tall upright lander leaves more room
    // alongside it than one lying on its side.
    private static Bounds WorldBounds(Vector3 position, Quaternion rotation, Vector3 size)
    {
        Vector3 a = rotation * (Vector3.right * size.x);
        Vector3 b = rotation * (Vector3.up * size.y);
        Vector3 c = rotation * (Vector3.forward * size.z);
        static float Span(float x, float y, float z) =>
            Mathf.Max(1.2f, Mathf.Abs(x) + Mathf.Abs(y) + Mathf.Abs(z));
        return new Bounds(position, new Vector3(Span(a.x, b.x, c.x), Span(a.y, b.y, c.y), Span(a.z, b.z, c.z)));
    }

    private static bool TryPad(int x, int y, int z, int width, int height, List<Bounds> occupied, out Vector3 ground)
    {
        ground = default;
        float low = float.PositiveInfinity, high = float.NegativeInfinity;
        // Both footprints fit within six samples per axis, offset by half a metre.
        for (int a = x - 3; a <= x + 2; a++)
        for (int b = z - 3; b <= z + 2; b++)
        {
            var surface = new Vector3Int(a, y, b);
            float below = VoxelTerrain.GetDensityWorldSpace(surface);
            float above = VoxelTerrain.GetDensityWorldSpace(surface + Vector3Int.up);
            if (below < Solid || above >= Solid ||
                VoxelTerrain.GetDensityWorldSpace(surface - Vector3Int.up) < Solid)
                return false;
            for (int offset = 2; offset <= height + 2; offset++)
                if (VoxelTerrain.GetDensityWorldSpace(new Vector3Int(a, y + offset, b)) >= Solid)
                    return false;

            float fraction = (below - Solid) / (below - above);
            low = Mathf.Min(low, fraction);
            high = Mathf.Max(high, fraction);
            if (high - low > 0.2f)
                return false;
        }
        ground = new Vector3(x, y + VoxelConstants.TerrainMeshOffset.y + high, z);
        var area = new Bounds(ground + Vector3.up * (height * 0.5f + 0.1f), new Vector3(width, height, width));
        foreach (Bounds obstruction in occupied)
            if (area.Intersects(obstruction))
                return false;
        return !RoomController.IsRoomValid(GridController.World.RoomController.GetRoom(ground + Vector3.up)) &&
            !Physics.CheckBox(area.center, area.extents, Quaternion.identity, Physics.AllLayers, QueryTriggerInteraction.Ignore);
    }
}
