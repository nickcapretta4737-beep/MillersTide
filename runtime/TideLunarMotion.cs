using System;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using UnityEngine;

namespace MillersTide;

internal static class TideLunarMotion
{
    // The seated pilot owns the shuttle's physics, even on a dedicated server.
    // Passenger cameras follow this same root, but only the pilot may move it.
    internal static DynamicThing LocalRoot()
    {
        if (GameManager.IsBatchMode) return null;
        Human local = Human.LocalHuman;
        if (!local || local.IsDead || local.IsBeingDestroyed) return null;
        if (local.ParentSlot == null) return local;
        return local.RootParent is Shuttle ship && ship && !ship.IsBeingDestroyed ? ship : null;
    }

    internal static bool CanPilot(DynamicThing root)
    {
        if (!root || root != LocalRoot() || root.ParentSlot != null || !root.HasAuthority ||
            !root.ActiveRigidbody || root.ActiveRigidbody.isKinematic || root.IsBeingDragged)
            return false;

        Human local = Human.LocalHuman;
        if (local.Unconscious || local.IsRagdoll) return false;
        if (root is Human)
        {
            MovementController movement = local.MovementController;
            return movement && movement.controllingBody == local.ActiveRigidbody &&
                !movement.SideGrabLock && !local.TargetLadder && local.Room == null &&
                !Cell.IsInCrewModule(local.Cell, out _) && !Mk3.FindShip?.Invoke(local);
        }

        return root is Shuttle ship && ship.DriverSlot.Get() == local;
    }

    internal static bool CrewReady(DynamicThing root)
    {
        if (root is not Shuttle ship || Mk3.Motion == null ||
            ship.GetComponent(Mk3.Motion) is not Component control || !control)
            return true;
        if (Mk3.Parked?.GetValue(control) is true) return false;

        // The Mk3 deck only carries walkers across short steps. A long jump
        // would strand them, so wait for everyone aboard to take a seat.
        if (Mk3.FindShip != null)
            foreach (Human rider in Human.AllHumans)
                if (rider && !rider.IsDead && !rider.IsBeingDestroyed && rider.ParentSlot == null &&
                    Mk3.FindShip(rider) == ship)
                    return false;
        return true;
    }

    private static readonly FieldInfo ControlPosition = typeof(Human).GetField("_controlPosition",
        BindingFlags.Instance | BindingFlags.NonPublic);

    internal static void Brake(DynamicThing root)
    {
        if (WorldManager.CurrentWorldId == TidePlugin.WorldId && GameManager.GameState == GameState.Running &&
            CanPilot(root))
            root.ResetInterpolation(Vector3.zero, Vector3.zero);
    }

    internal static bool Move(DynamicThing root, Vector3 position)
    {
        // Recheck after the approach fade. Authority or the occupied seat
        // may have changed while the destination was being prepared.
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId || GameManager.GameState != GameState.Running ||
            !float.IsFinite(position.sqrMagnitude) || !CanPilot(root) || !CrewReady(root)) return false;

        ApplyPose(root, position);
        return true;
    }

    private static void ApplyPose(DynamicThing root, Vector3 position)
    {
        Rigidbody body = root.ActiveRigidbody;
        Quaternion heading = body.rotation;
        body.position = position;
        // SnapTransform also updates the grid and flags the next native owner
        // update. The two-argument reset clears local-space interpolation.
        root.SnapTransform(position, heading);
        root.ResetInterpolation(Vector3.zero, Vector3.zero);
        if (root is Human pilot)
        {
            // ForceSetPosition is host-only. Keep the same control anchor on
            // a joining client in case its delayed setup finishes after entry.
            ControlPosition?.SetValue(pilot, position);
            pilot.LastValidPlayablePosition = new Vector2(position.x, position.z);
        }
        body.WakeUp();
    }

    // Resolve the optional hauler integration once, after mods have loaded.
    private static class Mk3
    {
        internal static readonly Type Motion;
        internal static readonly PropertyInfo Parked;
        internal static readonly Func<Human, Shuttle> FindShip;

        static Mk3()
        {
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Motion = assembly.GetType("ShuttlecraftMk3.CargoMotionControl");
                if (Motion == null) continue;
                Parked = Motion.GetProperty("Parked", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                MethodInfo find = assembly.GetType("ShuttlecraftMk3.CargoCabinMotion")?.GetMethod("FindShip",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(Human) }, null);
                if (find != null)
                    FindShip = (Func<Human, Shuttle>)Delegate.CreateDelegate(typeof(Func<Human, Shuttle>), find, false);
                break;
            }
        }
    }
}
