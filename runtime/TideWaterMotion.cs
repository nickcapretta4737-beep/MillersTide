using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Inventory;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.UI;
using CharacterCustomisation;
using HarmonyLib;
using UnityEngine;

namespace MillersTide;

internal sealed class TideWaterMotion : IDisposable
{
    private const float SurfaceInset = 0.02f;
    private const float ImmersionRate = 5f;
    private const float GroundSpeedLoss = 0.56f;
    private const float MaximumSwimSpeed = 1.8f;
    private const float VerticalSwimAcceleration = 9f;
    private const float MaximumBuoyancy = 1.30f;
    private const float FlowDepth = 1.8f;
    private const float RemoteFootClearance = 0.10f;
    private readonly Harmony patches = new(TidePlugin.ModId + ".watermotion");
    private static ConditionalWeakTable<Human, ImmersionSample> samples = new();
    private static Func<MovementController, bool> nearGround;
    private static Func<MovementController, bool> onGround;
    private static Func<Vector3, TideSwimSurf.Sample> sampleSurf;

    internal TideWaterMotion(Func<Vector3, TideSwimSurf.Sample> surfSampler)
    {
        var physics = AccessTools.DeclaredMethod(typeof(MovementController), nameof(MovementController.PhysicsUpdate), Type.EmptyTypes);
        var movement = AccessTools.DeclaredMethod(typeof(MovementController), "MovementHandler", Type.EmptyTypes);
        var groundContact = AccessTools.PropertyGetter(typeof(MovementController), "NearGround");
        var grounded = AccessTools.PropertyGetter(typeof(MovementController), "IsGround");
        if (physics == null || movement == null || groundContact == null || grounded == null)
            throw new MissingMethodException("Stationeers' player movement methods could not be found.");

        try
        {
            nearGround = (Func<MovementController, bool>)groundContact.CreateDelegate(typeof(Func<MovementController, bool>));
            onGround = (Func<MovementController, bool>)grounded.CreateDelegate(typeof(Func<MovementController, bool>));
            patches.Patch(physics, postfix: new HarmonyMethod(typeof(TideWaterMotion), nameof(ApplyWaterMotion)));
            patches.Patch(movement, transpiler: new HarmonyMethod(typeof(TideWaterMotion), nameof(UseWadingSpeed)));
            var dynamicPhysics = AccessTools.DeclaredMethod(typeof(DynamicThing), nameof(DynamicThing.PhysicsUpdate), Type.EmptyTypes);
            if (dynamicPhysics != null)
                patches.Patch(dynamicPhysics, transpiler: new HarmonyMethod(typeof(TideWaterMotion), nameof(FilterFloodAir)));
            var contacts = AccessTools.DeclaredMethod(typeof(MovementController), "AddContacts", new[] { typeof(Collision) });
            if (contacts != null)
                patches.Patch(contacts, postfix: new HarmonyMethod(typeof(TidePlayerWaveMotion), nameof(TidePlayerWaveMotion.OnContact)));
            sampleSurf = surfSampler;
        }
        catch
        {
            patches.UnpatchSelf();
            throw;
        }
    }

    // DynamicThing.PhysicsUpdate blends velocity toward the gas flow (including
    // storm wind) before it skips entity buoyancy. Gate that single read only:
    // never change the player's AtmosControl field or the room's actual pressure.
    private static IEnumerable<CodeInstruction> FilterFloodAir(IEnumerable<CodeInstruction> instructions)
    {
        var field = AccessTools.DeclaredField(typeof(DynamicThing), nameof(DynamicThing.AtmosControl));
        var result = new List<CodeInstruction>(instructions);
        int index = result.FindIndex(instruction => instruction.LoadsField(field));
        if (index < 0 || index + 1 >= result.Count ||
            (result[index + 1].opcode != OpCodes.Brfalse_S && result[index + 1].opcode != OpCodes.Brfalse) ||
            index != result.FindLastIndex(instruction => instruction.LoadsField(field)))
        {
            Debug.LogWarning("Miller's Tide could not identify the atmospheric velocity check. Keeping native air movement.");
            return result;
        }
        result.Insert(index + 1, new CodeInstruction(OpCodes.Ldarg_0));
        result.Insert(index + 2, new CodeInstruction(OpCodes.Call,
            AccessTools.DeclaredMethod(typeof(TideWaterMotion), nameof(AllowAirMotion))));
        return result;
    }

    private static bool AllowAirMotion(bool enabled, DynamicThing thing)
    {
        if (!enabled || thing is not Human player || !player || !player.MovementController)
            return enabled;
        MovementController movement = player.MovementController;
        return !CanApply(player, movement, movement.controllingBody) || !GetWaterState(player).SwimmingInFlood;
    }

