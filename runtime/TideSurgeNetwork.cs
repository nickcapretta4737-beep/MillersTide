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

// Brief visual events only. Clients never use this channel to fill rooms or
// apply force. Each packet adds cells, unlike a persistent spill snapshot.
internal sealed class TideSurgeNetwork : IDisposable
{
    internal const int Radius = 96;
    internal const int MaxPacket = 192;
    private static readonly FieldInfo HostId = typeof(NetworkManager).GetField("_hostId",
        BindingFlags.NonPublic | BindingFlags.Static);
    private static volatile TideSurgeNetwork active;
    private static bool registered;
    private readonly List<TideSurgeCell> pending = new();
    private readonly TideSurgeCell[] outgoing = new TideSurgeCell[MaxPacket];
    private bool accepting, warned;
    private long sequence, received, senderId;

    internal TideSurgeNetwork()
    {
        if (HostId?.FieldType != typeof(long))
            throw new MissingFieldException(typeof(NetworkManager).FullName, "_hostId");
        if (!registered)
        {
            var mod = new LaunchPadBooster.Mod(TidePlugin.ModId + ".surges", "1");
            mod.Networking.RegisterMessage<TideSurgeMessage>();
            registered = true;
        }
        active = this;
    }

    private static bool Running => WorldManager.CurrentWorldId == TidePlugin.WorldId &&
        GameManager.GameState == GameState.Running && !WorldManager.IsGamePaused;

    internal void Send(TideSurgeCell[] batch)
    {
        if (batch == null || batch.Length == 0 || batch.Length > WaveImpact.MaximumFloodedCells ||
            !GameManager.RunSimulation || NetworkManager.NetworkRole != NetworkRole.Server || !Running)
            return;
        var clients = NetworkBase.Clients;
        if (clients.Count == 0 || !TideSurgeMessage.Valid(batch)) return;
        for (int i = clients.Count - 1; i >= 0; i--)
        {
            try
            {
                if (i >= clients.Count) continue;
                var client = clients[i];
                if (client == null || client.IsHost || client.state != ClientState.Ready || client.ClientId == 0)
                    continue;
                foreach (Human player in Human.AllHumans)
                {
                    if (!player || player.OwnerClientId != client.ClientId || player.IsBeingDestroyed || player.IsDead)
                        continue;
                    Vector3 eye = player.CenterPosition;
                    if (!float.IsFinite(eye.sqrMagnitude)) continue;
                    int count = 0;
                    foreach (var cell in batch)
                    {
                        if ((cell.Grid.ToVector3() - eye).sqrMagnitude > Radius * Radius) continue;
                        outgoing[count++] = cell;
                        if (count != MaxPacket) continue;
                        SendPacket(client, count);
                        count = 0;
                    }
                    if (count > 0) SendPacket(client, count);
                    break;
                }
            }
            catch (Exception error)
            {
                if (warned) continue;
                warned = true;
                Debug.LogWarning($"Miller's Tide could not send a room surge. {error.Message}");
            }
        }
    }

    private void SendPacket(Client client, int count)
    {
        var cells = new TideSurgeCell[count];
        Array.Copy(outgoing, cells, count);
        new TideSurgeMessage { Sequence = ++sequence, Cells = cells }.SendToClient(client);
    }

    private static bool FromHost(long sender) => sender != -1 && NetworkManager.NetworkRole == NetworkRole.Client &&
        !GameManager.RunSimulation && HostId.GetValue(null) is long host && host == sender;

    internal static void Receive(TideSurgeMessage message, long sender)
    {
        var relay = active;
        if (relay == null || !FromHost(sender) || message.Sequence <= 0 ||
            message.Cells is not { Length: > 0 and <= MaxPacket } || !TideSurgeMessage.Valid(message.Cells))
            return;
        lock (relay.pending)
        {
            if (!relay.accepting || (relay.senderId == sender && message.Sequence <= relay.received)) return;
            if (relay.senderId != sender) relay.pending.Clear();
            relay.senderId = sender;
            relay.received = message.Sequence;
            if (relay.pending.Count + message.Cells.Length <= WaveImpact.MaximumFloodedCells)
                relay.pending.AddRange(message.Cells);
        }
    }

