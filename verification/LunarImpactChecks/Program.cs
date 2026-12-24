// dotnet run --project verification/LunarImpactChecks -c Release
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using MillersTide;
using Objects.Structures;
using TerrainSystem;
using UnityEngine;

void Check(bool pass, string name)
{
    if (!pass) throw new InvalidOperationException(name);
}
static bool TrySurface(Vector3 point, out Vector3 surface)
{
    Span<Vector3> sample = stackalloc Vector3[] { point };
    bool open = TideLunarImpacts.OpenSurfaces(sample) == 1;
    surface = sample[0];
    return open;
}
var world = GridController.World;
Frame Add(Vector3 point, string id = "StructureFrameIron", int floor = 0)
{
    var p = point with { y = 2361 + 2 * floor };
    var frame = new Frame { PrefabName = id, CenterPosition = p };
    world.Parts[new WorldGrid(p).Value] = frame;
    return frame;
}
void Clear()
{
    world.Parts.Clear();
    world.Faces.Clear();
    Physics.Hits.Clear();
    VoxelTerrain.Heights.Clear();
    VoxelTerrain.Densities.Clear();
}

var intervals = new HashSet<long>();
var firstHits = new HashSet<(float, float)>();
var start = new Vector3(-767, 2360, -767);
float farthest = 0;
using var run = new TideLunarImpacts();
for (int seed = -250; seed < 250; seed++)
{
    long last = 0;
    for (int n = 1; n <= 100; n++)
    {
        var day = TideLunarImpacts.Day(seed, n);
        intervals.Add(day - last);
        last = day;
    }
    Clear();
    for (int n = -145; n < 145; n++) Add(start + new Vector3(6 * n, 0, 2 * n));
    run.Plan(seed);
    var previous = new Dictionary<(float, float), int>();
    for (int i = 0; i < TideLunarImpacts.Count; i++)
    {
        Vector3 c = run.Center(i);
        Check(TideLunarSite.Contains(c) && MathF.Abs(c.x % 2) == 1 && MathF.Abs(c.z % 2) == 1, "Aim off grid or site");
        for (int x = -2; x <= 2; x += 2)
        for (int z = -2; z <= 2; z += 2)
            Check(previous.TryAdd((c.x + x, c.z + z), i), "Overlapping footprints");
    }
    var first = Enumerable.Range(0, TideLunarImpacts.Count).Select(run.Center).ToArray();
    run.Plan(seed);
    Check(first.SequenceEqual(Enumerable.Range(0, first.Length).Select(run.Center)), "Replay differs");
    Clear();
    run.Plan(seed);
    Check((run.Center(0) - start).magnitude <= 39f, "No impact near landing area");
    firstHits.Add((run.Center(0).x, run.Center(0).z));
    for (int i = 0; i < TideLunarImpacts.Count; i++)
    {
        var c = run.Center(i);
        farthest = MathF.Max(farthest, (c - start).magnitude);
        Check(!previous.TryGetValue((c.x, c.z), out int slot) || slot == i, "Reload can hit old tile again");
    }
}
Check(farthest is > 845 and < 858, "Open-ground footprint should reach the outer plateau");
Check(firstHits.Count >= 160, "Opening impacts still repeat around the landing pad");
Console.WriteLine($"PASS {firstHits.Count} distinct first impacts in 500 plans, all within 39 m");
Check(intervals.SetEquals([6L, 7L, 8L, 9L, 10L]), "Shower interval");
Console.WriteLine("PASS 50,000 intervals, 500 plans, disjoint 3x3 squares and replay after base removal");

Frame At(int x, int z, string id = "StructureFrameIron") => Add(start + new Vector3(x, 0, z), id);
var iron = At(0, 0);
var steel = At(-2, 0, "StructureFrame");
var concrete = At(2, 0, "StructureAAFConcrete26");
var aafIron = At(-2, 2, "StructureAAFIron62");
var aafSteel = At(2, -2, "StructureAAFSteel26");
var blocked = At(0, -2);
world.Faces[(new WorldGrid(blocked.CenterPosition).Value, Vector3.up)] = new Structure();
var buried = At(0, 2);
VoxelTerrain.Heights[(start.x, start.z + 2f)] = 2370f;
var outside = At(4, 0);
var protectedFrame = At(2, 2);
var shield = Add(protectedFrame.CenterPosition, "StructureAAFConcrete26", 2);
var behind = At(-2, -2);
var cover = Add(behind.CenterPosition, floor: 3);
cover.DamageState.Total = 91f;
TideLunarImpacts.Impact(start);
Check(iron.DamageState.Total == 20 && aafIron.DamageState.Total == 20, "Iron cap");
Check(steel.DamageState.Total == 5 && aafSteel.DamageState.Total == 5, "Steel cap");
Check(cover.DamageState.Total == 100 && behind.DamageState.Hits == 0, "Upper break");
foreach (var f in new[] { protectedFrame, shield, concrete, blocked, buried, outside })
    Check(f.DamageState.Hits == 0, "Damage behind cover, outside footprint or to concrete");
