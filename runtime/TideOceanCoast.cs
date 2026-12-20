using System;
using System.Threading;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

internal sealed class TideOceanCoast
{
    private const int GridSpacing = 2;
    private const int AnchorSpacing = 32;
    private const int HalfWidth = 96;
    private const int Side = 2 * HalfWidth / GridSpacing + 1;
    private const int Count = Side * Side;
    private const int ColumnsPerUpdate = 384;
    private const int CachedColumnsPerUpdate = 2048;
    private const float RefreshInterval = 8f;
    private const float MaximumShoreDistance = 48f;
    private const float OpenWaterDepth = 4f;
    private const float MaximumSwashReach = 2.4f;
    private const float MaximumSwashHeight = 0.30f;
    private const float SolidDensity = 127f / 255f;
    private const int MaximumSurfaceSearch = 8;

    // Mark only 16 m patches touched by a dig or soil replacement. Multiple
    // patches can share a slot safely: an alias only causes extra probes.
    // Terrain callbacks can arrive on another thread. Let the next shoreline
    // survey consume the new stamps instead of restarting a scan per voxel.
    private static readonly int[] edits = new int[128 * 128];
    private static int Patch(int x, int z) => ((x >> 4) & 127) + (((z >> 4) & 127) << 7);

    internal static void NoteTerrainEdit(Vector3 point)
    {
        int x = (int)Math.Floor(point.x), z = (int)Math.Floor(point.z);
        for (int a = (x - 1) >> 4; a <= (x + 1) >> 4; ++a)
        for (int b = (z - 1) >> 4; b <= (z + 1) >> 4; ++b)
            Interlocked.Increment(ref edits[Patch(a << 4, b << 4)]);
    }

    private Field ready = new();
    private Field pending = new();
    private readonly Vector2[] nearestShore = new Vector2[Count];
    private readonly float[] nearestDistanceSquared = new float[Count];
    private readonly int[] oceanQueue = new int[Count];
    private int nextColumn = Count;
    private int reuseOffsetX;
    private int reuseOffsetZ;
    private float lastFullRefresh;
    private float fallbackSeaLevel = TideSchedule.SeaLevel;
    private bool reuseColumns;
    private bool published;

    internal int Revision { get; private set; }

