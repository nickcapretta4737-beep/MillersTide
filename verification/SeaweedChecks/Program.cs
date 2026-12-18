using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Entities;
using LaunchPadBooster.Networking;
using MillersTide;
using TerrainSystem;
using UnityEngine;

int checks = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception(name);
    checks++;
}

Vector3 Site(int id, long number = 1) => TideSeaweedSites.At(id / 15, id % 15, number, WorldManager.Seed);
Vector3 Near(int id, long number = 1) => Site(id, number) - new Vector3(0, 0, 2);
void Request(Client sender, int id, long number = 1) =>
    Wire.Copy(new TideSeaweedRequest { Bloom = number, Id = id }).Process(sender.Connection);

using var seaweed = new TideSeaweed();
var saves = new TidePersistence();
var a = new Client { ClientId = 301, Connection = 41 };
var b = new Client { ClientId = 302, Connection = 43 };
var late = new Client { ClientId = 303, Connection = 46, state = ClientState.Joining };
var p = new Human { OwnerClientId = a.ClientId, CenterPosition = Near(0) };
var q = new Human { OwnerClientId = b.ClientId, CenterPosition = Near(0) };
NetworkBase.Clients.AddRange([a, b, late]);
Human.AllHumans.AddRange([p, q]);
NetworkManager.IsServer = true;
void Tick() => seaweed.Tick(10, 100, saves);
TideSeaweedBloom Saved() => TideSeaweedBloom.Start(1, saves.SeaweedProgress);
int Total() => p.Granted + q.Granted;

seaweed.Tick(9, 30, saves);
Request(a, 0);
Check(Wire.Sent.Count == 0, "No bloom before day ten");
seaweed.Tick(9, 0, saves);
Check(Total() == 0 && Wire.Sent.Count == 2 && Wire.Sent.All(x => x.Client != late),
    "No advance claims and only ready clients receive the first snapshot");

// Both players aim for the same clump before the host takes another step.
Request(a, 0);
Request(b, 0);
Tick();
Check(Total() == 10 && (p.Granted == 0 || q.Granted == 0), "Only one stack awarded");
Check(!Saved().Available(0) && Saved().Remaining(0) == 140, "One claim committed across sunset");
Request(a, 0);
Request(b, 0);
Tick();
Check(Total() == 10, "Replay cannot pay again");

p.CenterPosition = Near(1);
void Reject(string reason, int id = 1, long number = 1)
{
    Request(a, id, number);
    Tick();
    Check(Total() == 10 && Saved().Available(1), reason);
}
Reject("Other bloom", number: 2);
Reject("Invalid site", -1);
Reject("Outside reach", 5);
a.state = ClientState.Joining;
Reject("Not ready");
a.state = ClientState.Ready;
p.IsDead = true;
Reject("Dead");
p.IsDead = false;
p.OrganBrain.IsOnline = false;
Reject("Offline");
p.OrganBrain.IsOnline = true;
p.Cutters = false;
Reject("Wrong tool");
p.Cutters = true;
VoxelTerrain.Density = 1;
Reject("Terrain blocks the bed");
VoxelTerrain.Density = 0;
GridController.World.RoomController.Room = new();
Reject("Sealed room");
GridController.World.RoomController.Room = null;
GridController.World.Cell.AllStructures.Add(new());
Reject("Building on clump");
GridController.World.Cell.AllStructures.Clear();
TideLunar.Water -= 3;
Reject("Water withdrawn");
TideLunar.Water = TideSchedule.SeaLevel;
p.CanGive = false;
Reject("Failed delivery does not spend budget");
p.CanGive = true;

late.state = ClientState.Ready;
Time.unscaledTime += 2.1f;
Tick();
var joined = Wire.Sent.Single(x => x.Client == late).Snapshot;
Check(joined.Seed == WorldManager.Seed && joined.State.Remaining(0) == 140 &&
    joined.State.Remaining(1) == 150, "Late join sees the shared budget and seed");

Request(a, 1);
seaweed.ResetSession();
saves = new TidePersistence { SeaweedProgress = saves.SeaweedProgress };
Tick();
Check(Total() == 10 && !Wire.Sent.Last().Snapshot.State.Available(0) &&
    Wire.Sent.Last().Snapshot.State.Available(1), "Reload preserves claims and discards pending input");

