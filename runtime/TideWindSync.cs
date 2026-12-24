using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using LaunchPadBooster.Networking;
using UnityEngine;
using Reading = MillersTide.TideWind.TurbineConditions;

namespace MillersTide;

// Only the simulation host surveys the wind paths. Share the geometry result,
// leaving the local weather clock, rotor pressure, power curve and animation live.
internal sealed class TideWindSync : IDisposable
{
    private const float SendInterval = .125f, RepeatInterval = 2f, Timeout = 4.5f;
    private static readonly FieldInfo HostId = typeof(NetworkManager).GetField("_hostId",
        BindingFlags.NonPublic | BindingFlags.Static);
    private static volatile TideWindSync active;
    private static bool registered;
    private readonly object gate = new();
    private readonly List<KeyValuePair<long, Reading>> changes = new();
    // Only the merged snapshot escapes the receiver lock. Reuse the
    // scratch table between delta packets, even after a partial update.
    private readonly Dictionary<long, Reading> incomingChanges = new();
    private HashSet<Client> ready = new(), seen = new();
    private Dictionary<long, Reading> sent, assembling, complete, current;
    private Dictionary<long, Reading> publishedBase, receivedBase;
    private long sequence, receiving, sender, publishedId, receivedId, assemblingBase;
    private int expected;
    private float nextSend, nextRepeat, expires;
    private bool accepting, warned;

    internal TideWindSync()
    {
        if (HostId?.FieldType != typeof(long))
            throw new MissingFieldException(typeof(NetworkManager).FullName, "_hostId");
        if (!registered)
        {
            var mod = new LaunchPadBooster.Mod(TidePlugin.ModId + ".airflow", "2");
            mod.Networking.RegisterMessage<TideWindMessage>();
            registered = true;
        }
        active = this;
    }

    internal void Publish(Dictionary<long, Reading> readings, float now)
    {
        if (!GameManager.RunSimulation || NetworkManager.NetworkRole != NetworkRole.Server ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId || readings == null ||
            readings.Count > TideWindMessage.MaxRotors || now < nextSend) return;
        nextSend = now + SendInterval;
        try
        {
            var clients = NetworkBase.Clients;
            seen.Clear();
            bool joined = false;
            foreach (Client client in clients)
            {
                if (client == null || client.IsHost || client.state != ClientState.Ready) continue;
                seen.Add(client);
                joined |= !ready.Contains(client);
            }
            (ready, seen) = (seen, ready);
            if (ready.Count == 0 || (readings.Count == 0 && sent == null)) return;
            if (!joined && ReferenceEquals(readings, sent) && now < nextRepeat) return;

            // Every change set is relative to the last complete bank, never
            // the previous change set. Lost updates cannot accumulate drift.
            // A changed roster or grid requires fresh coordinates for all.
            bool delta = !joined && now < nextRepeat && publishedBase?.Count == readings.Count;
            changes.Clear();
            if (delta)
            {
                foreach (var row in readings)
                {
                    if (!publishedBase.TryGetValue(row.Key, out var initial) ||
                        initial.RotorGrid != row.Value.RotorGrid)
                    {
                        delta = false;
                        break;
                    }
                    if (initial != row.Value) changes.Add(row);
                }
            }
            if (!delta)
            {
                changes.Clear();
                foreach (var row in readings) changes.Add(row);
            }
            var rows = changes.ToArray();
            int batch = delta ? TideWindMessage.ChangeBatch : TideWindMessage.Batch;
            ++sequence;
            foreach (Client client in ready)
            {
                for (int index = 0; index < Math.Max(1, rows.Length); index += batch)
                    new TideWindMessage { Sequence = sequence, Base = delta ? publishedId : 0,
                        Total = rows.Length, Offset = index, Rows = rows }
                        .SendToClient(client);
            }
            sent = readings.Count == 0 ? null : readings;
            if (!delta)
            {
                publishedId = sequence;
                publishedBase = sent;
                nextRepeat = now + RepeatInterval;
            }
        }
        catch (Exception error)
        {
            nextRepeat = 0;
            if (!warned) Debug.LogWarning($"Miller's Tide could not send wind readings. {error.Message}");
            warned = true;
        }
    }

    private static bool ClientOnly => !GameManager.RunSimulation && NetworkManager.NetworkRole == NetworkRole.Client &&
        WorldManager.CurrentWorldId == TidePlugin.WorldId;
    private static bool FromHost(long id) => id != -1 && ClientOnly &&
        HostId.GetValue(null) is long host && host == id;

