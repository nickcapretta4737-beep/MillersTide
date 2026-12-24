using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Entities;
using LaunchPadBooster.Networking;
using MillersTide;
using UnityEngine;

static void Check(bool ok, string reason)
{
    if (!ok) throw new Exception(reason);
}
static byte[] Encode(TideSpillMessage message)
{
    using var stream = new MemoryStream();
    using var writer = new RocketBinaryWriter(stream);
    message.Serialize(writer);
    return stream.ToArray();
}
static TideSpillMessage Decode(byte[] bytes)
{
    using var reader = new RocketBinaryReader(new MemoryStream(bytes));
    var result = new TideSpillMessage();
    result.Deserialize(reader);
    return result;
}

using var relay = new TideSpillNetwork();
var ready = new Client { ClientId = 42 };
NetworkBase.Clients.AddRange([new() { IsHost = true }, new() { state = ClientState.Joining }, new() { Failed = true }, ready]);
var spill = new TideSpillStream(new(10, 51, -13), new(-1, 0, 0), .7f, 28, 1.4f, 1.8f, .8f, true);
var shaft = new TideSpillStream(new(5, 70, -11), default, .3f, 44, 0, .9f, .25f, false);
relay.Send([]);
relay.Send(null);
WorldManager.CurrentWorldId = "Mars";
relay.Send([spill]);
WorldManager.CurrentWorldId = TidePlugin.WorldId;
WorldManager.IsGamePaused = true;
relay.Send([shaft]);
WorldManager.IsGamePaused = false;
Check(Messages.Sent.Count == 0, "Sent outside running Miller session");
relay.Send([spill, shaft]);
relay.Send(null);
Human.AllHumans.Add(new Human { OwnerClientId = 42, CenterPosition = new(5, 26, -11) });
relay.Send(Enumerable.Repeat(spill, 63).Append(shaft).ToArray());
relay.Send([]);
relay.Send([]);
Check(Messages.Sent.Count == 3 && Messages.Sent.All(p => p.Target == ready), "Bad target or repeated empty traffic");
Check(Debug.Warnings == 1, "A disconnected peer skipped other deliveries or spammed warnings");
var startBytes = Encode(Messages.Sent[0].Packet);
var first = Decode(startBytes);
var capped = Decode(Encode(Messages.Sent[1].Packet));
var stop = Decode(Encode(Messages.Sent[2].Packet));
Check(first.Streams.SequenceEqual([spill, shaft]) && stop.Streams.Length == 0, "Horizontal/vertical payload mismatch");
Check(capped.Streams.Length == 16 && Encode(capped).Length == 665, "16-stream budget exceeded");
Check(capped.Streams[0].Equals(shaft), "A far-off outlet displaced the local cascade");
Console.WriteLine("PASS ready peers, 28 m fall and vertical shaft, bounded packets, single stop");

GameManager.RunSimulation = false;
NetworkManager.NetworkRole = NetworkRole.Client;
long host = NetworkManager.HostId;
relay.Send([spill]);
Check(Messages.Sent.Count == 3 && relay.TakeReceived() == null, "Client sent a packet or started with stale data");
first.Process(99);
first.Process(-1);
Check(relay.TakeReceived() == null, "Non-host updates accepted");
first.Process(host);
Check(relay.TakeReceived().SequenceEqual([spill, shaft]) && relay.TakeReceived() == null, "Snapshot delivery failed");
first.Process(host);
Check(relay.TakeReceived() == null, "Duplicate packet accepted");
capped.Process(host);
stop.Process(host);
capped.Process(host);
Check(relay.TakeReceived() is { Length: 0 } && relay.TakeReceived() == null, "Older packet resurrected a spill");
Console.WriteLine("PASS sender, latest-only delivery, duplicate and reordered packets");

