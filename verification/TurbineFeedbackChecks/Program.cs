using System.Diagnostics;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Entities;
using MillersTide;
using UnityEngine;

const long host = 321;
const float maxW = (float)TideTidalHydraulics.MaximumWatts;
const float maxFlow = (float)TideTidalHydraulics.LitresPerSecond;
var running = new TideTurbineReading(TurbineState.Running, maxW, maxFlow);
var partial = new TideTurbineReading(TurbineState.Running, maxW / 4, maxFlow / 4);
var stopped = new TideTurbineReading(TurbineState.PumpOff);
var waiting = default(TideTurbineReading).Describe();
var unconnected = new TideTurbineReading(TurbineState.Unconnected).Describe();
var near = Unit(11, 3);
var far = Unit(12, 9);
var cam = new Camera();
NetworkManager.SetHost(host);
NetworkManager.IsServer = true;
GameManager.IsBatchMode = true;
var samples = TideTidalTurbinePower.Samples;
samples[11] = partial;
samples[12] = running;
samples[13] = running;
Unit(14, 4).IsBeingDestroyed = true;
samples[14] = running;
Unit(15, 5).PrefabName = "StructureRTG";
samples[15] = running;

var nearby = Player(0);
var distant = Player(35);
var edge = Player(-21);
var local = Player(0);
local.IsHost = true;
var late = Player(0);
late.state = ClientState.Joining;
NetworkBase.Clients.Add(null);
NetworkBase.Clients.Add(new Client());
using (var server = new TideTurbineFeedback())
{
    server.Tick(null, true);
    Check(near.transform.Angle == 0 && far.transform.Angle == 0, "Dedicated server skips animation.");
    Check(nearby.Received.Count == 2 && edge.Received.Count == 1 && distant.Received.Count == 0,
        "Dedicated server sends live turbines within 24 m only.");
    Check(local.Received.Count == 0 && late.Received.Count == 0 && HarmonyLib.Harmony.Callback == null &&
        TideTurbineAudio.Flow == 0, "Server skips host and joining players, audio and tooltip patches.");
    Poll(server, null);
    Check(nearby.Received.Count == 2, "Unchanged readings wait for a refresh.");
    samples[11] = stopped;
    Poll(server, null);
    Check(nearby.Received.Count == 3 && Read(nearby.Received.Last()).Reading == stopped,
        "A stopped pump gets a change update without waiting for refresh.");
    late.state = ClientState.Ready;
    var respawned = Player(58);
    respawned.ClientId = 724;
    Human.AllHumans.Add(new Human { OwnerClientId = 724, CenterPosition = new(0) });
    distant.RegisteredHuman.CenterPosition = new(0);
    Poll(server, null, refresh: true);
    Check(late.Received.Count == 2 && distant.Received.Count == 2 &&
        late.Received.Select(Read).All(packet => packet.Reading == samples[packet.TurbineId]),
        "Stationary readings reach a late join and an approaching player.");
    Check(respawned.Received.Count == 2, "A respawned player still gets readings with a stale client character.");
    var output = near.OpenEnds[0];
    output.Cable = new Cable();
    output.Facing = false;
    samples[11] = new TideTurbineReading(TurbineState.Cable);
    Poll(server, null, refresh: true);
    Check(near.PowerCable == null, "A cable pointing away cannot be registered.");
    output.Facing = true;
    Poll(server, null, refresh: true);
    Poll(server, null, refresh: true);
    Check(near.PowerCable == output.Cable && output.Cable.CableNetwork.GetDeviceRegistration(near).Count == 1,
        "Late cable placement refreshes the native network exactly once.");
    output.Cable = null;
    foreach (var state in new[] { TurbineState.Unconnected, TurbineState.GridPending,
        TurbineState.ValveReversed, TurbineState.DrainBlocked })
    {
        samples[11] = new TideTurbineReading(state);
        Poll(server, null);
        var latest = Read(nearby.Received.Last());
        Check(latest.TurbineId == 11 && latest.Reading == samples[11] && latest.Reading.Valid &&
            latest.Reading.Describe() != waiting, $"Host sends a readable update for {state}.");
    }
    samples[11] = stopped;
}
var update = nearby.Received.Select(Read).First(packet => packet.TurbineId == 11);
Check(update.Reading == partial, "Serialization preserves the turbine ID, actual watts and litres per second.");
GameManager.IsBatchMode = false;
NetworkManager.IsServer = false;
NetworkManager.IsClient = true;
using (var client = new TideTurbineFeedback())
{
    NetworkManager.SetHost(-1);
    update.Process(-1);
    NetworkManager.SetHost(host);
    update.Process(host + 1);
    foreach (var bad in new TideTurbineReading[] {
        default, new((TurbineState)999), new(TurbineState.PumpOff, maxW, maxFlow),
        new(TurbineState.Running, float.NaN, maxFlow), new(TurbineState.Running, maxW, float.PositiveInfinity),
        new(TurbineState.Running, maxW * 2, maxFlow), new(TurbineState.Running, maxW, maxFlow * 2),
        new(TurbineState.Running, maxW, 0)
    }) TideTurbineFeedback.Receive(11, bad, host);
    TideTurbineFeedback.Receive(-1, running, host);
    Poll(client, cam);
    Check(Remote(client).Count == 0 && near.GetPassiveTooltip(null).State == unconnected &&
        TideTurbineAudio.Flow == 0, "Unauthenticated, non-host and invalid samples are ignored.");
    near.OpenEnds[0].Cable = new Cable();
    near.OpenEnds[0].Facing = false;
    Check(near.GetPassiveTooltip(null).State == new TideTurbineReading(TurbineState.CableFacing).Describe(),
        "A wire beneath the casing still needs a facing end.");
    near.OpenEnds[0].Facing = true;
    Check(near.GetPassiveTooltip(null).State == new TideTurbineReading(TurbineState.Inlet).Describe(),
        "A wired turbine reports the missing blue supply before any host packet.");
    near.OpenEnds[1].PipeNetwork = new();
    Check(near.GetPassiveTooltip(null).State == new TideTurbineReading(TurbineState.Outlet).Describe(),
        "A missing amber return is diagnosed locally.");
    near.OpenEnds[2].PipeNetwork = near.OpenEnds[1].PipeNetwork;
    Check(near.GetPassiveTooltip(null).State == new TideTurbineReading(TurbineState.Loop).Describe(),
        "A shorted return pipe is identified locally.");
    near.OpenEnds[2].PipeNetwork = new();
    Check(near.GetPassiveTooltip(null).State == waiting && !waiting.Contains("Generating"),
        "Connected ports alone cannot claim generation.");
    update.Process(host);
    nearby.Received.Select(Read).First(packet => packet.TurbineId == 12).Process(host);
    Poll(client, cam);
    Check(TideTurbineAudio.Flow == .25f && TideTurbineAudio.Position == near.CenterPosition,
        "Nearest running turbine uses its own fraction of the rated flow.");
    Check(near.transform.Angle == 1f && far.transform.Angle == 4f,
        "Each wheel turns at its own host-reported flow, independent of the nearest sound.");
    client.Tick(cam, true);
    Check(near.transform.Angle == 2f && far.transform.Angle == 8f,
        "The display interpolates motion between flow samples.");
    client.Tick(null, true);
    Check(near.transform.Angle == 2f && far.transform.Angle == 8f, "No camera suppresses motion.");
    Check(near.GetPassiveTooltip(null) == new PassiveTooltip(near.DisplayName, partial.Describe(), null),
        "Housing tooltip reports host production.");
    near.Original = new("Inlet", "Attach pipe", "Water");
    Check(near.GetPassiveTooltip(null) == new PassiveTooltip("Inlet", "Attach pipe", "Water\n" + partial.Describe()),
        "Port title, connection hint and extended text survive.");
    near.IsCursor = true;
    Poll(client, cam);
    Check(near.transform.Angle == 2f, "Placement cursor never turns.");
    Check(near.GetPassiveTooltip(null) == near.Original, "A placement preview retains its own tooltip.");
    near.IsCursor = false;
    near.IsBroken = true;
    Poll(client, cam);
    near.IsBroken = false;
    near.IsStructureCompleted = false;
    Poll(client, cam);
    near.IsStructureCompleted = true;
    near.transform.gameObject.activeInHierarchy = false;
    Poll(client, cam);
    near.transform.gameObject.activeInHierarchy = true;
    near.transform.Available = false;
    Poll(client, cam);
    near.transform.Available = true;
    Check(near.transform.Angle == 2f, "Broken, unwired, inactive and absent wheels are skipped.");
    near.Original = default;
    Read(nearby.Received[2]).Process(host);
    Poll(client, cam);
    Check(near.GetPassiveTooltip(null).State == stopped.Describe() && TideTurbineAudio.Flow == 1f &&
        TideTurbineAudio.Position == far.CenterPosition, "Stopped unit explains why and the next flowing unit plays.");
    Check(near.transform.Angle == 2f, "Stopped flow leaves the wheel in place.");
    float angle = far.transform.Angle;
    cam.transform.position = new(50);
    Poll(client, cam);
    Check(far.transform.Angle == angle, "Distant turbines are skipped.");
    Check(TideTurbineAudio.Flow == 0, "Beyond the audible radius the loop stops.");
    cam.transform.position = new(0);
    Poll(client, cam);
    angle = far.transform.Angle;
    Remote(client)[12] = (running, Stopwatch.GetTimestamp() - 6 * Stopwatch.Frequency);
    Poll(client, cam);
    Check(far.transform.Angle == angle, "Expired samples stop motion.");
    Check(TideTurbineAudio.Flow == 0 && !Remote(client).ContainsKey(12) && far.GetPassiveTooltip(null).State == unconnected,
        "Expired host sample stops audio and clears displayed output.");
    update.Process(host);
    Poll(client, cam);
    angle = near.transform.Angle;
    client.Tick(cam, false);
    Check(near.transform.Angle == angle, "Pause freezes the wheel.");
    Check(TideTurbineAudio.Flow == 0, "Pausing stops the voice.");
    client.ResetSession();
    Poll(client, cam);
    Check(near.transform.Angle == angle, "Session reset drops all previous rotors.");
    Check(TideTurbineAudio.Flow == 0 && near.GetPassiveTooltip(null).State == waiting && Remote(client).Count == 0,
        "Reset clears the previous server's state.");
}
Check(near.GetPassiveTooltip(null) == default, "Disposal removes the tooltip patch.");
NetworkManager.IsClient = false;
using (var solo = new TideTurbineFeedback())
{
    var quiet = Unit(23, 18);
    samples[23] = running;
    update.Process(host);
    solo.Tick(cam, true);
    Check(quiet.transform.Angle == 4f, "Visible flow still turns the wheel outside audible range.");
    float angle = quiet.transform.Angle;
    Time.deltaTime = 1;
    solo.Tick(cam, true);
    Check(quiet.transform.Angle - angle < 20, "Long frames stay below half a blade pitch.");
    Time.deltaTime = 1f / 60f;
    Check(Remote(solo).Count == 0 && near.GetPassiveTooltip(null).State == stopped.Describe() &&
        TideTurbineAudio.Position == far.CenterPosition && TideTurbineAudio.Flow == 1f,
        "Standalone play reads only the local simulation.");
}

