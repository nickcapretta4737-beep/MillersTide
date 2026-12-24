using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using LaunchPadBooster.Networking;
using Weather;

namespace MillersTide;

internal sealed class TideWeatherFilterNetwork : IDisposable
{
    private const float CorrectionInterval = 5f;
    private static readonly FieldInfo HostConnectionId = typeof(NetworkManager).GetField("_hostId",
        BindingFlags.NonPublic | BindingFlags.Static);
    private static volatile TideWeatherFilterNetwork active;
    private static bool registered;

    private readonly object sync = new();
    private Dictionary<long, int> outgoing = new();
    private Dictionary<long, int> changes = new();
    private readonly Dictionary<long, (int Hash, float Remaining, long Sender)> incoming = new();
    private readonly Dictionary<long, int> snapshot = new();
    private Dictionary<long, Client> ready = new();
    private Dictionary<long, Client> seen = new();
    private long nextPoll;
    private int lastEvent;
    private bool lastActive;
    private float nextCorrection;
    private bool warned;
    private bool retrySnapshot;
    private volatile Forecast forecast;

    private sealed class Forecast
    {
        internal readonly int Hash;
        internal readonly float Start;
        internal Forecast(int hash, float start) => (Hash, Start) = (hash, start);
    }

    internal TideWeatherFilterNetwork()
    {
        if (HostConnectionId?.FieldType != typeof(long))
            throw new MissingFieldException(typeof(NetworkManager).FullName, "_hostId");
        if (!registered)
        {
            var mod = new LaunchPadBooster.Mod(TidePlugin.ModId + ".weatherfilters", "1");
            mod.Networking.RegisterMessage<TideWeatherFilterMessage>();
            registered = true;
        }
        active = this;
    }

    // IC writes can come from a simulation thread. Only the main thread sends packets.
    internal static void NotifyChange(long stationId, int hash)
    {
        var relay = active;
        if (relay == null || stationId <= 0 || !NetworkManager.IsServer) return;
        lock (relay.sync)
            relay.outgoing[stationId] = hash;
    }

    internal static double EventSeconds(int hash)
    {
        var clock = active?.forecast;
        return clock != null && hash == clock.Hash ? (double)clock.Start - GameManager.GameTime : 0d;
    }

    private static bool FromHost(long sender) => sender != -1 && NetworkManager.IsClient &&
        HostConnectionId.GetValue(null) is long host && sender == host;

    internal static void Receive(TideWeatherFilterMessage message, long sender)
    {
        var relay = active;
        if (relay == null || !FromHost(sender) || message.StationId < 0 ||
            !float.IsFinite(message.Remaining) || (message.StationId != 0 && message.Remaining != 0f)) return;
        lock (relay.sync)
            relay.incoming[message.StationId] = (message.Hash, message.Remaining, sender);
    }

    internal void Tick()
    {
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId ||
            GameManager.GameState is not (GameState.Running or GameState.Paused)) return;
        if (NetworkManager.IsClient)
        {
            lock (sync)
            {
                if (incoming.Count == 0) return;
                foreach (var pair in incoming)
                {
                    var update = pair.Value;
                    if (!FromHost(update.Sender) || !TideWeatherFilters.IsSupported(update.Hash)) continue;
                    if (pair.Key == 0)
                        forecast = update.Hash == 0 ? null : new Forecast(update.Hash, GameManager.GameTime + update.Remaining);
                    else
                        TideWeatherFilters.ApplyRemote(pair.Key, update.Hash);
                }
                incoming.Clear();
            }
            return;
        }

        if (!NetworkManager.IsServer) return;
        long now = Stopwatch.GetTimestamp();
        if (now < nextPoll) return;
        nextPoll = now + Stopwatch.Frequency / 4;
        lock (sync)
            (changes, outgoing) = (outgoing, changes);

