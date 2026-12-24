using System;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Items;
using LaunchPadBooster.Networking;
using UnityEngine;

namespace MillersTide;

// Clients see nearby surfaces only. The atmosphere worker owns the liquid
// and handles both removing it and creating the native polluted-water ice.
internal sealed partial class TideFrozenPuddles : IDisposable
{
    internal const int Limit = 48;
    private readonly Vector3[] projected = new Vector3[Limit];
    private TideStillWaterBudget currentBudget;
    private MiningDrill captured;
    private Vector3 drillingAt;
    private float finishAt;
    private bool stopped;
    partial void InstallDrill();
    partial void UninstallDrill();
    private static readonly FieldInfo HostId = typeof(NetworkManager).GetField("_hostId",
        BindingFlags.NonPublic | BindingFlags.Static);
    private static bool registered;
    private static volatile TideFrozenPuddles active;
    private readonly TideWaterObservers observers = new();
    private readonly List<KeyValuePair<WorldGrid, float>> sites = new();
    private readonly List<Vector3> nearby = new(Limit);
    private readonly object sync = new();
    private Dictionary<long, Vector3> pending = new(), work = new();
    private readonly Dictionary<ulong, float> cooldown = new();
    private TidePuddleSnapshot incoming;
    private TideWinterIceVisuals visuals;
    private Vector3[] surfaces = Array.Empty<Vector3>();
    private long sequence, received;
    private float surveyAt, expireAt, nextMine;
    private bool full, warned, visible;
    internal string Prompt { get; private set; }

    internal TideFrozenPuddles()
    {
        if (HostId?.FieldType != typeof(long)) throw new MissingFieldException(typeof(NetworkManager).FullName, "_hostId");
        if (!registered)
        {
            var mod = new LaunchPadBooster.Mod(TidePlugin.ModId + ".puddleice", "1");
            mod.Networking.RegisterMessage<TidePuddleSnapshot>();
            mod.Networking.RegisterMessage<TideMinePuddle>();
            registered = true;
        }
        InstallDrill();
        active = this;
        TideStillWaterBudget.MiningEnabled = true;
    }

    private static bool Winter => TideClimate.WinterActive && WorldManager.CurrentWorldId == TidePlugin.WorldId;

    internal static void Receive(TidePuddleSnapshot packet, long sender)
    {
        var owner = active;
        if (owner == null || !NetworkManager.IsClient || GameManager.RunSimulation || sender == -1 ||
            packet.Points == null || HostId.GetValue(null) is not long host || sender != host) return;
        lock (owner.sync)
        {
            if (packet.Sequence <= owner.received) return;
            owner.received = packet.Sequence;
            owner.incoming = packet;
        }
    }

    internal static void Request(Vector3 point, long sender)
    {
        var owner = active;
        if (owner == null || !GameManager.RunSimulation || !NetworkManager.IsServer || sender == -1 ||
            !Valid(point)) return;
        lock (owner.sync)
            if (owner.pending.Count < 64) owner.pending[sender] = point;
    }

    internal static bool Valid(Vector3 p) => Mathf.Abs(p.x) < WorldGrid.WORLD_EXTENTS * .1f &&
        Mathf.Abs(p.z) < WorldGrid.WORLD_EXTENTS * .1f && p.y > 0 && p.y < WorldGrid.WORLD_EXTENTS * .1f;

