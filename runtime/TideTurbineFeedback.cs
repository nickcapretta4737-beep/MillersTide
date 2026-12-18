using System;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;
using LaunchPadBooster.Networking;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace MillersTide;

internal sealed class TideTurbineFeedback : IDisposable
{
    private static readonly FieldInfo HostId = typeof(NetworkManager).GetField("_hostId",
        BindingFlags.NonPublic | BindingFlags.Static);
    private static volatile TideTurbineFeedback active;
    private static bool registered;
    private readonly Harmony patches = new(TidePlugin.ModId + ".tidalturbine.readout");
    private readonly Dictionary<long, (TideTurbineReading Reading, long At)> remote = new();
    private readonly List<long> expired = new();
    private Dictionary<long, TideTurbineReading> current = new(), previous = new();
    private long nextPoll, nextRefresh;
    private readonly TideTurbineAudio audio = new();
    private readonly TideTurbineImpellers impellers = new();
    private Vector3 soundPosition;
    private float flow;
    private bool warned;
    private TideTurbineReading lastReading;
    private string lastText;

    internal TideTurbineFeedback()
    {
        if (HostId?.FieldType != typeof(long))
            throw new MissingFieldException(typeof(NetworkManager).FullName, "_hostId");
        if (!registered)
        {
            var mod = new LaunchPadBooster.Mod(TidePlugin.ModId + ".turbinefeedback", "1");
            mod.Networking.RegisterMessage<TideTurbineMessage>();
            registered = true;
        }
        if (!Application.isBatchMode && !GameManager.IsBatchMode)
            patches.Patch(AccessTools.DeclaredMethod(typeof(Device), nameof(Device.GetPassiveTooltip), new[] { typeof(Collider) }),
                postfix: new HarmonyMethod(typeof(TideTurbineFeedback), nameof(ShowReading)));
        active = this;
    }

    private static void ShowReading(Device __instance, ref PassiveTooltip __result)
    {
        var relay = active;
        if (relay == null || __instance is not RadioscopicThermalGenerator ||
            __instance.PrefabName != TideTidalTurbineBuildable.StructureName || __instance.IsCursor ||
            !__instance.IsStructureCompleted || __instance.IsBroken || WorldManager.CurrentWorldId != TidePlugin.WorldId)
            return;
        if (!relay.current.TryGetValue(__instance.ReferenceId, out var reading) ||
            reading.State is TurbineState.Unconnected or TurbineState.Cable)
        {
            var local = InspectPorts(__instance);
            // A cable sharing the cell can still face away from the turbine.
            if (reading.State == TurbineState.Waiting || local.State == TurbineState.CableFacing)
                reading = local;
        }
        if (relay.lastText == null || relay.lastReading != reading)
        {
            relay.lastText = reading.Describe();
            relay.lastReading = reading;
        }
        if (string.IsNullOrEmpty(__result.Title)) __result.Title = __instance.DisplayName;
        // Retain native connection and maintenance hints on the individual ports.
        if (string.IsNullOrEmpty(__result.State)) __result.State = relay.lastText;
        else __result.Extended = string.IsNullOrEmpty(__result.Extended)
            ? relay.lastText : __result.Extended + "\n" + relay.lastText;
    }

    // A new client can see the fittings before the first host sample arrives. Read
    // the native mating ends only. Never infer flow or watts from client pipe contents.
    private static TideTurbineReading InspectPorts(Device turbine)
    {
        var ports = turbine.OpenEnds;
        if (ports == null || ports.Count <= TideTidalTurbineBuildable.Outlet)
            return new(TurbineState.Unconnected);
        var output = ports[TideTidalTurbineBuildable.Output];
        var inlet = ports[TideTidalTurbineBuildable.Inlet]?.GetINetworkedPipe(true);
        var outlet = ports[TideTidalTurbineBuildable.Outlet]?.GetINetworkedPipe(true);
        if (!output?.GetCable(true))
        {
            if (output?.GetCable(false)) return new(TurbineState.CableFacing);
            return new(inlet == null && outlet == null ? TurbineState.Unconnected : TurbineState.Cable);
        }
        if (inlet == null) return new(TurbineState.Inlet);
        if (outlet == null) return new(TurbineState.Outlet);
        if (inlet.PipeNetwork != null && inlet.PipeNetwork == outlet.PipeNetwork) return new(TurbineState.Loop);
        return new(TurbineState.Waiting);
    }

    internal static void Receive(long id, TideTurbineReading reading, long sender)
    {
        var relay = active;
        if (relay == null || id <= 0 || !reading.Valid || !NetworkManager.IsClient ||
            sender == -1 || HostId.GetValue(null) is not long host || host != sender) return;
        lock (relay.remote)
            relay.remote[id] = (reading, Stopwatch.GetTimestamp());
    }

    private void GetRemoteReadings(long now)
    {
        current.Clear();
        lock (remote)
        {
            foreach (var pair in remote)
                if (now - pair.Value.At < 5 * Stopwatch.Frequency)
                    current[pair.Key] = pair.Value.Reading;
                else
                    expired.Add(pair.Key);
            foreach (long id in expired) remote.Remove(id);
            expired.Clear();
        }
    }

