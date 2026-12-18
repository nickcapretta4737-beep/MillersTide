// dotnet run --project verification/ArrivalChecks
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Serialization;
using HarmonyLib;
using LaunchPadBooster.Networking;
using MillersTide;
using UnityEngine;
using static MillersTide.TideArrivalProtection;

var patches = new Harmony();
Register(patches);
var live = new HashSet<long>();
string Save() => Capture(new XmlSaveLoad.WorldData(live));
int checks = 0;
void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
    checks++;
}

void NewWorld(bool dedicated = true)
{
    Reset();
    live.Clear();
    OrbitalSimulation.System = new();
    WorldSetting.Current = new();
    GameManager.ClientInfo.Clear();
    ThingSpawnData.PreSpawnedThingIds.Clear();
    GameManager.IsBatchMode = dedicated;
    GameManager.GameState = GameState.Running;
    Settings.CurrentData.StartLocalHost = false;
    NetworkManager.IsServer = dedicated;
    NetworkManager.IsClient = false;
    NetworkManager.LocalClientId = 0;
    Human.LocalHuman = null;
    Human.AllHumans.Clear();
    NetworkBase.Clients.Clear();
    Messages.Sent.Clear();
    Time.unscaledTime = 0f;
}

Human Join(ulong client, long body, bool respawn, params long[] supplies)
{
    var hooks = patches.Hooks[typeof(Human)];
    object[] args = [client, respawn, null];
    hooks.Before.Invoke(null, args);
    ThingSpawnData.PreSpawnedThingIds.UnionWith(supplies);
    live.UnionWith(supplies);
    Human spawned = null;
    if (body != 0)
    {
        live.Add(body);
        GameManager.ClientInfo.TryAdd(client, new());
        spawned = new Human(body) { OwnerClientId = client };
        Human.AllHumans.Add(spawned);
    }
    hooks.After.Invoke(null, [spawned, args[2]]);
    return spawned;
}

void Drop(string id, SpawnEvent kind, params long[] items)
{
    var hooks = patches.Hooks[typeof(SpawnData)];
    object[] args = [new SpawnData { Id = id, EventType = kind }, null, null];
    hooks.Before.Invoke(null, args);
    ThingSpawnData.PreSpawnedThingIds.UnionWith(items);
    live.UnionWith(items);
    hooks.After.Invoke(null, [args[2]]);
}

void Travel(double seconds)
{
    var sky = OrbitalSimulation.System;
    sky.SimulationTimeSeconds += seconds * sky.TimeScale;
    Advance();
}

bool Safe(params long[] ids) => ids.All(id => Protects(new Thing(id)));
bool Exposed(params long[] ids) => ids.All(id => !Protects(new Thing(id)));

NewWorld();
Drop("MillerTideLander", SpawnEvent.NewWorld, 11, 12);
Drop("MillerTideStarterAutolathe", SpawnEvent.NewWorld, 13);
Drop("Endurance", SpawnEvent.NewWorld, 14);
Drop("MillerTideBrutalCrate", SpawnEvent.NewPlayer, 15);
Check(Safe(11,12,13) && Exposed(14,15), "Only shared world supplies wait for the first arrival.");
Travel(3600);
var emptyServer = Save();
OrbitalSimulation.System = new();
Restore(emptyServer);
GameManager.GameState = GameState.Paused;
Join(41, 101, false, 102,103,104,105);
Check(Safe(101,102,103,104,105,11,12,13) && Exposed(14,15,106), "Personal and shared drop, unrelated items.");
Advance();
GameManager.GameState = GameState.Running;
Travel(200);
Join(42, 201, false, 202,203,204);
Join(41, 111, true, 112);
Check(Safe(101,111,112,105,201,202,203,204), "Respawn inherits only the existing clock.");
Check(Math.Abs(RemainingHours(41,111) - 6) < 1e-8 && RemainingHours(42,201) == 10,
    "The timer tracks the time left for each account.");
