using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Util;
using HarmonyLib;
using UnityEngine;

namespace MillersTide;

internal sealed class TideAsteroidGravity : IDisposable
{
    private const float Earth = 9.81f;
    private const float SurfaceGravity = 0.05f * Earth;
    private const float FullReach = 12f;
    private const float OuterReach = 24f;
    private readonly Harmony patches = new(TidePlugin.ModId + ".asteroidGravity");

    internal TideAsteroidGravity()
    {
        try
        {
            MethodInfo Method(Type type, string name) => AccessTools.DeclaredMethod(type, name)
                ?? throw new MissingMethodException(type.FullName, name);
            HarmonyMethod Hook(string name) => new(typeof(TideAsteroidGravity), name);
            patches.Patch(Method(typeof(DynamicThing), nameof(DynamicThing.PhysicsUpdate)), postfix: Hook(nameof(Pull)));
            patches.Patch(Method(typeof(Human), "CacheGForce"), postfix: Hook(nameof(ReadGravity)));
            patches.Patch(Method(typeof(MovementController), "LockToGround"), transpiler: Hook(nameof(GroundForces)));
            patches.Patch(Method(typeof(MovementController), "HandleJump"), transpiler: Hook(nameof(GroundForces)));
            patches.Patch(Method(typeof(MovementController), "get_IsInZeroG"), postfix: Hook(nameof(LunarGrounded)));
            patches.Patch(Method(typeof(MovementController), "HandleJetpack"),
                prefix: Hook(nameof(LunarThrust)), transpiler: Hook(nameof(JetpackForces)));
            patches.Patch(Method(typeof(MovementController), nameof(MovementController.PhysicsUpdate)),
                postfix: Hook(nameof(Stabilize)));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // A nominal ellipsoid follows the authored shape. The field also stops above
    // the flattened landing shelf. The 12 m inner band covers the irregular peaks.
    internal static Vector3 At(Vector3 point)
    {
        if (point.y >= TideLunarSite.Layer + 24f && TideLunarSite.Contains(point))
            return TideLunarSite.Gravity(point);
        if (point.y < 1792f - OuterReach || point.y >= 2048f + OuterReach || !float.IsFinite(point.sqrMagnitude))
            return default;

        int index = TideAsteroidTerrain.FieldAt(Vector3Int.FloorToInt(point));
        if (index < 0) return default;
        Bounds field = TideAsteroidLayout.Fields[index];
        Vector3 v = point - (Vector3)TideAsteroidLayout.Centers[index];
        Vector3Int radii = TideAsteroidLayout.Radii[index];
        float radius = v.magnitude;
        if (radius < 0.001f) return default;
        var scaled = new Vector3(v.x / radii.x, v.y / radii.y, v.z / radii.z);
        float clearance = Mathf.Max(radius * (1f - 1f / scaled.magnitude), point.y - (field.max.y - 3.5f));
        if (clearance >= OuterReach) return default;
        float strength = SurfaceGravity * Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(FullReach, OuterReach, clearance));

        // Stationeers walks upright. Keep pads level, then curve the pull inwards
        // along the flanks so things below the rock fall toward it too.
        float upright = Mathf.SmoothStep(0f, 1f, v.y / (0.45f * radii.y));
        return Vector3.Lerp(-v / radius, Vector3.down, upright).normalized * strength;
    }

    private static bool Active => WorldManager.CurrentWorldId == TidePlugin.WorldId &&
        GameManager.GameState == GameState.Running && !WorldManager.IsGamePaused;

    internal static bool InGravity(Vector3 position) => Active && At(position).sqrMagnitude > 0f;

    private static bool Free(DynamicThing thing) =>
        thing.ParentSlot == null && !(thing is IPlayerVehicle) && !thing.IsBeingDestroyed && !thing.IsCursor &&
        !thing.IsBeingDragged && !thing.OnConveyor && !thing.Joint && !Cell.IsInCrewModule(thing.Cell, out _);

    private static Vector3 Local(DynamicThing thing)
    {
        if (thing.Position.y < 1792f - OuterReach || thing.Room != null || !Active || !Free(thing))
            return default;
        return At(thing.Position);
    }

    private static bool OnMoon(Vector3 position) => position.y >= TideLunarSite.Layer + 24f;

    // In a room Stationeers supplies Earth-like gravity while walking, but
    // removes the extra ground force when the player switches to the jetpack.
    private static Vector3 LunarPilotGravity(Human pilot)
    {
        if (!pilot || !OnMoon(pilot.Position) || !Active || !Free(pilot) || pilot.TargetLadder != null)
            return default;
        return TideLunarSite.Gravity(pilot.Position);
    }

    // Let the game turn off planetary gravity in orbit first. Never enable
    // Rigidbody.useGravity here: on Miller that would apply the full 12.75 m/s².
    private static void Pull(DynamicThing __instance)
    {
        if (__instance is Human pilot && pilot.Room != null && !pilot.AddExtraGravity &&
            pilot.HasAuthority && OnMoon(pilot.Position))
        {
            var body = pilot.ActiveRigidbody;
            if (body && body.useGravity && !body.isKinematic && !body.IsSleeping())
            {
                var lunar = LunarPilotGravity(pilot);
                if (lunar.sqrMagnitude > 0f)
                    body.AddForce(lunar - Vector3.up * WorldManager.WorldGravity, ForceMode.Acceleration);
            }
            return;
        }

        Vector3 acceleration = Local(__instance);
        if (acceleration.sqrMagnitude <= 0f || !__instance.HasAuthority ||
            __instance is Entity { TargetLadder: not null })
            return;

        static void Apply(Rigidbody body, Vector3 force)
        {
            if (body && !body.isKinematic && !body.useGravity && !body.IsSleeping())
                body.AddForce(force, ForceMode.Acceleration);
        }
        Apply(__instance.ActiveRigidbody, acceleration);
        if (__instance is Entity { IsRagdoll: true } entity)
            foreach (var part in entity.RagdollParts)
                Apply(part.Rigidbody, acceleration);
    }

    private static void ReadGravity(Human __instance, ref float ____gForce)
    {
        if (____gForce == 0f)
            ____gForce = Local(__instance).magnitude / (OnMoon(__instance.Position) ? TideLunarSite.EarthReference : Earth);
    }

    private static void LunarGrounded(MovementController __instance, ref bool __result)
    {
        if (__result && LunarPilotGravity(__instance.parentEntity).sqrMagnitude > 0f)
            __result = false;
    }

    // Keep an active pack on during the orbital transfer. Apply the native
    // Moon's output setting and vertical thrust without changing global gravity.
    private static void LunarThrust(MovementController __instance, ref float __0, ref bool __1)
    {
        if (__1 || __instance.ControlMode != MovementController.Mode.Jetpack) return;
        var pilot = __instance.parentEntity;
        if (LunarPilotGravity(pilot).sqrMagnitude <= 0f || !pilot.TryGetJetpack(out var pack) || !pack) return;
        __0 *= pack.OutputSetting;
        __1 = true;
    }

    private static IEnumerable<CodeInstruction> JetpackForces(IEnumerable<CodeInstruction> instructions)
    {
        var gravity = typeof(Physics).GetProperty(nameof(Physics.gravity)).GetMethod;
        var adjust = AccessTools.DeclaredMethod(typeof(TideAsteroidGravity), nameof(ThrustGravity));
        int count = 0;
        foreach (var op in instructions)
        {
            yield return op;
            if (!op.Calls(gravity)) continue;
            ++count;
            yield return new CodeInstruction(OpCodes.Ldarg_0);
            yield return new CodeInstruction(OpCodes.Call, adjust);
        }
        if (count != 2) throw new InvalidOperationException("Stationeers changed the jetpack gravity calculation.");
    }

    private static Vector3 ThrustGravity(Vector3 original, MovementController movement)
    {
        Vector3 lunar = LunarPilotGravity(movement.parentEntity);
        return lunar.sqrMagnitude > 0f ? lunar : original;
    }

    // Native stabilization brakes drift but skips hover above the space boundary.
    private static void Stabilize(MovementController __instance)
    {
        bool indoor = __instance.ControlMode == MovementController.Mode.JetpackGravity;
        if (!__instance.enabled || (!indoor && __instance.ControlMode != MovementController.Mode.Jetpack))
            return;
        Human pilot = __instance.parentEntity;
        Rigidbody body = __instance.controllingBody;
        if (!pilot || !pilot.HasAuthority || !body || body != pilot.ActiveRigidbody ||
            body.isKinematic || body.useGravity != indoor ||
            (indoor && (pilot.Room == null || pilot.AddExtraGravity || !OnMoon(pilot.Position))) ||
            !pilot.TryGetJetpack(out var pack) || !pack || !pack.OnOff || !pack.JetPackActivate || !pack.HasPropellent)
            return;
        Vector3 acceleration = indoor ? LunarPilotGravity(pilot) : Local(pilot);
        if (acceleration.sqrMagnitude <= 0f) return;
        body.AddForce(-acceleration, ForceMode.Acceleration);
        pack.CurrentEmission |= 1; // native down-stabilization jet
    }

    // Keep native collision tests, walking, damping and jump timing. Its ground
    // correction adds +2.95 m/s² on Miller and would launch an asteroid walker.
    private static IEnumerable<CodeInstruction> GroundForces(IEnumerable<CodeInstruction> instructions)
    {
        var offset = AccessTools.DeclaredField(typeof(WorldManager), nameof(WorldManager.EarthGravityOffset));
        var jump = AccessTools.DeclaredMethod(typeof(RocketMath), nameof(RocketMath.MapToScale),
            new[] { typeof(float), typeof(float), typeof(float), typeof(float), typeof(float) });
        int count = 0;
        foreach (var instruction in instructions)
        {
            yield return instruction;
            string helper = instruction.LoadsField(offset) ? nameof(GroundOffset) :
                instruction.Calls(jump) ? nameof(JumpMultiplier) : null;
            if (helper == null) continue;
            count++;
            yield return new CodeInstruction(OpCodes.Ldarg_0);
            yield return new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(TideAsteroidGravity), helper));
        }
        if (count != 1) throw new InvalidOperationException("Stationeers changed the ground force calculation.");
    }

    private static Vector3 GroundOffset(Vector3 original, MovementController movement)
    {
        Vector3 gravity = Local(movement.parentEntity);
        if (gravity.sqrMagnitude <= 0f) return original;
        // LockToGround adds this only near contact, never on the jump tick.
        if (OnMoon(movement.parentEntity.Position) && gravity.y <= -TideLunarSite.SurfaceGravity)
            return Vector3.down * (TideLunarSite.EarthReference - TideLunarSite.SurfaceGravity);
        return Vector3.zero;
    }

    private static float JumpMultiplier(float original, MovementController movement)
    {
        float gravity = Local(movement.parentEntity).magnitude;
        if (gravity <= 0f || movement.jumpForce <= 0f) return original;
        if (OnMoon(movement.parentEntity.Position))
            return RocketMath.MapToScale(0f, 1f, .6f, 1f, gravity / TideLunarSite.EarthReference);
        // Bound an asteroid jump to a 2.5 m arc. A planet-strength impulse can
        // otherwise carry the walker right through the edge of the field.
        return Mathf.Min(original, movement.controllingBody.mass * Mathf.Sqrt(5f * gravity) / movement.jumpForce);
    }

    public void Dispose() => patches.UnpatchSelf();
}