    internal TideSurgeCell[] TakeReceived()
    {
        lock (pending)
        {
            accepting = NetworkManager.NetworkRole == NetworkRole.Client && !GameManager.RunSimulation && Running;
            if (pending.Count == 0) return null;
            var batch = accepting && FromHost(senderId) ? pending.ToArray() : null;
            pending.Clear();
            return batch;
        }
    }

    internal void ResetSession()
    {
        lock (pending)
        {
            pending.Clear();
            accepting = false;
            received = 0;
        }
        sequence = 0;
        warned = false;
    }

    public void Dispose()
    {
        if (active == this) active = null;
        ResetSession();
    }
}

public sealed class TideSurgeMessage : INetworkMessage
{
    internal long Sequence;
    internal TideSurgeCell[] Cells;
    private static readonly Grid3[] Directions =
    {
        new(20, 0, 0), new(-20, 0, 0), new(0, 20, 0), new(0, -20, 0), new(0, 0, 20), new(0, 0, -20)
    };

    private static bool Center(int n) => n >= -WorldGrid.WORLD_EXTENTS && n <= WorldGrid.WORLD_EXTENTS &&
        n % 20 is 10 or -10;

    internal static bool Valid(TideSurgeCell[] cells)
    {
        foreach (var cell in cells)
            if (!Center(cell.Grid.x) || !Center(cell.Grid.y) || !Center(cell.Grid.z) ||
                !(cell.Delay >= 0f && cell.Delay <= 1f) || Array.IndexOf(Directions, cell.Direction) < 0)
                return false;
        return true;
    }

    // All points are within 96 m of one observer, hence at most 96 two-metre
    // steps apart. A byte for delay introduces at most 2 ms of error.
    // Header 21 bytes + 192 five-byte events = 981 bytes.
    public void Serialize(RocketBinaryWriter writer)
    {
        writer.WriteInt64(Sequence);
        writer.WriteByte((byte)Cells.Length);
        Grid3 origin = Cells[0].Grid;
        writer.WriteInt32(origin.x);
        writer.WriteInt32(origin.y);
        writer.WriteInt32(origin.z);
        foreach (var cell in Cells)
        {
            writer.WriteByte((byte)(TideSurgeNetwork.Radius + (cell.Grid.x - origin.x) / 20));
            writer.WriteByte((byte)(TideSurgeNetwork.Radius + (cell.Grid.y - origin.y) / 20));
            writer.WriteByte((byte)(TideSurgeNetwork.Radius + (cell.Grid.z - origin.z) / 20));
            writer.WriteByte((byte)Array.IndexOf(Directions, cell.Direction));
            writer.WriteByte((byte)(cell.Delay * 255f + .5f));
        }
    }

    public void Deserialize(RocketBinaryReader reader)
    {
        Cells = null;
        try
        {
            Sequence = reader.ReadInt64();
            int count = reader.ReadByte();
            if (count == 0 || count > TideSurgeNetwork.MaxPacket) return;
            int x = reader.ReadInt32(), y = reader.ReadInt32(), z = reader.ReadInt32();
            if (!Center(x) || !Center(y) || !Center(z)) return;
            const int bias = TideSurgeNetwork.Radius;
            var batch = new TideSurgeCell[count];
            for (int i = 0; i < count; ++i)
            {
                int dx = reader.ReadByte() - bias, dy = reader.ReadByte() - bias, dz = reader.ReadByte() - bias;
                int direction = reader.ReadByte();
                if (direction >= Directions.Length || dx * dx + dy * dy + dz * dz > bias * bias ||
                    (i == 0 && (dx != 0 || dy != 0 || dz != 0))) return;
                Grid3 grid = new(x + dx * 20, y + dy * 20, z + dz * 20);
                batch[i] = new TideSurgeCell(grid, Directions[direction], reader.ReadByte() / 255f);
            }
            Cells = batch;
        }
        catch (EndOfStreamException) { } // Leave Cells null on a truncated event.
    }

    public void Process(long clientId) => TideSurgeNetwork.Receive(this, clientId);
}
