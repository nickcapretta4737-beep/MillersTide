// dotnet run --project verification/EnduranceChecks -c Release
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using MillersTide;
using Objects.Rockets;
using UnityEngine;

const string prefab = "StructureLaunchMountOrbital";
const string dock = "Endurance Rocket Dock";
const string legacy = "Endurance Research Platform";
var anchor = new Vector3(1, 2001, 1);
var plan = DataCollection.Station.Structures;
var parts = OcclusionManager.AllThings;
var nodes = SpaceMapNode.AllSpaceMapNodes;
var destroyed = OnServer.Destroyed;
var outpost = new TideOrbitalOutpost();

static void Check(bool ok, string test)
{
    if (!ok) throw new InvalidOperationException(test);
}

void Reset()
{
    outpost.ResetSession();
    Time.unscaledTime = 0;
    GameManager.RunSimulation = true;
    GameManager.GameState = GameState.Running;
    WorldManager.CurrentWorldId = TidePlugin.WorldId;
    SpaceMap.Current = new();
    Rocket.AllRockets.Clear();
    ThingSpawnData.PreSpawnedThingIds.Clear();
    Debug.Warnings.Clear();
    parts.Clear();
    nodes.Clear();
    destroyed.Clear();
}

LaunchMount Mount(string name = dock)
{
    var mount = new LaunchMount { CustomName = name, Position = anchor, PrefabName = prefab };
    mount.SpaceMapNode = new SpaceMapNode { Owner = mount };
    nodes.Add(mount.SpaceMapNode);
    parts.Add(mount);
    return mount;
}

void Tick(float seconds, int version = 4, bool ready = true)
{
    Time.unscaledTime += seconds;
    outpost.TrySeed(version, ready);
}

void ConfirmRemoval(LaunchMount original, int version = 4)
{
    Check(destroyed.SequenceEqual([original]) && !outpost.DockMigrationComplete,
        "Only request destruction of the original mount, without prematurely stamping the save");
    var node = original.SpaceMapNode;
    OnServer.EndFrame();
    Tick(1, version);
    Tick(30, version);
    Check(outpost.DockMigrationComplete && outpost.Provisioned && !nodes.Contains(node) &&
        !parts.Contains(original) && destroyed.Count == 1 && Debug.Warnings.Count == 0, "Deferred removal confirmation");
}

Reset();
Check(plan.Count > 0 && plan.All(p => p.Prefab is not LaunchMount), "A launch mount remains in the blueprint");
Tick(0, 0);
Tick(30, 0);
Check(outpost.Provisioned && outpost.DockMigrationComplete && parts.Count == plan.Count &&
    !parts.OfType<LaunchMount>().Any() && nodes.Count == 0 && Debug.Warnings.Count == 0, "Fresh station");
Console.WriteLine($"PASS fresh Endurance using all {parts.Count} XML structures, no launch mount or node");

foreach (var (version, name) in new[] { (1, legacy), (2, legacy), (3, dock), (4, dock), (4, legacy) })
{
    Reset();
    var original = Mount(name);
    var moon = Mount("Moon • First landing");
    moon.Position = new(-715, 2361, -767);
    Tick(0, version);
    Tick(1, version);
    Check(destroyed.Count == 0 && !outpost.DockMigrationComplete, "Allow the rocket registry to load");
    Tick(1, version, ready: false);
    Check(destroyed.Count == 0, "Wait for habitat commissioning");
    Tick(1, version);
    ConfirmRemoval(original, version);
    Check(nodes.SequenceEqual([moon.SpaceMapNode]) && parts.Contains(moon) &&
        parts.Count == (version < 3 ? plan.Count + 1 : 1), "Preserve the lunar mount and existing station");
}
Console.WriteLine("PASS revisions 1–4, startup delay, habitat readiness, both dock names and preserved lunar mount");

foreach (int version in new[] { 0, 4, TideOrbitalOutpost.OpenBerthVersion })
{
    Reset();
    var existing = Mount();
    if (version == 4) existing.OwnerClientId = 42;
    Tick(0, version);
    Tick(30, version);
    Check(parts.SequenceEqual([existing]) && destroyed.Count == 0, "Never adopt an unmarked, owned or migrated mount");
}
Reset();
Tick(0);
Check(outpost.DockMigrationComplete && outpost.Provisioned && parts.Count == 0, "Missing original stays removed");
Reset();
Mount().Rotation = new(90);
Mount().Position = new(3, 2001, 1);
Mount().IsOrbital = false;
Mount().PrefabName = "StructureLaunchMount";
Mount("Custom dock");
Tick(0);
Tick(30);
Check(outpost.DockMigrationComplete && destroyed.Count == 0, "Lookalikes must not be removed");
Reset();
var renamed = Mount();
Tick(0);
renamed.CustomName = "My dock";
Tick(3);
Check(outpost.DockMigrationComplete && destroyed.Count == 0, "Recheck the name before removal");
Reset();
var replaced = Mount();
Tick(0);
OnServer.Destroy(replaced);
OnServer.EndFrame();
var replacement = Mount();
Tick(30);
Check(outpost.DockMigrationComplete && parts.SequenceEqual([replacement]) && !replacement.IsBeingDestroyed,
    "Never switch to a replacement even if it matches every legacy attribute");
