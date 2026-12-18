using System;
using System.IO;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Entities;
using LaunchPadBooster.Networking;
using UnityEngine;

namespace MillersTide;

// Only the host simulates discharge. Falling sheets and the currents in
// their source rooms have separate snapshots and lifetimes.
internal sealed partial class TideSpillNetwork : IDisposable
{
    internal const int MaxStreams = 16;
    private static readonly FieldInfo HostConnectionId = typeof(NetworkManager).GetField("_hostId",
        BindingFlags.NonPublic | BindingFlags.Static);
    private static volatile TideSpillNetwork active;
    private static bool registered;

    private readonly object incoming = new();
    private readonly float[] nearest = new float[MaxStreams];
    private TideSpillStream[] pending;
    private bool accepting, sentActive, warned;
    private long sequence, receivedSequence, senderId;

    internal TideSpillNetwork()
    {
        if (HostConnectionId?.FieldType != typeof(long))
            throw new MissingFieldException(typeof(NetworkManager).FullName, "_hostId");
        if (!registered)
        {
            var mod = new LaunchPadBooster.Mod(TidePlugin.ModId + ".spills", "1");
            mod.Networking.RegisterMessage<TideSpillMessage>();
            mod.Networking.RegisterMessage<TideDrainMessage>();
            registered = true;
        }
        active = this;
    }

    internal void Send(TideSpillStream[] streams)
    {
        if (streams == null || (streams.Length == 0 && !sentActive) ||
            !GameManager.RunSimulation || NetworkManager.NetworkRole != NetworkRole.Server ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId || GameManager.GameState != GameState.Running ||
            WorldManager.IsGamePaused)
            return;

        if (!Valid(streams)) return;

        ++sequence;
        bool sent = false;
        var clients = NetworkBase.Clients;
        // A disconnect during delivery can also remove a client from this list.
        for (int i = clients.Count - 1; i >= 0; i--)
        {
            try
            {
                if (i >= clients.Count) continue;
                var client = clients[i];
                if (client == null || client.IsHost || client.state != ClientState.Ready) continue;
                new TideSpillMessage { Sequence = sequence, Streams = ForClient(streams, client) }.SendToClient(client);
                sent = true;
            }
            catch (Exception exception)
            {
                if (warned) continue;
                warned = true;
                Debug.LogWarning($"Miller's Tide could not send a spill snapshot. {exception.Message}");
            }
        }
        sentActive = sent && streams.Length != 0;
    }

    private TideSpillStream[] ForClient(TideSpillStream[] streams, Client client)
    {
        if (streams.Length <= MaxStreams) return streams;
        var batch = new TideSpillStream[MaxStreams];
        foreach (Human player in Human.AllHumans)
        {
            if (!player || player.OwnerClientId != client.ClientId || player.IsBeingDestroyed || player.IsDead)
                continue;
            Vector3 eye = player.CenterPosition;
            if (!float.IsFinite(eye.sqrMagnitude)) continue;
            // Distance to the falling column also picks up observers at its foot.
            for (int i = 0; i < streams.Length; i++)
            {
                var s = streams[i];
                Vector3 offset = eye - s.Lip;
                Vector3 span = s.Direction * s.Reach - Vector3.up * s.Distance;
                float t = Math.Clamp(Vector3.Dot(offset, span) / span.sqrMagnitude, 0f, 1f);
                float distance = (offset - span * t).sqrMagnitude;
                int slot = Math.Min(i, MaxStreams);
                while (slot > 0 && distance < nearest[slot - 1])
                {
                    if (slot < MaxStreams)
                    {
                        nearest[slot] = nearest[slot - 1];
                        batch[slot] = batch[slot - 1];
                    }
                    slot--;
                }
                if (slot == MaxStreams) continue;
                nearest[slot] = distance;
                batch[slot] = s;
            }
            return batch;
        }
        Array.Copy(streams, batch, MaxStreams);
        return batch;
    }

