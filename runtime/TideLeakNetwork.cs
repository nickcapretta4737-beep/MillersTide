using System;
using System.Collections.Generic;
using System.IO;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using LaunchPadBooster.Networking;
using UnityEngine;

namespace MillersTide;

internal sealed partial class TideSpillNetwork
{
    private readonly HashSet<ulong> leakClients = new();
    private readonly TideLeakSource[] nearbyLeaks = new TideLeakSource[TideLeakMessage.Capacity];
    private TideLeakSource[] leakUpdate;
    private long leakSequence, leakHost;

    // The same small snapshot feeds the analyzer and the audiovisual effects.
    // Include a margin for movement between one-second exposure checks.
    internal void SendLeaks(TideLeakSource[] sources)
    {
        if (sources == null || (sources.Length == 0 && leakClients.Count == 0) ||
            !GameManager.RunSimulation || NetworkManager.NetworkRole != NetworkRole.Server ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId || GameManager.GameState != GameState.Running ||
            WorldManager.IsGamePaused) return;
        ++sequence;
        var clients = NetworkBase.Clients;
        observers.Begin();
        for (int i = clients.Count - 1; i >= 0; i--)
        {
            try
            {
                if (i >= clients.Count) continue;
                var client = clients[i];
                if (client == null || client.IsHost || client.state != ClientState.Ready) continue;
                int count = sources.Length > 0 && observers.Find(client.ClientId, out Vector3 point)
                    ? TideLeakSource.Nearest(sources, point, 32f, nearbyLeaks, nearest) : 0;
                if (count == 0 && !leakClients.Remove(client.ClientId)) continue;
                if (count > 0) leakClients.Add(client.ClientId);
                var batch = count > 0 ? new TideLeakSource[count] : Array.Empty<TideLeakSource>();
                if (count > 0) Array.Copy(nearbyLeaks, batch, count);
                new TideLeakMessage { Sequence = sequence, Sources = batch }.SendToClient(client);
            }
            catch (Exception exception)
            {
                if (warned) continue;
                warned = true;
                Debug.LogWarning($"Miller's Tide could not send room leaks. {exception.Message}");
            }
        }
        if (sources.Length == 0) leakClients.Clear();
    }

    internal static void Receive(TideLeakMessage message, long sender)
    {
        var relay = active;
        if (relay == null || !FromHost(sender) || message.Sequence <= 0 ||
            message.Sources == null || message.Sources.Length > TideLeakMessage.Capacity) return;
        foreach (var source in message.Sources)
            if (!source.Valid) return;
        lock (relay.incoming)
        {
            if (!relay.accepting || (relay.leakHost == sender && message.Sequence <= relay.leakSequence)) return;
            relay.leakHost = sender;
            relay.leakSequence = message.Sequence;
            relay.leakUpdate = message.Sources;
        }
    }

    // Read after TakeReceived has refreshed session and authority.
    internal TideLeakSource[] TakeLeaks()
    {
        lock (incoming)
        {
            if (GameManager.GameState != GameState.Running || WorldManager.IsGamePaused) return null;
            var update = leakUpdate;
            leakUpdate = null;
            return update != null && accepting && FromHost(leakHost) ? update : null;
        }
    }
}

public sealed class TideLeakMessage : INetworkMessage
{
    internal const int Capacity = TideSpillNetwork.MaxStreams;
    internal long Sequence;
    internal TideLeakSource[] Sources;

    public void Serialize(RocketBinaryWriter writer)
    {
        writer.WriteInt64(Sequence);
        writer.WriteByte((byte)Sources.Length);
        foreach (var s in Sources)
        {
            writer.WriteInt64(s.Id);
            writer.WriteSingle(s.Face.x);
            writer.WriteSingle(s.Face.y);
            writer.WriteSingle(s.Face.z);
            writer.WriteSingle(s.Direction.x);
            writer.WriteSingle(s.Direction.y);
            writer.WriteSingle(s.Direction.z);
            writer.WriteSingle(s.Strength);
        }
    }

    public void Deserialize(RocketBinaryReader reader)
    {
        Sources = null;
        try
        {
            Sequence = reader.ReadInt64();
            int count = reader.ReadByte();
            if (count > Capacity) return;
            var batch = new TideLeakSource[count];
            for (int i = 0; i < count; i++)
                batch[i] = new TideLeakSource(reader.ReadInt64(),
                    new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                    new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()), reader.ReadSingle());
            Sources = batch;
        }
        catch (EndOfStreamException) { }
    }

    public void Process(long clientId) => TideSpillNetwork.Receive(this, clientId);
}
