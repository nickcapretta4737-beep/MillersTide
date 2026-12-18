using System.Runtime.CompilerServices;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Entities;
using UnityEngine;

namespace MillersTide;

internal static class TidePlayerWaveMotion
{
    internal const float MinimumTravel = 60f;
    private const float MaximumTravel = 72f;
    private const float MaximumDuration = 10f;
    private static ConditionalWeakTable<Human, Surge> surges = new();

    private sealed class Surge
    {
        internal long PlayerId;
        internal Rigidbody Body;
        internal Vector3 Origin, Direction;
        internal float Start, Range, Speed, Lift;
        internal float LastDistance, Stalled;
    }

    internal static void ResetSession() => surges = new();

    internal static void Apply(Human player, Vector3 direction, float pressurePsi)
    {
        if (!IsFree(player) || !(pressurePsi > 0f) || !float.IsFinite(pressurePsi) ||
            (direction != Vector3.right && direction != Vector3.left))
            return;

        Rigidbody body = player.ActiveRigidbody;
        // A remote player can reach shelter before the host's hit arrives.
        // Recheck before releasing a ladder or handhold.
        if (!body || body.isKinematic || !float.IsFinite(body.position.sqrMagnitude) || !IsExposed(player))
            return;

        MovementController movement = player.MovementController;
        if (movement && movement.controllingBody == body)
        {
            var mode = movement.ControlMode;
            if (mode is MovementController.Mode.Seated or MovementController.Mode.CryoTube)
                return;
            if (mode is MovementController.Mode.Grab or MovementController.Mode.Ladder)
                movement.ControlMode = MovementController.Mode.Animation;
        }

        // The host already confirmed exposure, including for the owning remote client.
        // Track actual forward travel. A single ballistic kick is clipped by the
        // character speed limit and loses most of its range to swimming drag.
        float strength = Mathf.Sqrt(Mathf.Clamp01(pressurePsi / TideSchedule.PressurePsi));
        surges.Remove(player);
        surges.Add(player, new Surge
        {
            PlayerId = player.ReferenceId, Body = body, Origin = body.position, Direction = direction,
            Start = Time.fixedTime, Range = Mathf.Lerp(MinimumTravel, MaximumTravel, strength),
            Speed = Mathf.Lerp(15f, 17f, strength), Lift = Mathf.Lerp(6f, 9f, strength)
        });
    }

    private static bool IsFree(Human player) =>
        WorldManager.CurrentWorldId == TidePlugin.WorldId && player && player.HasAuthority &&
        !player.IsDead && !player.IsBeingDestroyed && !player.IsForceKinematic &&
        player.ParentSlot == null && !player.Joint && !player.IsBeingDragged;

    private static bool IsExposed(Human player)
    {
        var world = GridController.World;
        var rooms = world?.RoomController;
        Vector3 center = player.CenterPosition;
        if (rooms == null || player.GridController != world || !float.IsFinite(center.sqrMagnitude) ||
            RoomController.IsRoomValid(player.Room))
            return false;

        // On a floor or doorway seam, the occupied cell and body center can disagree.
        var occupied = player.WorldGrid;
        var middle = new WorldGrid(center);
        return !Enclosed(rooms, occupied) && (middle == occupied || !Enclosed(rooms, middle));
    }

    private static bool Enclosed(RoomController rooms, WorldGrid cell) =>
        RoomController.IsRoomValid(rooms.GetRoom(cell)) ||
        (Cell.IsInCrewModule(cell, out var cabin) && !cabin.IsOpen);

    // Called after native movement on the machine that owns this player. While
    // carried, use the breaking water's current instead of the gentle swim forces.
    internal static bool Advance(MovementController movement)
    {
        Human player = movement.parentEntity;
        if (!player || !surges.TryGetValue(player, out var surge))
            return false;

        Rigidbody body = movement.controllingBody;
        float elapsed = Time.fixedTime - surge.Start;
        if (!IsFree(player) ||
            player.ReferenceId != surge.PlayerId || !body || body != surge.Body || body != player.ActiveRigidbody ||
            body.isKinematic || !movement.enabled || movement.ControlMode is MovementController.Mode.Seated or
                MovementController.Mode.CryoTube or MovementController.Mode.Grab or MovementController.Mode.Ladder ||
            elapsed < 0f || elapsed > MaximumDuration)
            return Cancel(player);
        if (GameManager.GameState != GameState.Running || WorldManager.IsGamePaused)
            return false;

        if (!IsExposed(player))
            return Cancel(player);

        float distance = Vector3.Dot(body.position - surge.Origin, surge.Direction);
        if (!float.IsFinite(distance) || distance >= surge.Range)
            return Cancel(player);

        // Also stop if already wedged against scenery with no new collision event.
        surge.Stalled = distance - surge.LastDistance < Time.fixedDeltaTime ? surge.Stalled + Time.fixedDeltaTime : 0f;
        surge.LastDistance = distance;
        if (surge.Stalled > 0.15f)
            return Cancel(player);

        Vector3 velocity = body.velocity;
        float limit = player.MaxMovementSpeed;
        if (!float.IsFinite(velocity.sqrMagnitude) || !float.IsFinite(limit) || limit <= 0f)
            return Cancel(player);

        // A glancing obstruction can slow forward progress without stopping the
        // throw. Let lift expire at least as fast as on an unobstructed path.
        float liftDistance = Mathf.Max(distance, elapsed * surge.Speed);
        float lift = surge.Lift * (1f - 2f * Mathf.Clamp01(liftDistance / surge.Range));
        float forwardGap = Mathf.Max(0f, surge.Speed - Vector3.Dot(velocity, surge.Direction));
        float liftGap = Mathf.Max(0f, lift - velocity.y);
        Vector3 target = velocity + surge.Direction * forwardGap + Vector3.up * liftGap;
        Vector3 impulse = Vector3.ClampMagnitude(target, limit) - velocity;
        if (impulse.sqrMagnitude > 0.0001f)
            body.AddForce(impulse, ForceMode.VelocityChange);
        return true;
    }

    // The native controller reports both new and continuing contacts here.
    // Ignore the floor under the player's feet as the crest lifts them off.
    internal static void OnContact(MovementController __instance, Collision __0)
    {
        Human player = __instance.parentEntity;
        if (!player || !surges.TryGetValue(player, out var surge))
            return;
        for (int i = 0; i < __0.contactCount; i++)
        {
            Vector3 normal = __0.GetContact(i).normal;
            if (Vector3.Dot(normal, surge.Direction) < -0.5f || normal.y < -0.5f)
            {
                surges.Remove(player);
                return;
            }
        }
    }

    private static bool Cancel(Human player)
    {
        surges.Remove(player);
        return false;
    }
}
