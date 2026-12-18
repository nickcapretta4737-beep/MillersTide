// Use Unity's managed vector math, replacing native physics, rendering and game objects.
// Motion and its reflection-based discovery of the Mk3 cabin are production code.
global using Assets.Scripts.Objects;
global using Assets.Scripts.Objects.Entities;
global using TerrainSystem;
global using UnityEngine;
using MillersTide;

namespace Assets.Scripts
{
    static class OcclusionManager
    {
        internal static readonly Things AllThings = new();
        internal class Things : List<DynamicThing> { public IEnumerable<DynamicThing> Active() => this; }
    }
    enum GameState { Running }
    static class GameManager
    {
        public static bool IsBatchMode => false;
        public static GameState GameState => GameState.Running;
    }
    static class WorldManager { public static string CurrentWorldId => TidePlugin.WorldId; }
}

namespace Assets.Scripts.GridSystem
{
    static class Cell { public static bool IsInCrewModule(object cell, out object module) { module = null; return false; } }
}

namespace Assets.Scripts.Objects
{
    class DynamicThing : MillersTide.Component
    {
        public string PrefabName => this is Shuttle ? "ShuttlecraftMk3" : "Human";
        public Vector3 Position { get => ActiveRigidbody.position; set => ActiveRigidbody.position = value; }
        public Vector3 CenterPosition => Position;
        public MillersTide.Bounds Bounds => new(Position, Vector3.one);
        public bool IsCursor => false;
        public bool IsBeingDestroyed => false;
        public bool IsBeingDragged => false;
        public bool HasAuthority { get; set; } = true;
        public object ParentSlot { get; set; }
        public long ReferenceId => 4;
        public readonly Rigidbody ActiveRigidbody = new();
        public int Brakes, Snaps;
        public void ResetInterpolation(Vector3 velocity, Vector3 spin) => Brakes++;
        public void SnapTransform(Vector3 point, Quaternion heading) => Snaps++;
    }
    sealed class Shuttle : DynamicThing
    {
        public Shuttle DriverSlot => this;
        public Human Driver { get; set; }
        public Human Get() => Driver;
        public readonly ShuttlecraftMk3.CargoMotionControl Cabin = new();
        public object GetComponent(Type type) => Cabin;
    }
}

namespace Assets.Scripts.Objects.Entities
{
    sealed class Human : DynamicThing
    {
        public static Human LocalHuman;
        public static Human[] AllHumans;
        public Shuttle RootParent { get; set; }
        public bool IsDead => false;
        public bool Unconscious => false;
        public bool IsRagdoll => false;
        public bool TargetLadder => false;
        public object Room => null;
        public object Cell => null;
        public MovementController MovementController => new(ActiveRigidbody);
        public Vector2 LastValidPlayablePosition { get; set; }
    }
    class MovementController(Rigidbody body) : MillersTide.Component
    {
        public Rigidbody controllingBody => body;
        public bool SideGrabLock => false;
    }
}

namespace ShuttlecraftMk3
{
    sealed class CargoMotionControl : MillersTide.Component { public bool Parked { get; set; } }
    static class CargoCabinMotion { public static Shuttle FindShip(Human rider) => rider.RootParent; }
}

namespace TerrainSystem
{
    static class VoxelTerrain
    {
        public static object Octree = new();
        public static object ReadOnlyOctree => null;
        public static byte GetReadonlyDensityWorldSpace(Vector3Int point) => 0;
        public static readonly HashSet<Vector3Int> Solid = new();
        public static float GetDensityWorldSpace(Vector3Int point) => Solid.Contains(point) ? 1f : 0f;
    }
}

namespace MillersTide
{
    static class TidePlugin { public const string WorldId = "MillerTide"; }
    static class TideMannedRoutes
    {
        internal static bool? LunarLeg;
        internal static bool TryCrewView(Human human, out bool onMoon)
        {
            onMoon = LunarLeg == true;
            return LunarLeg.HasValue;
        }
    }
    static class TideAsteroidTerrain { public static bool Loaded = true; public static bool LunarTerrainLoaded() => Loaded; }
    class Component { public static implicit operator bool(Component component) => component != null; }
    class Rigidbody : Component
    {
        public Vector3 position;
        public Quaternion rotation => Quaternion.identity;
        public bool isKinematic => false;
        public void WakeUp() { }
    }
    readonly record struct Bounds(Vector3 center, Vector3 size)
    {
        public float SqrDistance(Vector3 point)
        {
            var d = point - center;
            return Vector3.Max(Vector3.zero, new Vector3(MathF.Abs(d.x), MathF.Abs(d.y), MathF.Abs(d.z)) - size / 2).sqrMagnitude;
        }
    }
    enum QueryTriggerInteraction { Ignore }
    static class Physics
    {
        public const int AllLayers = -1;
        public static readonly HashSet<Vector3> Checked = new();
        public static bool Blocked;
        public static bool CheckSphere(Vector3 point, float radius, int mask, QueryTriggerInteraction triggers)
        {
            Checked.Add(point);
            return Blocked;
        }
    }
    static class Debug { public static void Log(string message) { } }
    static class Time { public static float unscaledTime; }
    enum EventType { Repaint }
    enum TextAnchor { MiddleCenter }
    class Event { public static Event current => new(); public EventType type => EventType.Repaint; }
    static class Screen { public const int width = 1920, height = 1080; }
    static class Texture2D { public static object whiteTexture => null; }
    class GUIStyle
    {
        public GUIStyle(object style) { }
        public TextAnchor alignment;
        public int fontSize;
    }
    class GUI
    {
        public static GUI skin => new();
        public object label => null;
        public static Color color;
        public static void DrawTexture(Rect rect, object texture) { }
        public static void Label(Rect rect, string label, GUIStyle style) { }
    }
}