    internal static void Receive(TideWindMessage packet, long source)
    {
        var sync = active;
        if (sync == null || packet.Rows == null) return;
        lock (sync.gate)
        {
            if (!sync.accepting || !FromHost(source)) return;
            // A host change may not pass through the main menu. Its sequence
            // numbers and baseline IDs are independent of the old host's.
            if (sync.receiving != 0 && source != sync.sender) sync.ClearReceiver();
            if (packet.Sequence < sync.receiving) return;
            if (packet.Base != 0 && (packet.Base != sync.receivedId || sync.receivedBase == null ||
                packet.Total > sync.receivedBase.Count || sync.sender != source)) return;
            if (packet.Sequence > sync.receiving)
            {
                sync.sender = source;
                sync.receiving = packet.Sequence;
                sync.expected = packet.Total;
                sync.assemblingBase = packet.Base;
                if (packet.Base == 0)
                    sync.assembling = new Dictionary<long, Reading>(packet.Total);
                else
                {
                    sync.incomingChanges.Clear();
                    sync.assembling = sync.incomingChanges;
                }
            }
            var next = sync.assembling;
            if (next == null || packet.Total != sync.expected || source != sync.sender ||
                packet.Base != sync.assemblingBase) return;
            foreach (var row in packet.Rows)
            {
                if (packet.Base == 0) next[row.Key] = row.Value;
                else
                {
                    if (!sync.receivedBase.TryGetValue(row.Key, out var original)) return;
                    next[row.Key] = row.Value with { RotorGrid = original.RotorGrid };
                }
            }
            if (next.Count != packet.Total) return;
            // A published dictionary is immutable. A partial bank can never
            // replace the last good snapshot or extend its expiry time.
            if (packet.Base == 0)
            {
                sync.receivedBase = next;
                sync.receivedId = packet.Sequence;
                sync.complete = next;
            }
            else if (next.Count == 0)
                sync.complete = sync.receivedBase;
            else
            {
                var merged = new Dictionary<long, Reading>(sync.receivedBase);
                foreach (var row in next) merged[row.Key] = row.Value;
                sync.complete = merged;
            }
            sync.assembling = null;
        }
    }

    internal Dictionary<long, Reading> Read(float now)
    {
        if (!ClientOnly)
        {
            if (accepting) Reset();
            return null;
        }
        lock (gate)
        {
            accepting = true;
            if (complete != null)
            {
                if (FromHost(sender))
                {
                    current = complete;
                    expires = now + Timeout;
                }
                complete = null;
            }
            if (now >= expires) current = null;
            return current;
        }
    }

    // Caller holds gate. Keep client readiness across host changes.
    private void ClearReceiver()
    {
        assembling = complete = current = receivedBase = null;
        incomingChanges.Clear();
        receiving = sender = receivedId = assemblingBase = 0;
        expected = 0;
        expires = 0;
    }

    internal void Reset()
    {
        lock (gate)
        {
            accepting = warned = false;
            ready.Clear();
            seen.Clear();
            changes.Clear();
            ClearReceiver();
            sent = publishedBase = null;
            sequence = publishedId = 0;
            nextSend = nextRepeat = 0;
        }
    }

    public void Dispose()
    {
        if (active == this) active = null;
        Reset();
    }
}

public sealed class TideWindMessage : INetworkMessage
{
    // Stay under LaunchPadBooster's compression threshold, including its
    // 8-byte type ID and our 24-byte header. Deltas omit the coordinates.
    private const int RowBudget = 960 - 8 - 24;
    internal const int Batch = RowBudget / 25, ChangeBatch = RowBudget / 13, MaxRotors = 4096;
    internal long Sequence, Base;
    internal int Total, Offset;
    internal KeyValuePair<long, Reading>[] Rows;

    public void Serialize(RocketBinaryWriter writer)
    {
        writer.WriteInt64(Sequence);
        writer.WriteInt64(Base);
        writer.WriteInt32(Total);
        writer.WriteInt32(Offset);
        int batch = Base == 0 ? Batch : ChangeBatch;
        for (int i = Offset; i < Math.Min(Offset + batch, Total); i++)
        {
            var row = Rows[i];
            var grid = row.Value.RotorGrid;
            writer.WriteInt64(row.Key);
            if (Base == 0)
            {
                writer.WriteInt32(grid.x);
                writer.WriteInt32(grid.y);
                writer.WriteInt32(grid.z);
            }
            writer.WriteSingle(row.Value.Airflow);
            writer.WriteByte((byte)((row.Value.WithinWeatherHeight ? 1 : 0) | (row.Value.Covered ? 2 : 0)));
        }
    }

    public void Deserialize(RocketBinaryReader reader)
    {
        Rows = null;
        try
        {
            Sequence = reader.ReadInt64();
            Base = reader.ReadInt64();
            Total = reader.ReadInt32();
            Offset = reader.ReadInt32();
            int batch = Base == 0 ? Batch : ChangeBatch;
            if (Sequence <= 0 || Base < 0 || Base >= Sequence || Total < 0 || Total > MaxRotors || Offset < 0 ||
                Offset >= Math.Max(1, Total) || Offset % batch != 0) return;
            var rows = new KeyValuePair<long, Reading>[Math.Min(batch, Total - Offset)];
            for (int i = 0; i < rows.Length; i++)
            {
                long id = reader.ReadInt64();
                var grid = Base == 0 ? new Grid3(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32()) : default;
                float flow = reader.ReadSingle();
                byte flags = reader.ReadByte();
                if (id <= 0 || !(flow >= 0f && flow <= 1f) || flags > 3) return;
                rows[i] = new(id, new Reading(grid, flow, (flags & 1) != 0, (flags & 2) != 0));
            }
            Rows = rows;
        }
        catch (EndOfStreamException) { }
    }

    public void Process(long clientId) => TideWindSync.Receive(this, clientId);
}
