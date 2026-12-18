// dotnet run --project verification/AsteroidLandingChecks
using MillersTide;
using UnityEngine;
using Physics = MillersTide.Physics;

static void Check(bool ok, string detail)
{
    if (!ok) throw new InvalidOperationException(detail);
}

var dock = new Vector3(1f, 2001f, 1f);
int index = Enumerable.Range(0, TideAsteroidLayout.Centers.Length)
    .MaxBy(i => ((Vector3)TideAsteroidLayout.Centers[i] - dock).sqrMagnitude);
var rock = TideAsteroidLayout.Centers[index];
Check(TideAsteroidLayout.DeepSites[index].Name == "Nightfall" && rock == new Vector3Int(-1168, 1900, 1692),
    "Nightfall must be the farthest asteroid from the dock in three dimensions.");
VoxelTerrain.Load(Path.Combine(AppContext.BaseDirectory, "../../../../../Mod/GameData/Worlds/MillerTide/Terrain"),
    TideLunarLayout.Tiles);

var moon = TideLunarSite.Spawn;
Check(TideAsteroidLanding.TryFind(true, out var lunarPod, out var lunarCargo, lunar: true) &&
    (lunarPod - (moon - 4f * Vector3.forward)).sqrMagnitude < 0.001f &&
    (lunarCargo - (moon + 4f * Vector3.forward)).sqrMagnitude < 0.001f, "Bad lunar landing contacts.");
Check(TideLunarSite.Gravity(lunarPod + 4f * Vector3.up).y < -1.6f && TideLunarSite.Gravity(lunarCargo).y < -1.6f,
    "No gravity for the landing capsule or its supplies.");
VoxelTerrain.Excavated.Add(Vector3Int.FloorToInt(moon) - Vector3Int.up - 4 * Vector3Int.forward);
Check(TideAsteroidLanding.TryFind(true, out var alternate, out _, lunar: true) && alternate != lunarPod,
    "Reused a mined lunar pad.");
VoxelTerrain.Excavated.Clear();
Physics.Blockers.Add(new Bounds(lunarCargo + Vector3.up, Vector3.one));
Check(TideAsteroidLanding.TryFind(true, out alternate, out _, lunar: true) && alternate != lunarPod &&
    TideAsteroidLanding.TryFind(false, out var returning, out _, lunar: true) && returning == lunarPod,
    "Lunar landing ignored a blocked cargo slot or required it for a respawn.");
Physics.Blockers.Clear();
GridController.World.RoomController.Enclosed = true;
Check(!TideAsteroidLanding.TryFind(true, out _, out _, lunar: true), "Spawned inside an occupied lunar base.");
GridController.World.RoomController.Enclosed = false;
Console.WriteLine("PASS lunar landing contacts, gravity, excavation, blocked cargo, respawn and safe fallback");

static (Vector3 Pod, Vector3 Cargo) Find()
{
    Physics.Queries.Clear();
    Check(TideAsteroidLanding.TryFind(true, out var pod, out var cargo), "No usable landing pads.");
    Check(Math.Abs(pod.y - 1921.9f) < 0.02f && Math.Abs(cargo.y - 1921.9f) < 0.02f &&
        pod.x == cargo.x && cargo.z - pod.z == 8f, "Ground contact or lander separation changed.");
    Check(Physics.Queries[^2].size == new Vector3(4f, 10f, 4f) &&
        Physics.Queries[^1].size == new Vector3(5f, 14f, 5f), "Missing lander clearance.");
    return (pod, cargo);
}

var first = Find();
Check(first.Pod.x == rock.x && first.Pod.z == rock.z - 4 && first == Find(), "Unexpected initial site.");
foreach (var ground in new[] { first.Pod, first.Cargo })
{
    VoxelTerrain.Excavated.Add(Vector3Int.FloorToInt(ground));
    Check(Find() != first, "A mined floor was reused.");
    VoxelTerrain.Excavated.Clear();
    Physics.Blockers.Add(new Bounds(ground + Vector3.up, Vector3.one));
    Check(Find() != first, "A live collider was ignored.");
    Physics.Blockers.Clear();
    OcclusionManager.AllThings.Add(new Obstacle(ground + Vector3.up, Vector3.one));
    Check(Find() != first, "An unloaded collider was ignored.");
    OcclusionManager.AllThings.Clear();
}
Physics.Blockers.Add(new Bounds(first.Cargo + 12f * Vector3.up, Vector3.one));
Check(Find() != first, "Missed an obstacle during cargo descent.");
Check(TideAsteroidLanding.TryFind(false, out Vector3 respawn, out Vector3 noCargo) &&
    first.Pod == respawn && noCargo == default, "Respawn required an unused cargo pad.");
Physics.Blockers.Clear();
Physics.Blockers.Add(new Bounds(first.Pod + 9f * Vector3.up, Vector3.one));
Check(Find() != first, "Missed an obstacle during pod descent.");
Physics.Blockers.Clear();
var sideways = new Obstacle(first.Pod + new Vector3(4f, 3f, 0f), new Vector3(1f, 6f, 1f));
OcclusionManager.AllThings.Add(sideways);
Check(Find() == first, "An upright obstacle blocked an adjacent pad.");
sideways.Rotation = new Quaternion(0f, 0f, MathF.Sqrt(0.5f), MathF.Sqrt(0.5f));
Check(Find() != first, "A rotated obstacle extended over the pad.");
sideways.IsCursor = true;
Check(Find() == first, "A construction preview blocked the landing.");
OcclusionManager.AllThings.Clear();
for (int i = 0; i < 6; i++)
{
    var next = Find();
    float lift = i % 2 == 0 ? 6f : 0f;
    OcclusionManager.AllThings.Add(new Obstacle(next.Pod + Vector3.up * (1.5f + lift), new Vector3(2.62f, 3f, 2.62f)));
    OcclusionManager.AllThings.Add(new Obstacle(next.Cargo + Vector3.up * (3f + lift), new Vector3(3f, 6.2f, 3f)));
}
OcclusionManager.AllThings.Clear();
Check(first == Find(), "Moved after removing all obstructions.");
void Unavailable(string reason) => Check(!TideAsteroidLanding.TryFind(true, out var p, out var c) &&
    p == default && c == default, reason);
GridController.World.RoomController.Enclosed = true;
Unavailable("Spawned inside a base.");
GridController.World.RoomController.Enclosed = false;
Physics.Blockers.Add(new Bounds(first.Pod, Vector3.one * 100f));
Unavailable("Failed to decline a fully blocked crown.");
Physics.Blockers.Clear();
for (int x = -16; x <= 16; x++)
for (int z = -20; z <= 20; z++)
    VoxelTerrain.Excavated.Add(new Vector3Int(rock.x + x, 1921, rock.z + z));
Unavailable("Followed the mined surface.");
VoxelTerrain.Excavated.Clear();
VoxelConstants.Size = 1024;
Unavailable("A different terrain size allowed a landing.");
VoxelConstants.Size = 4096;
VoxelTerrain.ReadOnlyOctree = null;
Unavailable("Missing original terrain allowed a landing.");
VoxelTerrain.ReadOnlyOctree = new();
VoxelTerrain.Octree = null;
Unavailable("Missing voxel data allowed a landing.");
Console.WriteLine("PASS Nightfall distance, terrain, mining, descent, six concurrent arrivals, respawn and safe fallback");
