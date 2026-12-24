using System;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using BepInEx.Configuration;
using LaunchPadBooster.Networking;
using UnityEngine;

namespace MillersTide;

internal sealed class TideSeasonSettings : IDisposable
{
    private static readonly FieldInfo HostId = typeof(NetworkManager).GetField("_hostId",
        BindingFlags.NonPublic | BindingFlags.Static);
    private static volatile TideSeasonSettings active;
    private static bool registered;
    private readonly ConfigEntry<bool> server;
    private readonly bool? forced;
    private HashSet<Client> ready = new(), seen = new();
    private volatile TideSeasonMessage sample;
    private float nextPoll, nextRefresh;
    private bool lastSent, warned;

    internal TideSeasonSettings(ConfigFile config) : this(config, Environment.GetCommandLineArgs()) { }

    internal TideSeasonSettings(ConfigFile config, string[] arguments)
    {
        if (Application.isBatchMode || GameManager.IsBatchMode)
            server = config.Bind("Server", "Seasons", true,
                "Allow seasons on this dedicated server. False disables seasons without changing saved world choices.");
        foreach (string arg in arguments)
        {
            if (string.Equals(arg, "-MillerTideNoSeasons", StringComparison.OrdinalIgnoreCase)) forced = false;
            if (string.Equals(arg, "-MillerTideSeasons", StringComparison.OrdinalIgnoreCase)) forced = true;
        }
        if (HostId?.FieldType != typeof(long))
            throw new MissingFieldException(typeof(NetworkManager).FullName, "_hostId");
        if (!registered)
        {
            var mod = new LaunchPadBooster.Mod(TidePlugin.ModId + ".seasons", "1");
            mod.Networking.RegisterMessage<TideSeasonMessage>();
            registered = true;
        }
        active = this;
    }

    internal bool Enabled
    {
        get
        {
            if (!TidePlugin.IsWorldSession()) return false;
            if (GameManager.RunSimulation)
                return forced ?? ((server?.Value ?? true) && TidePersistence.SeasonsEnabled);
            var reading = sample;
            return reading != null && reading.Enabled && reading.Seed == WorldManager.Seed && FromHost(reading.Sender);
        }
    }

    private static bool FromHost(long sender) => sender != -1 && NetworkManager.IsClient &&
        !GameManager.RunSimulation && HostId.GetValue(null) is long host && sender == host;

    internal static void Receive(TideSeasonMessage message, long sender)
    {
        var target = active;
        if (target == null || !FromHost(sender) || !TidePlugin.IsWorldSession() || message.Seed != WorldManager.Seed)
            return;
        message.Sender = sender;
        target.sample = message;
    }

    internal void Tick()
    {
        if (!GameManager.RunSimulation || !NetworkManager.IsServer || !TidePlugin.IsWorldSession()) return;
        float now = Time.unscaledTime;
        if (now < nextPoll) return;
        nextPoll = now + 0.5f;
        bool enabled = Enabled;
        // Send as soon as each client is ready. Repeat occasionally in case
        // the client was still loading when the first packet arrived.
        bool refresh = now >= nextRefresh || enabled != lastSent;
        if (refresh) nextRefresh = now + 5f;
        lastSent = enabled;
        seen.Clear();
        foreach (Client client in NetworkBase.Clients)
        {
            if (client == null || client.IsHost || client.state != ClientState.Ready) continue;
            try
            {
                if (refresh || !ready.Contains(client))
                    new TideSeasonMessage { Enabled = enabled, Seed = WorldManager.Seed }.SendToClient(client);
                seen.Add(client);
            }
            catch (Exception error)
            {
                if (!warned) Debug.LogWarning($"Miller's Tide could not send the seasons setting. {error.Message}");
                warned = true;
            }
        }
        (ready, seen) = (seen, ready);
    }

    internal void ResetSession()
    {
        sample = null;
        ready.Clear();
        seen.Clear();
        nextPoll = nextRefresh = 0f;
        warned = false;
    }

    public void Dispose()
    {
        if (active == this) active = null;
        ResetSession();
    }
}

public sealed class TideSeasonMessage : INetworkMessage
{
    internal int Seed;
    internal bool Enabled;
    internal long Sender;
    public void Serialize(RocketBinaryWriter writer) { writer.WriteInt32(Seed); writer.WriteBoolean(Enabled); }
    public void Deserialize(RocketBinaryReader reader) { Seed = reader.ReadInt32(); Enabled = reader.ReadBoolean(); }
    public void Process(long clientId) => TideSeasonSettings.Receive(this, clientId);
}
