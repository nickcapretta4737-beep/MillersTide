using System;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Structures;
using Objects.Structures;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

internal static class TideForageDeck
{
    private const float ItemClearance = 0.25f;
    private const float ItemCrestClearance = 0.5f;
    private const float SurfaceClearance = 0.01f;
    private const float MinimumUpwardNormal = 0.95f;

    internal static bool IsCandidate(Structure support) =>
        support && support.ReferenceId > 0 && !support.IsCursor && !support.IsBeingDestroyed && !support.IsBroken &&
        (support.IsStructureCompleted || support is Frame && !support.CanAirPass) &&
        (support is Frame or Floor || support is Wall && IsHorizontal(support));

    internal static bool TryGetSurface(GridController world, Structure support, Vector3 sampleCenter,
        float seaLevel, float crestTop, out Vector3 top)
    {
        top = default;
        if (!GameManager.RunSimulation || WorldManager.CurrentWorldId != TidePlugin.WorldId ||
            world?.RoomController == null || world != GridController.World || !IsCandidate(support) ||
            support.GridController != world || !(crestTop > seaLevel))
            return false;

        // Casting down from the sky rejects a covered deck even when the cover touches its surface.
        float skyHeight = Mathf.Max(crestTop + 1f, PlanetaryAtmosphereSimulation.SpaceHeight);
        var origin = new Vector3(sampleCenter.x, skyHeight, sampleCenter.z);
        bool hitSkyCast = Physics.Raycast(origin, Vector3.down, out RaycastHit hit, skyHeight - seaLevel,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        Vector3 surface;
        if (hitSkyCast && OwnsCollider(support, hit.collider))
        {
            if (hit.normal.y < MinimumUpwardNormal)
                return false;
            surface = hit.point;
        }
        else
        {
            // A live collider can have holes. Trust its miss and fall back only when the collider is unavailable.
            if (HasActiveCollider(support) || !TryGetRegisteredTop(world, support, sampleCenter, out surface) ||
                (hitSkyCast && hit.point.y >= surface.y - SurfaceClearance) ||
                !HasClearRegisteredColumn(world, support, surface, skyHeight))
                return false;
        }

        if (surface.y <= seaLevel || surface.y + ItemCrestClearance >= crestTop ||
            !WorldManager.HasGravityAtHeight(surface.y))
            return false;

        var landingGrid = new WorldGrid(surface + Vector3.up * ItemClearance);
        if (RoomController.IsRoomValid(world.RoomController.GetRoom(landingGrid)) ||
            Cell.IsInCrewModule(landingGrid, out _))
            return false;

        Vector3 drySample = surface + Vector3.up * SurfaceClearance;
        var local = AtmosphericsController.World?.GetAtmosphereLocal(new WorldGrid(drySample), allowCrewModules: false);
        if (AtmosphereHelper.IsSubmerged(drySample, local, onlyWhenLiquidRendered: false))
            return false;

        top = surface;
        return true;
    }

    private static bool IsHorizontal(Structure support) =>
        Mathf.Abs(support.ThingTransform.forward.y) >= MinimumUpwardNormal ||
        support.PrefabName?.IndexOf("Floor", StringComparison.OrdinalIgnoreCase) >= 0;

    private static bool OwnsCollider(Structure support, Collider collider) =>
        collider && (Thing.TryFind(collider, out Thing owner)
            ? owner == support
            : collider.transform.IsChildOf(support.ThingTransform));

    private static bool HasActiveCollider(Structure support)
    {
        var colliders = support.CurrentBuildState?.Colliders;
        if (colliders == null)
            return false;
        foreach (Collider collider in colliders)
        {
            if (collider && collider.enabled && !collider.isTrigger && collider.gameObject.activeInHierarchy &&
                (Physics.DefaultRaycastLayers & (1 << collider.gameObject.layer)) != 0)
                return true;
        }
        return false;
    }

    private static bool TryGetRegisteredTop(GridController world, Structure support, Vector3 sample, out Vector3 surface)
    {
        var cell = new WorldGrid(support.CenterPosition);
        Grid3 sampleCell = new WorldGrid(sample).Value;
        surface = sample;
        if (sampleCell.x != cell.Value.x || sampleCell.z != cell.Value.z)
            return false;

        if (support is Frame && (support.PrefabName is "StructureFrameIron" or "StructureFrame") &&
            !support.CanAirPass && world.Get<Structure>(cell) == support)
        {
            surface.y = cell.Value.ToVector3().y + 1f;
            return true;
        }

        if (support is not Wall || support.CanAirPass || support.StructureCollisionType != CollisionType.BlockFace ||
            support.BlockingGrids == null)
            return false;

        foreach (Grid3 face in support.BlockingGrids)
        {
            // A horizontal face keeps the parent cell's X/Z and lies halfway toward an adjacent Y cell.
            if (face.x == cell.Value.x && face.z == cell.Value.z && Math.Abs(face.y - cell.Value.y) == 10 &&
                world.GetFaceStructures(face).Contains(support))
            {
                surface.y = face.ToVector3().y;
                return true;
            }
        }
        return false;
    }

    private static bool HasClearRegisteredColumn(GridController world, Structure support, Vector3 surface, float skyHeight)
    {
        if (!VoxelTerrain.Instance || VoxelTerrain.Octree == null ||
            VoxelTerrain.Instance.OctreeRaycast(surface + Vector3.up * SurfaceClearance, Vector3.up))
            return false;

        var cell = new WorldGrid(surface + Vector3.up * ItemClearance).Value;
        for (; cell.ToVector3().y < skyHeight; cell += Grid3.Up)
        {
            if (IsOtherStructure(world.Get<Structure>(new WorldGrid(cell)), support) ||
                IsOtherStructure(world.GetFaceStructure(cell, Vector3.up), support) ||
                IsOtherStructure(world.GetFaceStructure(cell, Vector3.down), support))
                return false;
        }
        return true;
    }

    private static bool IsOtherStructure(Structure other, Structure support) =>
        other && other != support && !other.IsCursor && !other.IsBeingDestroyed;
}
