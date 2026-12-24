// Synthetic scene with the native 2 m cell spacing, explicit dry rooms and local water heights.
using MillersTide;
using UnityEngine;
using Assets.Scripts.Objects;

namespace Assets.Scripts.Util { }

namespace UnityEngine
{
    internal class MonoBehaviour;
    internal static class Time { public static float unscaledTime; }
    internal readonly record struct Vector3(float x, float y, float z)
    {
        public static Vector3 one => new(1, 1, 1);
        public static Vector3 right => new(1, 0, 0);
        public static Vector3 up => new(0, 1, 0);
        public static Vector3 forward => new(0, 0, 1);
        public static Vector3 left => -right;
        public static Vector3 down => -up;
        public static Vector3 back => -forward;
        public float sqrMagnitude => Dot(this, this);
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x+b.x, a.y+b.y, a.z+b.z);
        public static Vector3 operator -(Vector3 a) => a * -1;
        public static Vector3 operator -(Vector3 a, Vector3 b) => a + -b;
        public static Vector3 operator *(Vector3 v, float d) => new(v.x*d, v.y*d, v.z*d);
        public static float Dot(Vector3 a, Vector3 b) => a.x*b.x + a.y*b.y + a.z*b.z;
        public static Vector3 Cross(Vector3 a, Vector3 b) => new(a.y*b.z-a.z*b.y, a.z*b.x-a.x*b.z, a.x*b.y-a.y*b.x);
        public static Vector3 Lerp(Vector3 a, Vector3 b, float t) => a + (b - a) * t;
    }
    internal readonly record struct Quaternion(Vector3 Normal)
    {
        public static Vector3 operator *(Quaternion q, Vector3 v) =>
            Vector3.Cross(Vector3.up, q.Normal) * v.x + Vector3.up * v.y + q.Normal * v.z;
    }
    internal static class Mathf
    {
        public static float Abs(float f) => Math.Abs(f);
        public static float Lerp(float a, float b, float t) => a + t * (b - a);
        public static float Min(float a, float b) => Math.Min(a, b);
        public static bool Approximately(float a, float b) => Math.Abs(a - b) < 0.0001f;
    }
    internal class Transform
    {
        public Vector3 position, forward = Vector3.forward, up = Vector3.up;
        public Vector3 right => Vector3.Cross(up, forward);
        public Quaternion rotation = new(Vector3.forward);
        public Vector3 TransformPoint(Vector3 point) => position + right * point.x + up * point.y + forward * point.z;
        public Transform parent;
        public bool IsChildOf(Transform ancestor) => this == ancestor || parent?.IsChildOf(ancestor) == true;
        public static implicit operator bool(Transform t) => t != null;
    }
    internal static class Debug { public static void LogWarning(string text) => throw new Exception(text); }
    internal enum QueryTriggerInteraction { Ignore }
    internal enum Layers { Terrain }
    internal class Collider
    {
        public Collider gameObject => this;
        public int layer;
        public Thing Owner;
        public static implicit operator bool(Collider c) => c != null;
    }
    internal record RaycastHit(Collider collider);
    internal static class Physics
    {
        public const int DefaultRaycastLayers = 0;
        public static Func<Vector3, Vector3, float, Collider> FirstHit;
        public static int RaycastNonAlloc(Vector3 p, Vector3 d, RaycastHit[] hits, float m, int l, QueryTriggerInteraction t)
        {
            if (FirstHit?.Invoke(p, d, m) is not { } collider) return 0;
            hits[0] = new RaycastHit(collider);
            return 1;
        }
        public static RaycastHit[] RaycastAll(Vector3 p, Vector3 d, float m, int l, QueryTriggerInteraction t) => [];
    }
}

