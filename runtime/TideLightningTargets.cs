using System;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

internal static class TideLightningTargets
{
    internal readonly record struct Impact(Vector3 Point, Vector3 Normal, Thing Target);

    private const float MinimumRange = 12f;
    private const float MaximumRange = 65f;
    private const float MaximumHeightDifference = 45f;
    private const float SurfaceInset = 0.12f;
    private const float VisibleChannelHeight = 150f;
    private const int LandProbes = 16;
    private const int StructureProbes = 12;
    private static readonly Collider[] nearbyColliders = new Collider[96];
    private static readonly Plane[] viewPlanes = new Plane[6];

    internal static bool TryFindDevice(Vector3 observer, Thing device, out Impact impact)
    {
        impact = default;
        GridController world = GridController.World;
        Vector3 center = device.CenterPosition;
        var cell = new WorldGrid(center);
        if (world?.RoomController == null || !TideGroundLightning.IsStormAt(center.y) ||
            RoomController.IsRoomValid(world.RoomController.GetRoom(cell)) || Cell.IsInCrewModule(cell, out _))
            return false;
        float sky = Mathf.Max(center.y + 30f, PlanetaryAtmosphereSimulation.SpaceHeight);
        return TryColumn(world, observer, center, sky, false, out impact, 0f) && impact.Target == device;
    }

    // A gale can bypass the whole bank of rods. Look down from the sky around
    // the chosen tip, independently of any player's camera or facing.
    internal static bool TryFindNearRod(Vector3 rodTip, System.Random random, out Impact impact)
    {
        impact = default;
        GridController world = GridController.World;
        if (random == null || !float.IsFinite(rodTip.sqrMagnitude) || world?.RoomController == null ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId || !WorldManager.HasGravityAtHeight(rodTip.y))
            return false;

        float skyHeight = Mathf.Max(rodTip.y + MaximumHeightDifference + 30f, PlanetaryAtmosphereSimulation.SpaceHeight);
        float angle = Between(random, 0f, 2f * Mathf.PI);
        for (int i = 0; i < LandProbes; i++, angle += 2.399963f)
        {
            // Space successive rays by the golden angle. Reserve the last four
            // for a narrow roof or platform surrounded by open sea.
            float range = i < LandProbes - 4 ? Between(random, 4f, 23f) : (LandProbes - i) * 0.85f;
            var column = new Vector3(rodTip.x + range * Mathf.Cos(angle), rodTip.y, rodTip.z + range * Mathf.Sin(angle));
            if (!TryColumn(world, rodTip, column, skyHeight, false, out var hit, 0.8f, TideLightningRodProtection.Radius) ||
                hit.Target && (hit.Target is not Structure || hit.Target.PrefabName == TideLightningRodBuildable.StructureName))
                continue;
            impact = hit;
            return true;
        }
        return false;
    }

    // Called once when scheduling an outdoor flash, on the Unity main thread.
    internal static bool TryFindImpact(Vector3 observer, Vector3 forward, Camera camera, System.Random random, out Impact impact)
    {
        impact = default;
        GridController world = GridController.World;
        if (random == null || !float.IsFinite(observer.sqrMagnitude) || world?.RoomController == null ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId || !WorldManager.HasGravityAtHeight(observer.y))
            return false;

        bool testView = camera;
        if (testView)
        {
            GeometryUtility.CalculateFrustumPlanes(camera, viewPlanes);
            forward = camera.transform.forward;
        }
        float skyHeight = Mathf.Max(observer.y + MaximumHeightDifference + 30f, PlanetaryAtmosphereSimulation.SpaceHeight);
        bool preferStructure = random.Next(2) == 0;
        return (preferStructure && TryStructure(world, observer, skyHeight, testView, random, out impact)) ||
            TryGround(world, observer, forward, skyHeight, testView, random, out impact) ||
            (!preferStructure && TryStructure(world, observer, skyHeight, testView, random, out impact));
    }

    private static bool TryStructure(GridController world, Vector3 observer, float skyHeight, bool testView,
        System.Random random, out Impact hit)
    {
        hit = default;
        int mask = Physics.DefaultRaycastLayers & ~(1 << (int)Layers.Terrain);
        int count = Physics.OverlapSphereNonAlloc(observer, MaximumRange, nearbyColliders, mask, QueryTriggerInteraction.Ignore);
        if (count == 0)
            return false;

        try
        {
            int start = random.Next(count);
            int probes = 0;
            for (int i = 0; i < count && probes < StructureProbes; i++)
            {
                var collider = nearbyColliders[(start + i) % count];
                if (!FindTarget(world, collider))
                    continue;
                Vector3 center = collider.bounds.center;
                if (!IsInRange(center, observer) || (testView && !MaySeeChannel(center)))
                    continue;
                probes++;
                if (TryColumn(world, observer, center, skyHeight, testView, out var candidate) && candidate.Target)
                {
                    hit = candidate;
                    return true;
                }
            }
        }
        finally
        {
            Array.Clear(nearbyColliders, 0, count);
        }
        return false;
    }

