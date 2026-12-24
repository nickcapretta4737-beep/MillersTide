using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Entities;
using LaunchPadBooster.Networking;
using MillersTide;
using UnityEngine;

internal static class SurgeChecks
{
    private static byte[] Encode(TideSurgeMessage packet)
    {
        using var stream = new MemoryStream();
        using var writer = new RocketBinaryWriter(stream);
        packet.Serialize(writer);
        return stream.ToArray();
    }

    private static TideSurgeMessage Decode(byte[] bytes)
    {
        using var reader = new RocketBinaryReader(new MemoryStream(bytes));
        var packet = new TideSurgeMessage();
        packet.Deserialize(reader);
        return packet;
    }

    internal static void Run(Action<bool, string> check)
    {
        using var surge = new TideSurgeNetwork();
        var sent = Messages.Surges;
        var near = new Client { ClientId = 1 };
        var far = new Client { ClientId = 2 };
        NetworkBase.Clients.Clear();
        NetworkBase.Clients.AddRange([near, far, new() { ClientId = 1, IsHost = true },
            new() { ClientId = 1, state = ClientState.Joining }, new() { ClientId = 3 },
            new() { ClientId = 4 }, new() { ClientId = 5, Failed = true }]);
        Human.AllHumans.Clear();
        Human.AllHumans.AddRange([new() { OwnerClientId = 1, CenterPosition = new(1, 1, 1) },
            new() { OwnerClientId = 2, CenterPosition = new(-501, 1, 1) },
            new() { OwnerClientId = 3, IsDead = true }, new() { OwnerClientId = 5 }]);
        Debug.Warnings = 0;
        var east = new TideSurgeCell(new(970, 10, 10), new(20, 0, 0), 0);
        var west = new TideSurgeCell(new(-950, 10, 10), new(-20, 0, 0), 1);
        var other = east with { Grid = new(-5010, 10, 10) };
        var invalid = new[] { east with { Direction = new(20, 20, 0) }, east with { Direction = new(0, 0, 10) },
            east with { Grid = new(0, 10, 10) }, east with { Grid = new(10, 81930, 10) },
            east with { Delay = float.NaN }, east with { Delay = -0.1f }, east with { Delay = 1.1f } };
        surge.Send([east]);
        NetworkManager.NetworkRole = NetworkRole.Server;
        GameManager.RunSimulation = true;
        surge.Send(null);
        surge.Send([]);
        WorldManager.IsGamePaused = true;
        surge.Send([east]);
        WorldManager.IsGamePaused = false;
        WorldManager.CurrentWorldId = "Mars";
        surge.Send([east]);
        WorldManager.CurrentWorldId = TidePlugin.WorldId;
        foreach (var bad in invalid) surge.Send([east, bad]);
        check(sent.Count == 0, "Invalid, idle, paused, client or off-world surge sent");
        surge.Send([east, west, other]);
        surge.Send([other]);
        var boundary = Decode(Encode(sent.Single(p => p.Target == near).Packet));
        check(sent.Count == 3 && sent.Where(p => p.Target == far).All(p => p.Packet.Cells.SequenceEqual([other])) &&
            boundary.Cells.SequenceEqual([east, west]), "Recipient filtering or 96 m boundary failed");
        sent.Clear();
        Grid3[] axes = [new(20, 0, 0), new(-20, 0, 0), new(0, 20, 0), new(0, -20, 0), new(0, 0, 20), new(0, 0, -20)];
        var room = Enumerable.Range(0, WaveImpact.MaximumFloodedCells).Select(i => new TideSurgeCell(
            new(10 + (i % 64 - 32) * 20, -10, 10 + (i / 64 - 16) * 20), axes[i % 6], i / 2047f)).ToArray();
        Human.Scans = 0;
        surge.Send(room);
        check(Human.Scans == 1, "A surge batch rescanned humans per connection");
        var packets = sent.Select(p => Encode(p.Packet)).ToArray();
        check(packets.Length == 11 && packets.Max(p => p.Length) == 981 && sent.All(p => p.Target == near) &&
            Debug.Warnings == 1, "Unbounded packet or disconnect disrupted delivery");
        long host = NetworkManager.HostId;
        boundary.Process(host);
        check(surge.TakeReceived() == null, "Server accepted room surge");
        GameManager.RunSimulation = false;
        NetworkManager.NetworkRole = NetworkRole.Client;
        check(surge.TakeReceived() == null, "Unexpected initial events");
        boundary.Process(-1);
        boundary.Process(99);
        foreach (var bad in invalid) new TideSurgeMessage { Sequence = 999, Cells = [bad] }.Process(host);
        new TideSurgeMessage { Sequence = 0, Cells = [east] }.Process(host);
        new TideSurgeMessage { Sequence = 999, Cells = room }.Process(host);
        var raw = packets[0];
        Decode(raw[..^1]).Process(host);
        foreach (var (index, value) in new[] { (8, 0), (8, 193), (9, 0), (21, 255), (24, 6), (26, 255) })
        {
            var bad = (byte[])raw.Clone();
            bad[index] = (byte)value;
            Decode(bad).Process(host);
        }
        check(surge.TakeReceived() == null, "Invalid packet, direction, timing or sender accepted");
        foreach (var bytes in packets)
        {
            var packet = Decode(bytes);
            packet.Process(host);
            packet.Process(host);
            boundary.Process(host);
        }
        new TideSurgeMessage { Sequence = 999, Cells = [east] }.Process(host);
        var cells = surge.TakeReceived();
        check(cells?.Length == room.Length && cells.Zip(room).All(p => p.First.Grid == p.Second.Grid &&
              p.First.Direction == p.Second.Direction && Math.Abs(p.First.Delay - p.Second.Delay) <= .002f) &&
              surge.TakeReceived() == null, "Large room events lost, reordered, over budget or duplicated");
        Console.WriteLine("PASS 2,048 nearby surge cells, 11 packets up to 981 bytes, six directions and ≤2 ms timing error");
        surge.ResetSession();
        surge.TakeReceived();
        boundary.Process(host);
        NetworkManager.HostId++;
        check(surge.TakeReceived() == null, "Queued events survived host change");
        boundary.Process(NetworkManager.HostId);
        check(surge.TakeReceived()?.Length == 2, "New host could not restart sequence");
        Decode(raw).Process(NetworkManager.HostId);
        WorldManager.CurrentWorldId = "Mars";
        check(surge.TakeReceived() == null, "Events leaked into another map");
        WorldManager.CurrentWorldId = TidePlugin.WorldId;
        surge.TakeReceived();
        Decode(packets[1]).Process(NetworkManager.HostId);
        surge.ResetSession();
        check(surge.TakeReceived() == null, "Reset retained surge");
        surge.Dispose();
        using var next = new TideSurgeNetwork();
        check(Relay.Registered.SequenceEqual([typeof(TideSpillMessage), typeof(TideDrainMessage), typeof(TideLeakMessage), typeof(TideSurgeMessage)]) &&
            next.TakeReceived() == null, "Registration collision or session leak");
        Console.WriteLine("PASS nearby recipients, host-only delivery, invalid payloads, ordering, reset and registration");
    }
}
