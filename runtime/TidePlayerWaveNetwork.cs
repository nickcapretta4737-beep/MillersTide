using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Entities;
using LaunchPadBooster.Networking;
using UnityEngine;

namespace MillersTide;

internal sealed class TidePlayerWaveNetwork : IDisposable
{
    private const int MaximumPendingContacts = 8;
    private static readonly long ContactLifetime = 3 * Stopwatch.Frequency;
    private static readonly FieldInfo HostConnectionId = typeof(NetworkManager).GetField("_hostId",
        BindingFlags.NonPublic | BindingFlags.Static);
    private static volatile TidePlayerWaveNetwork active;
    private static bool registered;

    private readonly Action<Human, Vector3, float, long> onLocalHit;
    private readonly Queue<(TidePlayerWaveMessage Crest, TideBreachPushMessage Breach, long Sender, long ReceivedAt)> incoming = new();
    private bool accepting;
    private long lastPlayerId;
    private long lastPass;

    internal TidePlayerWaveNetwork(Action<Human, Vector3, float, long> onLocalHit)
    {
        this.onLocalHit = onLocalHit ?? throw new ArgumentNullException(nameof(onLocalHit));
        if (HostConnectionId?.FieldType != typeof(long))
            throw new MissingFieldException(typeof(NetworkManager).FullName, "_hostId");
        if (!registered)
        {
            // Keep the protocol optional so Miller's Tide does not gate joining other worlds.
            var mod = new LaunchPadBooster.Mod(TidePlugin.ModId + ".playerwave", "1");
            mod.Networking.RegisterMessage<TidePlayerWaveMessage>();
            mod.Networking.RegisterMessage<TideBreachPushMessage>();
            mod.Networking.RegisterMessage<TideThrowImpactMessage>();
            registered = true;
        }
        active = this;
    }

    internal void Send(Human target, Vector3 direction, float pressurePsi, long pass)
    {
        if (!ValidPressure(pressurePsi) || direction != DirectionForPass(pass) ||
            !TryFindOwner(target, out Client client))
            return;

        new TidePlayerWaveMessage { PlayerId = target.ReferenceId, Pass = pass, PressurePsi = pressurePsi }
            .SendToClient(client);
        TideThrowImpact.AwaitContact(target, pass, breach: false);
    }

    internal bool SendBreach(Human target, Grid3 cell, int dx, int dz, long pass)
    {
        if (!TideBreachPush.IsCardinal(dx, dz) || !TryFindOwner(target, out Client client) || target.IsLocalPlayer)
            return false;
        new TideBreachPushMessage { PlayerId = target.ReferenceId, Pass = pass, Cell = cell, Dx = dx, Dz = dz }
            .SendToClient(client);
        TideThrowImpact.AwaitContact(target, pass, breach: true);
        return true;
    }

    private static bool TryFindOwner(Human target, out Client recipient)
    {
        recipient = null;
        if (!GameManager.RunSimulation || NetworkManager.NetworkRole != NetworkRole.Server ||
            !IsMillerSession() || !target || target.HasAuthority || target.ReferenceId <= 0)
            return false;

        ulong owner = target.OwnerClientId;
        if (owner == 0)
            return false;

        foreach (Client client in NetworkBase.Clients)
        {
            if (client == null || client.IsHost || client.state != ClientState.Ready || client.ClientId != owner)
                continue;

            recipient = client;
            return true;
        }
        return false;
    }

    internal static void Receive(TidePlayerWaveMessage message, long sender)
    {
        if (message.PlayerId > 0 && ValidPressure(message.PressurePsi))
            Enqueue(message, null, sender);
    }

    internal static void Receive(TideBreachPushMessage message, long sender)
    {
        if (message.PlayerId > 0 && TideBreachPush.IsCardinal(message.Dx, message.Dz))
            Enqueue(null, message, sender);
    }

    private static void Enqueue(TidePlayerWaveMessage crest, TideBreachPushMessage breach, long sender)
    {
        TidePlayerWaveNetwork relay = active;
        if (relay == null || !FromHost(sender))
            return;

        lock (relay.incoming)
        {
            if (relay.accepting && relay.incoming.Count < MaximumPendingContacts)
                relay.incoming.Enqueue((crest, breach, sender, Stopwatch.GetTimestamp()));
        }
    }