Console.WriteLine("PASS material caps, concrete, terrain, floor faces, a broken roof and perimeter");

Clear();
var active = At(0, 0);
var collider = new Collider { Owner = active };
active.CurrentBuildState.Colliders = [collider];
TideLunarImpacts.Impact(start);
Check(active.DamageState.Hits == 0, "Ray through hole");
Physics.Hits[(start.x, start.z)] = new RaycastHit(new Collider(), start + Vector3.up * 5f);
TideLunarImpacts.Impact(start);
Check(active.DamageState.Hits == 0, "External object");
Physics.Hits[(start.x, start.z)] = new RaycastHit(collider, start + Vector3.up * 2f);
NetworkManager.IsClient = true;
TideLunarImpacts.Impact(start);
NetworkManager.IsClient = false;
WorldManager.CurrentWorldId = "Mars";
TideLunarImpacts.Impact(start);
WorldManager.CurrentWorldId = TidePlugin.WorldId;
Check(active.DamageState.Hits == 0, "Wrong authority or world");
TideLunarImpacts.Impact(start);
Check(active.DamageState.Hits == 1, "Visible collider");
Console.WriteLine("PASS visible surfaces, obstructions, host authority and world isolation");

Clear();
const double period = 1200;
double epoch = TideLunarImpacts.Day(WorldManager.Seed, 1) * period;
var camera = CameraController.CurrentCamera = new();
camera.transform.position = start + Vector3.up * 3f;
using var clock = new TideLunarImpacts();
var landed = new List<int>();
clock.OnLanding = (shower, slot, point) => landed.Add(slot);
clock.Tick(epoch - 30, period);
Check(clock.Notice?.Contains("30") == true, "Warning");
var target = Add(clock.Center(0));
clock.Tick(epoch - 1.2, period);
Check(Graphics.Draws == 1 && Graphics.Last.vertices.Any(p => p.y > 60), "Falling rock missing");
TideLunarDefense.Powered = true;
clock.Tick(epoch - 0.32, period);
Check(Graphics.Last.vertices.Any(p => p.y > 1f && p.y < 3f), "Defense beam missing");
clock.Tick(epoch + 0.03, period);
Check(TideLunarDefense.Queries == 1 && target.DamageState.Hits == 0, "Blocked rock");
TideLunarDefense.Powered = false;
var second = Add(clock.Center(1), "StructureAAFSteel26");
clock.Tick(epoch + 2.45, period);
clock.Tick(epoch + 2.85, period);
clock.Tick(epoch + 2.85, period);
Check(second.DamageState.Total == 5, "Repeated tick");
clock.Dispose();
Check(Graphics.Last.destroyed, "Mesh cleanup");
clock.Tick(epoch + 2.85, period);
Check(second.DamageState.Total == 5, "Reload replayed completed rock");
Application.isBatchMode = true;
var previousDraws = Graphics.Draws;
var third = Add(clock.Center(2));
clock.Tick(epoch + 5.61, period);
Check(third.DamageState.Total == 20 && Graphics.Draws == previousDraws && clock.Notice == null, "Headless host");
var edge = Add(clock.Center(3) + new Vector3(2, 0, -2), floor: 14);
var edgeCenter = Add(clock.Center(3));
TideLunarDefense.ProtectedRoof = edge.CenterPosition;
clock.Tick(epoch + 8.25, period);
clock.Tick(epoch + 8.45, period);
Check(edge.DamageState.Hits == 0 && edgeCenter.DamageState.Hits == 0, "Laser missed elevated roof at footprint edge");
TideLunarDefense.Powered = true;
clock.Tick(epoch + 11.21, period);
Check(landed.SequenceEqual(new[] { 1, 2, 4 }), "Blocked, replayed or harmless asteroid incorrectly delivered to ore handling");
Console.WriteLine("PASS warning, flight, laser, burst, repeated tick, reload, cleanup and headless host");

Clear();
bool Defended() => TideLunarImpacts.TryIntercept(start, out _);
TideLunarDefense.Powered = true;
TideLunarDefense.ProtectedRoof = null;
TideLunarDefense.Queries = 0;
Check(!Defended() && !TrySurface(start, out _), "Missing terrain was treated as an ore site");
VoxelTerrain.Heights[(start.x, start.z)] = 2358.5f;
VoxelTerrain.Densities[new Vector3Int(-767,2358,-767)] = 1f;
VoxelTerrain.Densities[new Vector3Int(-767,2359,-767)] = 0.67f;
VoxelTerrain.Densities[new Vector3Int(-767,2360,-767)] = 0.33f;
Physics.Hits[(start.x,start.z)] = new RaycastHit(new Collider { Layer = (int)Layers.Terrain }, start + Vector3.up);
Check(TrySurface(start, out var plateau) && plateau == start,
    "Visible lunar terrain rejected its own ore or stopped at the deep ray sample");
