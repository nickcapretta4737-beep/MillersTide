using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Pipes;
using UnityEngine;
using Weather;

namespace UnityEngine
{
    internal readonly record struct Vector3(float x, float y, float z)
    {
        public static Vector3 up => new(0, 1, 0);
        public float sqrMagnitude => x * x + y * y + z * z;
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 operator *(Vector3 a, float b) => new(a.x * b, a.y * b, a.z * b);
    }
    internal class Object { public static implicit operator bool(Object target) => target != null; }
    internal sealed class Camera : Object
    {
        public bool isActiveAndEnabled = true;
        public Transform transform = new();
    }
    internal sealed class Transform { public Vector3 position; }
    internal readonly record struct RaycastHit(Collider collider);
    internal sealed class Collider : Object { public (int layer, int id) gameObject; }
    internal enum QueryTriggerInteraction { Ignore }
    internal static class Physics
    {
        public const int DefaultRaycastLayers = -1;
        public static int RaycastNonAlloc(Vector3 origin, Vector3 direction, RaycastHit[] hits, float distance,
            int mask, QueryTriggerInteraction query) => 0;
    }
    internal static class Mathf { public static float Max(float a, float b) => MathF.Max(a, b); }
    internal static class Time { public static float time; }
    internal static class Debug { public static void LogWarning(string text) => throw new Exception(text); }
}

namespace Assets.Scripts
{
    internal static class GameManager { public static bool RunSimulation = true; }
    internal static class WorldManager
    {
        public static string CurrentWorldId = MillersTide.TidePlugin.WorldId;
        public static bool HasGravityAtHeight(float y) => y < 800;
    }
    internal static class PlanetaryAtmosphereSimulation { public const float SpaceHeight = 800; }
    internal sealed class GridController
    {
        public static readonly GridController World = new();
        public readonly RoomController RoomController = new();
    }
    internal sealed class RoomController
    {
        public bool Sheltered;
        public bool GetRoom(GridSystem.WorldGrid cell) => Sheltered;
        public static bool IsRoomValid(bool room) => room;
    }
    internal enum Layers { Terrain }
}

namespace Assets.Scripts.GridSystem
{
    internal readonly record struct WorldGrid(Vector3 position);
    internal static class Cell { public static bool IsInCrewModule(WorldGrid grid, out int cabin) { cabin = 0; return false; } }
}

namespace Assets.Scripts.Atmospherics
{
    internal static class AtmosphereHelper
    {
        public static bool IsSubmerged(Vector3 air, object atmosphere, bool onlyWhenLiquidRendered) => false;
    }
    internal sealed class AtmosphericsController
    {
        public static AtmosphericsController World => null;
        public object GetAtmosphereLocal(GridSystem.WorldGrid grid, bool allowCrewModules) => null;
    }
}

namespace TerrainSystem
{
    internal sealed class VoxelTerrain : UnityEngine.Object
    {
        public static readonly VoxelTerrain Instance = new();
        public static object Octree => Instance;
        public static Vector3? Overhead;
        public bool OctreeRaycast(Vector3 origin, Vector3 direction, out Vector3? rock)
        {
            rock = Overhead;
            return rock.HasValue;
        }
    }
}