        // Vanilla replicates the event but omits its start time. The shared
        // clock stays signed through activation, including for late joiners.
        int eventHash = WeatherManager.CurrentWeatherEvent?.IdHash ?? 0;
        float remaining = eventHash == 0 ? 0f : WeatherManager.GetSecondsWhenNextWeatherEventIsActive();
        if (!TideWeatherFilters.IsSupported(eventHash) || !float.IsFinite(remaining))
        {
            eventHash = 0;
            remaining = 0f;
        }
        bool running = eventHash != 0 && WeatherManager.IsWeatherEventRunning;
        bool refresh = eventHash != lastEvent || running != lastActive ||
            (eventHash != 0 && GameManager.GameTime >= nextCorrection);
        if (refresh)
        {
            lastEvent = eventHash;
            lastActive = running;
            nextCorrection = GameManager.GameTime + CorrectionInterval;
        }

        // Failed sends may have included the removal of a filter. Replay zeroes
        // on the next snapshot so a still-connected client cannot retain stale data.
        bool includeResets = retrySnapshot;
        retrySnapshot = false;
        bool captured = false;
        seen.Clear();
        foreach (Client client in NetworkBase.Clients)
        {
            if (client == null || client.IsHost || client.state != ClientState.Ready) continue;
            bool joining = !ready.TryGetValue(client.connectionId, out Client previous) || !ReferenceEquals(client, previous);
            if (joining && !captured)
            {
                snapshot.Clear();
                foreach (WeatherStation station in WeatherStation.AllWeatherStations)
                {
                    if (!station || station.IsCursor || station.IsBeingDestroyed || station.ReferenceId <= 0 ||
                        TideWaveSignal.IsDedicated(station)) continue;
                    int hash = TideWeatherFilters.Read(station);
                    if (hash != 0 || includeResets) snapshot[station.ReferenceId] = hash;
                }
                captured = true;
            }
            try
            {
                foreach (var entry in joining ? snapshot : changes)
                    if (TideWeatherFilters.IsSupported(entry.Value))
                        new TideWeatherFilterMessage { StationId = entry.Key, Hash = entry.Value }.SendToClient(client);
                if (refresh || (joining && (eventHash != 0 || includeResets)))
                    new TideWeatherFilterMessage { Hash = eventHash, Remaining = remaining }.SendToClient(client);
                seen[client.connectionId] = client;
            }
            catch (Exception error)
            {
                // A disconnect during a send must not break the rest of the world update.
                // Only successful connections enter 'seen', so a live client gets a retry.
                if (!warned) UnityEngine.Debug.LogWarning($"Miller's Tide could not sync a Weather Station. {error}");
                warned = true;
                retrySnapshot = true;
            }
        }
        (ready, seen) = (seen, ready);
        changes.Clear();
    }

    internal void ResetSession()
    {
        lock (sync)
        {
            outgoing.Clear();
            incoming.Clear();
        }
        forecast = null;
        changes.Clear();
        snapshot.Clear();
        ready.Clear();
        seen.Clear();
        nextPoll = 0;
        lastEvent = 0;
        lastActive = false;
        nextCorrection = 0f;
        warned = false;
        retrySnapshot = false;
    }

    public void Dispose()
    {
        if (active == this) active = null;
        ResetSession();
    }
}

public sealed class TideWeatherFilterMessage : INetworkMessage
{
    // Positive IDs identify stations. Zero carries the shared native weather clock.
    internal long StationId;
    internal int Hash;
    internal float Remaining;

    public void Serialize(RocketBinaryWriter writer)
    {
        writer.WriteInt64(StationId);
        writer.WriteInt32(Hash);
        if (StationId == 0) writer.WriteSingle(Remaining);
    }

    public void Deserialize(RocketBinaryReader reader)
    {
        StationId = reader.ReadInt64();
        Hash = reader.ReadInt32();
        Remaining = StationId == 0 ? reader.ReadSingle() : 0f;
    }

    public void Process(long clientId) => TideWeatherFilterNetwork.Receive(this, clientId);
}