    internal void Drain()
    {
        if (GameManager.RunSimulation && IsMillerSession()) TideThrowImpact.Flush();
        if (!IsMillerSession() || NetworkManager.NetworkRole != NetworkRole.Client || GameManager.RunSimulation)
        {
            ResetSession();
            return;
        }

        lock (incoming)
            accepting = true;

        if (GameManager.GameState != GameState.Running || WorldManager.IsGamePaused)
            return;

        while (true)
        {
            Human player = Human.LocalHuman;
            TidePlayerWaveMessage hit;
            TideBreachPushMessage breach;
            long playerId, pass;
            lock (incoming)
            {
                if (incoming.Count == 0)
                    return;

                var entry = incoming.Peek();
                hit = entry.Crest;
                breach = entry.Breach;
                playerId = hit?.PlayerId ?? breach.PlayerId;
                pass = hit?.Pass ?? breach.Pass;
                if (!FromHost(entry.Sender) || Stopwatch.GetTimestamp() - entry.ReceivedAt >= ContactLifetime ||
                    (player && player.ReferenceId != playerId) ||
                    (lastPlayerId == playerId && pass <= lastPass))
                {
                    incoming.Dequeue();
                    continue;
                }

                // Local ownership may settle after the network connection becomes ready.
                if (!player || !player.HasAuthority || !player.IsLocalPlayer)
                    return;

                incoming.Dequeue();
            }

            if (player.IsDead || player.IsBeingDestroyed)
                continue;

            lastPlayerId = playerId;
            lastPass = pass;
            if (breach != null)
                TideBreachPush.ApplyLocal(player, breach.Cell, breach.Dx, breach.Dz, pass);
            else
                onLocalHit(player, DirectionForPass(pass), hit.PressurePsi, pass);
        }
    }

    internal void ResetSession()
    {
        lock (incoming)
        {
            accepting = false;
            incoming.Clear();
        }
        lastPlayerId = 0;
        lastPass = 0;
    }

    public void Dispose()
    {
        if (active == this)
            active = null;
        ResetSession();
    }

    private static bool FromHost(long sender) => sender != -1 && NetworkManager.NetworkRole == NetworkRole.Client &&
        !GameManager.RunSimulation && HostConnectionId.GetValue(null) is long host && sender == host;

    private static bool IsMillerSession() => WorldManager.CurrentWorldId == TidePlugin.WorldId &&
        (GameManager.GameState is GameState.Running or GameState.Paused);

    private static bool ValidPressure(float value) => value > 0f && value <= TideSchedule.MaximumPressurePsi;

    private static Vector3 DirectionForPass(long pass) => (pass & 1) == 0 ? Vector3.right : Vector3.left;
}

public sealed class TidePlayerWaveMessage : INetworkMessage
{
    internal long PlayerId;
    internal long Pass;
    internal float PressurePsi;

    public void Serialize(RocketBinaryWriter writer)
    {
        writer.WriteInt64(PlayerId);
        writer.WriteInt64(Pass);
        writer.WriteSingle(PressurePsi);
    }

    public void Deserialize(RocketBinaryReader reader)
    {
        PlayerId = reader.ReadInt64();
        Pass = reader.ReadInt64();
        PressurePsi = reader.ReadSingle();
    }

    public void Process(long clientId) => TidePlayerWaveNetwork.Receive(this, clientId);
}

// Distinct payload so an indoor push can never be decoded as an outdoor crest throw.
public sealed class TideBreachPushMessage : INetworkMessage
{
    internal long PlayerId, Pass;
    internal Grid3 Cell;
    internal int Dx, Dz;

    public void Serialize(RocketBinaryWriter writer)
    {
        writer.WriteInt64(PlayerId);
        writer.WriteInt64(Pass);
        writer.WriteInt32(Cell.x);
        writer.WriteInt32(Cell.y);
        writer.WriteInt32(Cell.z);
        writer.WriteInt32(Dx);
        writer.WriteInt32(Dz);
    }

    public void Deserialize(RocketBinaryReader reader)
    {
        PlayerId = reader.ReadInt64();
        Pass = reader.ReadInt64();
        Cell = new Grid3(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
        Dx = reader.ReadInt32();
        Dz = reader.ReadInt32();
    }

    public void Process(long clientId) => TidePlayerWaveNetwork.Receive(this, clientId);
}
