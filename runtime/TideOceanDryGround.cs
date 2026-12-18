using System;
using System.Collections.Generic;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

internal sealed class TideOceanDryGround
{
    private const int CellSize = 2;
    private const int HalfWidth = 64;
    private const int AnchorStep = 32;
    private const int Side = 2 * HalfWidth / CellSize + 1;
    private const int CellCount = Side * Side;
    private const int SampleSide = Side * CellSize + 3;
    private const int CellsPerUpdate = 768;
    internal const int MaximumDensityReadsPerUpdate = 1024;
    private const float RefreshInterval = 3.5f;
    private const float HorizonRefreshInterval = 9f;
    private const float SolidDensity = 132f / 255f;

    private readonly List<Vector2Int> combinedCuts = new();
    private readonly byte[] samples = new byte[SampleSide * SampleSide];
    private Field ready = new();
    private Field pending = new();
    private Vector3 meshOffset;
    private int nextCell = CellCount;
    private int firstSampleX;
    private int firstSampleZ;
    private int lowerY;
    private int upperY;
    private float lastFullRefresh = float.NegativeInfinity;
    private int readsRemaining;
    private int maximumReadsPerCell;
    private bool published;
    private bool reuseCells;

    internal int Revision { get; private set; }
    internal bool HasCuts => published && ready.Cuts.Count > 0;

    internal int Refresh(Vector2Int anchor, float seaLevel, float time, bool horizonOnly = false)
    {
        if (!float.IsFinite(seaLevel) || !VoxelTerrain.Instance || VoxelTerrain.Octree == null || VoxelTerrain.ReadOnlyOctree == null)
        {
            if (published && ready.Cuts.Count > 0)
                Revision++;
            published = false;
            nextCell = CellCount;
            ready.Cuts.Clear();
            return Revision;
        }

        var center = new Vector2Int(Mathf.RoundToInt((float)anchor.x / AnchorStep) * AnchorStep,
            Mathf.RoundToInt((float)anchor.y / AnchorStep) * AnchorStep);
        float interval = horizonOnly ? HorizonRefreshInterval : RefreshInterval;
        bool fresh = published && ready.SeaLevel == seaLevel &&
            time >= lastFullRefresh && time - lastFullRefresh < interval;
        if (nextCell == CellCount)
        {
            if (fresh && ready.Center.Equals(center))
                return Revision;
            Begin(center, seaLevel, fresh);
        }
        else if (pending.SeaLevel != seaLevel || Math.Abs(pending.Center.x - center.x) > AnchorStep ||
            Math.Abs(pending.Center.y - center.y) > AnchorStep)
            Begin(center, seaLevel, fresh);

        readsRemaining = MaximumDensityReadsPerUpdate;
        int stop = Math.Min(CellCount, nextCell + CellsPerUpdate);
        for (; nextCell < stop; nextCell++)
        {
            int x = pending.Center.x - HalfWidth + nextCell % Side * CellSize;
            int z = pending.Center.y - HalfWidth + nextCell / Side * CellSize;
            bool solid;
            if (!TryReuse(x, z, out solid))
            {
                // Finish each cell atomically, while capping even a cold-cache batch at this frame's budget.
                if (readsRemaining < maximumReadsPerCell)
                    break;
                solid = IsSolidCell(x, z);
            }
            pending.Solid[nextCell] = solid;
            if (solid)
                pending.Cuts.Add(new Vector2Int(x, z));
        }

        if (nextCell != CellCount)
            return Revision;

        if (!SameCuts(ready.Cuts, pending.Cuts))
            Revision++;
        (ready, pending) = (pending, ready);
        published = true;
        if (!reuseCells)
            lastFullRefresh = time;
        return Revision;
    }

    internal bool Covers(float minX, float maxX, float minZ, float maxZ)
    {
        if (!HasCuts || !(minX < maxX) || !(minZ < maxZ))
            return false;

        // Both meshes agree on the same 2 m cuts. Erase a detailed quad only when every cut cell it touches is solid.
        int firstX = Mathf.FloorToInt((minX - ready.Center.x + HalfWidth + 1f) / CellSize);
        int lastX = Mathf.CeilToInt((maxX - ready.Center.x + HalfWidth + 1f) / CellSize);
        int firstZ = Mathf.FloorToInt((minZ - ready.Center.y + HalfWidth + 1f) / CellSize);
        int lastZ = Mathf.CeilToInt((maxZ - ready.Center.y + HalfWidth + 1f) / CellSize);
        if (firstX < 0 || firstZ < 0 || lastX > Side || lastZ > Side || firstX >= lastX || firstZ >= lastZ)
            return false;
        for (int z = firstZ; z < lastZ; z++)
            for (int x = firstX; x < lastX; x++)
                if (!ready.Solid[z * Side + x])
                    return false;
        return true;
    }