    private static IEnumerable<CodeInstruction> UseWadingSpeed(IEnumerable<CodeInstruction> instructions)
    {
        var groundSpeed = AccessTools.DeclaredField(typeof(MovementController), nameof(MovementController.characterMaxSpeed));
        var wadingSpeed = AccessTools.DeclaredMethod(typeof(TideWaterMotion), nameof(ScaleGroundSpeed));
        var result = new List<CodeInstruction>(instructions);
        int index = result.FindIndex(instruction => instruction.LoadsField(groundSpeed));
        if (index < 0 || index != result.FindLastIndex(instruction => instruction.LoadsField(groundSpeed)))
            throw new InvalidOperationException("Stationeers changed the ground movement speed calculation.");

        result.Insert(index + 1, new CodeInstruction(OpCodes.Ldarg_0));
        result.Insert(index + 2, new CodeInstruction(OpCodes.Call, wadingSpeed));
        return result;
    }

    private static float ScaleGroundSpeed(float stockSpeed, MovementController movement)
    {
        Human player = movement.parentEntity;
        Rigidbody body = movement.controllingBody;
        return CanApply(player, movement, body)
            ? stockSpeed * (1f - GroundSpeedLoss * SmoothImmersion(GetWaterState(player).Immersion))
            : stockSpeed;
    }

    private static void ApplyWaterMotion(MovementController __instance)
    {
        if (TidePlayerWaveMotion.Advance(__instance))
            return;
        TideGaleJetpack.Apply(__instance);
        Human player = __instance.parentEntity;
        Rigidbody body = __instance.controllingBody;
        if (!CanApply(player, __instance, body))
            return;

        ImmersionSample water = GetWaterState(player);
        float immersed = water.Immersion;
        if (immersed <= 0f || !float.IsFinite(body.velocity.sqrMagnitude))
            return;

        float grip = SmoothImmersion(immersed);
        float swimming = SwimAmount(immersed);
        float waveGrip = SmoothImmersion((immersed - 0.18f) / 0.57f) * water.SurfaceCoupling;
        bool localWater = !water.Ocean;
        float gravity = -Physics.gravity.y;
        // The movement controller also applies the room gravity correction
        // near the floor while DynamicThing.Room catches up with the grid.
        if (player.Room != null ? player.AddExtraGravity : localWater && nearGround(__instance))
            gravity -= WorldManager.EarthGravityOffset.y;

        Vector3 velocity = body.velocity;
        Vector3 desiredSwim = Vector3.zero;
        float verticalStroke = 0f;
        if (swimming > 0f && CanReadSwimInput(player))
        {
            // The walking motor stops providing horizontal input once the player leaves the ground.
            if (!nearGround(__instance))
            {
                var direction = new Vector3(KeyManager.GetRightAxis(), 0f, KeyManager.GetForwardAxis());
                desiredSwim = player.CharacterRotationY.TransformDirection(Vector3.ClampMagnitude(direction, 1f)) *
                    (MaximumSwimSpeed * swimming);
            }
            float ascend = Mathf.Clamp01(Mathf.Abs(KeyManager.GetAscend()));
            float descend = Mathf.Clamp01(Mathf.Abs(KeyManager.GetDescend()));
            // The native motor already handles a jump or step off the floor.
            if (localWater && (onGround(__instance) || __instance.IsSteppingUp))
                ascend = 0f;
            verticalStroke = (ascend - descend) * VerticalSwimAcceleration * swimming;
        }

        var planarVelocity = new Vector3(velocity.x, 0f, velocity.z);
        Vector3 targetVelocity = desiredSwim + waveGrip * water.Surf.Current;
        if (water.Ocean)
            targetVelocity += water.Current * swimming;
        Vector3 acceleration = (targetVelocity - planarVelocity) * (4.6f * grip);
        float surfaceVelocity = waveGrip * water.Surf.VerticalSpeed;
        if (water.Ocean)
            surfaceVelocity += water.Updraft * swimming;
        // Only the open ocean gets extra lift. A doorway or broken wall
        // can remove native room membership while a base is still flooded.
        float buoyancy = localWater ? 1f : MaximumBuoyancy;
        acceleration.y = Mathf.Max(0f, gravity) * buoyancy * grip + verticalStroke -
            (velocity.y - surfaceVelocity) * (2.6f * grip);
        // Native DynamicThing buoyancy excludes entities. Only this owner applies the player force.
        body.AddForce(acceleration, ForceMode.Acceleration);
    }

    private static bool CanApply(Human player, MovementController movement, Rigidbody body) =>
        IsMillerRunning() && IsFreeSwimmer(player, movement) && player.HasAuthority && movement.enabled &&
        body && !body.isKinematic && body.useGravity && WorldManager.HasGravityAtHeight(body.position.y);

    private static bool IsMillerRunning() => WorldManager.CurrentWorldId == TidePlugin.WorldId &&
        GameManager.GameState == GameState.Running && !WorldManager.IsGamePaused;