Physics.Hits.Clear();
var underCrust = Add(start, floor: -1);
Check(!Defended(), "Laser fired at a frame under the surface");
TideLunarImpacts.Impact(start);
Check(underCrust.DamageState.Hits == 0, "Buried frame was struck on a headless host");
Clear();
VoxelTerrain.Heights[(start.x, start.z)] = start.y + 2;
Check(TrySurface(start, out var surface) && !Defended() &&
    surface == start + Vector3.up * 2, "Open terrain should use the saved elevation without firing");
Physics.Hits[(start.x, start.z)] = new RaycastHit(new Collider { Owner = new Thing() }, surface + Vector3.up);
Check(!Defended() && !TrySurface(start, out _), "Loose item or character treated as a building or ore surface");
Physics.Hits.Clear();
var middle = new WorldGrid(start + Vector3.up).Value;
world.Parts[middle] = new Geyser { CenterPosition = surface + Vector3.up };
Check(!Defended() && !TrySurface(start, out _), "Natural geyser acquired or accepted as ore site");
world.Parts[middle] = new Assets.Scripts.Objects.Structures.StructureSpawnPoint { CenterPosition = surface + Vector3.up };
Check(!Defended(), "Spawn marker acquired");
var lower = At(0, 0);
At(4, 0);
Check(!Defended() && TrySurface(start, out _) && TideLunarDefense.Queries == 0,
    "Fully buried structure or adjacent fourth cell acquired");
VoxelTerrain.Heights[(start.x, start.z)] = start.y;
Check(Defended() && !TrySurface(start, out _), "Headless frame roof was ignored");
lower.IsCursor = true;
Check(!Defended() && TrySurface(start, out _), "Placement ghost acquired");
lower.IsCursor = false;
lower.IgnoreSave = true;
Check(!Defended(), "Temporary object acquired");
lower.IgnoreSave = false;
lower.ReferenceId = 0;
Check(!Defended(), "Unregistered object acquired");
lower.ReferenceId = 7;
lower.IsBeingDestroyed = true;
Check(!Defended(), "Deleting object acquired");
Console.WriteLine("PASS bare, altered and obstructed terrain, buried roofs, generated objects and transient structures");

Clear();
TideLunarDefense.Powered = false;
var equipment = new Structure
{
    PrefabName = "StructureAreaPowerControl",
    CenterPosition = start + new Vector3(2.8f, 9f, -2.6f),
    Bounds = new Bounds(new Vector3(0.1f, 0.25f, 0.2f))
};
world.Faces[(new WorldGrid(equipment.CenterPosition).Value, Vector3.up)] = equipment;
TideLunarDefense.ProtectedRoof = start;
Check(!Defended(), "Covered landing point hid uncovered equipment");
TideLunarDefense.ProtectedRoof = equipment.CenterPosition;
Check(Defended(), "Off-center small device missed on headless world");
NetworkManager.IsClient = true;
Check(Defended(), "Client did not predict the same beam");
NetworkManager.IsClient = false;
VoxelTerrain.Heights[(start.x + 2, start.z - 2)] = start.y + 12;
Check(!Defended(), "Terrain on a corner cell missed");
VoxelTerrain.Heights.Clear();
equipment.CenterPosition = start + new Vector3(4f, 2f, 0f);
equipment.Bounds = new Bounds(new Vector3(0.2f, 1, 1.2f));
TideLunarDefense.ProtectedRoof = equipment.CenterPosition;
Check(!Defended(), "Outside fixture acquired");
equipment.Rotation = new Quaternion(true);
Check(Defended(), "Rotated multi-cell structure missed");
Clear();
var solid = At(0, 0, "StructureAAFConcrete26");
TideLunarDefense.ProtectedRoof = solid.CenterPosition;
Check(Defended(), "Protection erroneously restricted to damageable iron or steel");
var upper = Add(start, floor: 3);
Check(!Defended(), "Covered roof below an unprotected higher roof was targeted");
TideLunarDefense.ProtectedRoof = upper.CenterPosition;
Check(Defended(), "Higher exposed roof missed");
TideFirstLanding.Ghost = upper;
Check(!Defended(), "Auto-generated landing fitting triggered the defense");
TideFirstLanding.Ghost = null;
WorldManager.CurrentWorldId = "Mars";
Check(!Defended() && !TrySurface(start, out _), "Laser or ore query leaked to another world");
WorldManager.CurrentWorldId = TidePlugin.WorldId;
Console.WriteLine("PASS range at structure, corner equipment, rotation, elevation, stacked roofs and headless/client parity");
