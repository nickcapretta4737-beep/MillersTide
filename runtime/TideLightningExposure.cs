using System;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

internal static class TideLightningExposure
{
    private const float HeightRadius = 18f;
    private const float MinimumRelief = 1.25f;
    private const float HeightClearance = 0.15f;
    private const float HeadClearance = 0.12f;
    private static readonly RaycastHit[] coverHits = new RaycastHit[24];
    private static readonly Collider[] nearbyColliders = new Collider[96];
    private static readonly Vector3[] terrainDirections =
    {
        Vector3.right, Vector3.left, Vector3.forward, Vector3.back,
        new(0.707107f, 0f, 0.707107f), new(-0.707107f, 0f, 0.707107f),
        new(0.707107f, 0f, -0.707107f), new(-0.707107f, 0f, -0.707107f)
    };

    // Strike preparation runs on the host's main thread after the rain scheduler chooses a nearby strike.
    internal static bool TryMeasure(Human player, out Vector3 contact, out bool elevated)
    {
        contact = default;
        elevated = false;
        GridController world = GridController.World;
        if (!player || player.IsDead || player.IsBeingDestroyed || world?.RoomController == null ||
            player.GridController != world || !TryGetHead(player, out Vector3 head, out float feet))
            return false;

        if (head.y <= TideSchedule.SeaLevelAt(head.x) || !WorldManager.HasGravityAtHeight(head.y) ||
            !TideRainVisuals.IsRainingAt(head.y))
            return false;

        var headCell = new WorldGrid(head);
        if (IsEnclosed(world, headCell) || IsEnclosed(world, new WorldGrid(player.CenterPosition)) ||
            AtmosphereHelper.IsSubmerged(head, AtmosphericsController.World?.GetAtmosphereLocal(headCell, allowCrewModules: false),
                onlyWhenLiquidRendered: false))
            return false;

        Vector3 origin = head + Vector3.up * HeadClearance;
        float sky = Mathf.Max(origin.y + 24f, PlanetaryAtmosphereSimulation.SpaceHeight);
        VoxelTerrain terrain = VoxelTerrain.Instance;
        if (HasCover(player, origin, sky) || (terrain && VoxelTerrain.Octree != null && terrain.OctreeRaycast(origin, Vector3.up)))
            return false;

        contact = head;
        elevated = !HasHigherObject(player, head, sky) && IsAboveLocalTerrain(terrain, head, feet, sky);
        return true;
    }

    private static bool TryGetHead(Human player, out Vector3 head, out float feet)
    {
        Vector3 center = player.CenterPosition;
        CapsuleCollider body = player.MasterCollider;
        Bounds bounds = body ? body.bounds : default;
        bool hasBounds = bounds.size.y > 0f && float.IsFinite(bounds.center.sqrMagnitude);
        feet = hasBounds ? bounds.min.y : center.y - 0.85f;
        Transform bone = player.HeadBone;
        Vector3 rigHead = bone ? bone.position : default;
        // Several remote and headless character rigs do not animate their bones every frame.
        head = bone && (rigHead - center).sqrMagnitude < 4f && (!hasBounds ||
            (rigHead - bounds.center).sqrMagnitude < bounds.extents.sqrMagnitude + 0.5f)
            ? rigHead + Vector3.up * HeadClearance
            : hasBounds ? new Vector3(bounds.center.x, bounds.max.y - 0.04f, bounds.center.z) : center + Vector3.up * 0.72f;
        return float.IsFinite(head.sqrMagnitude) && float.IsFinite(feet);
    }

    private static bool IsEnclosed(GridController world, WorldGrid grid) =>
        RoomController.IsRoomValid(world.RoomController.GetRoom(grid)) ||
        Cell.IsInCrewModule(grid, out var cabin) && !cabin.IsOpen;

    private static bool HasCover(Human player, Vector3 origin, float sky)
    {
        int count = Physics.RaycastNonAlloc(origin, Vector3.up, coverHits, sky - origin.y,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        bool covered = count == coverHits.Length;
        for (int i = 0; i < count && !covered; i++)
        {
            Collider collider = coverHits[i].collider;
            covered = collider && (collider.gameObject.layer == (int)Layers.Terrain ||
                IsOtherObstacle(player, collider, includePeople: false));
        }
        Array.Clear(coverHits, 0, count);
        return covered;
    }

    private static bool HasHigherObject(Human player, Vector3 head, float sky)
    {
        float bottom = head.y - HeightClearance;
        float halfHeight = (sky - bottom) * 0.5f;
        var center = new Vector3(head.x, bottom + halfHeight, head.z);
        int mask = Physics.DefaultRaycastLayers & ~(1 << (int)Layers.Terrain);
        int count = Physics.OverlapBoxNonAlloc(center, new Vector3(HeightRadius, halfHeight, HeightRadius), nearbyColliders,
            Quaternion.identity, mask, QueryTriggerInteraction.Ignore);
        bool higher = count == nearbyColliders.Length;
        for (int i = 0; i < count && !higher; i++)
        {
            Collider collider = nearbyColliders[i];
            if (!collider || !IsOtherObstacle(player, collider, includePeople: true))
                continue;

            Bounds bounds = collider.bounds;
            float dx = head.x - Mathf.Clamp(head.x, bounds.min.x, bounds.max.x);
            float dz = head.z - Mathf.Clamp(head.z, bounds.min.z, bounds.max.z);
            higher = bounds.max.y >= bottom && dx * dx + dz * dz <= HeightRadius * HeightRadius;
        }
        Array.Clear(nearbyColliders, 0, count);
        return higher;
    }

    private static bool IsOtherObstacle(Human player, Collider collider, bool includePeople) =>
        Thing.TryFind(collider, out Thing owner) && owner && owner != player && !owner.IsCursor && !owner.IsBeingDestroyed &&
        (owner is Structure || includePeople && owner is Human { IsDead: false });

    private static bool IsAboveLocalTerrain(VoxelTerrain terrain, Vector3 head, float feet, float sky)
    {
        bool hasTerrain = terrain && VoxelTerrain.Octree != null;
        if (!hasTerrain)
            return false;

        var column = new Vector3(head.x, sky, head.z);
        float lowest = TerrainHeight(terrain, column);
        if (lowest >= head.y - HeightClearance)
            return false;
        foreach (Vector3 direction in terrainDirections)
        {
            for (int ring = 1; ring <= 2; ring++)
            {
                float height = TerrainHeight(terrain, column + direction * (HeightRadius * ring * 0.5f));
                if (height >= head.y - HeightClearance)
                    return false;
                lowest = Mathf.Min(lowest, height);
            }
        }
        // Ordinary standing height alone does not make flat ground an exposed high point.
        return feet - lowest >= MinimumRelief;
    }

    private static float TerrainHeight(VoxelTerrain terrain, Vector3 column)
    {
        float sea = TideSchedule.SeaLevelAt(column.x);
        if (Physics.Raycast(column, Vector3.down, out RaycastHit hit, column.y - sea,
                1 << (int)Layers.Terrain, QueryTriggerInteraction.Ignore))
            return Mathf.Max(sea, hit.point.y);

        column.y = Mathf.Min(column.y, VoxelConstants.Size - 1f);
        return terrain.OctreeRaycast(column, Vector3.down, out Vector3? point) && point.HasValue
            ? Mathf.Max(sea, point.Value.y + VoxelConstants.TerrainMeshOffset.y)
            : sea;
    }
}