    internal IReadOnlyList<Vector2Int> CombineWithRooms(IReadOnlyList<Vector2Int> rooms)
    {
        List<Vector2Int> cuts = ready.Cuts;
        if (cuts.Count == 0)
            return rooms;
        if (rooms.Count == 0)
            return cuts;

        combinedCuts.Clear();
        int land = 0;
        foreach (Vector2Int room in rooms)
        {
            while (land < cuts.Count && Compare(cuts[land], room) < 0)
                combinedCuts.Add(cuts[land++]);
            if (land < cuts.Count && cuts[land].Equals(room))
                land++;
            combinedCuts.Add(room);
        }
        while (land < cuts.Count)
            combinedCuts.Add(cuts[land++]);
        return combinedCuts;
    }

    private void Begin(Vector2Int center, float seaLevel, bool reuse)
    {
        meshOffset = VoxelConstants.TerrainMeshOffset;
        pending.Center = center;
        pending.SeaLevel = seaLevel;
        pending.Cuts.Clear();
        Array.Clear(samples, 0, samples.Length);
        firstSampleX = Mathf.FloorToInt(center.x - HalfWidth - 1f - meshOffset.x);
        firstSampleZ = Mathf.FloorToInt(center.y - HalfWidth - 1f - meshOffset.z);
        lowerY = Mathf.FloorToInt(seaLevel - meshOffset.y);
        upperY = Mathf.CeilToInt(seaLevel + TideSurfProfile.MaximumCrest - meshOffset.y);
        // A 2 m cell at a fractional mesh offset can touch up to four lattice points on either axis.
        maximumReadsPerCell = 16 * (upperY - lowerY + 1);
        reuseCells = reuse && Math.Abs(ready.Center.x - center.x) <= 2 * HalfWidth &&
            Math.Abs(ready.Center.y - center.y) <= 2 * HalfWidth;
        nextCell = 0;
    }

    private bool TryReuse(int x, int z, out bool solid)
    {
        solid = false;
        if (!reuseCells)
            return false;
        int column = (x - ready.Center.x + HalfWidth) / CellSize;
        int row = (z - ready.Center.y + HalfWidth) / CellSize;
        if ((uint)column >= Side || (uint)row >= Side)
            return false;
        solid = ready.Solid[row * Side + column];
        return true;
    }

    private bool IsSolidCell(int centerX, int centerZ)
    {
        int minX = Mathf.FloorToInt(centerX - 1f - meshOffset.x);
        int maxX = Mathf.CeilToInt(centerX + 1f - meshOffset.x);
        int minZ = Mathf.FloorToInt(centerZ - 1f - meshOffset.z);
        int maxZ = Mathf.CeilToInt(centerZ + 1f - meshOffset.z);
        int bound = VoxelConstants.Offset;
        if (minX < -bound || maxX >= bound || minZ < -bound || maxZ >= bound || lowerY < 0 || upperY >= VoxelConstants.Size)
            return false;

        // The terrain mesher interpolates these samples. A single air corner leaves the water opening visible.
        for (int z = minZ; z <= maxZ; z++)
            for (int x = minX; x <= maxX; x++)
                if (!ColumnIsSolid(x, z))
                    return false;
        return true;
    }

    private bool ColumnIsSolid(int x, int z)
    {
        int index = (z - firstSampleZ) * SampleSide + x - firstSampleX;
        byte state = samples[index];
        if (state != 0)
            return state == 2;

        for (int y = lowerY; y <= upperY; y++)
        {
            readsRemaining--;
            if (VoxelTerrain.GetDensityWorldSpace(new Vector3Int(x, y, z)) >= SolidDensity)
                continue;
            samples[index] = 1;
            return false;
        }
        samples[index] = 2;
        return true;
    }

    private static int Compare(Vector2Int a, Vector2Int b) => a.y != b.y ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x);

    private static bool SameCuts(List<Vector2Int> left, List<Vector2Int> right)
    {
        if (left.Count != right.Count)
            return false;
        for (int i = 0; i < left.Count; i++)
            if (!left[i].Equals(right[i]))
                return false;
        return true;
    }

    private sealed class Field
    {
        internal readonly bool[] Solid = new bool[CellCount];
        internal readonly List<Vector2Int> Cuts = new();
        internal Vector2Int Center;
        internal float SeaLevel;
    }
}