Check(RemainingHours(42,111) == 0 && RemainingHours(41,201) == 0, "The wrong account cannot see a body timer.");
Travel(100);
live.Remove(104);
var snapshot = Save();
Check(!string.IsNullOrEmpty(snapshot), "Save before any sweep.");
OrbitalSimulation.System = new() { SimulationTimeSeconds = -9705.52 };
Check(Exposed(101,111,201), "World isolation.");
Restore(snapshot);
Check(Safe(111,105,201,204,11), "Actual IDs restored after load.");
Check(Math.Abs(RemainingHours(41,111) - 4) < 1e-8, "Loading uses only the saved remainder.");
Check(Exposed(104), "Reused ID of consumed gear has no protection.");
Travel(199.99);
Check(Safe(111,112,11,201), "Protected until ten planetary hours.");
Travel(.01);
Check(Exposed(101,102,103,104,105,111,112,11,12,13) && Safe(201,204), "500s exact, independent grants.");
Join(41, 113, false, 114);
Join(41, 115, true, 116);
Check(Exposed(113,114,115,116), "Reconnect and respawn cannot renew.");
Check(RemainingHours(41,113) == 0 && RemainingHours(41,115) == 0, "Expired players see no timer.");
Travel(-100);
Travel(200);
Check(Exposed(201,202,203,204) && Save() == null, "A clock rewind cannot extend protection.");

NewWorld(false);
Join(10, 10, false, 20);
Check(Save() == null, "No solo protection.");
NetworkManager.IsClient = true;
Join(12, 12, false, 22);
Restore(snapshot);
Check(Save() == null && Exposed(12,22,111), "No client grants.");
NewWorld();
WorldSetting.Current.Id = "Mars";
Join(13, 13, false, 23);
Restore(snapshot);
Check(Save() == null && Exposed(13,23,201), "Miller only.");
NewWorld();
Join(1, 0, false, 2);
Join(5, 7, true, 8);
GameManager.ClientInfo.Add(4, new());
Restore(null);
Join(4, 3, false, 6);
Check(Save() == null && Exposed(2,7,8,3,6), "Failed spawn, respawn, legacy veteran.");
Check(RemainingHours(4,3) == 0 && Save() == null, "Checking an existing player's timer cannot grant immunity.");

NewWorld(false);
GameManager.GameState = GameState.Joining;
Settings.CurrentData.StartLocalHost = true;
Join(51, 301, false, 302);
Drop("MillerTideBrutalCrate", SpawnEvent.NewWorld, 303,304);
OrbitalSimulation.System.SimulationTimeSeconds = -6000;
OrbitalSimulation.System.DayLengthSeconds = 2400;
NetworkManager.IsServer = true;
GameManager.GameState = GameState.Running;
Advance();
Travel(999.99);
Check(Safe(301,302,303,304), "Hosted opening night, longer day.");
Travel(.01);
Check(Exposed(301,302,303,304), "40-minute day gives 1000s.");

