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

internal sealed class TideStructureImpactNetwork : IDisposable
{
    private const int MaximumPendingContacts = 8;
    private static readonly long ContactLifetime = 3 * Stopwatch.Frequency;
    private static readonly FieldInfo HostConnectionId = typeof(NetworkManager).GetField("_hostId",
        BindingFlags.NonPublic | BindingFlags.Static);
    private static volatile TideStructureImpactNetwork active;
    private static bool registered;

    private readonly Action<Human, Vector3, float, long> onLocalContact;
    private readonly Queue<(TideStructureImpactMessage Message, long Sender, long ReceivedAt)> incoming = new();
    private bool accepting;
    private long lastPlayerId;
    private long lastPass;

    internal TideStructureImpactNetwork(Action<Human, Vector3, float, long> onLocalContact)
    {
        this.onLocalContact = onLocalContact ?? throw new ArgumentNullException(nameof(onLocalContact));
        if (HostConnectionId?.FieldType != typeof(long))
            throw new MissingFieldException(typeof(NetworkManager).FullName, "_hostId");
        if (!registered)
        {
            // This effect does not affect session compatibility for players without the mod.
            var mod = new LaunchPadBooster.Mod(TidePlugin.ModId + ".structureimpact", "1");
            mod.Networking.RegisterMessage<TideStructureImpactMessage>();
            registered = true;
        }
        active = this;
    }

    internal void Send(Human target, Vector3 contact, float pressurePsi, long pass)
    {
        if (!GameManager.RunSimulation || NetworkManager.NetworkRole != NetworkRole.Server || !IsMillerSession() ||
            !target || target.HasAuthority || target.ReferenceId <= 0 || !ValidContact(contact, pressurePsi) ||
            !WaveImpact.IsNearStructureImpact(target.CenterPosition, contact))
            return;

        ulong owner = target.OwnerClientId;
        if (owner == 0)
            return;

        foreach (Client client in NetworkBase.Clients)
        {
            if (client == null || client.IsHost || client.state != ClientState.Ready || client.ClientId != owner)
                continue;

            new TideStructureImpactMessage
            {
                PlayerId = target.ReferenceId, Pass = pass, Contact = contact, PressurePsi = pressurePsi
            }.SendToClient(client);
            return;
        }
    }

    internal static void Receive(TideStructureImpactMessage message, long sender)
    {
        TideStructureImpactNetwork relay = active;
        if (relay == null || !FromHost(sender) || message.PlayerId <= 0 ||
            !ValidContact(message.Contact, message.PressurePsi))
            return;

        lock (relay.incoming)
        {
            if (relay.accepting && relay.incoming.Count < MaximumPendingContacts)
                relay.incoming.Enqueue((message, sender, Stopwatch.GetTimestamp()));
        }
    }

    internal void Drain()
    {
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
            TideStructureImpactMessage hit;
            lock (incoming)
            {
                if (incoming.Count == 0)
                    return;

                var entry = incoming.Peek();
                hit = entry.Message;
                if (!FromHost(entry.Sender) || Stopwatch.GetTimestamp() - entry.ReceivedAt >= ContactLifetime ||
                    (player && player.ReferenceId != hit.PlayerId) ||
                    (lastPlayerId == hit.PlayerId && hit.Pass <= lastPass))
                {
                    incoming.Dequeue();
                    continue;
                }

                // Local ownership may settle after the connection becomes ready.
                if (!player || !player.HasAuthority || !player.IsLocalPlayer)
                    return;

                incoming.Dequeue();
            }

            if (player.IsDead || player.IsBeingDestroyed ||
                !WaveImpact.IsNearStructureImpact(player.CenterPosition, hit.Contact))
                continue;

            lastPlayerId = hit.PlayerId;
            lastPass = hit.Pass;
            onLocalContact(player, hit.Contact, hit.PressurePsi, hit.Pass);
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

    private static bool ValidContact(Vector3 position, float pressure) =>
        float.IsFinite(position.x) && float.IsFinite(position.y) && float.IsFinite(position.z) &&
        pressure > 0f && pressure <= TideSchedule.MaximumPressurePsi;
}

public sealed class TideStructureImpactMessage : INetworkMessage
{
    internal long PlayerId;
    internal long Pass;
    internal Vector3 Contact;
    internal float PressurePsi;

    public void Serialize(RocketBinaryWriter writer)
    {
        writer.WriteInt64(PlayerId);
        writer.WriteInt64(Pass);
        writer.WriteSingle(Contact.x);
        writer.WriteSingle(Contact.y);
        writer.WriteSingle(Contact.z);
        writer.WriteSingle(PressurePsi);
    }

    public void Deserialize(RocketBinaryReader reader)
    {
        PlayerId = reader.ReadInt64();
        Pass = reader.ReadInt64();
        Contact = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        PressurePsi = reader.ReadSingle();
    }

    public void Process(long clientId) => TideStructureImpactNetwork.Receive(this, clientId);
}
