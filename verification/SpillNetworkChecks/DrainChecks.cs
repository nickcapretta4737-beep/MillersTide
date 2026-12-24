using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Entities;
using LaunchPadBooster.Networking;
using MillersTide;
using UnityEngine;

internal static class DrainChecks
{
    private static byte[] Encode(TideDrainMessage packet)
    {
        using var stream = new MemoryStream();
        using var writer = new RocketBinaryWriter(stream);
        packet.Serialize(writer);
        return stream.ToArray();
    }

    private static TideDrainMessage Decode(byte[] bytes)
    {
        using var reader = new RocketBinaryReader(new MemoryStream(bytes));
        var packet = new TideDrainMessage();
        packet.Deserialize(reader);
        return packet;
    }

    internal static void Run(TideSpillNetwork relay, Action<bool, string> check)
    {
        relay.ResetSession();
        var sent = Messages.Drains;
        var local = new Client { ClientId = 1 };
        var remote = new Client { ClientId = 2 };
        NetworkBase.Clients.Clear();
        NetworkBase.Clients.AddRange([local, remote, new() { IsHost = true, ClientId = 1 },
            new() { ClientId = 1, state = ClientState.Joining }, new() { ClientId = 3 },
            new() { ClientId = 4 }, new() { ClientId = 5, Failed = true }]);
        Human.AllHumans.Clear();
        Human.AllHumans.AddRange([new() { OwnerClientId = 1, CenterPosition = new(1, 1, 1) },
            new() { OwnerClientId = 2, CenterPosition = new(-501, 1, 1) },
            new() { OwnerClientId = 3, IsDead = true }, new() { OwnerClientId = 5 }]);
        Debug.Warnings = 0;
        var grate = new TideDrainCurrent(new(10, 10, 10), new(0f, -6f, 0f));
        var far = new TideDrainCurrent(new(-5010, 10, 10), new(-1f, 0f, 0f));
        var boundary = new TideDrainCurrent(new(170, 10, 10), new(2.13f, 0f, -.47f));
        var beyond = new TideDrainCurrent(new(190, 10, 10), new(6f, 0f, 0f));
        relay.SendCurrents([grate]);
        NetworkManager.NetworkRole = NetworkRole.Server;
        GameManager.RunSimulation = true;
        relay.SendCurrents(null);
        relay.SendCurrents([]);
        WorldManager.IsGamePaused = true;
        relay.SendCurrents([grate]);
        WorldManager.IsGamePaused = false;
        WorldManager.CurrentWorldId = "Mars";
        relay.SendCurrents([grate]);
        WorldManager.CurrentWorldId = TidePlugin.WorldId;
        check(sent.Count == 0, "Idle, off-world, paused or client current sent");
        Human.Scans = 0;
        relay.SendCurrents([grate, far, boundary, beyond]);
        check(Human.Scans == 1, "A drain batch rescanned humans per connection");
        check(sent.Count == 2 && sent.Single(p => p.Target == remote).Packet.Cells.SequenceEqual([far]) &&
            sent.Single(p => p.Target == local).Packet.Cells.SequenceEqual([grate, boundary]),
            "Currents must go only to ready human owners within 16 m");
        var first = Decode(Encode(sent.Single(p => p.Target == local).Packet));
        check(first.Cells[0].Equals(grate) && first.Cells[1].Grid == boundary.Grid &&
            (first.Cells[1].Velocity - boundary.Velocity).sqrMagnitude < .001f,
            "Signed cell offsets or 0.05 m/s velocity encoding failed");
        var room = Enumerable.Range(0, 128).Select(i => new TideDrainCurrent(
            new(10 + 20 * (i % 6 - 3), 10 + 20 * (i / 36 - 2), 10 + 20 * (i / 6 % 6 - 3)),
            new(-1.45f, -.1f, 2.13f))).ToArray();
        sent.Clear();
        relay.SendCurrents(room);
        relay.SendCurrents(null);
        relay.SendCurrents([]);
        relay.SendCurrents([]);
        check(sent.Count == 3 && sent.Single(p => p.Target == remote).Packet.Cells.Length == 0 &&
            sent.Count(p => p.Target == local && p.Packet.Cells.Length == 0) == 1 && Debug.Warnings == 1,
            "Current stop should send once on leaving range or stopping, despite disconnects");
        var raw = Encode(sent.Single(p => p.Packet.Cells.Length > 0).Packet);
        var full = Decode(raw);
        var stop = Decode(Encode(sent.Last(p => p.Target == local).Packet));
        check(raw.Length == 789 && full.Cells.Length == room.Length && full.Cells.Zip(room)
            .All(p => p.First.Grid == p.Second.Grid && (p.First.Velocity - p.Second.Velocity).sqrMagnitude < .001f),
            "Full 128-cell current exceeded the packet budget or lost data");
        Console.WriteLine("PASS 16 m client filtering, 128 currents in 789 bytes and one stop per client");

        long host = NetworkManager.HostId;
        first.Process(host);
        check(relay.TakeCurrents() == null, "Host accepted remote current");
        GameManager.RunSimulation = false;
        NetworkManager.NetworkRole = NetworkRole.Client;
        relay.TakeReceived();
        full.Process(-1);
        full.Process(host + 1);
        new TideDrainMessage { Sequence = 0, Cells = [grate] }.Process(host);
        new TideDrainMessage { Sequence = 999, Cells = new TideDrainCurrent[129] }.Process(host);
        foreach (int length in new[] { 0, 8, 9, 20, 24, raw.Length - 1 }) Decode(raw[..length]).Process(host);
        // Overflow count, off-center origin, nonzero first offset, excessive
        // speed, positive vertical velocity and a cell outside the envelope.
        foreach (var (offset, value) in new[] { (8, 129), (9, 0), (21, 129), (24, 255), (25, 129), (27, 150) })
        {
            var bad = (byte[])raw.Clone();
            bad[offset] = (byte)value;
            Decode(bad).Process(host);
        }
        check(relay.TakeCurrents() == null, "Invalid, truncated or non-host current accepted");
        first.Process(host);
        check(relay.TakeCurrents().SequenceEqual(first.Cells) && relay.TakeCurrents() == null,
            "The first valid current was lost or replayed");
        first.Process(host);
        check(relay.TakeCurrents() == null, "A duplicate current was accepted");
        full.Process(host);
        stop.Process(host);
        full.Process(host);
        check(relay.TakeCurrents() is { Length: 0 } && relay.TakeCurrents() == null,
            "Late current resurrected a stopped drain");
        relay.ResetSession();
        relay.TakeReceived();
        full.Process(host);
        NetworkManager.HostId++;
        check(relay.TakeCurrents() == null, "Previous host's queued currents survived");
        first.Process(NetworkManager.HostId);
        check(relay.TakeCurrents()?.Length == 2, "New host could not restart the current sequence");
        full.Process(NetworkManager.HostId);
        WorldManager.CurrentWorldId = "Mars";
        relay.TakeReceived();
        WorldManager.CurrentWorldId = TidePlugin.WorldId;
        relay.TakeReceived();
        check(relay.TakeCurrents() == null, "A queued current survived a world switch");
        first.Process(NetworkManager.HostId);
        check(relay.TakeCurrents()?.Length == 2, "Returning to the world failed to reset the current sequence");
        full.Process(NetworkManager.HostId);
        relay.ResetSession();
        relay.TakeReceived();
        check(relay.TakeCurrents() == null, "A queued current survived a session reset");
        Console.WriteLine("PASS drain sender, replay, truncation, velocity bounds, host change and session reset");
    }
}
