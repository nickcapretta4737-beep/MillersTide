using System;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using LaunchPadBooster.Networking;
using Objects.Rockets;
using UnityEngine;

namespace MillersTide;

internal enum EvaResult : byte { Wait, Outside, Boarded, Obstructed, Blocked, Full, Unavailable }

internal sealed partial class TideRocketEva
{
    private const float BoardRange = 6f;
    private static readonly Vector3[] Directions = { Vector3.forward, Vector3.right, Vector3.left, Vector3.back };
    private static readonly FieldInfo HostId = typeof(NetworkManager).GetField("_hostId",
        BindingFlags.NonPublic | BindingFlags.Static);

    private static bool Ready(Human actor) => actor && !actor.IsBeingDestroyed && !actor.IsDead &&
        !actor.Unconscious && !actor.IsRagdoll && !actor.TargetLadder && !actor.IsBeingDragged;
    internal static bool WithinReach(Vector3 point, Vector3 cabin) =>
        (point - cabin).sqrMagnitude <= BoardRange * BoardRange;
    private static bool Near(Human actor, CrewModule cabin) => WithinReach(actor.Position, cabin.ThingTransform.position);

    // The native airlock caches its launchpad atmosphere until touchdown.
    // Keep it closed. Test the actual physical cabin and the path beside it.
    private static bool CanReach(Rocket ship, CrewModule cabin, Vector3 point, Human actor)
    {
        if (!TideLunarFlight.PlayerBounds(Rocket.LowOrbitPlayableBounds).Contains(point) ||
            WorldManager.HasGravityAtHeight(point.y) ||
            ship.RocketState == RocketState.InSpace && TideAsteroidGravity.InGravity(point) ||
            RoomController.IsRoomValid(GridController.World.RoomController.GetRoom(point)) ||
            Cell.IsInCrewModule(new WorldGrid(point), out _)) return false;

        var hull = ship.RocketParentTransform;
        Vector3 inward = cabin.ThingTransform.position - point;
        foreach (var hit in Physics.RaycastAll(point, inward, inward.magnitude,
            Physics.AllLayers, QueryTriggerInteraction.Ignore))
        {
            var part = hit.transform;
            if (part.IsChildOf(actor.ThingTransform) || part.IsChildOf(cabin.ThingTransform) ||
                hull && part.IsChildOf(hull)) continue;
            // Landed structures have been detached from the moving parent.
            if (part.GetComponentInParent<CrewModuleChair>() is { } chair &&
                chair.RocketNetwork == ship.RocketNetwork) continue;
            return false;
        }
        return true;
    }

    // Keep equal choices in hatch order. In orbit the first clear side
    // faces the destination, so the hull does not fill the initial view.
    internal static void RankSides(Quaternion rotation, Vector3 bearing, Span<Vector3> sides)
    {
        for (int i = 0; i < Directions.Length; i++)
        {
            var side = rotation * Directions[i];
            float score = Vector3.Dot(side, bearing);
            int j = i;
            while (j > 0 && Vector3.Dot(sides[j - 1], bearing) < score)
            {
                sides[j] = sides[j - 1];
                j--;
            }
            sides[j] = side;
        }
    }

    internal static Vector3 ExitHeading(Vector3 bearing, Vector3 inward)
    {
        bearing.y = inward.y = 0f;
        return bearing.sqrMagnitude > .0001f && float.IsFinite(bearing.sqrMagnitude) ? bearing : inward;
    }

    private static bool FindExit(Rocket ship, CrewModule cabin, Human actor, Vector3 bearing, out Vector3 point)
    {
        point = default;
        var capsule = actor.MasterCollider;
        if (!capsule) return false;
        Vector3 scale = capsule.transform.lossyScale;
        float size = Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
        float radius = size * Mathf.Max(capsule.radius, capsule.height * .5f) +
            Vector3.Distance(capsule.transform.TransformPoint(capsule.center), actor.ThingTransform.position) + .1f;
        if (!(radius >= .25f && radius <= 3f)) return false;
        var hatch = cabin.ThingTransform;
        Span<Vector3> sides = stackalloc Vector3[4];
        RankSides(hatch.rotation, bearing, sides);
        bool orbit = ship.RocketState == RocketState.InSpace;
        // Three distances per side. Prefer short exits on real launchpads.
        for (int i = 0; i < sides.Length * 3; i++)
        {
            Vector3 direction = sides[orbit ? i / 3 : i % sides.Length];
            float gap = 3.5f + (orbit ? i % 3 : i / sides.Length);
            Vector3 candidate = hatch.position + direction * gap;
            if (Physics.CheckSphere(candidate, radius, Physics.AllLayers, QueryTriggerInteraction.Ignore) ||
                !CanReach(ship, cabin, candidate, actor)) continue;
            point = candidate;
            return true;
        }
        return false;
    }

    private static Slot FreeSeat(Rocket ship)
    {
        // GetSeatSlot returns the first empty chair, even when it is broken.
        foreach (var part in ship.RocketNetwork.Internals)
            if (part is CrewModuleChair seat && seat && !seat.IsBeingDestroyed && !seat.IsBroken &&
                seat.RocketNetwork == ship.RocketNetwork && seat.Slots is { Count: > 0 } &&
                seat.Slots[0] is { } slot && slot.Parent == seat && slot.IsEmpty()) return slot;
        return null;
    }

