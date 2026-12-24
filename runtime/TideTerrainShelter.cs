using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Structures;
using Assets.Scripts.Util;
using Objects.Structures;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

internal static class TideTerrainShelter
{
    private const int Surface = 127;
    // Covers the island relief, including tall excavations, without counting orbital rock as a roof.
    private const int RoofCheckDistance = 80;
    private const int MaxLeafSteps = 500;
    private const float RoofProbeLift = 0.55f;
    private const float FirstApproachSample = 4f;
    private const float RockFaceClearance = 2f;

    internal static bool BlocksWave(Vector3 point, Vector3 upstream, int colliderRange = 0,
        bool requireRoof = false)
    {
        if (VoxelTerrain.Octree?.Root == null || VoxelTerrain.ReadOnlyOctree == null)
            return false;

        if (IsPackedInRock(point))
            return true;

        // Crests travel along X. Keep the vertical basin probes and the jetpack wind test separate.
        bool crest = colliderRange > 0 && (upstream.x == 1f || upstream.x == -1f);
        if (crest && float.IsFinite(FirstRock(point, (int)upstream.x, colliderRange)))
            return !requireRoof || HasRockRoof(point);

        // Beyond normal collider range, require overhead cover all the way to the rock face.
        VoxelTerrain terrain = VoxelTerrain.Instance;
        if (!terrain || !HasRoof(terrain, point, crest))
            return false;

        float distanceToRock = float.PositiveInfinity;
        if (terrain.OctreeRaycast(point, upstream, out Vector3? hit) && hit.HasValue)
            distanceToRock = Vector3.Dot(hit.Value + VoxelConstants.TerrainMeshOffset - point, upstream);
        if (crest && distanceToRock > colliderRange)
        {
            // A thin wall may stand in front of the first dense octree hit, or be the only wall.
            Vector3 beyond = point + upstream * colliderRange;
            float limit = float.IsFinite(distanceToRock) ? distanceToRock - colliderRange : VoxelConstants.Size;
            float wall = FirstRock(beyond, (int)upstream.x, (int)limit + 1);
            if (colliderRange + wall < distanceToRock)
                distanceToRock = colliderRange + wall;
        }
        if (!float.IsFinite(distanceToRock))
            return false;

        float approachLength = distanceToRock - RockFaceClearance;
        if (approachLength <= 0f)
            return true;

        // A distant ridge should not shield an open tunnel mouth. Space the probes to keep long casts bounded.
        for (float distance = FirstApproachSample; distance < approachLength; distance *= 2f)
        {
            if (!HasRoof(terrain, point + upstream * distance, crest))
                return false;
        }
        return HasRoof(terrain, point + upstream * approachLength, crest);
    }

    private static bool HasRockRoof(Vector3 point) =>
        float.IsFinite(FirstRock(point, 1, RoofCheckDistance, vertical: true));

    private static bool HasRoof(VoxelTerrain terrain, Vector3 point, bool crest) =>
        crest ? HasRockRoof(point) : terrain.OctreeRaycast(point + Vector3.up * RoofProbeLift, Vector3.up);

    // OctreeRaycast skips densities up to 230. The mesh can already be solid at 128.
    // Test lattice planes along the ray, even when the host has no terrain collider.
    // Interpolate across the plane so a floor just below the ray doesn't count as a wall.
    private static float FirstRock(Vector3 point, int step, int range, bool vertical = false)
    {
        Vector3 grid = point - VoxelConstants.TerrainMeshOffset;
        Vector3Int lower = Vector3Int.FloorToInt(grid);
        int offset = VoxelConstants.Offset;
        if (lower.z < -offset || lower.z >= offset - 1 ||
            (vertical ? lower.x < -offset || lower.x >= offset - 1 : lower.y < 0 || lower.y >= VoxelConstants.Size - 1))
            return float.PositiveInfinity;

        float u = vertical ? grid.x - lower.x : grid.y - lower.y;
        float v = grid.z - lower.z;
        int plane = (vertical ? lower.y : lower.x) + (step > 0 ? 1 : 0);
        Vector3Int along = vertical ? new Vector3Int(1, 0, 0) : new Vector3Int(0, 1, 0);
        var across = new Vector3Int(0, 0, 1);
        int maxDepth = VoxelTerrain.Octree.MaxDepth;
        for (int i = 0; i < MaxLeafSteps && range > 0; i++)
        {
            if (vertical ? plane < 0 || plane >= VoxelConstants.Size : plane < -offset || plane >= offset)
                break;

            var world = vertical ? new Vector3Int(lower.x, plane, lower.z) : new Vector3Int(plane, lower.y, lower.z);
            Vector3Int origin = VoxelTerrain.WorldToOctreeSpace(world);
            int depth = 0;
            float a = Density(origin, ref depth);
            float b = Density(origin + along, ref depth);
            float c = Density(origin + across, ref depth);
            float d = Density(origin + along + across, ref depth);
            float near = a + (b - a) * u;
            float far = c + (d - c) * u;
            if (near + (far - near) * v > Surface)
                return (plane - (vertical ? grid.y : grid.x)) * step;

            // All four densities repeat until the smallest aligned octree leaf ends.
            int size = depth < maxDepth ? 1 << (maxDepth - depth) : 1;
            int index = (vertical ? origin.y : origin.x) & (size - 1);
            int advance = step > 0 ? size - index : index + 1;
            plane += step * advance;
            range -= advance;
        }
        return float.PositiveInfinity;
    }

