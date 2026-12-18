using System;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using HarmonyLib;
using Objects.Rockets;
using UnityEngine;

namespace MillersTide;

internal sealed class TideShuttleEva : IDisposable
{
    private const string CargoShuttlePrefab = "ShuttlecraftMkIIIHauler";
    private const float MaximumSpeed = 0.5f;
    private const float MaximumSpin = 0.15f;
    private static readonly float[] ExitDistances = { 5f, 6.5f, 8f };
    private static readonly Vector3[] ExitDirections =
    {
        Vector3.right, Vector3.left, Vector3.forward, Vector3.back, Vector3.down, Vector3.up,
        new Vector3(1f, -1f, 0f).normalized, new Vector3(-1f, -1f, 0f).normalized,
        new Vector3(0f, -1f, 1f).normalized, new Vector3(0f, -1f, -1f).normalized,
        new Vector3(1f, 1f, 0f).normalized, new Vector3(-1f, 1f, 0f).normalized,
        new Vector3(0f, 1f, 1f).normalized, new Vector3(0f, 1f, -1f).normalized
    };

    private delegate bool DeckSurface(Shuttle ship, Vector3 position, out Vector3 surface, out Vector3 normal);
    private static DeckSurface deckSurface;
    private static Type cargoMotionType;
    private static System.Reflection.PropertyInfo cargoParked;
    private readonly Harmony patches = new Harmony(TidePlugin.ModId + ".shuttleeva");

    internal TideShuttleEva()
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type placement = assembly.GetType("ShuttlecraftMk3.CargoSeatExitPlacement", throwOnError: false);
            if (placement == null)
                continue;

            var tryFind = AccessTools.DeclaredMethod(placement, "TryFind",
                new[] { typeof(Shuttle), typeof(Human), typeof(Vector3), typeof(Quaternion), typeof(Vector3).MakeByRefType() });
            Type deck = assembly.GetType("ShuttlecraftMk3.CargoDeckGrip", throwOnError: false);
            var surface = deck == null ? null : AccessTools.DeclaredMethod(deck, "Surface",
                new[] { typeof(Shuttle), typeof(Vector3), typeof(Vector3).MakeByRefType(), typeof(Vector3).MakeByRefType() });
            if (tryFind == null || surface == null)
                return;

            try
            {
                deckSurface = (DeckSurface)surface.CreateDelegate(typeof(DeckSurface));
                cargoMotionType = assembly.GetType("ShuttlecraftMk3.CargoMotionControl", throwOnError: false);
                cargoParked = cargoMotionType == null ? null : AccessTools.Property(cargoMotionType, "Parked");
                patches.Patch(tryFind, postfix: new HarmonyMethod(typeof(TideShuttleEva), nameof(FindExteriorExit)));
            }
            catch
            {
                Dispose();
                throw;
            }
            return;
        }
    }

    private static void FindExteriorExit(Shuttle __0, Human __1, ref Vector3 __4, ref bool __result)
    {
        if (__result || !__0 || !__1 || __1.IsDead || __1.IsBeingDestroyed || __0.IsBeingDestroyed ||
            __0.PrefabName != CargoShuttlePrefab || __1.ParentSlot?.Parent != __0 ||
            GameManager.GameState != GameState.Running || WorldManager.CurrentWorldId != TidePlugin.WorldId ||
            deckSurface == null)
            return;

        Rigidbody body = __0.ActiveRigidbody;
        CapsuleCollider capsule = __1.MasterCollider;
        if (!body || !capsule)
            return;

        Bounds lowOrbit = TideLunarFlight.PlayerBounds(Rocket.LowOrbitPlayableBounds);
        lowOrbit.Expand(-4f);
        Vector3 origin = body.position;
        if (!lowOrbit.Contains(origin) || WorldManager.HasGravityAtHeight(origin.y))
            return;

        Vector3 velocity = __0.HasAuthority ? body.velocity : __0.LastPhysicsUpdate.Velocity;
        Vector3 angularVelocity = __0.HasAuthority ? body.angularVelocity : __0.LastPhysicsUpdate.AngularVelocity;
        bool parked = __0.OnOff && cargoMotionType != null && cargoParked != null &&
            __0.GetComponent(cargoMotionType) is Component control && control &&
            cargoParked.GetValue(control) is true;
        if (!CanExitSafely(__0.OnOff, parked, velocity.sqrMagnitude, angularVelocity.sqrMagnitude))
            return;

        // The native exit retains the capsule's current orientation for its owner. Use a
        // conservative clearance envelope so an upside-down pilot has room in any orientation.
        Vector3 scale = capsule.transform.lossyScale;
        float maxScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
        float reach = Mathf.Max(capsule.radius, capsule.height * 0.5f) * maxScale;
        float radius = Vector3.Distance(capsule.transform.TransformPoint(capsule.center),
            __1.ThingTransform.position) + reach + 0.10f;
        if (!(radius >= 0.25f && radius <= 3f))
            return;

        RoomController rooms = GridController.World?.RoomController;
        if (rooms == null)
            return;

        foreach (float distance in ExitDistances)
        {
            foreach (Vector3 direction in ExitDirections)
            {
                Vector3 candidate = origin + direction * distance;
                if (!lowOrbit.Contains(candidate) || RoomController.IsRoomValid(rooms.GetRoom(candidate)) ||
                    (Cell.IsInCrewModule(new WorldGrid(candidate), out var cabin) && !cabin.IsOpen) ||
                    Physics.CheckSphere(candidate, radius, Physics.AllLayers, QueryTriggerInteraction.Ignore) ||
                    deckSurface(__0, candidate, out _, out _))
                    continue;

                // Keep the normal Cargo Shuttle seat transition. The candidate is outside its
                // deck footprint so its post-exit walker support does not move the player back in.
                __4 = candidate;
                __result = true;
                return;
            }
        }
    }

    internal static bool CanExitSafely(bool engineOn, bool parked, float speedSquared, float spinSquared) =>
        (!engineOn || parked) && speedSquared >= 0f && speedSquared <= MaximumSpeed * MaximumSpeed &&
        spinSquared >= 0f && spinSquared <= MaximumSpin * MaximumSpin;

    public void Dispose()
    {
        patches.UnpatchSelf();
        deckSurface = null;
        cargoMotionType = null;
        cargoParked = null;
    }
}
