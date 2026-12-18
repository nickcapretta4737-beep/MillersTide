using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

internal sealed class TideLightningRodProtection
{
    internal const float Radius = 25f;
    private const float TipClearance = 0.06f;
    private readonly List<(Device Rod, Vector3 Base, Vector3 Tip, long Grid)> rods = new();
    private readonly HashSet<long> candidates = new();
    private readonly RaycastHit[] coverHits = new RaycastHit[24];

    internal void Refresh(TideRodStormBudget budget, List<Device> surgeTargets = null)
    {
        rods.Clear();
        GridController world = GridController.World;
        if (world?.RoomController == null)
            return;

        foreach (Device device in Device.AllDevices.Active())
        {
            if (!device) continue;
            bool isRod = device.PrefabName == TideLightningRodBuildable.StructureName;
            if ((!isRod && surgeTargets == null) || device.GridController != world ||
                device.IsCursor || device.IsBeingDestroyed || device.IsBroken || !device.IsStructureCompleted)
                continue;
            if (!isRod)
            {
                if (TideGroundLightning.IsSurgeTarget(device)) surgeTargets.Add(device);
                continue;
            }

            // The world grid contains every surface base. The output cable identifies
            // the electrical grid, even when a roof temporarily covers this collector.
            var output = device.PowerCableNetwork;
            long grid = output != null && !output.BeingDestroyed && output.IsNetworkValid()
                ? output.ReferenceId : 0L;
            budget.Register(grid, device.ReferenceId);
            Vector3 tip = TideLightningRodBuildable.Tip(device);
            if (TipIsExposed(world, device, tip))
                rods.Add((device, TideLightningRodBuildable.Base(device), tip, grid));
        }
    }

    internal bool Protects(Vector3 position)
    {
        foreach (var entry in rods)
        {
            Vector3 offset = position - entry.Base;
            if (offset.x * offset.x + offset.z * offset.z <= Radius * Radius)
                return true;
        }
        return false;
    }

    internal bool TryFindCover(Vector3 point, out Device rod, out Vector3 tip, out long grid)
    {
        rod = null;
        tip = default;
        grid = 0;
        float nearest = Radius * Radius;
        foreach (var entry in rods)
        {
            Vector3 offset = point - entry.Base;
            float distance = offset.x * offset.x + offset.z * offset.z;
            if (!(distance <= nearest)) continue;
            nearest = distance;
            rod = entry.Rod;
            tip = entry.Tip;
            grid = entry.Grid;
        }
        return rod != null;
    }

    internal bool TrySelect(System.Random random, TideRodStormBudget budget, out Device rod, out Vector3 tip)
    {
        rod = null;
        tip = default;
        // Sample grids uniformly, then towers on the winning grid. A bank of rods
        // gets exactly the same odds as a single rod, with one roll per check.
        candidates.Clear();
        long selectedGrid = 0;
        foreach (var entry in rods)
        {
            if (budget.CanSpend(entry.Grid) && candidates.Add(entry.Grid) && random.Next(candidates.Count) == 0)
                selectedGrid = entry.Grid;
        }
        if (candidates.Count == 0 || !budget.TrySpend(selectedGrid, random.NextDouble()))
            return false;

        int count = 0;
        foreach (var entry in rods)
        {
            if (entry.Grid != selectedGrid || random.Next(++count) != 0) continue;
            rod = entry.Rod;
            tip = entry.Tip;
        }
        return rod != null;
    }

    internal void Clear()
    {
        rods.Clear();
        candidates.Clear();
    }

    private bool TipIsExposed(GridController world, Device rod, Vector3 tip)
    {
        if (!float.IsFinite(tip.sqrMagnitude) || tip.y <= TideSchedule.SeaLevelAt(tip.x) ||
            !WorldManager.HasGravityAtHeight(tip.y) || !TideGroundLightning.IsStormAt(tip.y))
            return false;

        Vector3 air = tip + Vector3.up * TipClearance;
        var cell = new WorldGrid(air);
        if (RoomController.IsRoomValid(world.RoomController.GetRoom(cell)) || Cell.IsInCrewModule(cell, out _) ||
            AtmosphereHelper.IsSubmerged(air, AtmosphericsController.World?.GetAtmosphereLocal(cell, allowCrewModules: false),
                onlyWhenLiquidRendered: false))
            return false;

        VoxelTerrain terrain = VoxelTerrain.Instance;
        if (terrain && VoxelTerrain.Octree != null && terrain.OctreeRaycast(air, Vector3.up))
            return false;

        float skyDistance = Mathf.Max(24f, PlanetaryAtmosphereSimulation.SpaceHeight - air.y);
        int count = Physics.RaycastNonAlloc(air, Vector3.up, coverHits, skyDistance, Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);
        bool covered = count == coverHits.Length;
        for (int index = 0; index < count && !covered; index++)
        {
            Collider collider = coverHits[index].collider;
            covered = collider && (collider.gameObject.layer == (int)Layers.Terrain ||
                Thing.TryFind(collider, out Thing owner) && owner && owner != rod && owner is Structure &&
                !owner.IsCursor && !owner.IsBeingDestroyed);
        }
        System.Array.Clear(coverHits, 0, count);
        return !covered;
    }
}
