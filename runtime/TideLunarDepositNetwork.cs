using System;
using System.IO;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.Networking;
using LaunchPadBooster.Networking;
using UnityEngine;

namespace MillersTide;

internal sealed partial class TideLunarDeposits
{
    private static readonly FieldInfo HostId = typeof(NetworkManager).GetField("_hostId",
        BindingFlags.NonPublic | BindingFlags.Static);
    private static volatile TideLunarDeposits active;
    private static bool registered;
    private TideDepositMessage pending;
    private readonly object sync = new();
    private long sequence;
    private float nextSend;
    private int finalUpdates;

    internal TideLunarDeposits()
    {
        if (HostId?.FieldType != typeof(long))
            throw new MissingFieldException(typeof(NetworkManager).FullName, "_hostId");
        if (!registered)
        {
            var mod = new LaunchPadBooster.Mod(TidePlugin.ModId + ".impactOre", "1");
            mod.Networking.RegisterMessage<TideDepositMessage>();
            registered = true;
        }
        active = this;
    }

    // One bounded snapshot for the archive and the wire. Store actual contact
    // heights rather than guessing the shape of an edited slope on each client.
    internal string Capture() => ready && shower > 0 ? Snapshot(false) : null;

    private string Snapshot(bool includeEmpty)
    {
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        writer.Write(seed);
        writer.Write(shower);
        for (int i = 0; i < Count; ++i)
        {
            var d = slots[i];
            if (d == null) continue;
            int mask = d.Mask;
            if (mask == 0) continue;
            writer.Write((byte)i);
            writer.Write((byte)mask);
            writer.Write((short)d.Positions[0].x);
            writer.Write((short)d.Positions[0].z);
            foreach (var p in d.Positions) writer.Write((short)p.y);
        }
        if (!includeEmpty && bytes.Length == 12) return null;
        return Convert.ToBase64String(bytes.ToArray());
    }

    private void Apply(string snapshot, double elapsed, double day)
    {
        if (string.IsNullOrEmpty(snapshot) || snapshot.Length > 1024) return;
        byte[] raw;
        try { raw = Convert.FromBase64String(snapshot); }
        catch (FormatException) { return; }
        const int header = 12, entry = 6 + Nodes * 2;
        if (raw.Length < header || raw.Length > header + Count * entry || (raw.Length - header) % entry != 0) return;
        using var bytes = new MemoryStream(raw);
        using var reader = new BinaryReader(bytes);
        if (reader.ReadInt32() != seed) return;
        long number = reader.ReadInt64();
        if (number < 1 || number < shower || number > (long)(elapsed / day / 8d) + 1) return;
        double since = elapsed - TideLunarImpacts.Day(seed, number) * day;
        if (since < -30 || since > day * Lifetime + Count * TideLunarImpacts.Spacing + 30) return;
        var incoming = new Deposit[Count];
        var masks = new int[Count];
        while (bytes.Position < bytes.Length)
        {
            int i = reader.ReadByte(), mask = reader.ReadByte();
            if (i >= Count || incoming[i] != null || mask == 0 || mask >= 1 << Nodes ||
                since < i * TideLunarImpacts.Spacing - 30) return;
            var d = incoming[i] = new Deposit();
            masks[i] = mask;
            int x = reader.ReadInt16(), z = reader.ReadInt16();
            for (int j = 0; j < Nodes; ++j)
            {
                var p = d.Positions[j] = new Vector3Int(x + X[j], reader.ReadInt16(), z + Z[j]);
                if (!TideLunarSite.Contains(p) || Math.Abs(p.y - d.Positions[0].y) > 5) return;
            }
        }
        if (number != shower) ClearSlots(number);
        for (int i = 0; i < Count; ++i)
        {
            int mask = masks[i] & AgeMask(i, elapsed, day);
            if (slots[i] is Deposit previous)
            {
                if (!previous.Retain(mask)) slots[i] = null;
            }
            else if (mask != 0 && incoming[i].Attach(mask)) slots[i] = incoming[i];
        }
    }

    internal static void Receive(TideDepositMessage message, long sender)
    {
        var target = active;
        if (target == null || GameManager.RunSimulation || !NetworkManager.IsClient || sender == -1 ||
            HostId.GetValue(null) is not long host || sender != host ||
            message.Data is not { Length: > 0 and <= 1024 }) return;
        lock (target.sync)
            if (message.Sequence > (target.pending?.Sequence ?? target.sequence))
                target.pending = message;
    }

    private void Consume(double elapsed, double day)
    {
        TideDepositMessage update;
        lock (sync)
        {
            update = pending;
            pending = null;
            if (update != null) sequence = update.Sequence;
        }
        if (update != null) Apply(update.Data, elapsed, day);
        // Retire any stale visual left by a missed final packet.
        if (shower > 0 && elapsed > (TideLunarImpacts.Day(seed, shower) + Lifetime) * day +
            Count * TideLunarImpacts.Spacing)
            ClearSlots(0);
    }

    private void Publish(bool any)
    {
        bool sendNow = changed;
        changed = false;
        if (!NetworkManager.IsServer) return;
        if (any) finalUpdates = 3;
        if (!any && finalUpdates <= 0 || !sendNow && Time.unscaledTime < nextSend) return;
        nextSend = Time.unscaledTime + 3f;
        if (!any) finalUpdates--;
        long revision = ++sequence;
        string data = null;
        foreach (var client in NetworkBase.Clients)
        {
            if (client == null || client.IsHost || client.state != ClientState.Ready) continue;
            try
            {
                data ??= Snapshot(true);
                new TideDepositMessage { Data = data, Sequence = revision }.SendToClient(client);
            }
            catch (Exception e) { Warn(e); }
        }
    }

    private void ResetNetwork()
    {
        lock (sync) { pending = null; sequence = 0; }
        nextSend = 0;
        finalUpdates = 0;
    }
}

public sealed class TideDepositMessage : INetworkMessage
{
    internal long Sequence;
    internal string Data;
    public void Serialize(RocketBinaryWriter writer)
    {
        writer.WriteInt64(Sequence);
        writer.WriteString(Data);
    }
    public void Deserialize(RocketBinaryReader reader)
    {
        Sequence = reader.ReadInt64();
        Data = reader.ReadString();
    }
    public void Process(long clientId) => TideLunarDeposits.Receive(this, clientId);
}
