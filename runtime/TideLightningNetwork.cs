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

internal sealed class TideLightningNetwork : IDisposable
{
    internal const float StrikeRangeSquared = 120f * 120f;
    // Random.Next() seeds are nonnegative. The sign bit adds a flag without changing the wire layout.
    internal const int RodStrikeFlag = int.MinValue;
    private const int MaximumPendingStrikes = 8;
    private static readonly long StrikeLifetime = 3 * Stopwatch.Frequency;
    private static readonly FieldInfo HostConnectionId = typeof(NetworkManager).GetField("_hostId",
        BindingFlags.NonPublic | BindingFlags.Static);
    private static volatile TideLightningNetwork active;
    private static bool registered;

    private readonly Action<Vector3, Vector3, int, long> onLocalStrike;
    private readonly Queue<(TideLightningMessage Strike, long Sender, long ReceivedAt)> incoming = new();
    private readonly HashSet<ulong> nearbyClients = new();
    private bool accepting;

    internal TideLightningNetwork(Action<Vector3, Vector3, int, long> onLocalStrike)
    {
        this.onLocalStrike = onLocalStrike ?? throw new ArgumentNullException(nameof(onLocalStrike));
        if (HostConnectionId?.FieldType != typeof(long))
            throw new MissingFieldException(typeof(NetworkManager).FullName, "_hostId");
        if (!registered)
        {
            // The shared flash and thunder do not affect compatibility for peers without Miller's Tide.
            var mod = new LaunchPadBooster.Mod(TidePlugin.ModId + ".lightning", "2");
            mod.Networking.RegisterMessage<TideLightningMessage>();
            registered = true;
        }
        active = this;
    }

    internal void Send(Vector3 point, Vector3 normal, int seed, long struckPlayerId)
    {
        if (!GameManager.RunSimulation || NetworkManager.NetworkRole != NetworkRole.Server ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId || GameManager.GameState != GameState.Running ||
            WorldManager.IsGamePaused || struckPlayerId < 0L || !IsValidStrike(point, normal))
            return;

        nearbyClients.Clear();
        foreach (Human player in Human.AllHumans)
        {
            if (!player || player.IsDead || player.IsBeingDestroyed || player.OrganBrain?.IsOnline != true ||
                player.OwnerClientId == 0 || !IsNearby(player, point))
                continue;
            nearbyClients.Add(player.OwnerClientId);
        }

        if (nearbyClients.Count == 0)
            return;

        foreach (Client client in NetworkBase.Clients)
        {
            if (client == null || client.IsHost || client.state != ClientState.Ready || !nearbyClients.Remove(client.ClientId))
                continue;
            new TideLightningMessage { Point = point, Normal = normal, Seed = seed, StruckPlayerId = struckPlayerId }
                .SendToClient(client);
        }
    }

    internal static void Receive(TideLightningMessage strike, long sender)
    {
        TideLightningNetwork relay = active;
        if (relay == null || !FromHost(sender) || strike.StruckPlayerId < 0L || !IsValidStrike(strike.Point, strike.Normal))
            return;

        lock (relay.incoming)
        {
            if (relay.accepting && relay.incoming.Count < MaximumPendingStrikes)
                relay.incoming.Enqueue((strike, sender, Stopwatch.GetTimestamp()));
        }
    }

    internal void Drain()
    {
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId || NetworkManager.NetworkRole != NetworkRole.Client ||
            GameManager.RunSimulation || GameManager.GameState is not (GameState.Running or GameState.Paused))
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
            TideLightningMessage strike;
            lock (incoming)
            {
                if (incoming.Count == 0)
                    return;

                var entry = incoming.Peek();
                if (!FromHost(entry.Sender) || Stopwatch.GetTimestamp() - entry.ReceivedAt >= StrikeLifetime)
                {
                    incoming.Dequeue();
                    continue;
                }

                // Joining players can receive the first strike before their local character is ready.
                if (!player || !player.HasAuthority || !player.IsLocalPlayer)
                    return;

                strike = incoming.Dequeue().Strike;
            }

            if (!player.IsDead && !player.IsBeingDestroyed && IsNearby(player, strike.Point))
                onLocalStrike(strike.Point, strike.Normal, strike.Seed, strike.StruckPlayerId);
        }
    }

    internal void ResetSession()
    {
        lock (incoming)
        {
            accepting = false;
            incoming.Clear();
        }
        nearbyClients.Clear();
    }

    public void Dispose()
    {
        if (active == this)
            active = null;
        ResetSession();
    }

    private static bool FromHost(long sender) => sender != -1 && NetworkManager.NetworkRole == NetworkRole.Client &&
        !GameManager.RunSimulation && HostConnectionId.GetValue(null) is long host && sender == host;

    private static bool IsNearby(Human player, Vector3 point) =>
        (player.CenterPosition - point).sqrMagnitude <= StrikeRangeSquared;

    private static bool IsValidStrike(Vector3 point, Vector3 normal) =>
        float.IsFinite(point.sqrMagnitude) && normal.sqrMagnitude is >= 0.8f and <= 1.2f;
}

public sealed class TideLightningMessage : INetworkMessage
{
    internal Vector3 Point;
    internal Vector3 Normal;
    internal int Seed;
    internal long StruckPlayerId;

    public void Serialize(RocketBinaryWriter writer)
    {
        writer.WriteSingle(Point.x);
        writer.WriteSingle(Point.y);
        writer.WriteSingle(Point.z);
        writer.WriteSingle(Normal.x);
        writer.WriteSingle(Normal.y);
        writer.WriteSingle(Normal.z);
        writer.WriteInt32(Seed);
        writer.WriteInt64(StruckPlayerId);
    }

    public void Deserialize(RocketBinaryReader reader)
    {
        Point = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        Normal = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        Seed = reader.ReadInt32();
        StruckPlayerId = reader.ReadInt64();
    }

    public void Process(long clientId) => TideLightningNetwork.Receive(this, clientId);
}