    internal void Prepare(Vector2Int anchor, float seaLevel, float now)
    {
        fallbackSeaLevel = seaLevel;
        Vector2Int center = new(Mathf.RoundToInt((float)anchor.x / AnchorSpacing) * AnchorSpacing,
            Mathf.RoundToInt((float)anchor.y / AnchorSpacing) * AnchorSpacing);
        VoxelTerrain terrain = VoxelTerrain.Instance;
        bool nativeReady = terrain && VoxelTerrain.Octree != null && VoxelTerrain.ReadOnlyOctree != null;
        Vector3 offset = VoxelConstants.TerrainMeshOffset;

        if (nextColumn == Count || pending.SeaLevel != seaLevel || pending.NativeTerrain != nativeReady ||
            !pending.MeshOffset.Equals(offset) ||
            Math.Abs(pending.Center.x - center.x) > AnchorSpacing || Math.Abs(pending.Center.y - center.y) > AnchorSpacing)
        {
            // Changing the tide changes depth and ocean connectivity, but not the
            // voxel surface. Keep the edit deadline independent of tide changes.
            bool matchingTerrain = published && ready.NativeTerrain == nativeReady && ready.MeshOffset.Equals(offset) &&
                now >= lastFullRefresh && now - lastFullRefresh < RefreshInterval;
            if (nextColumn == Count && matchingTerrain && ready.Center.Equals(center) && ready.SeaLevel == seaLevel)
                return;
            reuseOffsetX = (center.x - ready.Center.x) / GridSpacing;
            reuseOffsetZ = (center.y - ready.Center.y) / GridSpacing;
            reuseColumns = matchingTerrain && Math.Abs(reuseOffsetX) < Side && Math.Abs(reuseOffsetZ) < Side;
            pending.Center = center;
            pending.SeaLevel = seaLevel;
            pending.NativeTerrain = nativeReady;
            pending.MeshOffset = offset;
            pending.Origin = new Vector2(center.x - HalfWidth + offset.x, center.y - HalfWidth + offset.z);
            nextColumn = 0;
        }

        int stop = Math.Min(Count, nextColumn + (reuseColumns ? CachedColumnsPerUpdate : ColumnsPerUpdate));
        int remainingProbes = ColumnsPerUpdate;
        for (; nextColumn < stop && remainingProbes > 0; nextColumn++)
        {
            int column = nextColumn % Side;
            int row = nextColumn / Side;
            int cachedColumn = column + reuseOffsetX;
            int cachedRow = row + reuseOffsetZ;
            bool known = published && (uint)cachedColumn < Side && (uint)cachedRow < Side;
            int cachedIndex = cachedRow * Side + cachedColumn;
            int x = pending.Center.x - HalfWidth + column * GridSpacing;
            int z = pending.Center.y - HalfWidth + row * GridSpacing;
            // The authored island formula depends only on x and z. Reuse it
            // across tides, but still probe editable voxels on every full scan.
            float authored = known ? ready.AuthoredHeight[cachedIndex] : (float)AuthoredElevation(x, z);
            pending.AuthoredHeight[nextColumn] = authored;
            float height = authored + offset.y - 0.5f;
            pending.AuthoredWater[nextColumn] = height < pending.SeaLevel;
            int version = Volatile.Read(ref edits[Patch(x, z)]);
            pending.EditVersion[nextColumn] = version;
            if (reuseColumns && known && ready.EditVersion[cachedIndex] == version)
                height = ready.SurfaceHeight[cachedIndex];
            else
            {
                remainingProbes--;
                if (pending.NativeTerrain)
                    height = GetTerrainHeight(x, z, height, offset.y);
            }
            pending.SurfaceHeight[nextColumn] = height;
            pending.Depth[nextColumn] = pending.SeaLevel - height;
        }

        if (nextColumn == Count)
        {
            // Advancing the camera must not postpone a full refresh of edited terrain.
            if (!reuseColumns)
                lastFullRefresh = now;
            // Identical water columns also have identical shore distances.
            // Preserve the revision so the near mesh and breakers stay cached.
            if (published && ready.Center.Equals(pending.Center) && ready.MeshOffset.Equals(pending.MeshOffset) &&
                ready.SeaLevel == pending.SeaLevel && ready.NativeTerrain == pending.NativeTerrain &&
                pending.SurfaceHeight.AsSpan().SequenceEqual(ready.SurfaceHeight))
            {
                pending.EditVersion.AsSpan().CopyTo(ready.EditVersion);
                return;
            }

            int connected = FindConnectedOcean();
            BuildShoreDistances(connected);
            (ready, pending) = (pending, ready);
            published = true;
            Revision++;
        }
    }

    internal static bool IsAuthoredWater(float worldX, float worldZ, float seaLevel)
    {
        Vector3 offset = VoxelConstants.TerrainMeshOffset;
        return float.IsFinite(worldX) && float.IsFinite(worldZ) &&
            AuthoredElevation((double)worldX - offset.x, (double)worldZ - offset.z) + offset.y - 0.5d < seaLevel;
    }

    internal void Sample(float worldX, float worldZ, out float shoreDistance, out float waterDepth) =>
        Sample(worldX, worldZ, out shoreDistance, out waterDepth, out _);