    private static bool IsFreeSwimmer(Human player, MovementController movement) =>
        CanSwim(player) && movement && movement.ControlMode == MovementController.Mode.Animation;

    private static bool CanSwim(Human player) => player && player.State == EntityState.Alive &&
        !player.IsBeingDestroyed && player.ParentSlot == null && !player.Joint && !player.IsBeingDragged;

    internal static float SwimPoseWeight(Human player)
    {
        if (!IsMillerRunning() || !CanSwim(player))
            return 0f;

        if (player.HasAuthority)
        {
            MovementController movement = player.MovementController;
            if (!IsFreeSwimmer(player, movement) || onGround == null || onGround(movement))
                return 0f;
            return SwimAmount(GetWaterState(player).Immersion);
        }

        // Remote characters play replicated movement modes without updating their local ground-contact cache.
        Animator animator = player.Animator;
        if (!animator || animator.GetInteger(MovementController.ControlModeHash) != (int)MovementController.Mode.Animation)
            return 0f;
        ImmersionSample water = GetWaterState(player);
        float weight = SwimAmount(water.Immersion);
        if (weight <= 0f)
            return 0f;
        if (water.FootProbeFrame != water.Frame)
        {
            water.FootProbeFrame = water.Frame;
            water.FeetSupported = player.IsGrounded(player.AllButPlayerImmune, RemoteFootClearance);
        }
        return water.FeetSupported ? 0f : weight;
    }

    internal static bool IsInWater(Human player, Vector3 point) =>
        IsMillerRunning() && TryGetImmersion(player, point, out _);

    // A null liquid on success means the virtual sea. A real flooded cell
    // keeps its own composition and temperature, even below sea level.
    internal static bool TryGetImmersion(Human player, Vector3 point, out Atmosphere liquid)
    {
        liquid = null;
        GridController world = GridController.World;
        RoomController rooms = world?.RoomController;
        if (!player || rooms == null || player.GridController != world ||
            !float.IsFinite(point.sqrMagnitude))
            return false;

        var grid = new WorldGrid(point);
        if (Cell.IsInCrewModule(grid, out var cabin) && !cabin.IsOpen)
            return false;

        Room room = OccupiedRoom(rooms, player, grid);
        if (!ReferenceEquals(room, rooms.GetRoom(grid))) return false;
        float sea = TideLunar.WaterLevelAt(point);
        if (room == null && point.y < sea + TideSurfProfile.MaximumCrest &&
            (point.y < sea - TideSurfProfile.MaximumCrest ||
             point.y < sea + (sampleSurf?.Invoke(point).Height ?? 0f)))
            return true;

        liquid = AtmosphericsController.World?.GetAtmosphereLocal(grid, allowCrewModules: false);
        return point.y < LiquidSurface(liquid, grid.Value);
    }

    private static bool CanReadSwimInput(Human player) =>
        player.IsLocalPlayer && !GameManager.IsBatchMode && InventoryManager.EnablePlayerKeys &&
        InventoryManager.AllowMouseControl && KeyManager.InputState == KeyInputState.Game && !Cursor.visible &&
        !InputWindowBase.IsInputWindow && !CharacterCustomisationManager.IsSceneLoaded && !Stationpedia.IsOpenAndLocked;

    private static ImmersionSample GetWaterState(Human player)
    {
        ImmersionSample sample = samples.GetValue(player, static _ => new ImmersionSample());
        int frame = GameManager.FixedUpdateFrame;
        if (sample.Frame == frame)
            return sample;

        Room previousRoom = sample.Room;
        float measured = MeasureImmersion(player, sample, out sample.Surf, out sample.SurfaceCoupling);
        // Catch the knee-deep leading edge before displaced air can launch a
        // wading player. Keep the guard through surface bobbing and release it
        // when only the feet remain wet, independent of the eased swim pose.
        sample.SwimmingInFlood = !sample.Ocean && measured >= 0.25f;
        // Ease entry, but drop any excess lift immediately when a room drains.
        // A player crossing an airlock cannot bring the outside water level in.
        float previous = frame == sample.Frame + 1 && ReferenceEquals(previousRoom, sample.Room)
            ? sample.Immersion : 0f;
        sample.Immersion = measured <= 0f || (!sample.Ocean && measured < previous)
            ? measured : Mathf.MoveTowards(previous, measured, ImmersionRate * Time.fixedDeltaTime);
        sample.Frame = frame;
        return sample;
    }