relay.ResetSession();
relay.TakeReceived();
Decode(startBytes[..^1]).Process(host);
var oversized = (byte[])startBytes.Clone();
oversized[8] = 255;
Decode(oversized).Process(host);
foreach (var bad in new TideSpillStream[]
{
    new(new(float.NaN, 0, 0), default, 1, 1, 1, 1, 1, true),
    new(default, new Vector3(0, 1, 0), 1, 1, 1, 1, 1, true),
    new(default, new Vector3(2, 0, 0), 1, 1, 1, 1, 1, true),
    new(default, default, 1, float.PositiveInfinity, 1, 1, 1, true),
    new(default, default, 1, 1, 1, 1, -1, false)
})
    new TideSpillMessage { Sequence = 4, Streams = [bad] }.Process(host);
Check(relay.TakeReceived() == null, "Malformed payload accepted");
first.Process(host);
NetworkManager.HostId = 10;
Check(relay.TakeReceived() == null, "Packet from former host accepted");
first.Process(10);
WorldManager.CurrentWorldId = "Mars";
Check(relay.TakeReceived() == null, "Packet leaked into unrelated map");
WorldManager.CurrentWorldId = TidePlugin.WorldId;
relay.TakeReceived();
first.Process(10);
relay.ResetSession();
Check(relay.TakeReceived() == null, "Queued snapshot survived reset");
Console.WriteLine("PASS malformed packets, host change, world and session reset");
DrainChecks.Run(relay, Check);
SurgeChecks.Run(Check);

relay.ResetSession();
GameManager.RunSimulation = true;
NetworkManager.NetworkRole = NetworkRole.Server;
NetworkBase.Clients.Clear();
Messages.Sent.Clear();
var players = Human.AllHumans;
players.Clear();
for (ulong id = 100; id < 200; ++id) players.Add(new Human { OwnerClientId = id });
for (ulong id = 1; id <= 32; ++id)
{
    NetworkBase.Clients.Add(new Client { ClientId = id });
    players.Add(new Human { OwnerClientId = id, CenterPosition = new(1000, 0, 0) });
}
var columns = Enumerable.Range(0, 16).Select(i => new TideSpillStream(
    new(-i * 2, 128, 0), default, .4f, 128, 0, 1, .5f, true)).ToArray();
int fullBytes = Encode(new TideSpillMessage { Sequence = 1, Streams = columns }).Length;
Human.Scans = Human.CenterReads = 0;
relay.Send(columns);
Check(Messages.Sent.Count == 0 && Human.Scans == 1 && Human.CenterReads == 32,
    "Distant peers received spill traffic, scanned every body per peer or read disconnected transforms");
players.RemoveRange(0, 100);
Console.WriteLine($"PASS 32 distant peers, 16 streams, 0 bytes instead of {32 * fullBytes} payload bytes per update");
players[0].CenterPosition = new(192, 0, 0);
players[1].CenterPosition = new(0, 128, 0);
relay.Send(columns);
Check(Messages.Sent.Count == 2 && Messages.Sent.Single(p => p.Target.ClientId == 1).Packet.Streams.SequenceEqual([columns[0]]) &&
    Messages.Sent.Single(p => p.Target.ClientId == 2).Packet.Streams.SequenceEqual(columns),
    "The foot of a tall column, the 192 m boundary or the full nearby batch was lost");
players[0].CenterPosition = new(192.01f, 0, 0);
players[1].CenterPosition = new(1000, 0, 0);
Messages.Sent.Clear();
relay.Send(columns);
relay.Send(columns);
relay.Send([]);
Check(Messages.Sent.Count == 2 && Messages.Sent.All(p => p.Packet.Streams.Length == 0) &&
    Messages.Sent.Select(p => p.Target.ClientId).Order().SequenceEqual([1UL, 2UL]),
    "Leaving range should send one stop only to previous observers");
Messages.Sent.Clear();
players[0].CenterPosition = new(0, 0, 0);
relay.Send(columns);
relay.ResetSession();
relay.Send([]);
Check(Messages.Sent.Count == 1 && Messages.Sent[0].Target.ClientId == 1 &&
    Messages.Sent[0].Packet.Streams.SequenceEqual(columns), "Teleport or reset lost a batch or sent a stale stop");
Console.WriteLine("PASS tall column, teleport, per-observer stop, re-entry and world reset");
LeakChecks.Run(relay, Check);
SeasonSettingsChecks.Run(Check);
