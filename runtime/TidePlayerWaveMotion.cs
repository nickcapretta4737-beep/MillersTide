using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Entities;
using UnityEngine;

namespace MillersTide;

internal static class TidePlayerWaveMotion
{
    internal const float MinimumTravel = 80f;
    internal const float MaximumTravel = 96f;
    // Allow the capped jetpack motor time to carry a full-pressure hit.
    internal const float MaximumDuration = 12f;
    internal const float JetDuration = .55f;
    internal const float JetSpeed = 18f;
    // Each client simulates its controlled character. Remote bodies are moved
    // by their owners through the authenticated hit messages.
    private static Surge active;

    private sealed class Surge
    {
        internal Human Owner;
        internal bool Indoor;
        internal long PlayerId;
        internal Rigidbody Body;
        internal Vector3 Origin, Direction;
        internal float Start, Range, Speed, Lift;
        internal float LastDistance, Stalled;
    }

    internal static void ResetSession()
    {
        active = null;
        TideThrowImpact.Reset();
    }

    internal static void Apply(Human player, Vector3 direction, float pressurePsi, long pass = 0)
    {
        if (!IsFree(player) || !(pressurePsi > 0f) || !float.IsFinite(pressurePsi) ||
            (direction != Vector3.right && direction != Vector3.left))
            return;

        Rigidbody body = MotionBody(player);
        // A remote player can reach shelter before the host's hit arrives.
        // Recheck before releasing a ladder or handhold.
        if (!body || !IsExposed(player))
            return;

        MovementController movement = player.MovementController;
        if (movement)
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
        Launch(player, body, direction, pass, false, Mathf.Lerp(MinimumTravel, MaximumTravel, strength),
            Mathf.Lerp(18f, 20f, strength), Mathf.Lerp(7f, 9f, strength));
    }

    internal static bool ApplyBreach(Human player, Vector3 direction, long pass)
    {
        if (!IsFree(player)) return false;
        Rigidbody body = MotionBody(player);
        if (!body) return false;
        return Launch(player, body, direction, pass, true, JetSpeed * JetDuration, JetSpeed, 0f);
    }

    private static bool Launch(Human player, Rigidbody body, Vector3 direction, long pass,
        bool indoor, float range, float speed, float lift)
    {
        if (!float.IsFinite(body.position.sqrMagnitude) || WorldManager.IsGamePaused ||
            GameManager.GameState != GameState.Running) return false;
        var surge = new Surge
        {
            Owner = player, Indoor = indoor,
            PlayerId = player.ReferenceId, Body = body, Origin = body.position, Direction = direction,
            Start = Time.fixedTime, Range = range, Speed = speed, Lift = lift
        };
        // Deliver the hit immediately, before pressure damage can disable
        // the controller. The post-physics hook carries it through braking.
        if (!Drive(surge, 0f)) return false;
        active = surge;
        TideThrowImpact.Start(player, direction, pass, breach: indoor);
        return true;
    }

    private static bool IsFree(Human player) =>
        WorldManager.CurrentWorldId == TidePlugin.WorldId && player && player.HasAuthority &&
        !player.IsDead && !player.IsBeingDestroyed && (!player.IsForceKinematic || player.IsRagdoll) &&
        player.ParentSlot == null && !player.Joint && !player.IsBeingDragged && player.GridController == GridController.World;

    private static Rigidbody MotionBody(Human player)
    {
        Rigidbody root = player.ActiveRigidbody;
        if (root && !root.isKinematic && (root.detectCollisions || player.IsRagdoll)) return root;
        if (player.IsRagdoll && player.RagdollParts != null)
            foreach (var part in player.RagdollParts)
                if (part?.Rigidbody && !part.Rigidbody.isKinematic) return part.Rigidbody;
        return null;
    }

    private static bool IsExposed(Human player)
    {
        var world = GridController.World;
        var rooms = world?.RoomController;
        Vector3 center = player.CenterPosition;
        if (rooms == null || player.GridController != world || !float.IsFinite(center.sqrMagnitude))
            return false;

        // The cached player.Room can still be the room they left. Check
        // the live grid at both ends of the body before accepting the hit.
        // On a floor or doorway seam, the occupied cell and body center can disagree.
        var occupied = player.WorldGrid;
        var middle = new WorldGrid(center);
        return !Enclosed(rooms, occupied) && (middle == occupied || !Enclosed(rooms, middle));
    }

    private static bool Enclosed(RoomController rooms, WorldGrid cell) =>
        RoomController.IsRoomValid(rooms.GetRoom(cell)) ||
        (Cell.IsInCrewModule(cell, out var cabin) && !cabin.IsOpen);

