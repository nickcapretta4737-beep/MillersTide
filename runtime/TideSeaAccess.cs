using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Util;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

// A vent to the surface can remove a mine's room registration. Only follow
// passages below the current waterline when tracing a supply of seawater.
internal sealed class TideSeaAccess
{
    private static readonly TideSchedule.Frame Calm = new(600d, 0, 600d, 1200d);
    private const int MaximumCells = 384;
    private const int LateralSearchBudget = 2048;
    private const float RoofClearance = 80f;
    private readonly Dictionary<Grid3, bool> connected = new();
    private readonly HashSet<Grid3> visited = new();
    private readonly List<Grid3> pending = new();
    private int remaining;

    internal void BeginSample()
    {
        connected.Clear();
        remaining = LateralSearchBudget;
    }

    // A missing frame means calm high water. A zero-initialized Frame would
    // incorrectly apply pre-crest drawdown at some positions.
    internal bool ReachesSea(GridController world, Grid3 start) =>
        ReachesSea(world, start, TideSchedule.OceanFrame ?? Calm);

    internal bool ReachesSea(GridController world, Grid3 start, TideSchedule.Frame frame)
    {
        if (connected.TryGetValue(start, out bool result)) return result;
        if (VoxelTerrain.Octree == null || VoxelTerrain.ReadOnlyOctree == null ||
            !BelowSurface(start, frame)) return false;

        Span<Vector3> samples = stackalloc Vector3[4];
        if (OpenSeaColumn(world, start, frame, samples)) return connected[start] = true;
        if (remaining <= 0) return false;

        visited.Clear();
        pending.Clear();
        visited.Add(start);
        pending.Add(start);
        Span<Grid3> neighbors = stackalloc Grid3[GridController.CARDINAL_NEIGHBOUR_COUNT];
        for (int i = 0; i < pending.Count; i++)
        {
            if (remaining-- <= 0) return false;
            Grid3 from = pending[i];
            int count = 0;
            GridController.PopulateGridNeighbours(neighbors, ref count, from);
            for (int j = 0; j < count; j++)
            {
                Grid3 to = neighbors[j];
                if (visited.Contains(to) || !BelowSurface(to, frame) || !CanCross(world, from, to, samples))
                    continue;
                if (connected.TryGetValue(to, out result)) return Mark(result);
                if (OpenSeaColumn(world, to, frame, samples)) return Mark(true);
                // An incomplete search cannot prove either ocean access or a
                // dry compartment for other starting points in the same mine.
                if (pending.Count >= MaximumCells) return false;
                visited.Add(to);
                pending.Add(to);
            }
        }
        return Mark(false);
    }

    private bool Mark(bool reachesSea)
    {
        foreach (var grid in pending) connected[grid] = reachesSea;
        return reachesSea;
    }

    private static bool BelowSurface(Grid3 grid, TideSchedule.Frame frame)
    {
        Vector3 center = grid.ToVector3();
        return center.y > 0f && center.y - 1f < TideSchedule.SeaLevelAt(frame, center.x);
    }

    private static bool OpenSeaColumn(GridController world, Grid3 start, TideSchedule.Frame frame, Span<Vector3> samples)
    {
        Vector3 center = start.ToVector3();
        float sea = TideSchedule.SeaLevelAt(frame, center.x);
        if (!OceanSurface(center, sea)) return false;
        for (Grid3 from = start; from.ToVector3().y + 1f < sea; from += Grid3.Up)
            if (!CanCross(world, from, from + Grid3.Up, samples)) return false;
        return true;
    }

    // A newly closed wall/ceiling now blocks air links. For this one check
    // only, look through construction but never through the island itself.
    internal static bool WasOpenWater(GridController world, Grid3 start)
    {
        if (VoxelTerrain.Octree?.Root == null || VoxelTerrain.ReadOnlyOctree == null) return false;
        Vector3 center = start.ToVector3();
        float sea = TideSchedule.SeaLevelAt(center.x);
        if (!OceanSurface(center, sea)) return false;
        var original = Vector3Int.FloorToInt(center - VoxelConstants.TerrainMeshOffset);
        if (original.y < 0 || VoxelTerrain.GetReadonlyDensityWorldSpace(original) >= 127) return false;
        Span<Vector3> samples = stackalloc Vector3[4];
        for (Grid3 from = start; from.ToVector3().y + 1f < sea; from += Grid3.Up)
        {
            Grid3 next = from + Grid3.Up;
            if (!world.IsVoxelFaceOpen(from, next, from.Middle(next), samples)) return false;
        }
        return true;
    }

    private static bool OceanSurface(Vector3 center, float sea)
    {
        var surface = new Vector3(center.x, sea, center.z);
        var sample = Vector3Int.FloorToInt(surface - VoxelConstants.TerrainMeshOffset);
        int edge = VoxelConstants.Offset;
        // A stairwell cut through the island can have a clear vertical view.
        // Require an originally submerged column as well as a clear live path.
        if (sample.x < -edge || sample.x >= edge || sample.z < -edge || sample.z >= edge ||
            VoxelTerrain.GetReadonlyDensityWorldSpace(sample) >= 127 ||
            VoxelTerrain.GetDensityWorldSpace(sample) >= 127f / 255f)
            return false;
        // The orbital asteroid also lives in the world's terrain octree.
        var terrain = VoxelTerrain.Instance;
        return terrain is null || !terrain.OctreeRaycast(surface, Vector3.up, out Vector3? roof) ||
            !roof.HasValue || roof.Value.y + VoxelConstants.TerrainMeshOffset.y - sea > RoofClearance;
    }

    private static bool CanCross(GridController world, Grid3 from, Grid3 to, Span<Vector3> samples)
    {
        if (world.RoomController.GetRoom(to) != null) return false;
        Grid3 face = from.Middle(to);
        Cell next = world.GetCell(to);
        return !Cell.IsInCrewModule(next, out _) && next?.IsOpenAir(allowCrewModules: false) != false &&
            world.GetCell(from)?.IsOpenAir(face, allowCrewModules: false) != false &&
            next?.IsOpenAir(face, allowCrewModules: false) != false && world.IsVoxelFaceOpen(from, to, face, samples);
    }

    internal static bool WetFromLocalWater(GridController world, WorldGrid grid, float height, bool needsSupply)
    {
        // Residual saltwater can corrode metal. Only an actively supplied flood
        // may feed the leak routine, which adds water to the receiving room.
        if (needsSupply && !TideRoomWater.IsFlooded(world, grid)) return false;
        var cell = AtmosphericsController.World?.GetAtmosphereLocal(grid, allowCrewModules: false);
        if (cell == null || cell.BeingDestroyed || cell.ParentGridController != world ||
            cell.Mode != AtmosphereHelper.AtmosphereMode.World || cell.GasMixture.PollutedWater.Quantity.ToDouble() <= 0d)
            return false;
        double volume = cell.Volume.ToDouble();
        double water = (cell.GasMixture.Water.Quantity.ToDouble() + cell.GasMixture.PollutedWater.Quantity.ToDouble()) *
            TideSeawater.MolarVolume * cell.LiquidWorldVolumeScale;
        return volume >= 100d && water > 0d && grid.Value.ToVector3().y - 1d + 2d * water / volume >= height;
    }
}