    internal void Tick(Camera camera, bool running)
    {
        if (!running)
        {
            impellers.Clear();
            audio.Stop();
            nextPoll = nextRefresh = 0;
            return;
        }
        long now = Stopwatch.GetTimestamp();
        if (now >= nextPoll)
        {
            nextPoll = now + Stopwatch.Frequency / 4;
            (previous, current) = (current, previous);
            if (NetworkManager.IsClient) GetRemoteReadings(now);
            else TideTidalTurbinePower.CopyReadings(current);

            // Refresh stationary readings for late joins and approaching players.
            bool refresh = now >= nextRefresh;
            if (refresh) nextRefresh = now + 2 * Stopwatch.Frequency;
            float nearest = TideTurbineAudio.AudibleRange * TideTurbineAudio.AudibleRange;
            flow = 0f;
            impellers.Clear();
            foreach (var pair in current)
            {
                bool send = NetworkManager.IsServer &&
                    (refresh || !previous.TryGetValue(pair.Key, out var prior) || prior != pair.Value);
                bool flowing = camera && pair.Value.Flow > 0;
                bool checkCable = refresh && !NetworkManager.IsClient &&
                    pair.Value.State is TurbineState.Cable or TurbineState.GridPending or TurbineState.Unconnected;
                if ((!send && !flowing && !checkCable) || !Thing.TryFind(pair.Key, out Thing thing) ||
                    !thing || thing.IsBeingDestroyed || thing.PrefabName != TideTidalTurbineBuildable.StructureName)
                    continue;
                if (checkCable && thing is RadioscopicThermalGenerator unit) RefreshCable(unit);
                Vector3 position = thing.CenterPosition;
                if (send) SendNearby(pair.Key, pair.Value, position);
                if (!flowing) continue;
                float distance = (position - camera.transform.position).sqrMagnitude;
                if (distance <= 24f * 24f) impellers.Track(thing, pair.Value.Flow);
                if (distance >= nearest) continue;
                nearest = distance;
                soundPosition = position;
                flow = pair.Value.Flow;
            }
        }
        if (camera) impellers.Animate();
        if (camera && flow > 0) audio.Tick(soundPosition, flow / (float)TideTidalHydraulics.LitresPerSecond);
        else audio.Stop();
    }

    // Native cable additions can arrive after device initialization. Recheck the
    // actual facing connection on the main thread, never on the atmosphere worker.
    private static void RefreshCable(Device turbine)
    {
        if (!turbine.IsStructureCompleted || turbine.IsBroken || turbine.IsCursor ||
            turbine.OpenEnds == null || turbine.OpenEnds.Count <= TideTidalTurbineBuildable.Output) return;
        var cable = turbine.OpenEnds[TideTidalTurbineBuildable.Output]?.GetCable(true);
        if (!cable || cable.IsBeingDestroyed || cable.CableNetwork is not { BeingDestroyed: false } network) return;
        turbine.InitializeDataConnection();
        if (turbine.PowerCable == cable && network.GetDeviceRegistration(turbine)?.Contains(cable) != true)
            network.AddDevice(cable, turbine);
    }

    private void SendNearby(long id, TideTurbineReading reading, Vector3 position)
    {
        foreach (Client client in NetworkBase.Clients)
        {
            if (client == null || client.IsHost || client.state != ClientState.Ready) continue;
            if (!PlayerNearby(client, position)) continue;
            try
            {
                new TideTurbineMessage { TurbineId = id, Reading = reading }.SendToClient(client);
            }
            catch (Exception error)
            {
                if (!warned) Debug.LogWarning($"Miller's Tide could not send a turbine reading. {error.Message}");
                warned = true;
            }
        }
    }

    internal static bool PlayerNearby(Client client, Vector3 position)
    {
        var human = client.RegisteredHuman;
        if (human && !human.IsBeingDestroyed && (position - human.CenterPosition).sqrMagnitude <= 24f * 24f)
            return true;
        // Dedicated servers can retain an old character reference across a respawn.
        // Resolve its live owner as the other nearby world effects do.
        if (client.ClientId == 0) return false;
        foreach (var player in Human.AllHumans)
            if (player && player.OwnerClientId == client.ClientId && !player.IsBeingDestroyed &&
                player.OrganBrain?.IsOnline == true && (position - player.CenterPosition).sqrMagnitude <= 24f * 24f)
                return true;
        return false;
    }

    internal void ResetSession()
    {
        impellers.Clear();
        lock (remote) remote.Clear();
        current.Clear();
        previous.Clear();
        nextPoll = nextRefresh = 0;
        flow = 0;
        warned = false;
        audio.Stop();
    }

    public void Dispose()
    {
        if (active == this) active = null;
        patches.UnpatchSelf();
        ResetSession();
        audio.Dispose();
    }
}

public sealed class TideTurbineMessage : INetworkMessage
{
    internal long TurbineId;
    internal TideTurbineReading Reading;

    public void Serialize(RocketBinaryWriter writer)
    {
        writer.WriteInt64(TurbineId);
        writer.WriteInt32((int)Reading.State);
        writer.WriteSingle(Reading.Watts);
        writer.WriteSingle(Reading.Flow);
    }

    public void Deserialize(RocketBinaryReader reader)
    {
        TurbineId = reader.ReadInt64();
        Reading = new TideTurbineReading((TurbineState)reader.ReadInt32(), reader.ReadSingle(), reader.ReadSingle());
    }

    public void Process(long clientId) => TideTurbineFeedback.Receive(TurbineId, Reading, clientId);
}
