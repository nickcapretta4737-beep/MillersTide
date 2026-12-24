using Assets.Scripts.GridSystem;
using System.Reflection;
using UnityEngine;

namespace MillersTide;

// Real Unity vectors, game IL and generated terrain metadata, simulated scene and forces.
internal static class TidePlugin { internal const string ModId = "test", WorldId = "MillerTide"; }
internal static class TideAsteroidView { internal static bool IsReady => true; }
// The game's Harmony reflection initializer is Mono-specific. Use CLR reflection
// in this test process while exercising the real Harmony instructions.
internal static class AccessTools
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic |
        BindingFlags.Public | BindingFlags.DeclaredOnly;
    internal static FieldInfo DeclaredField(Type type, string name) => type.GetField(name, Flags);
    internal static MethodInfo DeclaredMethod(Type type, string name, Type[] args = null) =>
        args == null ? type.GetMethod(name, Flags) : type.GetMethod(name, Flags, args);
}
internal static class GameManager
{
    internal static bool IsBatchMode { get; set; }
    internal static GameState GameState = GameState.Running;
}
internal static class WorldManager
{
    internal const float WorldGravity = -12.75f;
    internal static readonly Vector3 EarthGravityOffset = Vector3.up * 2.95f;
    internal static string CurrentWorldId = TidePlugin.WorldId;
    internal static bool IsGamePaused;
}
internal sealed class Cell
{
    internal static bool IsInCrewModule(Cell cell, out object module)
    {
        module = cell;
        return cell != null;
    }
}
internal class Rigidbody
{
    internal bool isKinematic, useGravity, sleeping;
    internal float mass = 1f;
    internal Vector3 acceleration;
    public static implicit operator bool(Rigidbody body) => body != null;
    internal bool IsSleeping() => sleeping;
    internal void AddForce(Vector3 value, ForceMode mode)
    {
        if (mode != ForceMode.Acceleration) throw new InvalidOperationException("Expected mass-independent gravity.");
        acceleration += value;
    }
}
internal class DynamicThing
{
    internal Vector3 Position;
    internal object Room, ParentSlot;
    internal Cell Cell;
    internal bool HasAuthority = true, AddExtraGravity = true;
    internal bool IsCursor, IsBeingDragged, OnConveyor, Joint, IsBeingDestroyed;
    internal Rigidbody ActiveRigidbody = new();
    internal void PhysicsUpdate() { }
    public static implicit operator bool(DynamicThing value) => value != null;
}
internal interface IPlayerVehicle;
internal sealed class Ship : DynamicThing, IPlayerVehicle;
internal class Entity : DynamicThing
{
    internal object TargetLadder;
    internal bool IsRagdoll;
    internal List<Part> RagdollParts = new();
    internal sealed record Part(Rigidbody Rigidbody);
}
internal class Human : Entity
{
    internal readonly Pack Gear = new();
    internal bool TryGetJetpack(out Pack pack) { pack = Gear; return true; }
    internal sealed class Pack
    {
        internal bool OnOff = true, JetPackActivate = true, HasPropellent = true;
        internal float OutputSetting = .6f;
        internal int CurrentEmission;
        public static implicit operator bool(Pack pack) => pack != null;
    }
}
internal class MovementController(Human pilot)
{
    internal enum Mode { Animation, Jetpack, JetpackGravity }
    internal Mode ControlMode = Mode.Jetpack;
    internal bool enabled = true;
    internal Human parentEntity = pilot;
    internal Rigidbody controllingBody = pilot.ActiveRigidbody;
    internal float jumpForce = 8f;
    internal void PhysicsUpdate() { }
}