    private static bool Valid(TideSpillStream[] streams)
    {
        foreach (var s in streams)
        {
            if (!(Math.Abs(s.Lip.x) < 1e6f && Math.Abs(s.Lip.y) < 1e6f && Math.Abs(s.Lip.z) < 1e6f &&
                s.Direction.y == 0f && (s.Direction.sqrMagnitude == 0f || Math.Abs(s.Direction.sqrMagnitude - 1f) < .001f) &&
                s.Depth > 0f && s.Depth <= 2.5f && s.Distance > .025f && s.Distance <= 128f &&
                s.Reach >= 0f && s.Reach < 128f && s.Width > .01f && s.Width <= 2.5f &&
                s.Strength > 0f && s.Strength <= 1f))
                return false;
        }
        return true;
    }

    private static bool FromHost(long sender) => sender != -1 && NetworkManager.NetworkRole == NetworkRole.Client &&
        !GameManager.RunSimulation && HostConnectionId.GetValue(null) is long host && sender == host;

    internal static void Receive(TideSpillMessage message, long sender)
    {
        var relay = active;
        if (relay == null || !FromHost(sender) || message.Sequence <= 0 || message.Streams == null ||
            message.Streams.Length > MaxStreams || !Valid(message.Streams)) return;
        lock (relay.incoming)
        {
            if (!relay.accepting || (relay.senderId == sender && message.Sequence <= relay.receivedSequence))
                return;
            relay.senderId = sender;
            relay.receivedSequence = message.Sequence;
            relay.pending = message.Streams;
        }
    }

    // Keep just the newest batch. Null means no change, an empty batch means
    // the last active outlet stopped, even if an older update arrives later.
    internal TideSpillStream[] TakeReceived()
    {
        lock (incoming)
        {
            accepting = NetworkManager.NetworkRole == NetworkRole.Client && !GameManager.RunSimulation &&
                WorldManager.CurrentWorldId == TidePlugin.WorldId && GameManager.GameState is GameState.Running or GameState.Paused;
            if (!accepting)
            {
                pending = null;
                currentUpdate = null;
                currentSequence = 0;
                receivedSequence = 0;
                return null;
            }
            if (pending == null || GameManager.GameState != GameState.Running || WorldManager.IsGamePaused)
                return null;
            var batch = pending;
            pending = null;
            return FromHost(senderId) ? batch : null;
        }
    }

    internal void ResetSession()
    {
        lock (incoming)
        {
            accepting = false;
            pending = null;
            currentUpdate = null;
            currentSequence = 0;
            receivedSequence = 0;
        }
        flowingClients.Clear();
        sentActive = false;
        warned = false;
        sequence = 0;
    }

    public void Dispose()
    {
        if (active == this) active = null;
        ResetSession();
    }
}

public sealed class TideSpillMessage : INetworkMessage
{
    internal long Sequence;
    internal TideSpillStream[] Streams;

    public void Serialize(RocketBinaryWriter writer)
    {
        writer.WriteInt64(Sequence);
        writer.WriteByte((byte)Streams.Length);
        foreach (var s in Streams)
        {
            writer.WriteSingle(s.Lip.x);
            writer.WriteSingle(s.Lip.y);
            writer.WriteSingle(s.Lip.z);
            writer.WriteSingle(s.Direction.x);
            writer.WriteSingle(s.Direction.z);
            writer.WriteSingle(s.Depth);
            writer.WriteSingle(s.Distance);
            writer.WriteSingle(s.Reach);
            writer.WriteSingle(s.Width);
            writer.WriteSingle(s.Strength);
            writer.WriteBoolean(s.Landed);
        }
    }

    public void Deserialize(RocketBinaryReader reader)
    {
        Streams = null;
        try
        {
            Sequence = reader.ReadInt64();
            int count = reader.ReadByte();
            if (count > TideSpillNetwork.MaxStreams) return;
            var batch = new TideSpillStream[count];
            for (int i = 0; i < count; i++)
            {
                Vector3 lip = new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                Vector3 direction = new(reader.ReadSingle(), 0f, reader.ReadSingle());
                batch[i] = new TideSpillStream(lip, direction, reader.ReadSingle(), reader.ReadSingle(),
                    reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadBoolean());
            }
            Streams = batch;
        }
        catch (EndOfStreamException)
        {
            // A truncated packet cannot replace a complete snapshot.
        }
    }

    public void Process(long clientId) => TideSpillNetwork.Receive(this, clientId);
}