NewWorld(false);
Settings.CurrentData.StartLocalHost = true;
GameManager.GameState = GameState.Loading;
Join(41, 501, true, 502);
OrbitalSimulation.System.SignedDayAngle = 270;
Restore(snapshot);
NetworkManager.IsServer = true;
GameManager.GameState = GameState.Running;
Travel(199);
Check(Safe(501,502,201), "Local respawn before save clock restore.");
Travel(1);
Check(Exposed(501,502) && Safe(201), "Restore with positive orbit direction.");
NewWorld();
GameManager.GameState = GameState.Loading;
Join(52, 401, false, 402);
Restore(null);
Check(Safe(401,402), "First arrival before loading an older save.");
GameManager.GameState = GameState.Running;
for (int i = 0; i < 5000; i++) Travel(.1);
Check(Exposed(401,402), "Small frame increments expire on time.");
NewWorld();
Join(70, 701, false, 702);
Travel(120);
live.Clear();
var noGear = Save();
OrbitalSimulation.System.PlayerBody = new();
Check(Exposed(701,702) && Save() == null, "New save reusing the orbital simulation has its own grants.");
Restore(noGear);
Join(70, 703, true, 704);
Check(Exposed(701,702) && Safe(703,704), "Respawn still works if no original object survives a save.");
Travel(380);
Check(Exposed(703,704), "Respawn after a save does not restart the clock.");
var invalid = Convert.FromBase64String(snapshot);
BitConverter.GetBytes(double.NaN).CopyTo(invalid, 13);
foreach (string broken in new[] { "!", snapshot[..^4], Convert.ToBase64String(invalid),
    new string('x', MaximumSnapshotLength + 1), Convert.ToBase64String([..Convert.FromBase64String(snapshot), 9]) })
{
    Restore(broken);
    Check(Save() == null && Exposed(101,201), "Invalid or partial records discarded atomically.");
}
CheckTimerNetwork();
Console.WriteLine($"Passed {checks} arrival checks for dedicated, hosted and single-player worlds.");