static void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
    Console.WriteLine("PASS " + name);
}
static RadioscopicThermalGenerator Unit(long id, float x)
{
    var turbine = new RadioscopicThermalGenerator
    {
        ReferenceId = id, CenterPosition = new(x),
        DisplayName = "Tidal Backup Turbine", PrefabName = TideTidalTurbineBuildable.StructureName
    };
    Thing.Registry.Add(id, turbine);
    return turbine;
}
static Client Player(float x)
{
    var player = new Client { RegisteredHuman = new Thing { CenterPosition = new(x) } };
    NetworkBase.Clients.Add(player);
    return player;
}
static TideTurbineMessage Read(byte[] payload)
{
    var packet = new TideTurbineMessage();
    using var reader = new RocketBinaryReader(new MemoryStream(payload));
    packet.Deserialize(reader);
    if (reader.BaseStream.Position != payload.Length) throw new Exception("Packet has unread data.");
    return packet;
}
// Advance only poll deadlines and sample timestamps, keeping the real transport and expiry checks.
static FieldInfo Field(string name) => typeof(TideTurbineFeedback).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
static void Poll(TideTurbineFeedback relay, Camera camera, bool refresh = false)
{
    Field("nextPoll").SetValue(relay, 0L);
    Field("nextRefresh").SetValue(relay, refresh ? 0L : long.MaxValue);
    relay.Tick(camera, true);
}
static Dictionary<long, (TideTurbineReading, long)> Remote(TideTurbineFeedback relay) =>
    (Dictionary<long, (TideTurbineReading, long)>)Field("remote").GetValue(relay);
