using System;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Entities;
using LaunchPadBooster.Networking;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

internal sealed class TideSeaweed : IDisposable
{
    private const int Beds = TideSeaweedSites.PerIsland;
    private const int Count = TideSeaweedBloom.Count;
    private const float SightRange = 96f;
    private static readonly FieldInfo HostId = typeof(NetworkManager).GetField("_hostId",
        BindingFlags.NonPublic | BindingFlags.Static);
    private static volatile TideSeaweed active;
    private static bool registered;

    private readonly Vector3[] sites = new Vector3[Count];
    private readonly bool[] visible = new bool[Count];
    private readonly object sync = new();
    private Dictionary<long, TideSeaweedRequest> requests = new(), work = new();
    private TideSeaweedMessage incoming;
    private TideSeaweedVisuals visuals;
    private TideSeaweedBloom bloom;
    private long scheduled;
    private int seed;
    private float nextUpdate, noticeUntil, nextCut;
    private bool announced, warned;
    private int lastHarvested = -1;
    private string cutPrompt;
    internal string Notice { get; private set; }
    internal string Prompt { get; private set; }

    internal TideSeaweed()
    {
        if (HostId?.FieldType != typeof(long))
            throw new MissingFieldException(typeof(NetworkManager).FullName, "_hostId");
        if (!registered)
        {
            var mod = new LaunchPadBooster.Mod(TidePlugin.ModId + ".seaweed", "1");
            mod.Networking.RegisterMessage<TideSeaweedMessage>();
            mod.Networking.RegisterMessage<TideSeaweedRequest>();
            registered = true;
        }
        active = this;
    }

    // Only the host publishes harvest state. Clients can request a clump by
    // index, never a position, reward amount, or player to receive it.
    internal static void Receive(TideSeaweedMessage message, long sender)
    {
        var target = active;
        if (target == null || !NetworkManager.IsClient || GameManager.RunSimulation || sender == -1 ||
            HostId.GetValue(null) is not long host || sender != host || !message.State.Valid)
            return;
        lock (target.sync) target.incoming = message;
    }

    internal static void Request(TideSeaweedRequest request, long sender)
    {
        var target = active;
        if (target == null || !NetworkManager.IsServer || !GameManager.RunSimulation || sender == -1 ||
            request.Bloom <= 0 || (uint)request.Id >= Count)
            return;
        lock (target.sync)
            if (request.Bloom == target.scheduled && target.requests.Count < 64)
                target.requests[sender] = request;
    }

    internal void Tick(long dawn, double untilDawn, TidePersistence saves)
    {
        try
        {
            long number = TideSeaweedBloom.EventAt(dawn, untilDawn);
            if (number != scheduled)
            {
                Close(number);
                if (number != 0 && GameManager.RunSimulation && saves != null)
                    Begin(TideSeaweedBloom.Start(number, saves.SeaweedProgress), WorldManager.Seed);
            }
            if (number == 0) return;
            if (!GameManager.RunSimulation && NetworkManager.IsClient)
            {
                TideSeaweedMessage update;
                lock (sync) { update = incoming; incoming = null; }
                if (update == null || update.State.Number != number) return;
                if (bloom.Number != number)
                    Begin(update.State, update.Seed);
                else if (seed == update.Seed)
                    // Delayed packets must not bring back clumps already cut.
                    bloom = new(number, bloom.Low | update.State.Low, bloom.High | update.State.High);
                return;
            }
            if (!GameManager.RunSimulation || !NetworkManager.IsServer || !bloom.Valid) return;
            lock (sync) (work, requests) = (requests, work);
            foreach (var entry in work)
            {
                var request = entry.Value;
                if (request.Bloom != number || !bloom.Available(request.Id)) continue;
                var client = Client.Find(entry.Key);
                if (client == null || client.IsHost || client.ClientId == 0 || client.state != ClientState.Ready)
                    continue;
                foreach (var player in Human.AllHumans)
                {
                    if (!player || player.OwnerClientId != client.ClientId || player.IsDead ||
                        player.IsBeingDestroyed || player.OrganBrain?.IsOnline != true) continue;
                    Harvest(player, request.Id, saves);
                    break;
                }
            }
            // A small periodic snapshot covers late joins and missed updates.
            if (Time.unscaledTime < nextUpdate) return;
            nextUpdate = Time.unscaledTime + 2f;
            foreach (var client in NetworkBase.Clients)
            {
                if (client == null || client.IsHost || client.state != ClientState.Ready) continue;
                try { new TideSeaweedMessage { State = bloom, Seed = seed }.SendToClient(client); }
                catch (Exception e) { Warn(e); }
            }
        }
        catch (Exception e) { Warn(e); }
        finally { work.Clear(); }
    }

    private void Begin(TideSeaweedBloom state, int worldSeed)
    {
        bloom = state;
        seed = worldSeed;
        for (int id = 0; id < Count; id++)
            sites[id] = TideSeaweedSites.At(id / Beds, id % Beds, state.Number, seed);
    }

    private bool OpenWater(int id, out Vector3 point)
    {
        point = sites[id];
        point.y = TideLunar.WaterLevelAt(point);
        // Leave room for the hanging fronds during withdrawal. Player-built
        // rooms and terrain edits can close an otherwise valid offshore site.
        if (point.y < TideSchedule.SeaLevel - 2f) return false;
        var grid = new WorldGrid(point);
        var world = GridController.World;
        if (world?.RoomController == null || RoomController.IsRoomValid(world.RoomController.GetRoom(grid)) ||
            world.GetCell(grid)?.AllStructures.Count is > 0 || Cell.IsInCrewModule(grid, out _))
            return false;
        return VoxelTerrain.GetDensityWorldSpace(Vector3Int.FloorToInt(point - Vector3.up)) <= 127f / 255f;
    }

