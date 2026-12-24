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

internal sealed partial class TideWinterIce : IDisposable
{
    internal const int Yield = 5;
    private const int Beds = TideSeaweedSites.PerIsland;
    private const int Count = TideSeaweedBloom.Count;
    private static readonly FieldInfo HostId = typeof(NetworkManager).GetField("_hostId",
        BindingFlags.NonPublic | BindingFlags.Static);
    private static volatile TideWinterIce active;
    private static bool registered;

    // Seaweed and ice have separate save fields but the same two 45-bit
    // banks. A day number plus both banks occupies 32 ASCII characters.
    private TideSeaweedBloom taken;
    private readonly Vector3[] sites = new Vector3[Count];
    private readonly object sync = new();
    private Dictionary<long, TideWinterIceRequest> requests = new(), work = new();
    private TideWinterIceState incoming;
    private TideWinterIceVisuals visuals;
    private long scheduled;
    private int seed;
    private float nextSend, nextMine;
    private bool warned;
    internal string Prompt { get; private set; }

    internal TideWinterIce()
    {
        if (HostId?.FieldType != typeof(long))
            throw new MissingFieldException(typeof(NetworkManager).FullName, "_hostId");
        if (!registered)
        {
            var mod = new LaunchPadBooster.Mod(TidePlugin.ModId + ".winterice", "1");
            mod.Networking.RegisterMessage<TideWinterIceState>();
            mod.Networking.RegisterMessage<TideWinterIceRequest>();
            registered = true;
        }
        InstallItem();
        active = this;
    }

    internal static void Receive(TideWinterIceState packet, long sender)
    {
        var target = active;
        if (target == null || !NetworkManager.IsClient || GameManager.RunSimulation || sender == -1 ||
            HostId.GetValue(null) is not long host || sender != host || !packet.Taken.Valid) return;
        lock (target.sync)
        {
            var pending = target.incoming;
            if (pending != null && pending.Seed == packet.Seed && pending.Taken.Number == packet.Taken.Number)
                packet.Taken = Combine(pending.Taken, packet.Taken);
            target.incoming = packet;
        }
    }

    private static TideSeaweedBloom Combine(TideSeaweedBloom a, TideSeaweedBloom b) =>
        new(a.Number, a.Low | b.Low, a.High | b.High);

    internal static void Request(TideWinterIceRequest request, long sender)
    {
        var target = active;
        if (target == null || !GameManager.RunSimulation || !NetworkManager.IsServer || sender == -1 ||
            request.Day < 1 || (uint)request.Id >= Count) return;
        lock (target.sync)
            if (request.Day == target.scheduled && target.requests.Count < 64)
                target.requests[sender] = request;
    }

    // The forecast rolls to tomorrow's sunset once tonight's tail has
    // passed. Don't let that rollover re-form the floes before sunrise.
    internal static long IceDay(long dawn, double untilDawn, TideSchedule.Frame frame)
    {
        if (dawn < 0 || dawn == long.MaxValue || !TideSchedule.IsFinite(untilDawn) ||
            !TideSchedule.IsFinite(frame.PassedSeconds) || !(frame.SunsetInterval > 0d)) return 0;
        if (untilDawn > 0d && untilDawn < frame.SecondsUntilSunset &&
            frame.PassedSeconds < TideSchedule.PassageSeconds / 2d) return 0;
        return untilDawn > 0d ? dawn : dawn + 1;
    }

    internal static Vector3 Site(int id, long day, int seed)
    {
        // A step of 32 in the bed's 64-location sequence flips the high
        // Z bit. The floe is exactly four metres from a simultaneous bloom.
        long cycle = day % 10 == 0 ? day / 10 : day;
        return TideSeaweedSites.At(id / Beds, id % Beds, (cycle & 63) + 32, seed);
    }