    private static bool TryGround(GridController world, Vector3 observer, Vector3 forward, float skyHeight, bool testView,
        System.Random random, out Impact hit)
    {
        hit = default;
        float heading = forward.x * forward.x + forward.z * forward.z > 0.001f
            ? Mathf.Atan2(forward.z, forward.x)
            : Between(random, 0f, 2f * Mathf.PI);
        for (int i = 0; i < LandProbes; i++)
        {
            float angle = heading + Between(random, -1.1f, 1.1f);
            float range = Between(random, MinimumRange, MaximumRange);
            var column = new Vector3(observer.x + range * Mathf.Cos(angle), observer.y, observer.z + range * Mathf.Sin(angle));
            if (!TryColumn(world, observer, column, skyHeight, testView, out var candidate))
                continue;
            if (!candidate.Target)
            {
                hit = candidate;
                return true;
            }
            if (!hit.Target)
                hit = candidate;
        }

        // An exposed roof is also a suitable target when the nearby ground is all ocean.
        return hit.Target;
    }

    private static bool TryColumn(GridController world, Vector3 observer, Vector3 column, float skyHeight,
        bool testView, out Impact impact, float minimumRange = MinimumRange, float maximumRange = MaximumRange)
    {
        impact = default;
        var origin = new Vector3(column.x, skyHeight, column.z);
        float sea = TideSchedule.SeaLevelAt(column.x);
        if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, skyHeight - sea,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) || !hit.collider || hit.normal.y < 0.30f ||
            !IsInRange(hit.point, observer, minimumRange, maximumRange) ||
            (testView && !MaySeeChannel(hit.point)) || hit.point.y <= sea + SurfaceInset)
            return false;

        Thing target = FindTarget(world, hit.collider);
        if (!target && hit.collider.gameObject.layer != (int)Layers.Terrain)
            return false;

        Vector3 air = hit.point + Vector3.up * SurfaceInset;
        var grid = new WorldGrid(air);
        if (RoomController.IsRoomValid(world.RoomController.GetRoom(grid)) || Cell.IsInCrewModule(grid, out _))
            return false;
        var atmosphere = AtmosphericsController.World?.GetAtmosphereLocal(grid, allowCrewModules: false);
        if (AtmosphereHelper.IsSubmerged(air, atmosphere, onlyWhenLiquidRendered: false))
            return false;

        // An unloaded terrain collider above the first physics hit would still shelter it.
        VoxelTerrain terrain = VoxelTerrain.Instance;
        if (terrain && VoxelTerrain.Octree != null && terrain.OctreeRaycast(hit.point + Vector3.up * 0.55f, Vector3.up))
            return false;

        impact = new Impact(hit.point, hit.normal, target);
        return true;
    }

    private static Thing FindTarget(GridController world, Collider collider)
    {
        if (!collider || !Thing.TryFind(collider, out Thing owner) || !owner || owner.GridController != world ||
            owner.IsCursor || owner.IsBeingDestroyed)
            return null;
        return owner is Structure || owner is DynamicThing { ParentSlot: null, IsBurnable: true } ? owner : null;
    }

    private static bool IsInRange(Vector3 point, Vector3 observer, float minimum = MinimumRange, float maximum = MaximumRange)
    {
        Vector3 offset = point - observer;
        float distanceSquared = offset.x * offset.x + offset.z * offset.z;
        return distanceSquared >= minimum * minimum && distanceSquared <= maximum * maximum &&
            Mathf.Abs(offset.y) <= MaximumHeightDifference;
    }

    // A player looking up can see the bolt even when its physical impact is below the bottom of the screen.
    private static bool MaySeeChannel(Vector3 point) => GeometryUtility.TestPlanesAABB(viewPlanes,
        new Bounds(point + Vector3.up * (VisibleChannelHeight * 0.5f), new Vector3(2f, VisibleChannelHeight, 2f)));

    private static float Between(System.Random random, float minimum, float maximum) =>
        Mathf.Lerp(minimum, maximum, (float)random.NextDouble());
}