TideSeaweedMessage afterCut = null;
for (int id = 1; id < 90; ++id)
{
    var sender = id % 2 == 0 ? a : b;
    (sender == a ? p : q).CenterPosition = Near(id);
    Request(sender, id);
    Tick();
    if (id == 1) afterCut = Wire.Sent.Last(x => x.Client == late).Snapshot;
    Check(Total() == (id + 1) * 10 && !Saved().Available(id), $"Claim at {id}");
    if (id % 15 == 14)
        Check(Saved().Remaining(id / 15) == 0 && Total() == (id / 15 + 1) * 150,
            $"Island {id / 15} shared limit");
}
Check(!Wire.Sent.Last().Snapshot.State.Available(89), "Last bit survives the wire");
seaweed.ResetSession();
Tick();
Request(a, 88);
Tick();
Check(Total() == 900, "Fully harvested save does not restock");
seaweed.Tick(10, 0, saves);
p.CenterPosition = Near(0, 2);
seaweed.Tick(20, 100, saves);
Request(a, 0, 1);
seaweed.Tick(20, 100, saves);
Check(Total() == 900, "Previous cycle request ignored at a fresh bed");
Request(a, 0, 2);
seaweed.Tick(20, 100, saves);
Check(Total() == 910 && TideSeaweedBloom.Start(2, saves.SeaweedProgress).Remaining(0) == 140,
    "New budget ten days later");

// Replay actual serialized snapshots from the host on a late-joining client.
seaweed.ResetSession();
NetworkManager.IsServer = false;
NetworkManager.IsClient = true;
saves = new TidePersistence();
var local = Human.LocalHuman = new Human { IsLocalPlayer = true, HasAuthority = true, Cutters = false };
var camera = new Camera();
var ocean = new TideVisuals();
void Look(int id)
{
    camera.transform.position = local.CenterPosition = Near(id);
    seaweed.Observe(camera, ocean, saves);
}
Tick();
joined.Process(a.Connection);
Tick();
Look(1);
Check(seaweed.Notice == null && seaweed.Prompt == null, "Clients cannot announce a bloom");
Wire.Sent.Last().Snapshot.Process(NetworkManager.HostId);
Tick();
Look(1);
Check(seaweed.Notice == null && seaweed.Prompt == null, "Wrong cycle snapshot ignored");
seaweed.ResetSession();
joined.Process(NetworkManager.HostId);
Tick();
Look(0);
Check(seaweed.Notice?.Contains("around the island") == true &&
    seaweed.Prompt == null && !TideSeaweedVisuals.Visible.ContainsKey(0),
    "First packet before local tick announces bloom without spent bed");
TideSeaweedCut.Press = true;
Look(1);
Check(seaweed.Prompt?.Contains("Equip wire cutters") == true &&
    Wire.Requests.Count == 0 && TideSeaweedVisuals.Visible.ContainsKey(1), "Tool hint and no invalid request");
local.Cutters = true;
camera.transform.forward = new(0, 0, -1);
Look(1);
Check(seaweed.Prompt == null && Wire.Requests.Count == 0, "Must face the clump");
camera.transform.forward = new(0, 0, 1);
Look(1);
Look(1);
Check(seaweed.Prompt?.Contains("+10 switchgrass") == true &&
    seaweed.Prompt.Contains("10 / 150") &&
    Wire.Requests.Single() is { Bloom: 1, Id: 1 }, "Cut prompt and one request during cooldown");
Check(local.Granted == 0 && saves.SeaweedProgress == null, "Client cannot award itself");
afterCut.Process(NetworkManager.HostId);
Tick();
Look(1);
Check(seaweed.Prompt == null && !TideSeaweedVisuals.Visible.ContainsKey(1), "Claim hides clump and prompt");
Time.unscaledTime += 19;
joined.Process(NetworkManager.HostId);
Tick();
Look(1);
Check(seaweed.Notice == null && seaweed.Prompt == null && Wire.Requests.Count == 1,
    "Delayed snapshot cannot replenish or repeat the notice");
TideSeaweedCut.Press = false;
Look(2);
Check(seaweed.Prompt?.Contains("20 / 150") == true, "Other beds show the island's current harvest");
joined.Process(NetworkManager.HostId);
seaweed.ResetSession();
Tick();
Look(2);
Check(seaweed.Prompt == null && seaweed.Notice == null && TideSeaweedVisuals.Visible.Count == 0,
    "Reset clears queued state, visuals and HUD");
joined.Process(NetworkManager.HostId);
Tick();
Look(2);
Check(seaweed.Notice != null, "New session announces current bloom");
seaweed.Tick(10, 0, saves);
Check(seaweed.Prompt == null && seaweed.Notice == null && TideSeaweedVisuals.Visible.Count == 0,
    "Dawn clears HUD and visuals");

// A listen host takes the local path without sending a packet to itself.
seaweed.ResetSession();
NetworkManager.IsClient = false;
NetworkManager.IsServer = true;
Tick();
TideSeaweedCut.Press = true;
Look(3);
Look(3);
Check(local.Granted == 10 && !Saved().Available(3) && Wire.Requests.Count == 1,
    "Local host shares the same persisted budget");
Console.WriteLine($"Seaweed checks passed ({checks} assertions)");
