using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using UnityEngine;

namespace UnityEngine
{
    internal sealed class Transform
    {
        internal Vector3 position;
        internal Vector3 right => Vector3.right;
        internal Vector3 up => new(0, 1, 0);
    }
    internal sealed class Collider : Object
    {
        internal Bounds bounds;
        internal Thing Owner;
    }
    internal enum QueryTriggerInteraction { Ignore }
    internal struct Quaternion { internal static Quaternion identity => default; }
    internal static class Physics
    {
        internal const int DefaultRaycastLayers = -1;
        internal static Collider[] Equipment = [];
        internal static int Queries;
        internal static int OverlapBoxNonAlloc(Vector3 p, Vector3 extent, Collider[] into, Quaternion rotation,
            int mask, QueryTriggerInteraction interaction)
        {
            Queries++;
            int count = Math.Min(Equipment.Length, into.Length);
            Array.Copy(Equipment, into, count);
            return count;
        }
    }
}

namespace Assets.Scripts
{
    internal enum Layers { Terrain }
    internal static class GameManager { internal static int FixedUpdateFrame => 0; }
    internal sealed class Room { }
    internal sealed class RoomController
    {
        internal static RoomController World => GridController.World.RoomController;
        internal readonly Dictionary<Grid3, Room> RoomLookup = new();
        internal bool Sealed;
        internal bool SealedAtBody;
        internal Room GetRoom(WorldGrid point) => GetRoom(point.Point);
        internal Room GetRoom(Vector3 point) => Sealed || (SealedAtBody && point.x < 0) ? new Room() : null;
        internal static bool IsRoomValid(Room room) => room != null;
    }
    internal sealed class AtmosphericsController
    {
        internal static readonly AtmosphericsController World = new();
        internal float WaterLevel;
    }
}

namespace Assets.Scripts.GridSystem
{
    internal readonly record struct WorldGrid(Vector3 Point)
    {
        internal Grid3 Value => new(Point);
    }
    internal readonly record struct Grid3(Vector3 Point)
    {
        // RoomLookup uses decimeters, with grid cells centered on odd meters.
        private static int Snap(float value) => 20 * (int)MathF.Round((value - 1f) / 2f) + 10;
        internal int x => Snap(Point.x);
        internal int y => Snap(Point.y);
        internal int z => Snap(Point.z);
        internal static Grid3 Up => new(new(0, 2, 0));
        internal Vector3 ToVector3() => Point;
        public static Grid3 operator +(Grid3 a, Grid3 b) => new(a.Point + b.Point);
    }
    internal sealed class GridController
    {
        internal readonly RoomController RoomController = new();
        internal static readonly GridController World = new();
    }
    internal static class Cell
    {
        internal static bool Cabin;
        internal sealed class Module { internal bool IsOpen => false; }
        internal static bool IsInCrewModule(WorldGrid point, out Module module)
        {
            module = Cabin ? new Module() : null;
            return Cabin;
        }
    }
}

namespace Assets.Scripts.Objects
{
    internal class Thing : UnityEngine.Object
    {
        internal static bool TryFind(Collider collider, out Thing owner) => (owner = collider.Owner) != null;
        internal GridController GridController = GridController.World;
        internal bool IsCursor { get; init; }
        internal bool IsBeingDestroyed { get; init; }
    }
    internal class Structure : Thing { internal bool IsStructureCompleted = true; }
    internal class Device : Structure { }
    internal class DynamicThing : Thing { internal object ParentSlot { get; init; } }
}

namespace Assets.Scripts.Objects.Pipes
{
    internal sealed class FloorDrain : Structure { }
}

namespace Assets.Scripts.Objects.Entities
{
    internal class Entity : DynamicThing { }
    internal class Brain { internal bool IsOnline { get; init; } = true; }
    internal sealed class Human : Entity
    {
        internal static readonly List<Human> AllHumans = new();
        internal static Human LocalHuman;
        internal Room Room { get; set; }
        internal Vector3 CenterPosition => MasterCollider.bounds.center;
        internal bool IsDead { get; init; }
        internal bool IsLocalPlayer { get; init; }
        internal long ReferenceId;
        internal readonly Collider MasterCollider = new();
        internal Brain OrganBrain { get; init; } = new();
        internal WorldGrid WorldGrid => new(MasterCollider.bounds.center);
    }
}
