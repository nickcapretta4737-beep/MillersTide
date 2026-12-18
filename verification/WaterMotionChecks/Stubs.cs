using System.Reflection;
using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Entities;
using MillersTide;
using UnityEngine;

namespace UnityEngine
{
    public static class Debug { public static void LogWarning(string message) { } }
    public class Component { public static implicit operator bool(Component value) => value != null; }
    public class Transform { public Vector3 TransformDirection(Vector3 v) => v; }
    public class Collision { }
    public class Animator : Component { public int GetInteger(int hash) => 0; }
    public struct Vector3(float x, float y, float z)
    {
        public float x = x, y = y, z = z;
        public static Vector3 up => new(0, 1, 0);
        public static Vector3 zero => default;
        public float sqrMagnitude => x*x + y*y + z*z;
        public float magnitude => MathF.Sqrt(sqrMagnitude);
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x+b.x, a.y+b.y, a.z+b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x-b.x, a.y-b.y, a.z-b.z);
        public static Vector3 operator *(Vector3 a, float n) => new(a.x*n, a.y*n, a.z*n);
        public static Vector3 operator *(float n, Vector3 a) => a * n;
        public static float Dot(Vector3 a, Vector3 b) => a.x*b.x + a.y*b.y + a.z*b.z;
        public static Vector3 ClampMagnitude(Vector3 v, float max) => v.magnitude > max ? v * (max / v.magnitude) : v;
    }
    public record struct Bounds(Vector3 center, Vector3 size)
    {
        public Vector3 min => center - size * .5f;
        public Vector3 max => center + size * .5f;
    }
    public class Collider : Component { public Bounds bounds; }
    public enum ForceMode { Acceleration }
    public class Rigidbody : Component
    {
        public Vector3 position, velocity, Acceleration;
        public bool isKinematic, useGravity = true, detectCollisions = true;
        public void AddForce(Vector3 force, ForceMode mode) => Acceleration += force;
    }
    public static class Physics { public static Vector3 gravity = new(0, -9.81f, 0); }
    public static class Time { public const float fixedDeltaTime = .02f; public static float time; }
    public static class Cursor { public static bool visible; }
    public static class Mathf
    {
        public static float Abs(float v) => MathF.Abs(v);
        public static float Max(float a, float b) => MathF.Max(a,b);
        public static float Min(float a, float b) => MathF.Min(a,b);
        public static float Clamp(float v, float min, float max) => Math.Clamp(v, min, max);
        public static float Clamp01(float v) => Clamp(v, 0, 1);
        public static float MoveTowards(float v, float target, float step) => v + Clamp(target - v, -step, step);
    }
}

namespace Assets.Scripts
{
    public enum GameState { Running, Paused }
    public static class GameManager
    {
        private static void FixedUpdate() { }
        public static GameState GameState = GameState.Running;
        public static bool IsBatchMode;
        public static int FixedUpdateFrame;
        public static float GameTickSpeedSeconds = .5f;
    }
    public static class WorldManager
    {
        public static string CurrentWorldId = TidePlugin.WorldId;
        public static bool IsGamePaused;
        public static bool HasGravityAtHeight(float y) => y < 1000;
        public static Vector3 EarthGravityOffset;
    }
    public class MovementController : Component
    {
        public enum Mode { Animation, Jetpack }
        public const int ControlModeHash = 1;
        public Mode ControlMode = Mode.Animation;
        public Human parentEntity;
        public Rigidbody controllingBody = new();
        public bool enabled = true;
        public bool NearGround { get; set; }
        public bool IsGround { get; set; }
        public bool IsSteppingUp { get; set; }
        public float characterMaxSpeed = 5;
        public void PhysicsUpdate() { }
        private void MovementHandler() { }
    }
    public enum KeyInputState { Game, Menu }
    public static class KeyManager
    {
        public static KeyInputState InputState = KeyInputState.Game;
        public static float Vertical, Forward;
        public static float GetRightAxis() => 0;
        public static float GetForwardAxis() => Forward;
        public static float GetAscend() => Math.Max(Vertical, 0);
        public static float GetDescend() => Math.Min(Vertical, 0);
    }
    public class GridController
    {
        public static GridController World = new();
        public RoomController RoomController = new();
    }
    public class Room { public bool Valid = true; }
    public class RoomController
    {
        public Dictionary<Grid3, Room> Rooms = new();
        public Room GetRoom(WorldGrid grid) => Rooms.GetValueOrDefault(grid.Value);
        public Room GetRoom(Vector3 point) => GetRoom(new WorldGrid(point));
        public static bool IsRoomValid(Room room) => room?.Valid == true;
    }
}

namespace Assets.Scripts.GridSystem
{
    public readonly record struct Grid3(int x, int y, int z)
    {
        public static Grid3 Up => new(0, 20, 0);
        public Vector3 ToVector3() => new(x / 10f, y / 10f, z / 10f);
        public static Grid3 operator +(Grid3 a, Grid3 b) => new(a.x+b.x, a.y+b.y, a.z+b.z);
    }
    public readonly record struct WorldGrid(Grid3 Value)
    {
        public WorldGrid(Vector3 p) : this(new Grid3(CellIndex(p.x), CellIndex(p.y), CellIndex(p.z))) { }
        private static int CellIndex(float value) => 20 * (int)MathF.Round((value - 1f) / 2f) + 10;
    }
    public class Cabin { public bool IsOpen; }
    public static class Cell
    {
        public static Cabin CrewModule;
        public static bool IsInCrewModule(WorldGrid grid, out Cabin cabin) => (cabin = CrewModule) != null;
    }
}

