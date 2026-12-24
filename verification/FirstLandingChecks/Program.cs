// dotnet run --project verification/FirstLandingChecks -c Release
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using MillersTide;
using Objects.Rockets;
using Objects.Structures;
using TerrainSystem;
using UnityEngine;

void Check(bool ok, string test)
{
    if (!ok) throw new Exception(test);
}
const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Static;
var type = typeof(TideFirstLanding);
Vector3[] Sites(string name) => (Vector3[])type.GetField(name, Flags).GetValue(null);
bool Allowed(Rocket rocket, SpaceMapNode node) =>
    (bool)type.GetMethod("AllowTarget", Flags).Invoke(null, [rocket, node]);
var beach = new Vector3(69, 21, 13);
var moonSites = Sites("MoonSites");
VoxelTerrain.Sample(moonSites);
foreach (var site in moonSites)
{
    Check((bool)type.GetMethod("Clear", Flags).Invoke(null, [site]), $"Missing ground or clearance at {site}");
    Check(MathF.Abs(site.x % 2) == 1 && MathF.Abs(site.y % 2) == 1 && MathF.Abs(site.z % 2) == 1, "Grid alignment");
}
Console.WriteLine($"PASS authored terrain support and clearance at {moonSites.Length} lunar sites");
var parts = OcclusionManager.AllThings;
using var controller = new TideFirstLanding();
controller.Tick();
controller.Tick();
Check(parts.Count == 1 && SpaceMapNode.AllSpaceMapNodes.Count == 1 && TideFirstLanding.PlanetId == 0,
    "No surface mount, node, starter ID or support frames");
var moon = parts.OfType<LaunchMount>().Single();
Check(moon.IsOrbital && moon.Position == moonSites[0] && moon.CustomName == "Moon • First landing", "Moon starter");
Check(TideFirstLanding.Advice(beach) == null && TideFirstLanding.Advice(moon.Position, out var ghost).Contains("automatically on touchdown") && ghost == moon, "Instructions");
Check(TideFirstLanding.Advice(new Vector3(501, 21, 501)) == null, "Distant advice");
Console.WriteLine("PASS fresh save creates only the Moon starter and leaves the beach empty");

// Even the original location and label must not turn a player's build into a starter.
var planet = Thing.Create<LaunchMount>("StructureLaunchMount".GetHashCode(), beach, Quaternion.identity, 0);
planet.CustomName = "Miller • First landing";
var rocket = new Rocket { CurrentNode = planet.SpaceMapNode, RocketState = RocketState.OnLaunchMount };
controller.ResetSession();
controller.Tick();
Check(parts.Count == 2 && TideFirstLanding.PlanetId == 0 && !TideFirstLanding.IsGhost(planet) &&
    TideFirstLanding.Advice(beach) == null && Allowed(rocket, moon.SpaceMapNode), "Native player mount after reload");
NetworkManager.IsClient = true;
Check(TideFirstLanding.Advice(beach) == null && TideFirstLanding.Advice(moon.Position).Contains("automatically on touchdown"),
    "Joining client only infers the lunar fitting");
NetworkManager.IsClient = false;
Console.WriteLine("PASS player-built mount at the old beach site has no starter restrictions on host or client");