    private static float MeasureImmersion(Human player, ImmersionSample sample, out TideSwimSurf.Sample surf, out float surfaceCoupling)
    {
        sample.Ocean = false;
        sample.Room = null;
        surf = default;
        surfaceCoupling = 0f;
        GridController world = GridController.World;
        RoomController rooms = world?.RoomController;
        if (rooms == null || player.GridController != world || !player.MasterCollider)
            return 0f;

        Bounds bounds = player.MasterCollider.bounds;
        Vector3 center = bounds.center;
        float bottom = bounds.min.y + SurfaceInset;
        float top = bounds.max.y - SurfaceInset;
        if (!(top - bottom > SurfaceInset) || !float.IsFinite(top - bottom) || !float.IsFinite(center.sqrMagnitude))
            return 0f;

        WorldGrid centerGrid = new(center);
        if (Cell.IsInCrewModule(centerGrid, out var cabin) && !cabin.IsOpen)
            return 0f;

        sample.Room = OccupiedRoom(rooms, player, centerGrid);
        float nativeBottom = bottom;
        var atmospheres = AtmosphericsController.World;
        float sea = TideLunar.WaterLevelAt(center);
        // A submerged room can lose its Room while the doors are open. Local
        // liquid at the swimmer's center takes precedence over the virtual sea.
        if (sample.Room == null && bottom < sea + TideSurfProfile.MaximumCrest &&
            center.y >= LiquidSurface(atmospheres, centerGrid.Value))
        {
            var waves = sampleSurf?.Invoke(center) ?? default;
            float oceanSurface = sea + waves.Height;
            if (oceanSurface > bottom)
            {
                surf = waves;
                sample.Ocean = true;
                if (TideSchedule.OceanFrame is { } frame)
                {
                    sample.Current = TideLunar.Flow(center, frame);
                    sample.Updraft = 2.8f * TideVents.Heat(center);
                }
                else
                {
                    sample.Current = default;
                    sample.Updraft = 0f;
                }
                nativeBottom = Mathf.Min(oceanSurface, top);
                surfaceCoupling = 1f - SmoothImmersion((oceanSurface - top) / FlowDepth);
            }
        }

        float wetLength = nativeBottom - bottom;
        if (atmospheres != null && nativeBottom < top)
        {
            var first = new WorldGrid(new Vector3(center.x, nativeBottom + SurfaceInset, center.z));
            for (Grid3 grid = first.Value; grid.ToVector3().y - 1f < top; grid += Grid3.Up)
            {
                // A collider can cross a cell boundary at a floor or ceiling.
                // Never borrow floodwater from the compartment on the other side.
                if (!ReferenceEquals(sample.Room, rooms.GetRoom(new WorldGrid(grid)))) continue;
                float cellBottom = grid.ToVector3().y - 1f;
                float waterSurface = LiquidSurface(atmospheres, grid);
                wetLength += Mathf.Max(0f, Mathf.Min(top, waterSurface) - Mathf.Max(nativeBottom, cellBottom));
            }
        }

        return Mathf.Clamp01(wetLength / (top - bottom));
    }

    // Cells can briefly disagree at doorways or while a room is being rebuilt.
    // Like the native ocean, wait for all room references to clear before
    // allowing outdoor surf, currents and vent updrafts to act on the player.
    private static Room OccupiedRoom(RoomController rooms, Human player, WorldGrid probe) =>
        rooms.GetRoom(player.WorldGrid) ?? player.Room ?? rooms.GetRoom(player.CenterPosition) ?? rooms.GetRoom(probe);

    internal static float LiquidSurface(AtmosphericsController atmospheres, Grid3 grid) =>
        LiquidSurface(atmospheres?.GetAtmosphereLocal(new WorldGrid(grid), allowCrewModules: false), grid);

    private static float LiquidSurface(Atmosphere atmosphere, Grid3 grid)
    {
        if (atmosphere == null || atmosphere.BeingDestroyed || atmosphere.TotalVolumeLiquids <= LiquidSolver.RenderThreshold(atmosphere))
            return float.NegativeInfinity;

        float ratio = atmosphere.LiquidVolumeRatio;
        return float.IsFinite(ratio) ? grid.ToVector3().y - 1f + 2f * Mathf.Clamp01(ratio) : float.NegativeInfinity;
    }

    private static float SwimAmount(float immersion) => SmoothImmersion((immersion - 0.50f) / 0.35f);

    private static float SmoothImmersion(float value)
    {
        value = Mathf.Clamp01(value);
        return value * value * (3f - 2f * value);
    }

    public void Dispose()
    {
        patches.UnpatchSelf();
        nearGround = null;
        onGround = null;
        sampleSurf = null;
        samples = new();
    }

    private sealed class ImmersionSample
    {
        internal int Frame = int.MinValue;
        internal int FootProbeFrame = int.MinValue;
        internal bool FeetSupported;
        internal float Immersion;
        internal TideSwimSurf.Sample Surf;
        internal float SurfaceCoupling;
        internal bool Ocean, SwimmingInFlood;
        internal Room Room;
        internal Vector3 Current;
        internal float Updraft;
    }
}
