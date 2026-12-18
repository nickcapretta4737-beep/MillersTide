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
        internal static readonly VoxelTerrain Instance = new();
        internal static readonly object Octree = new(), ReadOnlyOctree = new();
        public static implicit operator bool(VoxelTerrain terrain) => terrain != null;
        internal static float GetDensityWorldSpace(Vector3Int p) =>
            p.y <= (Wall && Math.Abs(p.x) < 8 ? 19 : 13) ? 1f : 0f;
    }
}