Console.WriteLine("PASS ownership, lookalikes, removed and replaced mounts, changed names and migration marker");

var blockers = new Dictionary<string, Action<LaunchMount, SpaceMapNode, Rocket>>
{
    ["occupied slot"] = (m, _, _) => m.HasOccupiedSlot = true,
    ["registry still loading"] = (_, _, _) => Rocket.AllRockets.Add(null),
    ["unassigned node"] = (m, _, _) => m.SpaceMapNode = null,
    ["wrong owner"] = (_, n, _) => n.Owner = new(),
    ["retiring node"] = (_, n, _) => n.BeingDestroyed = true,
    ["parked on map"] = (_, n, r) => n.RocketsHere.Add(r),
    ["parked in registry"] = (_, n, r) => r.CurrentNode = n,
    ["landing"] = (_, n, r) => r.TargetNode = n,
    ["departure"] = (_, n, r) => r.CurrentTransit = new() { From = n },
    ["arrival"] = (_, n, r) => r.CurrentTransit = new() { Destination = n },
    ["future departure"] = (_, n, r) => { r.TargetNode = new(); r.AllPaths = [null, new() { From = n }]; },
    ["future arrival"] = (_, n, r) => { r.CurrentTransit = new(); r.AllPaths = [null, new() { Destination = n }]; }
};
foreach (var (name, block) in blockers)
{
    Reset();
    var original = Mount();
    var node = original.SpaceMapNode;
    Tick(0);
    var rocket = new Rocket();
    Rocket.AllRockets.AddRange([new(), rocket]);
    block(original, node, rocket);
    Tick(2);
    Check(destroyed.Count == 0 && !outpost.DockMigrationComplete && Debug.Warnings.Count == 0, name);
    original.HasOccupiedSlot = false;
    Rocket.AllRockets.Remove(null);
    original.SpaceMapNode = node;
    node.Owner = original;
    node.BeingDestroyed = false;
    node.RocketsHere.Clear();
    rocket.CurrentNode = rocket.TargetNode = null;
    rocket.CurrentTransit = null; // Native Reset can leave old AllPaths entries behind.
    Tick(9);
    Check(destroyed.Count == 0, "Retry throttle");
    Tick(1);
    ConfirmRemoval(original);
}
Console.WriteLine($"PASS {blockers.Count} deferred-removal cases, retry throttle and stale path history");

foreach (int version in new[] { 0, 4 })
{
    Reset();
    if (version == 4) Mount();
    GameManager.RunSimulation = false;
    Tick(0, version);
    Tick(30, version);
    GameManager.RunSimulation = true;
    WorldManager.CurrentWorldId = "Mars";
    Tick(30, version);
    WorldManager.CurrentWorldId = TidePlugin.WorldId;
    GameManager.GameState = GameState.Loading;
    Tick(30, version);
    GameManager.GameState = GameState.Running;
    SpaceMap.Current.LowOrbitHubNode = null;
    Tick(30, version);
    Check(!outpost.Provisioned && destroyed.Count == 0 && parts.Count == (version == 4 ? 1 : 0), "Authority and world guards");
    SpaceMap.Current = new();
    Tick(0, version);
    Check(outpost.Provisioned, "A skipped check must not permanently block startup");
    GameManager.RunSimulation = false;
    Tick(30, version);
    Check(destroyed.Count == 0, "Lost authority while pending");
}
Console.WriteLine("PASS client, other world, loading and missing orbital hub guards");

Reset();
var retained = Mount(legacy);
plan[0].Execute(null, null);
var untouched = parts.ToArray();
plan[5].Fail = true;
Tick(0, 2);
plan[5].Fail = false;
OnServer.EndFrame();
Tick(30, 2);
Check(!outpost.Provisioned && !outpost.DockMigrationComplete && parts.SequenceEqual(untouched) &&
    nodes.SequenceEqual([retained.SpaceMapNode]) && destroyed.Count == 4 && Debug.Warnings.Count == 1,
    "Partial failure must retain the old dock and any previously spawned structures");
Reset();
plan.Add(new StructureSpawnData(prefab, new(SpawnPositionRule.Explicit, new(anchor))));
Tick(0, 0);
plan.RemoveAt(plan.Count - 1);
Check(!outpost.Provisioned && parts.Count == 0 && Debug.Warnings.Count == 1, "Reject a mount in the plan before spawning");
Console.WriteLine("PASS partial rollback preserves old structures and dock, bad blueprint rejected");