    internal void Tick(TideStillWaterBudget budget)
    {
        try
        {
            if (!Winter)
            {
                if (visible)
                {
                    // Thaw can remove the target while the drill is held.
                    var held = captured;
                    ResetSession();
                    captured = held;
                    stopped = true;
                }
                return;
            }
            visible = true;
            float now = Time.unscaledTime;
            if (!GameManager.RunSimulation)
            {
                TidePuddleSnapshot packet;
                lock (sync) { packet = incoming; incoming = null; }
                if (packet != null) Show(packet.Points, packet.Full, now);
                else if (surfaces.Length != 0 && now >= expireAt) Show(Array.Empty<Vector3>(), false, now);
                return;
            }
            if (budget == null) return;
            if (NetworkManager.IsServer)
            {
                lock (sync) (work, pending) = (pending, work);
                foreach (var entry in work)
                {
                    var peer = Client.Find(entry.Key);
                    if (peer == null || peer.IsHost || peer.ClientId == 0 || peer.state != ClientState.Ready ||
                        cooldown.TryGetValue(peer.ClientId, out float earliest) && now < earliest) continue;
                    foreach (var human in Human.AllHumans)
                    {
                        if (!human || human.OwnerClientId != peer.ClientId || human.IsDead || human.IsBeingDestroyed ||
                            human.OrganBrain?.IsOnline != true) continue;
                        if (Mine(human, entry.Value, budget)) cooldown[peer.ClientId] = now + .5f;
                        break;
                    }
                }
            }
            if (now < surveyAt) return;
            surveyAt = now + .5f;
            bool atLimit = !budget.Snapshot(sites);
            if (!GameManager.IsBatchMode && Human.LocalHuman)
                Show(Near(Human.LocalHuman.CenterPosition), atLimit, now);
            if (sites.Count == 0 || !NetworkManager.IsServer) return;
            observers.Begin();
            foreach (var peer in NetworkBase.Clients)
            {
                if (peer == null || peer.IsHost || peer.state != ClientState.Ready ||
                    !observers.Find(peer.ClientId, out var eye)) continue;
                var points = Near(eye);
                if (points.Length != 0)
                    new TidePuddleSnapshot { Sequence = ++sequence, Points = points, Full = atLimit }.SendToClient(peer);
            }
        }
        catch (Exception error) { Warn(error); }
        finally { work.Clear(); }
    }

    private Vector3[] Near(Vector3 eye)
    {
        nearby.Clear();
        foreach (var site in sites)
        {
            var surface = site.Key.Value.ToVector3();
            surface.y += site.Value - 1f;
            if ((surface - eye).sqrMagnitude <= 16f * 16f) nearby.Add(surface);
        }
        if (nearby.Count == 0) return Array.Empty<Vector3>();
        if (nearby.Count > Limit)
        {
            nearby.Sort((a, b) => (a - eye).sqrMagnitude.CompareTo((b - eye).sqrMagnitude));
            nearby.RemoveRange(Limit, nearby.Count - Limit);
        }
        return nearby.ToArray();
    }

    private void Show(Vector3[] points, bool atLimit, float now)
    {
        expireAt = now + 1.6f;
        full = atLimit;
        for (int i = points.Length; i < surfaces.Length; ++i) visuals?.Hide(i);
        surfaces = points;
        for (int i = 0; i < surfaces.Length; ++i)
        {
            projected[i] = TideWinterIceVisuals.Project(surfaces[i]);
            (visuals ??= new TideWinterIceVisuals()).Show(i, projected[i], 0f, ground: true);
        }
    }

    private static bool Mine(Human human, Vector3 point, TideStillWaterBudget budget)
    {
        if (!GameManager.RunSimulation || !Winter || budget == null || !Valid(point)) return false;
        var grid = new WorldGrid(point);
        Vector3 center = grid.Value.ToVector3();
        float depth = point.y - center.y + 1f;
        if (point.x != center.x || point.z != center.z || depth <= 0f || depth > .5001f ||
            TideWinterIce.ActiveTool(human, floor: true) is not MiningDrill drill ||
            !TideSeaweedCut.CanReach(human, TideWinterIceVisuals.Project(point) + Vector3.up * .04f) ||
            !budget.Request(grid, depth)) return false;
        drill.OnUseItem(1f, null);
        return true;
    }

    partial void CheckObstruction(Vector3 eye, float distance, ref bool blocked);

