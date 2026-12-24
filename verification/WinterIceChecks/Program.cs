using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Items;
using LaunchPadBooster.Networking;
using MillersTide;
using TerrainSystem;
using UnityEngine;

static void Check(bool yes, string why)
{
    if (!yes) throw new InvalidOperationException(why);
}

List<SpawnGas> donor = [new(Chemistry.GasType.Nitrogen, 5f, 273.15f), new(Chemistry.GasType.Water, 20f, 273.15f)];
var ice = new Ice { SpawnContents = donor };
TideWinterIce.Configure(ice);
Check(donor[0].Type == Chemistry.GasType.Nitrogen && donor.Count == 2 && ice.SpawnContents != donor,
    "Stock ice was edited");
Check(ice.SpawnContents.Count == 2 && ice.SpawnContents.Sum(g => g.Quantity) == 25f &&
    ice.SpawnContents.Single(g => g.Type == Chemistry.GasType.PollutedWater).Quantity ==
    99f * ice.SpawnContents.Single(g => g.Type == Chemistry.GasType.Water).Quantity &&
    ice.meltTemperature == ice.temperature && ice.temperature > 276.15f, "Incorrect meltwater");
for (int id = 0; id < 90; id++)
for (int bloom = 1; bloom <= 64; bloom++)
{
    var kelp = TideSeaweedSites.At(id / 15, id % 15, bloom, 827);
    var position = TideWinterIce.Site(id, bloom * 10, 827);
    Check((kelp - position).sqrMagnitude == 16f && position.y == TideSchedule.SeaLevel,
        "Overlap with harvestable kelp");
}
Console.WriteLine("PASS 99/1 mixture, stock ice isolation, 5760 simultaneous bloom positions");

using var winter = new TideWinterIce();
var saves = new TidePersistence();
var a = new Client { ClientId = 11, Connection = 60 };
var b = new Client { ClientId = 12, Connection = 61 };
var late = new Client { ClientId = 13, Connection = 62, state = ClientState.Joining };
NetworkBase.Clients.AddRange([a, b, late]);
NetworkManager.IsServer = true;
const int day = 51;
Vector3 Near(int id, long d = day) => TideWinterIce.Site(id, d, WorldManager.Seed) - new Vector3(0,0,2);
var p = new Human { OwnerClientId = 11, CenterPosition = Near(0) };
var q = new Human { OwnerClientId = 12, CenterPosition = Near(0) };
Human.AllHumans.AddRange([p,q]);
void Request(Client c, int id, long d = day) =>
    Wire.Copy(new TideWinterIceRequest { Day = d, Id = id }).Process(c.Connection);
void Tick(long dawn = day - 1, double until = -120d, double passage = -300d)
{
    TideClimate.Update(true, dawn, until, 1000);
    TideSchedule.SetOceanFrame(new TideSchedule.Frame(100, 2, passage, 1000));
    winter.Tick(dawn, until, saves);
}
int Total() => p.Granted + q.Granted;
Tick();
Check(Wire.Sent.Count == 2 && Wire.Sent.All(x => x.Client != late), "Ready clients");
var before = Wire.Sent[0].Snapshot;
Request(a,0);
Request(b,0);
Tick();
Check(Total() == 5 && saves.WinterIceProgress.Length == 32 && !TideSeaweedBloom.Start(day, saves.WinterIceProgress).Available(0),
    "Simultaneous requests paid twice");
winter.ResetSession();
Tick();
Request(a,0);
Tick();
Check(Total() == 5, "Reload restored spent ice");
Tick(14);
Request(a,0);
Tick();
Request(a,0);
Tick();
Check(Total() == 5, "A thaw restored spent ice");
p.CenterPosition = Near(1);
void Reject(string why, int id = 1, long d = day)
{
    Request(a,id,d);
    Tick();
    Check(Total() == 5, why);
}
Reject("Bad site", -1);
Reject("Stale day",1,day-1);
Reject("Too far",2);
p.Equipped = false; Reject("No tool"); p.Equipped = true;
p.Blocked = true; Reject("Blocked reach"); p.Blocked = false;
p.CanGive = false; Reject("Failed item delivery"); p.CanGive = true;
p.OrganBrain.IsOnline = false; Reject("Disconnected"); p.OrganBrain.IsOnline = true;
VoxelTerrain.Density = 1; Reject("Filled bed"); VoxelTerrain.Density = 0;
GridController.World.RoomController.Room = new(); Reject("Room"); GridController.World.RoomController.Room = null;
GridController.World.Cell.AllStructures.Add(new()); Reject("Floor"); GridController.World.Cell.AllStructures.Clear();
for (int id = 1; id < 90; ++id)
{
    p.CenterPosition = Near(id);
    Request(a,id);
    Tick();
}
Check(Total() == 450, "Daily world cap");
late.state = ClientState.Ready;
Time.unscaledTime += 3;
Tick();
var after = Wire.Sent.Single(x => x.Client == late).Snapshot;
Check(!Enumerable.Range(0,90).Any(after.Taken.Available), "Late join restored spent ice");
Tick(day, 400, -800);
Check(TideWinterIce.IceDay(day, 400, TideSchedule.OceanFrame.Value) == 0, "Floes returned overnight");
Tick(day, 0);
p.CenterPosition = Near(0, day+1);
Request(a,0,day+1);
Tick(day, -10);
Check(Total() == 455, "Fresh dawn must restore ice");
Console.WriteLine("PASS host validation, two-player race, reload, daily limit, thaw, late join and next dawn");

winter.ResetSession();
NetworkManager.IsServer = false;
NetworkManager.IsClient = true;
var camera = new Camera();
camera.transform.position = Near(0);
p.CenterPosition = Near(0);
p.IsLocalPlayer = p.HasAuthority = true;
Human.LocalHuman = p;
void Observe() => winter.Observe(camera, new TideVisuals(), saves);
Tick();
before.Process(51);
Tick(); Observe();
Check(winter.Prompt == null, "Untrusted state accepted");
before.Process(NetworkManager.HostId);
Tick(); Observe();
Check(winter.Prompt != null && TideWinterIceVisuals.Visible.ContainsKey(0), "No local target");
double localCrest = -TideSchedule.SecondsSinceCrest(new TideSchedule.Frame(100, 2, 0, 1000), Near(0).x);
Tick(day-1, -490, localCrest - 1);
Observe();
Check(!TideWinterIceVisuals.Visible.ContainsKey(0), "Imminent wave should clear floe");
Tick(); Observe();
TideSeaweedCut.Press = true;
Observe();
Check(Wire.Requests.Single().Id == 0 && Total() == 455, "Client bypassed server");
after.Process(NetworkManager.HostId);
Tick(); Observe();
before.Process(NetworkManager.HostId);
Tick(); Observe();
Check(winter.Prompt == null && TideWinterIceVisuals.Visible.Count == 0, "Stale state recreated ice");
Console.WriteLine("PASS authenticated client snapshots, local crest, requests and delayed replay");
winter.ResetSession();
FrozenPuddleChecks.Run(Check);