void CheckTimerNetwork()
{
    NewWorld(false);
    using var relay = new TideArrivalNetwork();
    bool Shows(double seconds) => Math.Abs(relay.LocalSeconds() - seconds) < 1e-6;
    void Local(Human human)
    {
        Human.LocalHuman = human;
        NetworkManager.LocalClientId = human.OwnerClientId;
        human.IsLocalPlayer = human.HasAuthority = true;
    }
    var solo = Join(10, 101, false);
    Local(solo);
    Check(Shows(0), "No solo HUD grant.");
    NewWorld(false);
    NetworkManager.IsServer = true;
    var host = Join(20, 201, false);
    Local(host);
    Check(Shows(500), "A first-time multiplayer host sees 08:20.");
    Check(Protects(host), "The host timer matches actual immunity.");
    GameManager.ClientInfo.Add(21, new());
    host.OwnerClientId = NetworkManager.LocalClientId = 21;
    Check(!Protects(host) && Shows(0), "An existing player taking over a protected body cannot inherit immunity.");
    host.OwnerClientId = NetworkManager.LocalClientId = 20;
    NetworkBase.Clients.Add(new Client { ClientId = 20, IsHost = true, state = ClientState.Ready });
    relay.Tick();
    Check(Messages.Sent.Count == 0, "A local host needs no network notification.");
    Travel(100);
    Check(Shows(400), "Host timer follows the registered character.");
    host.IsDead = true;
    Local(Join(20, 202, true));
    Check(Shows(400), "A host respawn cannot refresh the countdown.");
    Travel(400);
    Check(Shows(0) && !Protects(Human.LocalHuman), "Host timer and immunity end together.");

    NewWorld();
    relay.ResetSession();
    var sky = OrbitalSimulation.System;
    sky.DayLengthSeconds = 2400;
    GameManager.ClientInfo.Add(31, new());
    var veteran = Join(31, 301, false);
    var guest = Join(32, 302, false);
    Travel(100);
    var later = Join(33, 303, false);
    var remote = new Client { ClientId = 32, state = ClientState.Ready };
    var joining = new Client { ClientId = 33, state = ClientState.Joining };
    NetworkBase.Clients.AddRange([new Client { ClientId = 31, state = ClientState.Ready }, remote, joining]);
    relay.Tick();
    Check(Shows(0), "The dedicated server has no local countdown.");
    Check(Messages.Sent.Count(e => e.Message.Hours > 0) == 1 &&
        Messages.Sent.Any(e => e.Client == remote && e.Message.PlayerId == guest.ReferenceId && Math.Abs(e.Message.Hours - 9) < 1e-8),
        "Only ready players with a grant receive their countdown.");
    var first = Messages.Sent.Single(e => e.Client == remote).Message;
    Check(first.DayAngle == sky.SignedDayAngle && first.Phase == sky.SimulationTimeSeconds, "Timer round trip keeps the signed orbit and phase.");
    joining.state = ClientState.Ready;
    Time.unscaledTime += 2;
    relay.Tick();
    Check(Messages.Sent.Any(e => e.Client == joining && e.Message.PlayerId == later.ReferenceId && e.Message.Hours == 10),
        "A late joiner gets their own countdown after becoming ready.");
    Messages.Sent.Clear();
    NetworkBase.Clients.Remove(remote);
    Travel(100);
    var returning = new Client { ClientId = 32, state = ClientState.Ready };
    NetworkBase.Clients.Add(returning);
    Time.unscaledTime += 2;
    relay.Tick();
    var resumed = Messages.Sent.Single(e => e.Client == returning).Message;
    Check(Math.Abs(resumed.Hours - 8) < 1e-8, "A replacement connection gets only the original time left.");
    Check(!Messages.Sent.Any(e => e.Client.ClientId == veteran.OwnerClientId && e.Message.Hours > 0),
        "An existing character from an older world never gets an active timer.");
    Messages.Sent.Clear();
    Travel(800);
    Time.unscaledTime += 2;
    relay.Tick();
    var expired = Messages.Sent.Single(e => e.Client == returning).Message;
    Check(expired.Hours == 0 && expired.PlayerId == guest.ReferenceId, "The host explicitly clears an expired HUD timer.");
    Messages.Sent.Clear();
    Time.unscaledTime += 2;
    relay.Tick();
    Check(!Messages.Sent.Any(e => e.Client == returning), "Cleared timers generate no further traffic.");

    // The native join packet carries phase and rate. The client's day length setting can differ.
    relay.ResetSession();
    Reset();
    NetworkManager.IsServer = GameManager.IsBatchMode = false;
    NetworkManager.IsClient = true;
    Local(guest);
    sky.SimulationTimeSeconds = resumed.Phase;
    sky.SyncedRate = sky.TimeScale;
    sky.DayLengthSeconds = 1200;
    resumed.Process(NetworkManager.HostId + 1);
    Check(Shows(0), "Another client cannot supply a timer.");
    resumed.Process(NetworkManager.HostId);
    Check(Shows(800) && !Protects(guest), "A remote HUD follows the server day length without granting local immunity.");
    relay.ResetSession();
    Check(Shows(0), "A session change clears an active timer.");
    resumed.Process(NetworkManager.HostId);
    expired.Process(NetworkManager.HostId);
    Check(Shows(0), "An explicit expiry clears the HUD even if the client clock lags.");
    resumed.Process(NetworkManager.HostId);
    new TideArrivalMessage { PlayerId = 302, Hours = double.NaN, Phase = resumed.Phase, DayAngle = resumed.DayAngle }.Process(NetworkManager.HostId);
    Check(Shows(800), "Invalid time samples cannot replace the valid one.");
    GameManager.GameState = GameState.Paused;
    Time.unscaledTime += 2;
    GameManager.GameState = GameState.Running;
    Check(Shows(800), "Real time cannot consume immunity while the world is paused.");
    Travel(1);
    Check(Shows(799), "A client updates from orbital time between messages.");
    Local(veteran);
    resumed.Process(NetworkManager.HostId);
    Check(Shows(0), "A packet for a different character is hidden.");
    Local(guest);
    resumed.Process(NetworkManager.HostId);
    Check(Shows(799), "Receiving the same packet again cannot restart the countdown.");
    guest.HasAuthority = false;
    Check(Shows(0), "An unowned character cannot display the timer.");
    guest.HasAuthority = true;
    guest.IsBeingDestroyed = true;
    Check(Shows(0), "The timer is hidden during character teardown.");
    guest.IsBeingDestroyed = false;
    Travel(799);
    Check(Shows(0), "The client hides the timer on expiry without waiting for a final message.");
}