    private static byte Density(Vector3Int cell, ref int depth)
    {
        var tree = VoxelTerrain.Octree;
        var live = tree.Get(cell, out var node, out _);
        if (live.Depth > depth)
            depth = live.Depth;
        if (node != null && node.IsModified)
            return live.Density;

        // An unedited leaf may border a player edit inside a larger natural air node.
        // Retain both boundaries so the scan never skips a freshly placed dirt wall.
        var natural = VoxelTerrain.ReadOnlyOctree.Get(cell, (sbyte)tree.MaxDepth);
        if (natural.Depth > depth)
            depth = natural.Depth;
        return natural.Density;
    }

    // A rock shelter is not necessarily a Stationeers Room. For targets
    // that require a closed hangar, follow side passages too. A cliff or
    // an overhang by itself does not count. Never cache across wave slices.
    internal sealed class Enclosures
    {
        private const int SearchLimit = 2048;
        private readonly Dictionary<Grid3, bool> results = new();
        private readonly HashSet<Grid3> seen = new();
        private readonly List<Grid3> queue = new();
        private int remaining;

        internal void BeginSweep()
        {
            Invalidate();
            remaining = SearchLimit * 2;
        }

        internal void Invalidate() => results.Clear();

        internal bool Contains(Vector3 point)
        {
            if (!float.IsFinite(point.sqrMagnitude) || VoxelTerrain.Octree?.Root == null ||
                VoxelTerrain.ReadOnlyOctree == null || !TryGetCell(point, out _)) return false;
            if (IsPackedInRock(point)) return true;
            Grid3 start = new WorldGrid(point).Value;
            if (results.TryGetValue(start, out bool enclosed)) return enclosed;
            if (remaining <= 0) return false;
            if (!HasRockRoof(start.ToVector3())) return results[start] = false;

            var world = GridController.World;
            Span<Grid3> adjacent = stackalloc Grid3[GridController.CARDINAL_NEIGHBOUR_COUNT];
            Span<Vector3> samples = stackalloc Vector3[4];
            seen.Clear();
            queue.Clear();
            seen.Add(start);
            queue.Add(start);
            for (int i = 0; i < queue.Count; i++)
            {
                // On an incomplete search leave the normal exposure rules in
                // force. Never infer safety just because the work limit ran out.
                if (remaining-- <= 0) return false;
                Grid3 from = queue[i];
                int count = 0;
                GridController.PopulateGridNeighbours(adjacent, ref count, from);
                for (int j = 0; j < count; j++)
                {
                    Grid3 next = adjacent[j];
                    if (next.y < 0 || seen.Contains(next)) continue;
                    Grid3 face = from.Middle(next);
                    if (!world.IsVoxelFaceOpen(from, next, face, samples) ||
                        Sealed(world, face, next)) continue;
                    if (results.TryGetValue(next, out enclosed)) return Remember(enclosed);
                    if (!TryGetCell(next.ToVector3(), out _) ||
                        next.y > from.y && !HasRockRoof(next.ToVector3())) return Remember(false);
                    if (queue.Count >= SearchLimit) return false;
                    seen.Add(next);
                    queue.Add(next);
                }
            }
            return Remember(true);
        }

        private static bool Sealed(GridController world, Grid3 face, Grid3 next)
        {
            // The equipment being checked may itself fill its cell. Only
            // architecture can close a path, never a machine or ship hull.
            if (world.Get<Structure>(next, StructureElement.Center) is Frame frame &&
                WaveImpact.IsIntactSeal(frame)) return true;
            foreach (var panel in world.GetFaceStructures(face))
                if (panel is Wall or Door or Cladding && panel is not Door { IsOpen: true } &&
                    WaveImpact.IsIntactSeal(panel)) return true;
            return false;
        }

        private bool Remember(bool enclosed)
        {
            foreach (Grid3 cell in queue) results[cell] = enclosed;
            return enclosed;
        }
    }

    internal static bool IsTerrainLocked(Vector3 center)
    {
        if (VoxelTerrain.Octree?.Root == null || VoxelTerrain.ReadOnlyOctree == null ||
            !TryGetCell(center, out var lower))
            return false;

        // A full side or the top of the cell must be embedded in solid terrain.
        // A foundation resting on dirt, a corner contact or a distant roof doesn't qualify.
        bool west = true, east = true, south = true, north = true, top = true;
        for (int x = 0; x <= 1; x++)
        for (int z = 0; z <= 1; z++)
        {
            bool upper = IsSolid(lower + new Vector3Int(x, 1, z));
            top &= upper;
            if (upper && IsSolid(lower + new Vector3Int(x, 0, z)))
                continue;
            if (x == 0) west = false;
            else east = false;
            if (z == 0) south = false;
            else north = false;
        }
        return west || east || south || north || top;
    }

    private static bool TryGetCell(Vector3 point, out Vector3Int lower)
    {
        // Native mesh positions are shifted from the density lattice.
        lower = Vector3Int.FloorToInt(point - VoxelConstants.TerrainMeshOffset);
        int offset = VoxelConstants.Offset;
        return lower.x >= -offset && lower.x < offset - 1 && lower.z >= -offset && lower.z < offset - 1 &&
            lower.y >= 0 && lower.y < VoxelConstants.Size - 1;
    }

    private static bool IsSolid(Vector3Int sample) =>
        VoxelTerrain.GetDensityWorldSpace(sample) > Surface / 255f;

    private static bool IsPackedInRock(Vector3 point)
    {
        if (!TryGetCell(point, out var lower))
            return false;

        for (int x = 0; x <= 1; x++)
        for (int y = 0; y <= 1; y++)
        for (int z = 0; z <= 1; z++)
        {
            if (!IsSolid(lower + new Vector3Int(x, y, z)))
                return false;
        }
        return true;
    }
}