    internal void Tick(long day, double untilDawn, TidePersistence saves)
    {
        try
        {
            long number = TideClimate.IceActive && TideSchedule.OceanFrame is { } frame &&
                WorldManager.CurrentWorldId == TidePlugin.WorldId ? IceDay(day, untilDawn, frame) : 0;
            if (number != scheduled) Close(number);
            if (number == 0) return;
            if (NetworkManager.IsClient && !GameManager.RunSimulation)
            {
                TideWinterIceState packet;
                lock (sync) { packet = incoming; incoming = null; }
                if (packet == null || packet.Taken.Number != number) return;
                if (taken.Number != number) Begin(packet.Taken, packet.Seed);
                else if (seed == packet.Seed) taken = Combine(taken, packet.Taken);
                return;
            }
            if (!GameManager.RunSimulation || saves == null) return;
            if (taken.Number != number)
            {
                var state = TideSeaweedBloom.Start(number, saves.WinterIceProgress);
                if (!state.Valid) return;
                Begin(state, WorldManager.Seed);
            }
            if (!NetworkManager.IsServer) return;
            lock (sync) (requests, work) = (work, requests);
            foreach (var entry in work)
            {
                var request = entry.Value;
                if (request.Day != number || !taken.Available(request.Id)) continue;
                var client = Client.Find(entry.Key);
                if (client == null || client.IsHost || client.ClientId == 0 || client.state != ClientState.Ready) continue;
                foreach (var player in Human.AllHumans)
                {
                    if (!player || player.OwnerClientId != client.ClientId || player.IsDead ||
                        player.IsBeingDestroyed || player.OrganBrain?.IsOnline != true) continue;
                    Harvest(player, request.Id, saves);
                    break;
                }
            }
            if (Time.unscaledTime < nextSend) return;
            nextSend = Time.unscaledTime + 2f;
            foreach (var client in NetworkBase.Clients)
            {
                if (client == null || client.IsHost || client.state != ClientState.Ready) continue;
                try { new TideWinterIceState { Taken = taken, Seed = seed }.SendToClient(client); }
                catch (Exception e) { Warn(e); }
            }
        }
        catch (Exception e) { Warn(e); }
        finally { work.Clear(); }
    }

    private void Begin(TideSeaweedBloom state, int worldSeed)
    {
        taken = state;
        seed = worldSeed;
        for (int id = 0; id < Count; ++id) sites[id] = Site(id, state.Number, seed);
    }

    private bool OpenWater(int id, out Vector3 point)
    {
        point = sites[id];
        if (!TideClimate.IceActive || TideSchedule.OceanFrame is not { } frame ||
            TideSchedule.SecondsSinceCrest(frame, point.x) >= -5d) return false;
        point.y = TideSchedule.SeaLevelAt(frame, point.x);
        if (!float.IsFinite(point.y) || point.y < TideSchedule.SeaLevel - 2.2f) return false;
        GridController world = GridController.World;
        if (world?.RoomController == null) return false;
        // Test the skirt and the exposed top against terrain edits and rooms
        // even when the site center itself still lies in an open cell.
        for (int corner = 0; corner < 4; ++corner)
        {
            var edge = point + new Vector3((corner & 1) == 0 ? -.86f : .86f, -.48f,
                (corner & 2) == 0 ? -.86f : .86f);
            if (VoxelTerrain.GetDensityWorldSpace(Vector3Int.FloorToInt(edge)) >= 127f / 255f ||
                !Clear(world, edge) || !Clear(world, edge + Vector3.up)) return false;
        }
        return Clear(world, point) &&
            VoxelTerrain.GetDensityWorldSpace(Vector3Int.FloorToInt(point - Vector3.up)) < 127f / 255f;
    }

    private static bool Clear(GridController world, Vector3 point)
    {
        var grid = new WorldGrid(point);
        return !RoomController.IsRoomValid(world.RoomController.GetRoom(grid)) &&
            world.GetCell(grid)?.AllStructures.Count is not > 0 && !Cell.IsInCrewModule(grid, out _);
    }

    private void Harvest(Human player, int id, TidePersistence saves)
    {
        if (!GameManager.RunSimulation || saves == null || !taken.Available(id) ||
            !OpenWater(id, out var point) || !TideSeaweedCut.CanReach(player, point) || !Ready(player)) return;
        var updated = taken.Cut(id);
        string marker = updated.Save();
        if (!Give(player, point)) return;
        taken = updated;
        saves.WinterIceProgress = marker;
        nextSend = 0f;
        visuals?.Hide(id);
    }