    internal bool TryGetNearestShore(Vector3 observer, float range, out Vector3 source)
    {
        source = observer;
        Vector2 point = new((observer.x - ready.Origin.x) / GridSpacing, (observer.z - ready.Origin.y) / GridSpacing);
        if (!published || !(point.x >= 0f && point.y >= 0f && point.x < Side - 1 && point.y < Side - 1))
            return false;

        float rangeInCells = range / GridSpacing;
        float bestDistance = rangeInCells * rangeInCells;
        Vector2 best = default;
        int row = (int)point.y;
        int column = (int)point.x;
        bool found = false;
        // The nearest-shore working arrays describe ready until the next field is published on this thread.
        for (int z = row; z <= row + 1; z++)
        {
            for (int x = column; x <= column + 1; x++)
            {
                int index = z * Side + x;
                if (nearestDistanceSquared[index] >= MaximumShoreDistance * MaximumShoreDistance)
                    continue;

                Vector2 candidate = nearestShore[index];
                float distance = (point - candidate).sqrMagnitude;
                if (distance >= bestDistance)
                    continue;

                bestDistance = distance;
                best = candidate;
                found = true;
            }
        }

        if (found)
            source = new Vector3(ready.Origin.x + best.x * GridSpacing, ready.SeaLevel + 0.3f,
                ready.Origin.y + best.y * GridSpacing);
        return found;
    }

    internal void Sample(float worldX, float worldZ, out float shoreDistance, out float waterDepth, out bool canSwell)
    {
        float x = (worldX - ready.Origin.x) / GridSpacing;
        float z = (worldZ - ready.Origin.y) / GridSpacing;
        if (!published || x < 0f || z < 0f || !(x < Side - 1 && z < Side - 1))
        {
            shoreDistance = MaximumShoreDistance;
            waterDepth = OpenWaterDepth;
            canSwell = IsAuthoredWater(worldX, worldZ, fallbackSeaLevel);
            return;
        }

        int column = (int)x;
        int row = (int)z;
        int index = row * Side + column;
        float u = x - column;
        float v = z - row;
        float southwest = ready.Depth[index];
        float southeast = ready.Depth[index + 1];
        float northwest = ready.Depth[index + Side];
        float northeast = ready.Depth[index + Side + 1];
        float south = Mathf.Lerp(southwest, southeast, u);
        float north = Mathf.Lerp(northwest, northeast, u);
        waterDepth = Mathf.Lerp(south, north, v);
        float coastDistance = Interpolate(ready.ShoreDistance, index, u, v);
        float oceanInfluence = Mathf.Lerp(Mathf.Lerp(OceanSide(index), OceanSide(index + 1), u),
            Mathf.Lerp(OceanSide(index + Side), OceanSide(index + Side + 1), u), v);
        canSwell = waterDepth > 0f ? oceanInfluence > 0f :
            waterDepth > -MaximumSwashHeight && Mathf.Abs(coastDistance) < MaximumSwashReach;

        // Keep a pit's native depth sign without using its rim as a shoreline for the sea.
        shoreDistance = waterDepth >= 0f ? Mathf.Abs(coastDistance) : -Mathf.Abs(coastDistance);
        if (waterDepth == 0f)
        {
            shoreDistance = 0f;
        }
        else if (oceanInfluence > 0f &&
            (Mathf.Abs(coastDistance) < GridSpacing * 0.5f || (coastDistance > 0f) != (waterDepth > 0f)))
        {
            float across = Mathf.Lerp(southeast - southwest, northeast - northwest, v);
            float along = north - south;
            float slope = Mathf.Sqrt(across * across + along * along);
            if (slope > 0.0001f)
                shoreDistance = Mathf.Clamp(waterDepth * GridSpacing / slope, -GridSpacing, GridSpacing);
        }
    }

    private float OceanSide(int index) => ready.ConnectedWater[index] ? 1f : ready.Depth[index] > 0f ? -1f : 0f;

    private static float Interpolate(float[] values, int index, float u, float v) =>
        Mathf.Lerp(Mathf.Lerp(values[index], values[index + 1], u),
            Mathf.Lerp(values[index + Side], values[index + Side + 1], u), v);

