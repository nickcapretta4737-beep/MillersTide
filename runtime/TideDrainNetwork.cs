using System;
using System.Collections.Generic;
using System.IO;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Entities;
using LaunchPadBooster.Networking;
using UnityEngine;

namespace MillersTide;

internal sealed partial class TideSpillNetwork
{
    private readonly HashSet<ulong> flowingClients = new();
    private readonly TideDrainCurrent[] nearby = new TideDrainCurrent[TideDrainMessage.Capacity];
    private TideDrainCurrent[] currentUpdate;
    private long currentSequence, currentHost;

    // A client simulates its own swimmer and any loose gear it owns. Send
    // just the nearby wet cells, then one stop when the last current dies.
    internal void SendCurrents(TideDrainCurrent[] cells)
    {
        if (cells == null || (cells.Length == 0 && flowingClients.Count == 0) ||
            !GameManager.RunSimulation || NetworkManager.NetworkRole != NetworkRole.Server ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId || GameManager.GameState != GameState.Running ||
            WorldManager.IsGamePaused) return;
        ++sequence;
        var clients = NetworkBase.Clients;
        for (int i = clients.Count - 1; i >= 0; i--)
        {
            try
            {
                if (i >= clients.Count) continue;
                var client = clients[i];
                if (client == null || client.IsHost || client.state != ClientState.Ready) continue;
                int count = 0;
                foreach (Human player in Human.AllHumans)
                {
                    if (!player || player.IsBeingDestroyed || player.IsDead || player.OwnerClientId != client.ClientId)
                        continue;
                    Vector3 point = player.CenterPosition;
                    foreach (var cell in cells)
                    {
                        if (!((cell.Grid.ToVector3() - point).sqrMagnitude <= 16f * 16f)) continue;
                        nearby[count++] = cell;
                        if (count == nearby.Length) break;
                    }
                    break;
                }
                if (count == 0 && !flowingClients.Remove(client.ClientId)) continue;
                if (count > 0) flowingClients.Add(client.ClientId);
                var batch = count > 0 ? new TideDrainCurrent[count] : Array.Empty<TideDrainCurrent>();
                if (count > 0) Array.Copy(nearby, batch, count);
                new TideDrainMessage { Sequence = sequence, Cells = batch }.SendToClient(client);
            }
            catch (Exception exception)
            {
                if (warned) continue;
                warned = true;
                Debug.LogWarning($"Miller's Tide could not send room currents. {exception.Message}");
            }
        }
        if (cells.Length == 0) flowingClients.Clear();
    }

    internal static void Receive(TideDrainMessage message, long sender)
    {
        var relay = active;
        if (relay == null || !FromHost(sender) || message.Sequence <= 0 ||
            message.Cells == null || message.Cells.Length > TideDrainMessage.Capacity) return;
        lock (relay.incoming)
        {
            if (!relay.accepting || (relay.currentHost == sender && message.Sequence <= relay.currentSequence)) return;
            relay.currentHost = sender;
            relay.currentSequence = message.Sequence;
            relay.currentUpdate = message.Cells;
        }
    }

    // TakeReceived updates session/authority before this read.
    internal TideDrainCurrent[] TakeCurrents()
    {
        lock (incoming)
        {
            var batch = currentUpdate;
            currentUpdate = null;
            return batch != null && accepting && FromHost(currentHost) ? batch : null;
        }
    }
}

public sealed class TideDrainMessage : INetworkMessage
{
    internal const int Capacity = TideDrainCurrent.Capacity;
    internal long Sequence;
    internal TideDrainCurrent[] Cells;

    // One grid origin, then three signed cell offsets and three velocity
    // components at 0.05 m/s resolution. A full snapshot takes 789 bytes.
    public void Serialize(RocketBinaryWriter writer)
    {
        writer.WriteInt64(Sequence);
        writer.WriteByte((byte)Cells.Length);
        if (Cells.Length == 0) return;
        var origin = Cells[0].Grid;
        writer.WriteInt32(origin.x);
        writer.WriteInt32(origin.y);
        writer.WriteInt32(origin.z);
        foreach (var cell in Cells)
        {
            writer.WriteByte((byte)(128 + (cell.Grid.x - origin.x) / 20));
            writer.WriteByte((byte)(128 + (cell.Grid.y - origin.y) / 20));
            writer.WriteByte((byte)(128 + (cell.Grid.z - origin.z) / 20));
            writer.WriteByte((byte)(128 + Math.Round(cell.Velocity.x * 20f)));
            writer.WriteByte((byte)(128 + Math.Round(cell.Velocity.y * 20f)));
            writer.WriteByte((byte)(128 + Math.Round(cell.Velocity.z * 20f)));
        }
    }

    public void Deserialize(RocketBinaryReader reader)
    {
        Cells = null;
        try
        {
            Sequence = reader.ReadInt64();
            int count = reader.ReadByte();
            if (count > Capacity) return;
            if (count == 0) { Cells = Array.Empty<TideDrainCurrent>(); return; }
            int x = reader.ReadInt32(), y = reader.ReadInt32(), z = reader.ReadInt32();
            static bool Center(int value) => value >= -WorldGrid.WORLD_EXTENTS &&
                value <= WorldGrid.WORLD_EXTENTS && value % 20 is 10 or -10;
            if (!Center(x) || !Center(y) || !Center(z)) return;
            var batch = new TideDrainCurrent[count];
            for (int i = 0; i < count; i++)
            {
                int dx = reader.ReadByte() - 128, dy = reader.ReadByte() - 128, dz = reader.ReadByte() - 128;
                var grid = new Grid3(x + dx * 20, y + dy * 20, z + dz * 20);
                var velocity = new Vector3((reader.ReadByte() - 128) * .05f,
                    (reader.ReadByte() - 128) * .05f, (reader.ReadByte() - 128) * .05f);
                if (!Center(grid.x) || !Center(grid.y) || !Center(grid.z) || velocity.y > 0f ||
                    velocity.sqrMagnitude > 6.05f * 6.05f || dx * dx + dy * dy + dz * dz > (i == 0 ? 0 : 256)) return;
                batch[i] = new TideDrainCurrent(grid, velocity);
            }
            Cells = batch;
        }
        catch (EndOfStreamException) { }
    }

    public void Process(long clientId) => TideSpillNetwork.Receive(this, clientId);
}