    internal static bool CarriedByCrest(Human player) =>
        active is { Indoor: false } && ReferenceEquals(active.Owner, player);

    // MovementController is deregistered while stunned. The game manager
    // finishes both the character motor and the separate body physics here.
    internal static void AfterPhysics()
    {
        if (active != null) Advance(active.Owner);
    }

    internal static bool Advance(Human player)
    {
        var surge = active;
        if (surge == null || !ReferenceEquals(player, surge.Owner)) return false;
        if (!IsFree(player) || player.ReferenceId != surge.PlayerId)
            return Cancel(player);
        float elapsed = Time.fixedTime - surge.Start;
        MovementController movement = player.MovementController;
        if (movement && movement.ControlMode is MovementController.Mode.Seated or MovementController.Mode.CryoTube or
                MovementController.Mode.Grab or MovementController.Mode.Ladder ||
            elapsed < 0f || elapsed > MaximumDuration)
            return Cancel(player);
        if (GameManager.GameState != GameState.Running || WorldManager.IsGamePaused)
            return false;

        Rigidbody body = MotionBody(player);
        if (!body || body != surge.Body || (!surge.Indoor && !IsExposed(player)) ||
            (surge.Indoor && Cell.IsInCrewModule(player.WorldGrid, out _)))
            return Cancel(player);

        float distance = Vector3.Dot(body.position - surge.Origin, surge.Direction);
        if (!float.IsFinite(distance)) return Cancel(player);
        if (distance >= surge.Range || surge.Indoor && elapsed >= JetDuration)
        {
            // The player can still coast into a wall after the jet lets go.
            active = null;
            return false;
        }

        // Also stop if already wedged against scenery with no new collision event.
        surge.Stalled = distance - surge.LastDistance < Time.fixedDeltaTime ? surge.Stalled + Time.fixedDeltaTime : 0f;
        surge.LastDistance = distance;
        if (surge.Stalled > 0.15f || !Drive(surge, Mathf.Max(distance, elapsed * surge.Speed)))
            return Cancel(player);
        return true;
    }

    private static bool Drive(Surge surge, float liftDistance)
    {
        Human player = surge.Owner;
        Rigidbody body = surge.Body;
        Vector3 velocity = body.velocity;
        float limit = player.MaxMovementSpeed;
        if (!float.IsFinite(velocity.sqrMagnitude) || !float.IsFinite(limit) || limit <= 0f)
            return false;

        float forward = Vector3.Dot(velocity, surge.Direction);
        Vector3 change;
        if (surge.Indoor)
        {
            // Reserve the existing vertical and sideways speed. The jet
            // through a door must never turn into a second buoyancy motor.
            float sideSpeed = (velocity - surge.Direction * forward).sqrMagnitude;
            float available = Mathf.Sqrt(Mathf.Max(0f, limit * limit - sideSpeed));
            change = surge.Direction * Mathf.Max(0f, System.Math.Min(available, surge.Speed) - forward);
        }
        else
        {
            float lift = surge.Lift * (1f - 2f * Mathf.Clamp01(liftDistance / surge.Range));
            Vector3 target = velocity + surge.Direction * Mathf.Max(0f, surge.Speed - forward) +
                Vector3.up * Mathf.Max(0f, lift - velocity.y);
            change = Vector3.ClampMagnitude(target, limit) - velocity;
        }
        if (change.sqrMagnitude <= .0001f) return true;

        // Change velocity once, leaving positions, gravity and collisions to
        // PhysX. A queued AddForce isn't reflected in velocity until simulation
        // and would stack with the first correction on the next fixed tick.
        body.velocity += change;
        if (player.IsRagdoll && player.RagdollParts != null)
        {
            foreach (var part in player.RagdollParts)
            {
                var limb = part?.Rigidbody;
                if (limb && !limb.isKinematic && limb != body) limb.velocity += change;
            }
        }
        return true;
    }

    // The native controller reports both new and continuing contacts here.
    // Ignore the floor under the player's feet as the crest lifts them off.
    internal static void OnContact(MovementController __instance, Collision __0)
    {
        Human player = __instance.parentEntity;
        TideThrowImpact.Contact(player, __0);
        var surge = active;
        if (!player || surge == null || !ReferenceEquals(player, surge.Owner))
            return;
        for (int i = 0; i < __0.contactCount; i++)
        {
            Vector3 normal = __0.GetContact(i).normal;
            if (Vector3.Dot(normal, surge.Direction) < -0.5f || !surge.Indoor && normal.y < -0.5f)
            {
                Cancel(player);
                return;
            }
        }
    }

    private static bool Cancel(Human player)
    {
        active = null;
        TideThrowImpact.Stop(player);
        return false;
    }
}