// Restore the saved receipt for a rocket already parked on a pre-0.3.4 starter.
controller.ResetSession();
TideFirstLanding.PlanetId = planet.ReferenceId;
controller.Tick();
Check(parts.Count == 2 && TideFirstLanding.Advice(beach).Contains("screwdriver"), "Old surface starter preserved");
Check(!Allowed(rocket, moon.SpaceMapNode), "Stage zero should block launch");
planet.CustomName = "Renamed surface";
planet.CurrentBuildStateIndex = 1;
Check(!Allowed(rocket, moon.SpaceMapNode) && TideFirstLanding.Advice(planet.Position).Contains("4 more"), "Stage one");
rocket.TargetNode = moon.SpaceMapNode;
type.GetMethod("CheckDeparture", Flags).Invoke(null, [rocket]);
Check(rocket.TargetNode == null, "Queued route cleared");
planet.CurrentBuildStateIndex = 2;
Check(Allowed(rocket, moon.SpaceMapNode) && !TideFirstLanding.IsGhost(planet), "Finished surface can depart");
rocket.RocketState = RocketState.Landing;
rocket.Progress = 0.5f;
Check(Allowed(rocket, moon.SpaceMapNode), "Arrival permitted");
moon.CustomName = "Renamed moon";
rocket.CurrentNode = moon.SpaceMapNode;
rocket.RocketState = RocketState.OnLaunchMount;
rocket.Progress = 0;
var finish = type.GetMethod("FinishMoonLanding", Flags);
void Land(Rocket ship, bool loading = false) => finish.Invoke(null, [ship, loading]);
var originalMoonNode = moon.SpaceMapNode;
var originalMoonId = moon.ReferenceId;
WorldManager.CurrentWorldId = "Mars";
Land(rocket);
Check(Allowed(rocket, planet.SpaceMapNode) && TideFirstLanding.Advice(moon.Position) == null, "Other map");
WorldManager.CurrentWorldId = TidePlugin.WorldId;
NetworkManager.IsClient = true;
Land(rocket);
NetworkManager.IsClient = false;
GameManager.RunSimulation = false;
Land(rocket);
GameManager.RunSimulation = true;
rocket.RocketState = RocketState.Landing;
Land(rocket);
rocket.RocketState = RocketState.OnLaunchMount;
rocket.Progress = 0.5f;
Land(rocket);
rocket.Progress = 0;
rocket.BeingDestroyed = true;
Land(rocket);
rocket.BeingDestroyed = false;
moon.IsBroken = true;
Land(rocket);
moon.IsBroken = false;
moon.IsBeingDestroyed = true;
Land(rocket);
moon.IsBeingDestroyed = false;
originalMoonNode.BeingDestroyed = true;
Land(rocket);
originalMoonNode.BeingDestroyed = false;
rocket.CurrentNode = new SpaceMapNode { Owner = moon };
Land(rocket);
Check(moon.CurrentBuildStateIndex == 0 && moon.Updates == 0, "Unsafe lunar mount completion");

rocket.SetCurrentNode(originalMoonNode);
rocket.TargetNode = planet.SpaceMapNode;
Land(rocket);
Land(rocket);
Check(moon.CurrentBuildStateIndex == 1 && moon.Updates == 1 && parts.Count == 2 &&
    moon.SpaceMapNode == originalMoonNode && rocket.CurrentNode == originalMoonNode && moon.ReferenceId == originalMoonId &&
    moon.CustomName == "Renamed moon" && rocket.TargetNode == planet.SpaceMapNode, "Survival finishes in place, preserving the return route");
Check(Allowed(rocket, planet.SpaceMapNode) && TideFirstLanding.Advice(moon.Position) == null, "Lunar release");
Console.WriteLine("PASS Survival landing preserves rocket, pad, chart node, name and queued destination");

LaunchMount Fitting(Vector3 site, bool orbital = true) =>
    Thing.Create<LaunchMount>((orbital ? "StructureLaunchMountOrbital" : "StructureLaunchMount").GetHashCode(),
        site, Quaternion.identity, 0);
Rocket Parked(LaunchMount pad)
{
    var ship = new Rocket { RocketState = RocketState.OnLaunchMount };
    ship.SetCurrentNode(pad.SpaceMapNode);
    return ship;
}

var creativePad = Fitting(moonSites[1]);
WorldManager.Creative = true;
var snap = new Rocket { RocketState = RocketState.OnLaunchMount, Progress = 1f, CurrentNode = planet.SpaceMapNode,
    TargetNode = creativePad.SpaceMapNode, CurrentTransit = new NodeTransit { Destination = creativePad.SpaceMapNode } };
Land(snap, loading: true);
Check(creativePad.Updates == 0, "No completion of a future target from a serialized route");
Land(snap);
Check(snap.CurrentNode == planet.SpaceMapNode && snap.TargetNode == creativePad.SpaceMapNode,
    "Immediate touchdown leaves the native route transition intact");