    private static float GetTerrainHeight(int x, int z, float expected, float meshOffsetY)
    {
        int bound = VoxelConstants.Offset;
        int latticeY = Mathf.FloorToInt(expected - meshOffsetY);
        if (x < -bound || x >= bound || z < -bound || z >= bound ||
            latticeY <= MaximumSurfaceSearch || latticeY + MaximumSurfaceSearch >= VoxelConstants.Size)
            return expected;

        float density = VoxelTerrain.GetDensityWorldSpace(new Vector3Int(x, latticeY, z));
        int direction = density >= SolidDensity ? 1 : -1;
        for (int step = 1; step <= MaximumSurfaceSearch; step++)
        {
            int neighborY = latticeY + step * direction;
            float neighbor = VoxelTerrain.GetDensityWorldSpace(new Vector3Int(x, neighborY, z));
            if ((neighbor >= SolidDensity) != (density >= SolidDensity))
            {
                float fraction = (SolidDensity - density) / (neighbor - density);
                return neighborY - direction + fraction * direction + meshOffsetY;
            }
            density = neighbor;
        }

        // A joining client can see an empty column until the native terrain is delivered.
        return expected;
    }

    private int FindConnectedOcean()
    {
        Array.Clear(pending.ConnectedWater, 0, Count);
        int count = 0;
        // A terrain edit can remove an authored ocean cell, so require it to be wet today as well.
        for (int index = 0; index < Count; index++)
        {
            if (pending.AuthoredWater[index])
                JoinOcean(index, ref count);
        }

        for (int next = 0; next < count && count < Count; next++)
        {
            int index = oceanQueue[next];
            int x = index % Side;
            if (x > 0)
                JoinOcean(index - 1, ref count);
            if (x + 1 < Side)
                JoinOcean(index + 1, ref count);
            if (index >= Side)
                JoinOcean(index - Side, ref count);
            if (index + Side < Count)
                JoinOcean(index + Side, ref count);
        }
        return count;
    }

    private void JoinOcean(int index, ref int count)
    {
        if (pending.Depth[index] <= 0f || pending.ConnectedWater[index])
            return;
        pending.ConnectedWater[index] = true;
        oceanQueue[count++] = index;
    }

    private void BuildShoreDistances(int connected)
    {
        Array.Fill(nearestDistanceSquared, MaximumShoreDistance * MaximumShoreDistance);
        if (connected == 0 || connected == Count)
        {
            Array.Fill(pending.ShoreDistance, connected == 0 ? -MaximumShoreDistance : MaximumShoreDistance);
            return;
        }
        float[] depth = pending.Depth;
        bool[] ocean = pending.ConnectedWater;
        for (int z = 0; z < Side; z++)
        {
            for (int x = 0; x < Side; x++)
            {
                int index = z * Side + x;
                if (x + 1 < Side && ocean[index] != ocean[index + 1])
                {
                    float fraction = depth[index] / (depth[index] - depth[index + 1]);
                    Vector2 crossing = new(x + fraction, z);
                    LocateShore(index, x, z, crossing);
                    LocateShore(index + 1, x + 1, z, crossing);
                }
                if (z + 1 < Side && ocean[index] != ocean[index + Side])
                {
                    float fraction = depth[index] / (depth[index] - depth[index + Side]);
                    Vector2 crossing = new(x, z + fraction);
                    LocateShore(index, x, z, crossing);
                    LocateShore(index + Side, x, z + 1, crossing);
                }
            }
        }

        SpreadShoreDistances(1);
        SpreadShoreDistances(-1);
        for (int i = 0; i < Count; i++)
        {
            float distance = Mathf.Sqrt(nearestDistanceSquared[i]);
            pending.ShoreDistance[i] = ocean[i] ? distance : -distance;
        }
    }