    internal void Observe(Camera camera, TideVisuals ocean, TidePersistence saves)
    {
        Prompt = null;
        if (!taken.Valid || !camera || camera.orthographic) return;
        try
        {
            Vector3 eye = camera.transform.position, forward = camera.transform.forward;
            Human player = Human.LocalHuman;
            bool local = player && player.IsLocalPlayer && player.HasAuthority && !player.IsDead && !player.IsBeingDestroyed;
            int target = -1;
            for (int id = 0; id < Count; ++id)
            {
                if (!taken.Available(id) || (sites[id] - eye).sqrMagnitude > 100f * 100f ||
                    !OpenWater(id, out var point))
                {
                    visuals?.Hide(id);
                    continue;
                }
                var surface = point;
                surface.y += ocean?.SurfaceHeightAt(point) ?? 0f;
                (visuals ??= new TideWinterIceVisuals()).Show(id, surface, Time.time);
                if (!local || (point - player.CenterPosition).sqrMagnitude > TideSeaweedCut.Reach * TideSeaweedCut.Reach)
                    continue;
                float along = Vector3.Dot(surface - eye, forward);
                if (along < 0f) continue;
                Vector3 miss = surface - (eye + forward * along);
                if (miss.sqrMagnitude + 3f * miss.y * miss.y <= 1.25f &&
                    TideSeaweedCut.CanReach(player, point)) target = id;
            }
            if (target < 0) return;
            if (!Ready(player))
            {
                Prompt = "Sea ice   •   Equip a pickaxe or powered mining drill";
                return;
            }
            Prompt = "Sea ice   •   Primary Action   •   +5 sea ice\nMeltwater   •   99% polluted water, 1% water";
            if (Time.unscaledTime < nextMine || !TideSeaweedCut.Pressed()) return;
            nextMine = Time.unscaledTime + .5f;
            if (GameManager.RunSimulation) Harvest(player, target, saves);
            else if (NetworkManager.IsClient)
                new TideWinterIceRequest { Day = taken.Number, Id = target }.SendToHost();
        }
        catch (Exception e) { Warn(e); }
    }

    private void Close(long number)
    {
        lock (sync)
        {
            scheduled = number;
            requests.Clear();
            if (number == 0 || incoming?.Taken.Number != number) incoming = null;
        }
        taken = default;
        nextSend = nextMine = 0f;
        Prompt = null;
        visuals?.Dispose();
        visuals = null;
    }

    private void Warn(Exception error)
    {
        if (!warned) Debug.LogWarning($"Miller's Tide could not update coastal ice. {error}");
        warned = true;
    }

    internal void ResetSession()
    {
        Close(0);
        work.Clear();
        warned = false;
    }

    public void Dispose()
    {
        if (active == this) active = null;
        ResetSession();
        UninstallItem();
    }
}

public sealed class TideWinterIceState : INetworkMessage
{
    internal TideSeaweedBloom Taken;
    internal int Seed;
    public void Serialize(RocketBinaryWriter writer)
    {
        writer.WriteInt64(Taken.Number);
        writer.WriteInt64(Taken.Low);
        writer.WriteInt64(Taken.High);
        writer.WriteInt32(Seed);
    }
    public void Deserialize(RocketBinaryReader reader)
    {
        Taken = new(reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt64());
        Seed = reader.ReadInt32();
    }
    public void Process(long clientId) => TideWinterIce.Receive(this, clientId);
}

public sealed class TideWinterIceRequest : INetworkMessage
{
    internal long Day;
    internal int Id;
    public void Serialize(RocketBinaryWriter writer)
    {
        writer.WriteInt64(Day);
        writer.WriteInt32(Id);
    }
    public void Deserialize(RocketBinaryReader reader)
    {
        Day = reader.ReadInt64();
        Id = reader.ReadInt32();
    }
    public void Process(long clientId) => TideWinterIce.Request(this, clientId);
}