WorldManager.Creative = false;
Check(creativePad.CurrentBuildStateIndex == 1 && creativePad.Updates == 1, "Creative completes a player lunar mount");
var empty = Fitting(moonSites[2]);
var ordinaryPad = Fitting(moonSites[3], false);
ordinaryPad.CurrentBuildStateIndex = 1;
var oldShip = Parked(ordinaryPad);
var distant = Fitting(new Vector3(1101, 3385, 1101));
var orbital = Fitting(new Vector3(1, 2001, 1));
var beachPad = Fitting(beach + Vector3.right * 20f, false);
var saved = Rocket.AllRockets;
saved.AddRange([rocket, oldShip, Parked(distant), Parked(orbital), Parked(beachPad)]);
controller.ResetSession();
GameManager.GameState = GameState.Loading;
Land(oldShip);
controller.Tick();
Check(ordinaryPad.CurrentBuildStateIndex == 1, "Premature save mutation");
GameManager.GameState = GameState.Running;
controller.Tick();
controller.Tick();
Check(ordinaryPad.CurrentBuildStateIndex == 2 && ordinaryPad.Updates == 1 && moon.Updates == 1 &&
    oldShip.CurrentNode == ordinaryPad.SpaceMapNode && TideFirstLanding.MoonId == originalMoonId &&
    parts.Count == 8, "Save recovery finishes intermediate stage and reuses occupied renamed starter");
Check(new[] { empty, distant, orbital, beachPad }.All(p => p.Updates == 0), "Only occupied lunar mounts");
Console.WriteLine("PASS loaded regular and orbital rockets, renamed starter without receipt, no free empty or off-Moon mounts");

var detached = new Rocket { RocketState = RocketState.OnLaunchMount,
    RocketNetwork = new RocketNetwork { Anchor = new Structure { Position = empty.RocketTransformPosition + Vector3.right * 2f } } };
Land(detached);
detached.RocketNetwork.Anchor.Position = empty.RocketTransformPosition;
detached.Velocity = 1;
Land(detached);
detached.Velocity = 0;
empty.SpaceMapNode.RocketsHere.Add(oldShip);
Land(detached);
empty.SpaceMapNode.RocketsHere.Clear();
var duplicate = Fitting(empty.Position);
Land(detached);
OnServer.Destroy(duplicate);
Check(empty.Updates == 0 && detached.CurrentNode == null, "Do not guess at adjacent, moving, occupied or ambiguous sockets");
Land(detached);
Land(detached);
Check(empty.Updates == 1 && detached.CurrentNode == empty.SpaceMapNode && detached.SizedTo == empty &&
    empty.SpaceMapNode.RocketsHere.Single() == detached, "Recover one exact unoccupied lunar socket");
var legacy = Fitting(Sites("OriginalSites")[1]);
var legacyShip = Parked(legacy);
Land(legacyShip);
Check(legacy.Updates == 0, "Old layer is not lunar in a new save");
TideLunarSite.Legacy = true;
Land(legacyShip);
TideLunarSite.Legacy = false;
Check(legacy.Updates == 1, "Legacy lunar save");
Console.WriteLine("PASS exact socket relinking, occupied and ambiguous socket rejection and legacy lunar layout");
saved.Clear();
foreach (var pad in new[] { empty, creativePad, ordinaryPad, distant, orbital, beachPad, legacy }) OnServer.Destroy(pad);

long mId = TideFirstLanding.MoonId, pId = TideFirstLanding.PlanetId;
OnServer.Destroy(moon);
OnServer.Destroy(planet);
controller.ResetSession();
TideFirstLanding.MoonId = mId;
TideFirstLanding.PlanetId = pId;
controller.ResetSession();
controller.Tick();
Check(parts.Count == 0 && !SpaceMapNode.AllSpaceMapNodes.Any(), "No rebuilding removed pads");
controller.ResetSession();
parts.Clear();
NetworkManager.IsClient = true;
controller.Tick();
Check(parts.Count == 0, "Client creation");
NetworkManager.IsClient = false;
SpaceMap.Current.EntryNode.OtherNodes = 32;
controller.Tick();
Check(parts.Count == 0, "Node limit");
SpaceMap.Current.EntryNode.OtherNodes = 0;
controller.ResetSession();
VoxelTerrain.Excavated = true;
controller.Tick();
Check(parts.Count == 0, "Disturbed terrain");
VoxelTerrain.Excavated = false;
controller.ResetSession();
parts.Add(new Structure { Position = moonSites[0] });
controller.Tick();
Check(parts.OfType<LaunchMount>().Single().Position == moonSites[1] && parts.Count == 2, "Alternate lunar site only");
controller.ResetSession();
controller.Tick();
Check(parts.Count == 2 && TideFirstLanding.MoonId == parts.OfType<LaunchMount>().Single().ReferenceId &&
    TideFirstLanding.PlanetId == 0, "Existing lunar first landing adoption");
Console.WriteLine("PASS removed pads stay removed, authority, node limit, excavations, occupied sites and marker recovery");
