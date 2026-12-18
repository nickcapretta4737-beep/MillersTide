using System.Runtime.CompilerServices;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Items;
using UnityEngine;
using Weather;

namespace MillersTide;

internal static class TideGaleJetpack
{
    private sealed class Gust
    {
        internal float Last = float.NegativeInfinity;
        internal float Next;
    }

    private static readonly ConditionalWeakTable<Human, Gust> gusts = new();

    // Called after the movement controller has applied thrust and stabilization.
    // The player owner simulates the throw. Ordinary storm wind still supplies the drag.
    internal static void Apply(MovementController movement)
    {
        if (!TideDawnStorm.IsActive || GameManager.GameState != GameState.Running || WorldManager.IsGamePaused ||
            !movement || !movement.enabled || movement.ControlMode is not
                (MovementController.Mode.Jetpack or MovementController.Mode.JetpackGravity))
            return;

        Human player = movement.parentEntity;
        Rigidbody body = movement.controllingBody;
        if (!player || !player.HasAuthority || player.State != EntityState.Alive || player.IsBeingDestroyed ||
            player.ParentSlot != null || player.Joint || player.IsBeingDragged || player.IsForceKinematic ||
            (!player.IsLocalPlayer && player.OrganBrain?.IsOnline != true) ||
            !body || body.isKinematic || player.ActiveRigidbody != body)
            return;

        float now = Time.fixedTime;
        Gust gust = gusts.GetValue(player, static _ => new Gust());
        if (now >= gust.Last && now < gust.Next)
            return;

        if (!player.TryGetJetpack(out Jetpack pack) || !pack || !pack.JetPackActivate || !pack.HasPropellent)
            return;
        // With stabilization off an airborne pilot can coast between burns.
        int emission = pack.CurrentEmission;
        if ((emission <= 0 || (emission & (int)Jetpack.Emission.ClearAll) != 0) &&
            (!player.MasterCollider || player.IsGrounded(player.AllButPlayerImmune)))
            return;

        Vector3 point = player.CenterPosition;
        var world = GridController.World;
        if (world?.RoomController == null || player.GridController != world || !float.IsFinite(point.sqrMagnitude) ||
            WeatherManager.IsAboveStormHeight(point.y) || !WorldManager.HasGravityAtHeight(point.y) ||
            !player.CanBeExposedToStorm() || RoomController.IsRoomValid(world.RoomController.GetRoom(point)) ||
            Cell.IsInCrewModule(new WorldGrid(point), out _) || TideWaterMotion.IsInWater(player, point) ||
            !TideWind.TryGetDownwind(out Vector3 downwind) || TideTerrainShelter.BlocksWave(point, -downwind))
            return;

        float wind = TideGaleWind.Speed;
        float limit = player.MaxMovementSpeed;
        Vector3 velocity = body.velocity;
        if (!float.IsFinite(velocity.sqrMagnitude) || !float.IsFinite(wind) || wind <= 0f ||
            !float.IsFinite(limit) || limit <= 0f)
            return;

        // Repeated gusts close only the remaining speed gap. Never stack full
        // impulses on a pilot already being swept downwind or launched by a wave.
        float strength = Mathf.InverseLerp(TideGaleWind.Sustained, TideGaleWind.Peak, wind);
        float speed = Mathf.Lerp(16f, 24f, strength);
        float lift = Mathf.Lerp(3f, 5f, strength);
        float horizontal = Mathf.Clamp(speed - Vector3.Dot(velocity, downwind), 0f, speed + 4f);
        float vertical = Mathf.Clamp(lift - velocity.y, 0f, lift);
        Vector3 target = velocity + downwind * horizontal + Vector3.up * vertical;
        Vector3 impulse = Vector3.ClampMagnitude(target, Mathf.Max(limit, velocity.magnitude)) - velocity;
        if (impulse.sqrMagnitude > 0.0001f)
            body.AddForce(impulse, ForceMode.VelocityChange);
        gust.Last = now;
        gust.Next = now + Mathf.Lerp(2.8f, 1.6f, strength);
    }
}
