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
Check(TideFirstLanding.Advice(beach) == null && TideFirstLanding.Advice(moon.Position, out var ghost).Contains("amber fitting") && ghost == moon, "Instructions");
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
Check(TideFirstLanding.Advice(beach) == null && TideFirstLanding.Advice(moon.Position).Contains("amber fitting"),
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
Check(!Allowed(rocket, planet.SpaceMapNode) && Allowed(rocket, null) && Allowed(rocket, moon.SpaceMapNode), "Renamed lunar pad lock");
WorldManager.CurrentWorldId = "Mars";
Check(Allowed(rocket, planet.SpaceMapNode) && TideFirstLanding.Advice(moon.Position) == null, "Other map");
WorldManager.CurrentWorldId = TidePlugin.WorldId;
WorldManager.Creative = true;
Check(Allowed(rocket, planet.SpaceMapNode) && TideFirstLanding.Advice(moon.Position) == null, "Creative lock bypass");
var complete = type.GetMethod("CheckDeparture", Flags);
NetworkManager.IsClient = true;
complete.Invoke(null, [rocket]);
NetworkManager.IsClient = false;
Check(moon.CurrentBuildStateIndex == 0, "Client completed the mount");
rocket.RocketState = RocketState.Landing;
complete.Invoke(null, [rocket]);
Check(moon.CurrentBuildStateIndex == 0, "Midflight completion");
rocket.RocketState = RocketState.OnLaunchMount;
complete.Invoke(null, [rocket]);
WorldManager.Creative = false;
Check(moon.CurrentBuildStateIndex == 1 && parts.Count == 2, "Creative should finish the same fitting on touchdown");
Check(Allowed(rocket, planet.SpaceMapNode) && TideFirstLanding.Advice(moon.Position) == null, "Lunar release");
Console.WriteLine("PASS stage locks, rename, cancellation, landing, restored route, completion and other maps");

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