internal enum StructureElement { Center, Down, Up }
internal readonly record struct Grid3(int x, int y, int z)
{
    public static readonly Grid3 East = new(20, 0, 0), North = new(0, 0, 20);
    public static readonly Grid3 Up = new(0, 20, 0);
    public Grid3 Middle(Grid3 b) => new((x + b.x) / 2, (y + b.y) / 2, (z + b.z) / 2);
    public static Grid3 operator -(Grid3 a, Grid3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
    public Vector3 ToVector3() => new(x * 0.1f, y * 0.1f, z * 0.1f);
    public static implicit operator Vector3(Grid3 v) => v.ToVector3();
}
internal readonly record struct WorldGrid(Grid3 Value)
{
    public static readonly WorldGrid INVALID = new(-1, -1, -1);
    public WorldGrid(int x, int y, int z) : this(new Grid3(x,y,z)) { }
    public WorldGrid(Vector3 p) : this(Snap(p.x), Snap(p.y), Snap(p.z)) { }
    private static int Snap(float p) => (int)MathF.Round((p - 1f) / 2f) * 20 + 10;
}
internal class Room;
internal class RoomController
{
    public readonly Dictionary<WorldGrid, Room> Sealed = [];
    public Room GetRoom(Vector3 point) => GetRoom(new WorldGrid(point));
    public Room GetRoom(WorldGrid cell) => Sealed.GetValueOrDefault(cell);
    public static bool IsRoomValid(Room room) => room != null;
}
internal static class Cell
{
    public static WorldGrid? Crew;
    public sealed class Cabin { public bool IsOpen; }
    public static bool IsInCrewModule(WorldGrid g, out Cabin module) => (module = g == Crew ? new() : null) != null;
}
internal class GridController
{
    public static readonly GridController World = new();
    public const int CARDINAL_NEIGHBOUR_COUNT = 6;
    public static void PopulateGridNeighbours(Span<Grid3> cells, ref int count, Grid3 g)
    {
        cells[count++] = g with { x = g.x - 20 };
        cells[count++] = g with { x = g.x + 20 };
        cells[count++] = g with { z = g.z - 20 };
        cells[count++] = g with { z = g.z + 20 };
        cells[count++] = g with { y = g.y - 20 };
        cells[count++] = g with { y = g.y + 20 };
    }

    // Stationeers checks four terrain samples on each side of a shared face.
    public bool IsVoxelFaceOpen(Grid3 from, Grid3 to, Grid3 face, Span<Vector3> samples)
    {
        bool Open(Grid3 cell)
        {
            for (int dx = -1; dx <= 0; dx++)
            for (int dy = -1; dy <= 0; dy++)
            for (int dz = -1; dz <= 0; dz++)
            {
                if ((face.x != cell.x && (face.x < cell.x) != (dx < 0)) ||
                    (face.y != cell.y && (face.y < cell.y) != (dy < 0)) ||
                    (face.z != cell.z && (face.z < cell.z) != (dz < 0))) continue;
                if (TerrainSystem.VoxelTerrain.GetDensityWorldSpace(
                    new(cell.x / 10 + dx, cell.y / 10 + dy, cell.z / 10 + dz)) < 127f / 255f) return true;
            }
            return false;
        }
        return Open(from) && Open(to);
    }
    public readonly RoomController RoomController = new();
    public Structure GetFaceStructure(Vector3 p, Vector3 dir) => null;
    public readonly Dictionary<Grid3, HashSet<Structure>> Faces = [];
    public HashSet<Structure> GetFaceStructures(Grid3 face) => Faces.GetValueOrDefault(face) ?? [];
    public bool CanContainAtmos(WorldGrid g, bool allowCrewModules) => true;
    public readonly Dictionary<WorldGrid, Structure> Supports = [];
    public readonly Dictionary<Grid3, SmallCell> Devices = [];
    public SmallCell GetSmallCell(Grid3 grid) => Devices.GetValueOrDefault(grid);
    public Grid3 WorldToLocalGrid(Vector3 p, float size, float offset) =>
        new((int)MathF.Round(p.x * 10), (int)MathF.Round(p.y * 10), (int)MathF.Round(p.z * 10));
    public T Get<T>(WorldGrid g) where T : Structure => Supports.GetValueOrDefault(g) as T;
    public T Get<T>(Grid3 grid, StructureElement element) where T : Structure =>
        element == StructureElement.Center ? Get<T>(new WorldGrid(grid)) :
        GetFaceStructures(new(grid.x, grid.y + (element == StructureElement.Up ? 10 : -10), grid.z)).FirstOrDefault() as T;
}
internal sealed record SmallCell(Structure Device, Structure Other = null);
internal static class WorldManager
{
    public static string CurrentWorldId = TidePlugin.WorldId;
    public static bool HasGravityAtHeight(float height) => height < 500f;
}
internal static class GameManager { public static bool RunSimulation => !NetworkManager.IsClient; }
internal static class ThreadedManager { public static bool IsThread; }
internal static class NetworkManager { public static bool IsClient, IsServer; }
internal static class OcclusionManager
{
    public static class AllThings
    {
        public static readonly List<Thing> Items = [];
        public static IEnumerable<Thing> Active() => Items;
    }
}
internal static class OnServer
{
    public static readonly List<Thing> Destroyed = [];
    public static void MoveToWorld(DynamicThing child, float force)
    {
        if (force != 0 || !GameManager.RunSimulation || WorldManager.CurrentWorldId != TidePlugin.WorldId)
            throw new Exception("Unexpected locker drop");
        if (child.ParentSlot.Blocked) return;
        MoveToWorld(child, child.ThingTransform.position, child.ThingTransform.rotation);
    }
    public static void MoveToWorld(DynamicThing child, Vector3 position, Quaternion rotation)
    {
        if (child.ParentSlot?.Get() != child) throw new Exception("Unexpected slot removal");
        child.ParentSlot.Occupant = null;
        child.ParentSlot = null;
        child.ThingTransform.parent = null;
        child.ThingTransform.position = position;
        child.ThingTransform.rotation = rotation;
    }
    public static void Destroy(Thing device)
    {
        if ((device is Assets.Scripts.Objects.Structures.Locker || device.PrefabName == "StructureSuitStorageLocker") &&
            device.Slots.Any(slot => slot.Get()))
            throw new Exception("Locker still owns inventory at teardown");
        if (device is Objects.Rockets.LaunchMount mount)
            mount.OnDestroy();
        // Native portable destruction also vents any contents left on the tank.
        if (device is DynamicGasCanister tank && tank.InternalAtmosphere?.IsAwaitingEvent == true)
            throw new Exception("Early portable removal would release the same gas twice");
        // A removal during foreach invalidates the pool enumerator and fails the test.
        if (!OcclusionManager.AllThings.Items.Remove(device))
            throw new Exception("Repeated destroy");
        device.IsBeingDestroyed = true;
        Destroyed.Add(device);
    }
}
internal class Thing : MonoBehaviour
{
    public GridController GridController = GridController.World;
    public IndestructableDamageState DamageState = new();
    public bool IsBroken, IsOpen;
    public Bounds Bounds;
    public List<Slot> Slots = [];
    public long ReferenceId;
    public bool IsBeingDestroyed, IsCursor, Indestructable, DestroyChildrenOnDead;
    public string PrefabName;
    public Vector3 CenterPosition, Position;
    public Quaternion Rotation = new(Vector3.forward);
    public Transform ThingTransform = new();
    public Entity AttachedPassenger;
    public T GetComponentInChildren<T>(bool includeInactive) where T : Entity => AttachedPassenger as T;
    public static implicit operator bool(Thing t) => t != null;
    public static bool TryFind(Collider c, out Thing t) => (t = c?.Owner) != null;
}
internal class Structure : Thing
{
    public GridBounds GridBounds;
    public Vector3 RegisteredPosition => Position;
    public Quaternion RegisteredRotation => Rotation;
    public List<BuildState> BuildStates;
    public bool IsStructureCompleted;
    public float GridSize = 2f;
    public bool CanAirPass;
    public int CurrentBuildStateIndex;
    public BuildState CurrentBuildState;
    public Unit MaxPressureDelta;
    public ToolBasic RepairTools;
    public Grid3[] BlockingGrids;
    public PlacementSnap PlacementType;
}
internal enum PlacementSnap { FaceMount, Grid, Face }
internal class Cladding : Structure;
internal class BuildState { public bool BlockAir; }
internal class ToolBasic { public bool IsValid() => true; public Thing ToolEntry2; }
internal class IndestructableDamageState
{
    public bool Defend, Indestructable;
    public float Total, MaxDamage = 100;
    public void Damage(ChangeDamageType kind, float amount, DamageUpdateType update) => Total += amount;
}
internal enum ChangeDamageType { Increment }
internal enum DamageUpdateType { Brute }
internal class Wall : Structure
{
    public enum WallMaterial { Default, Metal, Composite, Glass }
    public WallMaterial WallMaterialType;
}
internal enum SmallGridBlock { Covers = 8, Everything = int.MaxValue }
internal class SmallGrid : Structure
{
    public const float SmallGridSize = 0.5f, SmallGridOffset = 0.25f;
    public SmallGridBlock SmallCollisionType = SmallGridBlock.Everything;
    public bool PortBlocked;
    public bool IsPipeEndCollision(SmallGrid other) => PortBlocked || other.PortBlocked;
}
internal class Door : SmallGrid;
internal class WallTransparent : Wall;
internal class Floor : Wall;
internal class Frame : Structure;
internal class Cable : SmallGrid, Objects.Rockets.IRocketInternals
{
    internal enum Type { normal, heavy }
    internal Type CableType;
    internal bool RupturedPrefab => true;
    public bool StrictlyInternal => false;
    public Networks.RocketNetwork RocketNetwork { get; set; }
    internal object CableNetwork = new();
    internal bool IsStraight;
    internal int StraightUnitLength;
    internal Vector3 ThingTransformPosition => Position;
    internal Quaternion ThingTransformRotation => Rotation;
    internal int Breaks;
    internal void Break() => Breaks++;
}
internal class SolarPanel : Structure;
internal class WindTurbineGenerator : Structure { public Vector3? Rotor; }
internal class LargeWindTurbineGenerator : WindTurbineGenerator;
internal class ElectricalInputOutput : SmallGrid;
internal class AreaPowerControl : ElectricalInputOutput;
internal class Transformer : ElectricalInputOutput, Objects.Rockets.IRocketInternals
{
    public bool StrictlyInternal => PrefabName == "StructureRocketTransformerSmall";
    public Networks.RocketNetwork RocketNetwork { get; set; }
}
internal class Battery : ElectricalInputOutput;
internal class DeviceInputOutput : Structure;
internal class Fermenter : DeviceInputOutput;
internal class DeviceInputOutputCircuit : DeviceInputOutput;
internal class Autolathe : Structure;
internal class ElectronicsPrinter : Structure;
internal class HydraulicPipeBender : Structure;
internal class ToolManufactory : Structure;
internal class OrganicsPrinter : Structure;
internal class SecurityPrinter : Structure;
internal class TerraformingManufactory : Structure;
internal class AirConditioner : DeviceInputOutputCircuit;
internal class FiltrationMachine : DeviceInputOutputCircuit;
internal class RocketFiltrationMachine : FiltrationMachine, Objects.Rockets.IRocketInternals
{
    public bool StrictlyInternal => true;
    public Networks.RocketNetwork RocketNetwork { get; set; }
}
internal class ElectrolysisMachine : DeviceInputOutputCircuit;
internal class Nitrolyzer : DeviceInputOutputCircuit;
internal class CombustorMachine : DeviceInputOutputCircuit;

namespace Assets.Scripts
{
    namespace GridSystem { }
    namespace Atmospherics { }
    namespace Networking { }
    namespace Objects
    {
        namespace Electrical { }
        namespace Entities { }
        namespace Pipes { }
        namespace Structures { }
    }
}
namespace Objects { namespace Structures { } namespace Electrical { } namespace Pipes { } }