    private void Harvest(Human player, int id, TidePersistence saves)
    {
        if (!GameManager.RunSimulation || saves == null || !bloom.Available(id) ||
            !TideSeaweedCut.HasCutters(player) || !OpenWater(id, out var surface) ||
            !TideSeaweedCut.CanReach(player, surface))
            return;
        // All cuts execute serially on the host main thread. Commit the bit only
        // after the full native switchgrass stack has been delivered.
        if (!TideSeaweedCut.Give(player, surface, TideSeaweedBloom.Yield)) return;
        bloom = bloom.Cut(id);
        saves.SeaweedProgress = bloom.Save();
        nextUpdate = 0f;
    }

    internal void Observe(Camera camera, TideVisuals ocean, TidePersistence saves)
    {
        Prompt = null;
        if (!bloom.Valid || !camera || camera.orthographic) return;
        try
        {
            var eye = camera.transform.position;
            var forward = camera.transform.forward;
            Human player = Human.LocalHuman;
            bool local = player && player.IsLocalPlayer && player.HasAuthority && !player.IsDead && !player.IsBeingDestroyed;
            if (local && !announced && eye.y < TideSchedule.SeaLevel + 250f)
            {
                announced = true;
                noticeUntil = Time.unscaledTime + 18f;
            }
            Notice = Time.unscaledTime < noticeUntil
                ? "Seaweed spotted around the island!  •  Harvest with wire cutters until dawn." : null;
            int target = -1;
            for (int id = 0; id < Count; id++)
            {
                if (!bloom.Available(id) || (sites[id] - eye).sqrMagnitude > SightRange * SightRange ||
                    !OpenWater(id, out var point))
                {
                    if (visible[id]) visuals?.Hide(id);
                    visible[id] = false;
                    continue;
                }
                var surface = point;
                surface.y += ocean?.SurfaceHeightAt(point) ?? 0f;
                (visuals ??= new TideSeaweedVisuals()).Show(id, surface, Time.time);
                visible[id] = true;
                if (!local || (point - player.CenterPosition).sqrMagnitude > TideSeaweedCut.Reach * TideSeaweedCut.Reach) continue;
                // Cover the floating crown and the trailing blades below it.
                var center = surface - Vector3.up * 0.45f;
                float distance = Vector3.Dot(center - eye, forward);
                if (distance < 0f) continue;
                var miss = center - (eye + forward * distance);
                if (miss.sqrMagnitude <= 1f && TideSeaweedCut.CanReach(player, point))
                    target = id;
            }
            if (target < 0) return;
            bool ready = TideSeaweedCut.HasCutters(player);
            if (!ready)
            {
                Prompt = "Seaweed   •   Equip wire cutters to harvest";
                return;
            }
            const int limit = Beds * TideSeaweedBloom.Yield;
            int harvested = limit - bloom.Remaining(target / Beds);
            if (harvested != lastHarvested)
            {
                lastHarvested = harvested;
                cutPrompt = $"Seaweed   •   Primary Action   •   +{TideSeaweedBloom.Yield} switchgrass\n" +
                    $"Island harvest   {harvested} / {limit}";
            }
            Prompt = cutPrompt;
            if (Time.unscaledTime < nextCut || !TideSeaweedCut.Pressed()) return;
            nextCut = Time.unscaledTime + 0.35f;
            if (GameManager.RunSimulation)
                Harvest(player, target, saves);
            else if (NetworkManager.IsClient)
                new TideSeaweedRequest { Bloom = bloom.Number, Id = target }.SendToHost();
        }
        catch (Exception e) { Warn(e); }
    }

    private void Warn(Exception e)
    {
        if (!warned) Debug.LogWarning($"Miller's Tide could not update a seaweed bloom. {e}");
        warned = true;
    }

    private void Close(long nextBloom = 0)
    {
        if (visuals != null)
        {
            visuals.Dispose();
            visuals = null;
            Array.Clear(visible, 0, visible.Length);
        }
        lock (sync)
        {
            scheduled = nextBloom;
            requests.Clear();
            if (nextBloom == 0 || incoming?.State.Number != nextBloom) incoming = null;
        }
        bloom = default;
        announced = false;
        Notice = Prompt = null;
        nextUpdate = noticeUntil = nextCut = 0f;
    }

    internal void ResetSession()
    {
        Close();
        work.Clear();
        warned = false;
    }

    public void Dispose()
    {
        if (active == this) active = null;
        ResetSession();
    }
}

public sealed class TideSeaweedMessage : INetworkMessage
{
    internal TideSeaweedBloom State;
    internal int Seed;

    public void Serialize(RocketBinaryWriter writer)
    {
        writer.WriteInt64(State.Number);
        writer.WriteInt64(State.Low);
        writer.WriteInt64(State.High);
        writer.WriteInt32(Seed);
    }

    public void Deserialize(RocketBinaryReader reader)
    {
        State = new TideSeaweedBloom(reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt64());
        Seed = reader.ReadInt32();
    }

    public void Process(long clientId) => TideSeaweed.Receive(this, clientId);
}

public sealed class TideSeaweedRequest : INetworkMessage
{
    internal long Bloom;
    internal int Id;

    public void Serialize(RocketBinaryWriter writer)
    {
        writer.WriteInt64(Bloom);
        writer.WriteInt32(Id);
    }

    public void Deserialize(RocketBinaryReader reader)
    {
        Bloom = reader.ReadInt64();
        Id = reader.ReadInt32();
    }

    public void Process(long clientId) => TideSeaweed.Request(this, clientId);
}
