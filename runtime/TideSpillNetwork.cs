using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Entities;
using LaunchPadBooster.Networking;
using UnityEngine;

namespace MillersTide;

// Snapshot the first usable body per owner once per water update. Read lazily
// so the host and joining clients alone don't trigger a character scan.
internal sealed class TideWaterObservers
{
    private readonly Dictionary<ulong, Vector3?> positions = new();
    private bool sampled;

    internal void Begin() => sampled = false;

    internal bool Find(ulong owner, out Vector3 position)
    {
        if (owner == 0)
        {
            position = default;
            return false;
        }
        if (!sampled)
        {
            positions.Clear();
            foreach (Client peer in NetworkBase.Clients)
                if (peer != null && !peer.IsHost && peer.state == ClientState.Ready && peer.ClientId != 0)
                    positions[peer.ClientId] = null;
            // Long-running saves may retain many disconnected bodies. Never
            // fetch their transforms, and finish as soon as all owners match.
            int missing = positions.Count;
            foreach (Human player in Human.AllHumans)
            {
                if (!player || !positions.TryGetValue(player.OwnerClientId, out var found) || found.HasValue ||
                    player.IsBeingDestroyed || player.IsDead) continue;
                Vector3 center = player.CenterPosition;
                if (!float.IsFinite(center.sqrMagnitude)) continue;
                positions[player.OwnerClientId] = center;
                if (--missing == 0) break;
            }
            sampled = true;
        }
        positions.TryGetValue(owner, out var result);
        position = result.GetValueOrDefault();
        return result.HasValue;
    }
}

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
    private readonly TideWaterObservers observers = new();
    private HashSet<Client> watching = new(), visible = new();
    private readonly TideSpillStream[] selected = new TideSpillStream[MaxStreams];
    private readonly float[] nearest = new float[MaxStreams];
    private TideSpillStream[] pending;
    private bool accepting, warned;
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
            mod.Networking.RegisterMessage<TideLeakMessage>();
            registered = true;
        }
        active = this;
    }

    internal void Send(TideSpillStream[] streams)
    {
        if (streams == null || (streams.Length == 0 && watching.Count == 0) ||
            !GameManager.RunSimulation || NetworkManager.NetworkRole != NetworkRole.Server ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId || GameManager.GameState != GameState.Running ||
            WorldManager.IsGamePaused)
            return;

        var clients = NetworkBase.Clients;
        if (clients.Count == 0)
        {
            watching.Clear();
            return;
        }
        if (!Valid(streams)) return;

        ++sequence;
        observers.Begin();
        // A disconnect during delivery can also remove a client from this list.
        for (int i = clients.Count - 1; i >= 0; i--)
        {
            try
            {
                if (i >= clients.Count) continue;
                var client = clients[i];
                if (client == null || client.IsHost || client.state != ClientState.Ready) continue;
                var batch = ForClient(streams, client);
                if (batch.Length == 0 && !watching.Contains(client)) continue;
                new TideSpillMessage { Sequence = sequence, Streams = batch }.SendToClient(client);
                if (batch.Length > 0) visible.Add(client);
            }
            catch (Exception exception)
            {
                if (warned) continue;
                warned = true;
                Debug.LogWarning($"Miller's Tide could not send a spill snapshot. {exception.Message}");
            }
        }
        (watching, visible) = (visible, watching);
        visible.Clear();
    }

    private TideSpillStream[] ForClient(TideSpillStream[] streams, Client client)
    {
        if (streams.Length == 0) return streams;
        if (!observers.Find(client.ClientId, out Vector3 eye))
        {
            // A ready connection can precede its character during a join or respawn.
            if (streams.Length <= MaxStreams) return streams;
            var fallback = new TideSpillStream[MaxStreams];
            Array.Copy(streams, fallback, MaxStreams);
            return fallback;
        }

        // The renderer draws out to 64 m. Leave room for a 30 m chase camera
        // and fast travel between updates. Include the entire falling column.
        const float radius = 192f;
        int count = 0;
        foreach (var s in streams)
        {
            Vector3 offset = eye - s.Lip;
            Vector3 span = s.Direction * s.Reach - Vector3.up * s.Distance;
            float t = Math.Clamp(Vector3.Dot(offset, span) / span.sqrMagnitude, 0f, 1f);
            float distance = (offset - span * t).sqrMagnitude;
            if (distance > radius * radius) continue;
            if (streams.Length <= MaxStreams)
            {
                selected[count++] = s;
                continue;
            }
            int slot = count;
            while (slot > 0 && distance < nearest[slot - 1])
            {
                if (slot < MaxStreams)
                {
                    nearest[slot] = nearest[slot - 1];
                    selected[slot] = selected[slot - 1];
                }
                slot--;
            }
            if (slot == MaxStreams) continue;
            nearest[slot] = distance;
            selected[slot] = s;
            if (count < MaxStreams) ++count;
        }
        if (count == 0) return Array.Empty<TideSpillStream>();
        if (count == streams.Length) return streams;
        var batch = new TideSpillStream[count];
        Array.Copy(selected, batch, count);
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
                leakUpdate = null;
                leakSequence = 0;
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
            leakUpdate = null;
            leakSequence = 0;
            receivedSequence = 0;
        }
        leakClients.Clear();
        flowingClients.Clear();
        watching.Clear();
        visible.Clear();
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