    private void SpreadShoreDistances(int direction)
    {
        int start = direction > 0 ? 0 : Side - 1;
        for (int z = start; z >= 0 && z < Side; z += direction)
        {
            for (int x = start; x >= 0 && x < Side; x += direction)
            {
                int index = z * Side + x;
                int priorX = x - direction;
                int priorZ = z - direction;
                if (priorX >= 0 && priorX < Side)
                    ShareShore(index, x, z, z * Side + priorX);
                if (priorZ < 0 || priorZ >= Side)
                    continue;
                int priorRow = priorZ * Side;
                ShareShore(index, x, z, priorRow + x);
                if (x > 0)
                    ShareShore(index, x, z, priorRow + x - 1);
                if (x + 1 < Side)
                    ShareShore(index, x, z, priorRow + x + 1);
            }
        }
    }

    private void ShareShore(int index, int x, int z, int neighbor)
    {
        if (nearestDistanceSquared[neighbor] < MaximumShoreDistance * MaximumShoreDistance)
            LocateShore(index, x, z, nearestShore[neighbor]);
    }

    private void LocateShore(int index, int x, int z, Vector2 point)
    {
        float dx = (x - point.x) * GridSpacing;
        float dz = (z - point.y) * GridSpacing;
        float squared = dx * dx + dz * dz;
        if (squared < nearestDistanceSquared[index])
        {
            nearestDistanceSquared[index] = squared;
            nearestShore[index] = point;
        }
    }

    // Match the heights in tools/BuildWorld.mjs while native terrain is still streaming.
    private static double AuthoredElevation(double x, double z)
    {
        double seabed = 14.15 + 0.51 * Math.Sin(0.0061 * x + 0.0037 * z)
            + 0.36 * Math.Sin(0.0141 * z - 0.0036 * x) + 0.15 * Math.Cos(0.042 * x + 0.025 * z);
        double starter = 6.25 * Bench(x, z, 0, 0, 198, 118, 0.55);
        double east = 55 * Bench(x, z, 446, -278, 310, 180, 0.33);
        double west = 42 * Bench(x, z, -588, 305, 270, 170, 0.38);
        double causeway = 7.4 * Bench(x, z, 212, -118, 233, 63, 0.12);
        double outerShoal = 4.3 * Bench(x, z, 670, 633, 464, 160, 0.20);
        double original = seabed + Math.Max(Math.Max(starter, east), Math.Max(west, Math.Max(causeway, outerShoal)));
        if (x < -1024 && z < -1024)
            original += 8 * Bench(x, z, -1330, -1280, 210, 140, 0.38);
        else if (x > 1024 && z > 1024)
            original += 12 * Bench(x, z, 1320, 1330, 155, 235, 0.38);
        double depth = TideSchedule.SeaLevel - original;
        double blend = Math.Max(0d, Math.Min(1d, (depth - 1.65d) / (3d - 1.65d)));
        return original - 0.90d * (blend * blend * (3d - 2d * blend));
    }

    private static double Bench(double x, double z, int centerX, int centerZ, double radiusX, double radiusZ, double flat)
    {
        double u = (x - centerX) / radiusX;
        double v = (z - centerZ) / radiusZ;
        double t = Math.Max(0d, Math.Min(1d, (1d - u * u - v * v) / (1d - flat * flat)));
        return t * t * (3d - 2d * t);
    }

    private sealed class Field
    {
        internal readonly int[] EditVersion = new int[Count];
        internal readonly float[] AuthoredHeight = new float[Count];
        internal readonly float[] SurfaceHeight = new float[Count];
        internal readonly float[] Depth = new float[Count];
        internal readonly float[] ShoreDistance = new float[Count];
        internal readonly bool[] AuthoredWater = new bool[Count];
        internal readonly bool[] ConnectedWater = new bool[Count];
        internal Vector2Int Center;
        internal Vector3 MeshOffset;
        internal Vector2 Origin;
        internal float SeaLevel;
        internal bool NativeTerrain;
    }
}
