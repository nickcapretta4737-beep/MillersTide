using System;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Entities;
using LaunchPadBooster.Networking;
using UnityEngine;

namespace MillersTide;

// Only the host decides immunity. These samples are for the local display only.
internal sealed class TideArrivalNetwork : IDisposable
{
    private static readonly FieldInfo HostId = typeof(NetworkManager).GetField("_hostId",
        BindingFlags.NonPublic | BindingFlags.Static);
    private static volatile TideArrivalNetwork active;
    private static bool registered;
    private readonly HashSet<long> notified = new();
    private volatile TideArrivalMessage sample;
    private float nextSend;
    private bool warned;

    internal TideArrivalNetwork()
    {
        if (HostId?.FieldType != typeof(long))
            throw new MissingFieldException(typeof(NetworkManager).FullName, "_hostId");
        if (!registered)
        {
            var mod = new LaunchPadBooster.Mod(TidePlugin.ModId + ".arrivalclock", "1");
            mod.Networking.RegisterMessage<TideArrivalMessage>();
            registered = true;
        }
        active = this;
    }

    // Character creation precedes ClientState.Ready. Recheck once per second so
    // late joins, respawns and reconnects also receive their existing deadline.
    internal void Tick()
    {
        if (!GameManager.RunSimulation || !NetworkManager.IsServer ||
            WorldSetting.Current?.Id != TidePlugin.WorldId || Time.unscaledTime < nextSend)
            return;
        nextSend = Time.unscaledTime + 1f;
        var sky = OrbitalSimulation.System;
        if (sky?.PlayerBody == null)
            return;
        foreach (Human player in Human.AllHumans)
        {
            if (!player || player.IsDead || player.IsBeingDestroyed || player.HasAuthority ||
                player.OwnerClientId == 0 || player.ReferenceId <= 0)
                continue;
            long id = player.ReferenceId;
            double hours = TideArrivalProtection.RemainingHours(player.OwnerClientId, id);
            if (hours == 0d && !notified.Remove(id))
                continue;
            foreach (Client client in NetworkBase.Clients)
            {
                if (client == null || client.IsHost || client.state != ClientState.Ready ||
                    client.ClientId != player.OwnerClientId)
                    continue;
                try
                {
                    new TideArrivalMessage
                    {
                        PlayerId = id, Hours = hours, Phase = sky.SimulationTimeSeconds,
                        DayAngle = OrbitalSimulation.CalculateTimeScale(sky) * sky.DayLengthSeconds
                    }.SendToClient(client);
                    if (hours > 0d) notified.Add(id);
                }
                catch (Exception error)
                {
                    if (!warned) Debug.LogWarning($"Miller's Tide could not send a wave immunity timer. {error.Message}");
                    warned = true;
                }
                break;
            }
        }
    }

    internal static void Receive(TideArrivalMessage message, long sender)
    {
        var relay = active;
        if (relay == null || !NetworkManager.IsClient || GameManager.RunSimulation ||
            sender == -1 || HostId.GetValue(null) is not long host || sender != host ||
            message.PlayerId <= 0 || !(message.Hours >= 0d && message.Hours <= TideArrivalProtection.Hours) ||
            !TideSchedule.IsFinite(message.Phase) || !TideSchedule.IsFinite(message.DayAngle) || message.DayAngle == 0d)
            return;
        relay.sample = message;
    }

    internal double LocalSeconds()
    {
        if (WorldSetting.Current?.Id != TidePlugin.WorldId)
            return 0d;
        Human player = Human.LocalHuman;
        var sky = OrbitalSimulation.System;
        if (!player || !player.HasAuthority || !player.IsLocalPlayer || player.IsDead || player.IsBeingDestroyed ||
            sky?.PlayerBody == null || sky.TimeScale == 0d)
            return 0d;

        double hours, day;
        if (GameManager.RunSimulation)
        {
            hours = TideArrivalProtection.RemainingHours(NetworkManager.LocalClientId, player.ReferenceId);
            if (hours <= 0d) return 0d;
            day = OrbitalSimulation.CalculateTimeScale(sky) * sky.DayLengthSeconds;
        }
        else
        {
            var reading = sample;
            if (!NetworkManager.IsClient || reading == null || reading.PlayerId != player.ReferenceId)
                return 0d;
            // The game's network clock supplies the live phase and speed. Use the
            // host's solar day angle even when the client's day setting differs.
            day = reading.DayAngle;
            double elapsed = (sky.SimulationTimeSeconds - reading.Phase) * 24d / day;
            hours = reading.Hours - Math.Max(0d, elapsed);
        }
        double seconds = hours * (day / sky.TimeScale) / 24d;
        return hours > 1e-9 && seconds > 0d && TideSchedule.IsFinite(seconds) ? seconds : 0d;
    }

    internal void ResetSession()
    {
        sample = null;
        notified.Clear();
        nextSend = 0f;
        warned = false;
    }

    public void Dispose()
    {
        if (active == this) active = null;
        ResetSession();
    }
}

public sealed class TideArrivalMessage : INetworkMessage
{
    internal long PlayerId;
    internal double Hours, Phase, DayAngle;

    public void Serialize(RocketBinaryWriter writer)
    {
        writer.WriteInt64(PlayerId);
        writer.WriteDouble(Hours);
        writer.WriteDouble(Phase);
        writer.WriteDouble(DayAngle);
    }

    public void Deserialize(RocketBinaryReader reader)
    {
        PlayerId = reader.ReadInt64();
        Hours = reader.ReadDouble();
        Phase = reader.ReadDouble();
        DayAngle = reader.ReadDouble();
    }

    public void Process(long clientId) => TideArrivalNetwork.Receive(this, clientId);
}
