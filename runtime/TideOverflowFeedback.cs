using System;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using LaunchPadBooster.Networking;
using UnityEngine;

namespace MillersTide;

// Only a successful world transfer can lift a cap. The simulation worker
// publishes IDs, never Unity objects. A missed refresh closes the cap locally.
internal sealed class TideOverflowFeedback : IDisposable
{
    private static readonly FieldInfo HostId = typeof(NetworkManager).GetField("_hostId",
        BindingFlags.NonPublic | BindingFlags.Static);
    private static volatile TideOverflowFeedback active;
    private static bool registered;
    private readonly object gate = new();
    private const byte Liquid = 1, Gas = 2;
    private Dictionary<long, byte> pending = new(), batch = new();
    private readonly Dictionary<long, (FloorDrain Drain, float Until, byte Phases)> open = new();
    private readonly List<long> closing = new();
    private readonly TideFeedbackRecipients recipients = new();
    private float nextPoll;
    private bool accepting, warned;

    internal TideOverflowFeedback()
    {
        if (!registered && HostId?.FieldType == typeof(long))
        {
            var mod = new LaunchPadBooster.Mod(TidePlugin.ModId + ".overflow", "1");
            mod.Networking.RegisterMessage<TideOverflowMessage>();
            registered = true;
        }
        active = this;
    }

    internal static void Report(FloorDrain drain, bool liquid, bool gas) =>
        active?.Queue(drain.ReferenceId, (byte)((liquid ? Liquid : 0) | (gas ? Gas : 0)));

    internal static void Receive(long id, byte phases, long sender)
    {
        if (sender != -1 && NetworkManager.NetworkRole == NetworkRole.Client && !GameManager.RunSimulation &&
            HostId?.GetValue(null) is long host && sender == host)
            active?.Queue(id, phases);
    }

    private void Queue(long id, byte phases)
    {
        if (id <= 0 || phases == 0 || phases > (Gas | Liquid)) return;
        lock (gate)
        {
            if (!accepting) return;
            if (pending.TryGetValue(id, out byte current) || pending.Count < 1024)
                pending[id] = (byte)(current | phases);
        }
    }

    internal void Tick()
    {
        float now = Time.time;
        if (now < nextPoll) return;
        nextPoll = now + .1f;
        lock (gate)
        {
            accepting = true;
            if (pending.Count == 0 && open.Count == 0) return;
            (batch, pending) = (pending, batch);
        }

        bool serve = registered && GameManager.RunSimulation && NetworkManager.NetworkRole == NetworkRole.Server;
        bool render = !Application.isBatchMode && !GameManager.IsBatchMode;
        if (serve && batch.Count != 0) recipients.Capture();
        else recipients.Clear();
        if (!render && recipients.Count == 0)
        {
            batch.Clear();
            return;
        }
        float until = now + Mathf.Clamp(GameManager.GameTickSpeedSeconds * 1.6f, .6f, 2f);
        foreach (var item in batch)
        {
            long id = item.Key;
            byte phases = item.Value;
            if (!Thing.TryFind(id, out Thing thing) || thing is not FloorDrain drain || !drain ||
                drain.IsBeingDestroyed || !TideOverflowBuildable.IsEmitter(drain)) continue;
            if (render)
            {
                if (!open.TryGetValue(id, out var previous) || previous.Drain != drain || previous.Phases != phases)
                    SetCap(drain, phases);
                open[id] = (drain, until, phases);
            }
            if (recipients.Count == 0) continue;
            Vector3 position = drain.Position;
            for (int i = 0; i < recipients.Count; ++i)
            {
                Client client = recipients.Nearby(i, position);
                if (client == null) continue;
                try { new TideOverflowMessage { Id = id, Phases = phases }.SendToClient(client); }
                catch (Exception error) { Warn(error); }
            }
        }
        recipients.Clear();
        batch.Clear();
        foreach (var item in open)
        {
            var (drain, end, _) = item.Value;
            if (drain && !drain.IsBeingDestroyed && now < end) continue;
            if (drain && !drain.IsBeingDestroyed) SetCap(drain, 0);
            closing.Add(item.Key);
        }
        foreach (long id in closing) open.Remove(id);
        closing.Clear();
    }

    private void SetCap(FloorDrain drain, byte phases)
    {
        try { TideOverflowVisuals.SetFlow(drain.transform, (phases & Liquid) != 0, (phases & Gas) != 0); }
        catch (Exception error) { Warn(error); }
    }

    private void Warn(Exception error)
    {
        if (!warned) Debug.LogWarning($"Miller's Tide skipped overflow animation. {error.Message}");
        warned = true;
    }

    internal void ResetSession()
    {
        lock (gate)
        {
            accepting = false;
            pending.Clear();
        }
        foreach (var item in open.Values)
            if (item.Drain && !item.Drain.IsBeingDestroyed) SetCap(item.Drain, 0);
        batch.Clear();
        open.Clear();
        recipients.Clear();
        closing.Clear();
        nextPoll = 0;
        warned = false;
    }

    public void Dispose()
    {
        if (active == this) active = null;
        ResetSession();
    }
}

public sealed class TideOverflowMessage : INetworkMessage
{
    internal long Id;
    internal byte Phases;
    public void Serialize(RocketBinaryWriter writer)
    {
        writer.WriteInt64(Id);
        writer.WriteByte(Phases);
    }
    public void Deserialize(RocketBinaryReader reader)
    {
        Id = reader.ReadInt64();
        Phases = reader.ReadByte();
    }
    public void Process(long clientId) => TideOverflowFeedback.Receive(Id, Phases, clientId);
}