namespace Assets.Scripts.Objects
{
    internal class Thing : UnityEngine.Object
    {
        public long ReferenceId;
        public string PrefabName;
        public Vector3 CenterPosition = new(0, 20, 0);
        public bool IsCursor, IsBeingDestroyed, IsBroken;
        public GridController GridController = GridController.World;
        public static bool TryFind(Collider collider, out Thing owner) { owner = null; return false; }
    }
    internal class Structure : Thing { public bool IsStructureCompleted = true; }
    namespace Motherboards { internal enum LogicType { On } }
    internal sealed class WeatherStation : Pipes.Device { }
    namespace Pipes
    {
        internal sealed class CableNetwork(long id)
        {
            public long ReferenceId = id;
            public bool BeingDestroyed;
            public bool IsNetworkValid() => true;
        }
        internal class Device : Structure
        {
            public CableNetwork PowerCableNetwork;
            public bool OnOff = true, Powered = true, HasOnOffState = true, Indestructable;
            public bool CanLogicWrite(Motherboards.LogicType field) => HasOnOffState;
            public void SetLogicValue(Motherboards.LogicType field, double state) => OnOff = state != 0d;
            public static class AllDevices
            {
                public static readonly List<Device> Rods = new();
                public static IEnumerable<Device> Active() => Rods;
            }
        }
    }
    namespace Entities
    {
        internal enum EntityState { Alive, Sleeping }
        internal sealed class Brain { public bool IsOnline = true; }
        internal sealed class Human : Thing
        {
            public static readonly List<Human> AllHumans = new();
            public bool IsDead, IsLocalPlayer, IsSleeping;
            public EntityState State;
            public Brain OrganBrain = new();
            public Vector3 Forward = new(1, 0, 0);
        }
    }
}

namespace Weather
{
    internal static class WeatherManager
    {
        public static float WeatherStartTime;
        public static bool IsAboveStormHeight(float y) => y >= 500;
    }
}

namespace Objects.Structures { internal sealed class Frame : Structure; }

namespace MillersTide
{
    internal sealed partial class WaveImpact
    {
        private static bool CanAffectStructure(Structure structure) => throw new NotSupportedException();
    }
    internal static class TidePlugin { public const string WorldId = "MillerTide"; }
    internal static class TideSchedule
    {
        public const float SeaLevel = 18;
        public static float SeaLevelAt(float x) => SeaLevel;
    }
    internal static class TideDawnStorm { public static bool IsActive; }
    internal static class TideRainVisuals
    {
        public static bool Raining;
        public static bool IsRainingAt(float y) => (Raining || TideWeatherFront.Current.Electrical) && !WeatherManager.IsAboveStormHeight(y);
    }
    internal static class TideLightningNetwork { public const int RodStrikeFlag = int.MinValue; }
    internal static class TideLightningRodBuildable
    {
        public const string StructureName = "StructureMillerTideLightningRod";
        public static Vector3 Base(Structure rod) => rod.CenterPosition;
        public static Vector3 Tip(Structure rod) => Base(rod) + Vector3.up * 6;
    }
    internal static class TideLightningRodPower
    {
        public static readonly List<Device> Pulses = new();
        public static void BeginStrike(Device rod) => Pulses.Add(rod);
    }
    internal static class TideLightningTargets
    {
        public readonly record struct Impact(Vector3 Point, Vector3 Normal, Thing Target);
        public static int Ground;
        public static bool DrySurface;
        public static Thing GroundTarget;
        public static Vector3? DevicePoint;
        public static bool TryFindDevice(Vector3 observer, Thing thing, out Impact impact)
        {
            impact = new(DevicePoint ?? thing.CenterPosition, Vector3.up, thing);
            return DrySurface && !GridController.World.RoomController.Sheltered;
        }
        public static bool TryFindImpact(Vector3 observer, Vector3 forward, Camera camera, Random random, out Impact impact)
        {
            Ground++;
            impact = new(observer + forward * 14, Vector3.up, GroundTarget);
            return DrySurface;
        }
    }
    internal static class TideLightningIgnition
    {
        public static int Calls;
        public static void TryIgnite(Thing target, Vector3 point, Vector3 normal) => Calls++;
    }
    internal static class TideLightningExposure
    {
        public static Vector3? Contact;
        public static bool Measured;
        public static bool TryMeasure(Human player, out Vector3 point, out bool elevated)
        {
            point = Contact ?? player.CenterPosition;
            elevated = false;
            Measured = Contact.HasValue;
            return Measured;
        }
    }
    internal static class TideLightningCharge
    {
        public static int Calls;
        public static void Apply(Human player) => Calls++;
    }
    internal static class TideLightningKnockout
    {
        public static int Calls;
        public static void Apply(Human player) => Calls++;
    }
}
