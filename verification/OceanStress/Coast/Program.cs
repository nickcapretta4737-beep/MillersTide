// dotnet run --project verification/OceanStress/Coast -c Release
// Use actual Unity math with a synthetic flat voxel field and a removable seawall.
using System.Diagnostics;
using MillersTide;
using TerrainSystem;
using UnityEngine;

var coast = new TideOceanCoast();
Vector2Int anchor = new(0, 1408);
float now = 0;
void Refresh()
{
    now += 9f;
    for (int i = 0; i < 25; i++) coast.Prepare(anchor, 18, now);
}

Refresh();
int revision = coast.Revision;
if (revision == 0 || coast.TryGetNearestShore(new Vector3(0,17,1408), 24, out _))
    throw new Exception("Missing open ocean");
for (int i = 0; i < 15; i++) Refresh();
var start = Stopwatch.GetTimestamp();
for (int i = 0; i < 150; i++) Refresh();
Console.WriteLine($"150 unchanged scans of 9409 columns, {Stopwatch.GetElapsedTime(start).TotalMilliseconds/150:F3} ms/scan, {coast.Revision-revision} redundant rebuilds including warmup");
if (coast.Revision != revision && !args.Contains("--baseline")) throw new Exception("Unchanged terrain rebuilt the mesh");
for (int i = 0; i < 60; i++)
{
    VoxelTerrain.Wall = (i & 1) == 0;
    Refresh();
    coast.Sample(0, 1408, out float distance, out float depth, out bool swell);
    bool nearby = coast.TryGetNearestShore(new Vector3(0,17,1408), 24, out var source);
    if (nearby != VoxelTerrain.Wall || (depth < 0) != nearby || swell == nearby ||
        (nearby && (distance >= 0 || source.y <= 18)) || (!nearby && distance != 48))
        throw new Exception($"Stale field at {i} with distance={distance}, depth={depth}, nearby={nearby}, swell={swell}");
}

for (int i = 0; i < 18; i++)
{
    anchor = new Vector2Int(32*i, 1408);
    for (int frame = 0; frame < 25; frame++) coast.Prepare(anchor, 18, now += .015f);
    coast.Sample(anchor.x, anchor.y, out float distance, out _, out bool swell);
    if (!swell || distance != 48) throw new Exception("Camera movement damaged shoreline");
}

// Changing the tide or the camera must not copy old depths into the new area.
// Compare a moving, partially reused field directly against fresh scans.
for (int i = 0; i < 30; i++)
{
    var reference = new TideOceanCoast();
    anchor = new Vector2Int(160 + i % 5 * 32, -160 + i / 5 * 32);
    float level = 18 - i / 5 * 0.5f;
    for (int j = 0; j < 25; j++)
    {
        now += 0.015f;
        coast.Prepare(anchor, level, now);
        reference.Prepare(anchor, level, now);
    }
    for (int x = anchor.x - 90; x <= anchor.x + 90; x += 3)
    for (int z = anchor.y - 90; z <= anchor.y + 90; z += 3)
    {
        coast.Sample(x, z, out float distance, out float depth, out bool swell);
        reference.Sample(x, z, out float expected, out float expectedDepth, out bool expectedSwell);
        if (distance != expected || depth != expectedDepth || swell != expectedSwell)
            throw new Exception($"Stale field at {x}, {z}");
    }
}
Console.WriteLine("PASS 60 edits, 18 camera anchors and 111630 sample checks at six tide levels");

// Time the final rapid return to high tide. Reusing a terrain sample must
// never reuse the old water depth, connectivity or shoreline distances.
anchor = new Vector2Int(0, 1408);
VoxelTerrain.Wall = true;
coast = new TideOceanCoast();
for (int frame = 0; frame < 25; frame++) coast.Prepare(anchor, 14.5f, 0f);
int reads = 0;
for (int step = 1; step <= 7; step++)
{
    float level = 14.5f + step * .5f;
    var reference = new TideOceanCoast();
    for (int frame = 0; frame < 25; frame++) reference.Prepare(anchor, level, 0f);
    int before = VoxelTerrain.Reads;
    for (int frame = 0; frame < 25; frame++) coast.Prepare(anchor, level, step + frame * .015f);
    reads += VoxelTerrain.Reads - before;
    for (int x = -40; x <= 40; x++)
    {
        coast.Sample(x, anchor.y, out float distance, out float depth, out bool swell);
        reference.Sample(x, anchor.y, out float expected, out float expectedDepth, out bool expectedSwell);
        if (distance != expected || depth != expectedDepth || swell != expectedSwell)
            throw new Exception($"Stale returning tide at {x} m, level {level}");
    }
}
Console.WriteLine($"Returning tide, seven half-metre steps, {reads} voxel reads after initial survey");
if (!args.Contains("--baseline"))
{
    if (reads != 0) throw new Exception("Re-probed terrain during a tide change");
    VoxelTerrain.Wall = false;
    for (int frame = 0; frame < 25; frame++) coast.Prepare(anchor, 18f, 8f);
    if (coast.TryGetNearestShore(new Vector3(0,17,1408), 24, out _))
        throw new Exception("Tide changes postponed the terrain edit scan");

    // Mimic an edit on both X and Z patch boundaries between two tide levels.
    // Just the four touched patches should be read, even on the negative side.
    VoxelTerrain.Wall = true;
    TideOceanCoast.NoteTerrainEdit(new Vector3(0, 18, 1408));
    int startReads = VoxelTerrain.Reads;
    for (int frame = 0; frame < 25; frame++) coast.Prepare(anchor, 17.5f, 9f);
    int dirtyReads = VoxelTerrain.Reads - startReads;
    if (dirtyReads <= 0 || dirtyReads > 4 * 64 * 9 ||
        !coast.TryGetNearestShore(new Vector3(0, 17, 1408), 10, out _))
        throw new Exception("Missed local terrain edit or invalidated the whole shoreline");
    coast.Sample(-4f, 1406f, out _, out float west, out _);
    coast.Sample(4f, 1410f, out _, out float east, out _);
    if (west >= 0 || east >= 0) throw new Exception("Edit did not invalidate both sides of patch border");
    Console.WriteLine($"PASS edited shoreline detected on next tide step, {dirtyReads} local voxel probes");
}
namespace MillersTide { internal static class TideSchedule { public const float SeaLevel = 18; } }
namespace TerrainSystem
{
    internal static class VoxelConstants
    {
        public const int Offset = 2048, Size = 4096;
        public static Vector3 TerrainMeshOffset => default;
    }
    internal sealed class VoxelTerrain
    {
        internal static bool Wall;
        internal static int Reads;
        internal static readonly VoxelTerrain Instance = new();
        internal static readonly object Octree = new(), ReadOnlyOctree = new();
        public static implicit operator bool(VoxelTerrain terrain) => terrain != null;
        internal static float GetDensityWorldSpace(Vector3Int p)
        {
            Reads++;
            return p.y <= (Wall && Math.Abs(p.x) < 8 ? 19 : 13) ? 1f : 0f;
        }
    }
}