    private EvaResult Transfer(Human actor, Rocket ship, bool board)
    {
        if (!Live || !GameManager.RunSimulation || NetworkManager.IsClient || !Ready(actor) || !CanVisit(ship))
            return EvaResult.Wait;
        var cabin = ship.RocketNetwork.CrewModule;
        if (cabin.IsBeingDestroyed || cabin.IsBroken) return EvaResult.Unavailable;
        if (board)
        {
            if (actor.ParentSlot != null || !Near(actor, cabin) || !CanReach(ship, cabin, actor.Position, actor))
                return EvaResult.Blocked;
            var slot = FreeSeat(ship);
            if (slot == null) return EvaResult.Full;
            OnServer.MoveToSlot(actor, slot);
            if (actor.ParentSlot != slot) return EvaResult.Wait;
            lock (walkers) walkers.Remove(actor);
            return EvaResult.Boarded;
        }
        // Keep reboarding available for a crew outside on an older save.
        if (ship.RocketState == RocketState.InSpace && !WorldManager.IsCreative()) return EvaResult.Unavailable;
        if (actor.ParentSlot?.Parent is not CrewModuleChair chair || !chair || chair.IsBeingDestroyed ||
            chair.RocketNetwork != ship.RocketNetwork || actor.ParentSlot.Get() != actor)
            return EvaResult.Wait;
        var center = cabin.ThingTransform.position;
        var bearing = ship.RocketState == RocketState.InSpace
            ? TideDestinationSky.Bearing(ship.CurrentNode.Id, center) : Vector3.zero;
        if (!FindExit(ship, cabin, actor, bearing, out var point)) return EvaResult.Obstructed;
        Vector3 toward = ExitHeading(bearing, center - point);
        Quaternion facing = toward.sqrMagnitude > .0001f ? Quaternion.LookRotation(toward) : Quaternion.identity;
        OnServer.MoveToWorld(actor, point, facing, Vector3.zero, Vector3.zero);
        if (actor.ParentSlot != null) return EvaResult.Wait;
        if (ship.RocketState == RocketState.InSpace)
            lock (walkers) walkers[actor] = ship;
        return EvaResult.Outside;
    }

    internal static void Receive(long sender, TideRocketEvaRequest request)
    {
        var self = active;
        if (self == null || !Live || !NetworkManager.IsServer || !GameManager.RunSimulation ||
            sender == -1 || request.RocketId == 0 || request.NodeId == 0) return;
        lock (self.requests)
            if (self.requests.Count < 64 && !self.requests.ContainsKey(sender)) self.requests.Add(sender, request);
    }

    internal static void Receive(long sender, TideRocketEvaReply message)
    {
        var self = active;
        if (self != null && Live && NetworkManager.IsClient && !GameManager.RunSimulation &&
            sender != -1 && HostId?.GetValue(null) is long host && sender == host)
            self.reply = message;
    }

    private void HandleRequests()
    {
        if (!NetworkManager.IsServer) return;
        KeyValuePair<long, TideRocketEvaRequest>[] queued;
        lock (requests)
        {
            if (requests.Count == 0) return;
            queued = new KeyValuePair<long, TideRocketEvaRequest>[requests.Count];
            ((ICollection<KeyValuePair<long, TideRocketEvaRequest>>)requests).CopyTo(queued, 0);
            requests.Clear();
        }
        foreach (var entry in queued)
        {
            if (cooldown.TryGetValue(entry.Key, out var end) && Time.unscaledTime < end) continue;
            Client sender = null;
            foreach (var client in NetworkBase.Clients)
                if (client != null && client.connectionId == entry.Key && !client.IsHost &&
                    client.state == ClientState.Ready && client.ClientId != 0) { sender = client; break; }
            if (sender == null) continue;
            cooldown[entry.Key] = Time.unscaledTime + .5f;
            Human actor = sender.RegisteredHuman;
            bool Valid(Human person) => Ready(person) && person.OrganBrain?.IsOnline == true &&
                person.OwnerClientId == sender.ClientId;
            if (!Valid(actor)) actor = Human.AllHumans.Find(Valid);
            if (!actor) continue;
            var request = entry.Value;
            var ship = Rocket.AllRockets.Find(r => r != null && r.ReferenceId == request.RocketId);
            var result = ship?.CurrentNode?.ReferenceId == request.NodeId
                ? Transfer(actor, ship, request.Board) : EvaResult.Wait;
            new TideRocketEvaReply { ActorId = actor.ReferenceId, Result = result }.SendToClient(sender);
        }
    }
}

// The request never supplies a player, seat, position, or velocity. Include
// the stop so a packet from a previous visit cannot eject the crew elsewhere.
public sealed class TideRocketEvaRequest : INetworkMessage
{
    internal long RocketId, NodeId;
    internal bool Board;
    public void Serialize(RocketBinaryWriter w) { w.WriteInt64(RocketId); w.WriteInt64(NodeId); w.WriteBoolean(Board); }
    public void Deserialize(RocketBinaryReader r) { RocketId = r.ReadInt64(); NodeId = r.ReadInt64(); Board = r.ReadBoolean(); }
    public void Process(long clientId) => TideRocketEva.Receive(clientId, this);
}

public sealed class TideRocketEvaReply : INetworkMessage
{
    internal long ActorId;
    internal EvaResult Result;
    public void Serialize(RocketBinaryWriter w) { w.WriteInt64(ActorId); w.WriteByte((byte)Result); }
    public void Deserialize(RocketBinaryReader r) { ActorId = r.ReadInt64(); Result = (EvaResult)r.ReadByte(); }
    public void Process(long clientId) => TideRocketEva.Receive(clientId, this);
}