namespace Assets.Scripts.Atmospherics
{
    public class Atmosphere
    {
        public bool BeingDestroyed;
        public float LiquidVolumeRatio = 1;
        public float TotalVolumeLiquids => LiquidVolumeRatio * 8000;
    }
    public static class LiquidSolver { public static float RenderThreshold(Atmosphere a) => .01f; }
    public class AtmosphericsController
    {
        public static AtmosphericsController World = new();
        public Dictionary<Grid3, Atmosphere> Water = new();
        public Atmosphere GetAtmosphereLocal(WorldGrid grid, bool allowCrewModules) => Water.GetValueOrDefault(grid.Value);
    }
}
namespace Assets.Scripts.Inventory
{
    public static class InventoryManager { public static bool EnablePlayerKeys = true, AllowMouseControl = true; }
}
namespace Assets.Scripts.UI
{
    public static class InputWindowBase { public static bool IsInputWindow; }
    public static class Stationpedia { public static bool IsOpenAndLocked; }
}
namespace CharacterCustomisation
{
    public static class CharacterCustomisationManager { public static bool IsSceneLoaded; }
}
namespace Assets.Scripts.Objects
{
    public enum EntityState { Alive, Dead }
    public class DynamicThing : Component
    {
        public bool AtmosControl = true;
        public void PhysicsUpdate() { }
        private void ApplyLiquidFlowForce() { }
    }
    public class Item : DynamicThing
    {
        public bool HasAuthority = true, IsCursor, IsBeingDestroyed, IsForceKinematic, Joint, IsBeingDragged, OnConveyor;
        public object ParentSlot;
        public GridController GridController = GridController.World;
        public WorldGrid WorldGrid;
        public Vector3 CenterPosition;
        public Rigidbody ActiveRigidbody = new();
        public Atmospherics.Atmosphere WorldAtmosphere = new();
    }
}
namespace Assets.Scripts.Objects.Entities
{
    public class Human : DynamicThing
    {
        public bool HasAuthority = true, IsLocalPlayer = true;
        public EntityState State = EntityState.Alive;
        public bool IsBeingDestroyed, Joint, IsBeingDragged, AddExtraGravity;
        public object ParentSlot;
        public Room Room;
        public WorldGrid WorldGrid;
        public Collider MasterCollider = new();
        public Vector3 CenterPosition;
        public GridController GridController = GridController.World;
        public MovementController MovementController;
        public Transform CharacterRotationY = new();
        public Animator Animator = new();
        public int AllButPlayerImmune;
        public bool IsGrounded(int mask, float clearance) => MovementController.IsGround;
    }
}
namespace MillersTide
{
    public static class TidePlugin { public const string ModId = "test", WorldId = "MillerTide"; }
    public static class TideThrowImpact { public static float DragScale(Human player) => 1f; }
    public static class TidePlayerWaveMotion
    {
        public static bool CarriedByCrest(Human player) => false;
        public static void AfterPhysics() { }
        public static void OnContact() { }
    }
    public static class TideGaleJetpack { public static void Apply(MovementController m) { } }
    public static class TideSwimSurf { public readonly record struct Sample(float Height, float VerticalSpeed, Vector3 Current); }
    public static class TideSurfProfile { public const float MaximumCrest = 1; }
    public static class TideSchedule { public static object OceanFrame = new(); }
    public static class TideLunar
    {
        public static float Sea = 18;
        public static float WaterLevelAt(Vector3 p) => Sea;
        public static Vector3 Current;
        public static Vector3 Flow(Vector3 p, object frame) => Current;
    }
    public static class TideVents { public static float Strength; public static float Heat(Vector3 point) => Strength; }
}

// Only the method and property lookups are needed to initialize the production callback.
namespace HarmonyLib
{
    public class Harmony
    {
        public Harmony(string id) { }
        public static bool ItemFlowHooked;
        public void Patch(MethodInfo method, HarmonyMethod prefix = null, HarmonyMethod postfix = null, HarmonyMethod transpiler = null)
        {
            if (method.Name == "ApplyLiquidFlowForce" && prefix != null) ItemFlowHooked = true;
        }
        public void UnpatchSelf() { }
    }
    public class HarmonyMethod { public HarmonyMethod(Type type, string name) { } }
    public class CodeInstruction
    {
        public OpCode opcode;
        public object operand;
        public CodeInstruction(OpCode code, object operand = null) { opcode = code; this.operand = operand; }
        public bool LoadsField(FieldInfo field) => opcode == OpCodes.Ldfld && Equals(field, operand);
    }
    public static class AccessTools
    {
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        public static MethodInfo DeclaredMethod(Type type, string name, Type[] args = null) => type.GetMethod(name, Flags);
        public static MethodInfo PropertyGetter(Type type, string name) => type.GetProperty(name, Flags)?.GetMethod;
        public static FieldInfo DeclaredField(Type type, string name) => type.GetField(name, Flags);
    }
}