    private bool Target(Camera camera, out Human human, out Vector3 point)
    {
        point = default;
        human = Human.LocalHuman;
        if (!Winter || surfaces.Length == 0 || !camera || camera.orthographic || !human ||
            !human.HasAuthority || !human.IsLocalPlayer || human.IsDead || human.IsBeingDestroyed) return false;
        Vector3 eye = camera.transform.position, forward = camera.transform.forward;
        if (forward.y >= -.01f) return false;
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < surfaces.Length; ++i)
        {
            Vector3 top = projected[i] + Vector3.up * .03f;
            float t = (top.y - eye.y) / forward.y;
            if (t < 0 || t >= nearest || (eye + forward * t - top).sqrMagnitude > .78f * .78f ||
                !TideSeaweedCut.CanReach(human, top + Vector3.up * .01f)) continue;
            nearest = t;
            point = surfaces[i];
        }
        if (float.IsInfinity(nearest)) return false;
        bool blocked = false;
        CheckObstruction(eye, nearest, ref blocked);
        return !blocked;
    }

    internal void Observe(Camera camera, TideStillWaterBudget budget)
    {
        currentBudget = budget;
        Prompt = null;
        if (surfaces.Length == 0) return;
        try
        {
            if (!Target(camera, out var human, out _)) return;
            Prompt = full ? "Frozen puddle   •   Collect loose ice to free a slot"
                : TideWinterIce.ActiveTool(human, floor: true) is MiningDrill
                    ? "Frozen puddle   •   Drill for polluted water ice"
                    : "Frozen puddle   •   Equip a powered mining drill";
        }
        catch (Exception error) { Warn(error); }
    }

    // A press belongs to either the ice or the regular digging action. Once
    // claimed, never pass the same hold through to newly exposed rock.
    internal bool TryDrill(Camera camera, bool pressed, out MiningDrill started)
    {
        started = null;
        if (!pressed)
        {
            captured = null;
            return false;
        }
        bool held = captured is not null;
        if (held && stopped) return true;
        if (!TideSeaweedCut.CanUseTool() || !Target(camera, out var human, out var point) ||
            TideWinterIce.ActiveTool(human, floor: true) is not MiningDrill drill)
        {
            stopped = held;
            return held;
        }
        if (!held)
        {
            captured = drill;
            stopped = full;
            drillingAt = point;
            finishAt = Time.time + Math.Max(.05f, drill.GetMineCompletionTime());
            if (!full) started = drill;
            return true;
        }
        if (full || drill != captured || (point - drillingAt).sqrMagnitude > .5f * .5f)
        {
            stopped = true;
            return true;
        }
        if (Time.time < finishAt || Time.unscaledTime < nextMine) return true;
        nextMine = Time.unscaledTime + .5f;
        finishAt = Time.time + Math.Max(.05f, drill.GetMineCompletionTime());
        if (GameManager.RunSimulation) Mine(human, point, currentBudget);
        else if (NetworkManager.IsClient) new TideMinePuddle { Point = point }.SendToHost();
        return true;
    }

    private void Warn(Exception error)
    {
        if (!warned) Debug.LogWarning($"Miller's Tide could not update frozen puddles. {error}");
        warned = true;
    }

    internal void ResetSession()
    {
        lock (sync) { incoming = null; pending.Clear(); received = 0; }
        work.Clear();
        cooldown.Clear();
        sites.Clear();
        surfaces = Array.Empty<Vector3>();
        visuals?.Dispose();
        visuals = null;
        Prompt = null;
        currentBudget = null;
        captured = null;
        visible = warned = false;
        nextMine = surveyAt = 0f;
    }

    public void Dispose()
    {
        UninstallDrill();
        if (active == this)
        {
            active = null;
            TideStillWaterBudget.MiningEnabled = false;
        }
        ResetSession();
    }
}

public sealed class TideMinePuddle : INetworkMessage
{
    internal Vector3 Point;
    public void Serialize(RocketBinaryWriter writer)
    {
        writer.WriteSingle(Point.x);
        writer.WriteSingle(Point.y);
        writer.WriteSingle(Point.z);
    }
    public void Deserialize(RocketBinaryReader reader) => Point = new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
    public void Process(long clientId) => TideFrozenPuddles.Request(Point, clientId);
}

public sealed class TidePuddleSnapshot : INetworkMessage
{
    internal long Sequence;
    internal bool Full;
    internal Vector3[] Points;
    public void Serialize(RocketBinaryWriter writer)
    {
        writer.WriteInt64(Sequence);
        writer.WriteBoolean(Full);
        writer.WriteByte((byte)Points.Length);
        foreach (var p in Points)
        {
            writer.WriteSingle(p.x);
            writer.WriteSingle(p.y);
            writer.WriteSingle(p.z);
        }
    }
    public void Deserialize(RocketBinaryReader reader)
    {
        Points = null;
        Sequence = reader.ReadInt64();
        Full = reader.ReadBoolean();
        int count = reader.ReadByte();
        if (count > TideFrozenPuddles.Limit) return;
        var points = new Vector3[count];
        for (int i = 0; i < count; ++i)
        {
            var point = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            if (!TideFrozenPuddles.Valid(point)) return;
            points[i] = point;
        }
        Points = points;
    }
    public void Process(long clientId) => TideFrozenPuddles.Receive(this, clientId);
}
