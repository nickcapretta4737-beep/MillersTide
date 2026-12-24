using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Entities;
using LaunchPadBooster.Networking;
using MillersTide;
using UnityEngine;

internal static class LeakChecks
{
    internal static void Run(TideSpillNetwork relay, Action<bool, string> check)
    {
        var packets = Messages.Leaks;
        var viewer = Human.AllHumans[0];
        var leaks = Enumerable.Range(1, 40).Reverse().Select(id =>
            new TideLeakSource(id, new Vector3(id, 0, 0), Vector3.up, .95f)).ToArray();
        var seep = TideLeakSource.Groundwater(new(-1, 0, 0), Vector3.up, .125f);
        var changed = TideLeakSource.Groundwater(seep.Face, seep.Direction, 10f);
        check(seep.Valid && changed.Valid && seep.Id < 0 && seep.Id == changed.Id &&
            seep.Id != TideLeakSource.Groundwater(new(-3, 0, 0), seep.Direction, .125f).Id &&
            seep.Id != TideLeakSource.Groundwater(seep.Face, new(0, -1, 0), .125f).Id,
            "groundwater outlet ID does not follow its position and direction");
        leaks[^1] = seep;
        relay.SendLeaks([]);
        relay.SendLeaks(leaks);
        viewer.CenterPosition = new(1000, 0, 0);
        relay.SendLeaks(leaks);
        relay.SendLeaks([]);
        check(packets.Count == 2 && packets.All(p => p.Target.ClientId == viewer.OwnerClientId) &&
            packets[0].Packet.Sources.SequenceEqual(leaks.Reverse().Take(16)) && packets[1].Packet.Sources.Length == 0,
            "only nearest 16 outlets, nearby ready observer, single stop on leaving range");

        static TideLeakMessage Read(byte[] bytes)
        {
            using var reader = new RocketBinaryReader(new MemoryStream(bytes));
            var update = new TideLeakMessage();
            update.Deserialize(reader);
            return update;
        }
        using var stream = new MemoryStream();
        using var writer = new RocketBinaryWriter(stream);
        packets[0].Packet.Serialize(writer);
        byte[] bytes = stream.ToArray();
        check(bytes.Length == 585, "unexpected leak packet size");
        var first = Read(bytes);
        GameManager.RunSimulation = false;
        NetworkManager.NetworkRole = NetworkRole.Client;
        long host = NetworkManager.HostId;
        relay.TakeReceived();
        first.Process(host + 1);
        Read(bytes[..^1]).Process(host);
        bytes[8] = 17;
        Read(bytes).Process(host);
        foreach (var bad in new TideLeakSource[]
        {
            new(-1, default, Vector3.up, .5f),
            new(seep.Id, default, seep.Direction, .125f),
            new(seep.Id, seep.Face, new(0, -1, 0), .125f),
            TideLeakSource.Groundwater(seep.Face, seep.Direction, 0f),
            TideLeakSource.Groundwater(seep.Face, seep.Direction, -1f),
            TideLeakSource.Groundwater(seep.Face, seep.Direction, 10.01f),
            TideLeakSource.Groundwater(seep.Face, seep.Direction, float.NaN),
            TideLeakSource.Groundwater(seep.Face, seep.Direction, float.PositiveInfinity),
            new(1, default, Vector3.up, .49f),
            new(1, default, Vector3.up, 1f),
            new(1, default, Vector3.up, float.NaN),
            new(1, new(float.NaN, 0, 0), Vector3.up, .5f),
            new(1, default, new(0, 1, 1), .5f)
        })
            new TideLeakMessage { Sequence = 1, Sources = [bad] }.Process(host);
        check(relay.TakeLeaks() == null, "malformed leak or non-host sender accepted");
        first.Process(host);
        var received = relay.TakeLeaks();
        check(received.SequenceEqual(packets[0].Packet.Sources), "lost leak data in transit");
        check(received[0].IsGroundwater && received[0].Damage == 0 && received[0].RateLitersPerSecond == .125 &&
            !received[1].IsGroundwater && received[1].Damage == .95f, "mixed groundwater and panel data");
        packets[1].Packet.Process(host);
        first.Process(host);
        check(relay.TakeLeaks() is { Length: 0 } && relay.TakeLeaks() == null, "reordered leak resurrected");
        relay.ResetSession();
        relay.TakeReceived();
        first.Process(host);
        relay.ResetSession();
        check(relay.TakeLeaks() == null, "leak survived session reset");
        Console.WriteLine("PASS groundwater and structural leaks, host authority, packet bounds, nearest outlets, invalid data, stops and reset");
    }
}
