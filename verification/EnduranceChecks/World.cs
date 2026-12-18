using System.Xml.Linq;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Serialization;
using MillersTide;
using Objects.Rockets;
using UnityEngine;

namespace MillersTide
{
    static class TidePlugin { public const string WorldId = "MillerTide"; }
    static class TideStationRetrofit
    {
        public static bool IsLegacyAuxiliaryFitting(string name, Vector3 position) => false;
    }
}

namespace UnityEngine
{
    record struct Vector3(float x, float y, float z)
    {
        public float sqrMagnitude => x*x + y*y + z*z;
        public static Vector3 one => new(1, 1, 1);
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x+b.x, a.y+b.y, a.z+b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x-b.x, a.y-b.y, a.z-b.z);
        public static Vector3 operator *(Vector3 v, float s) => new(v.x*s, v.y*s, v.z*s);
    }
    readonly record struct Vector3Int(int x, int y, int z)
    {
        public static Vector3Int RoundToInt(Vector3 v) => new((int)MathF.Round(v.x), (int)MathF.Round(v.y), (int)MathF.Round(v.z));
    }
    readonly record struct Bounds(Vector3 center, Vector3 size)
    {
        public Vector3 extents => size * 0.5f;
        public Vector3 min => center - extents;
        public Vector3 max => center + extents;
        public bool Contains(Vector3 p) => p.x >= min.x && p.x <= max.x && p.y >= min.y &&
            p.y <= max.y && p.z >= min.z && p.z <= max.z;
    }
    readonly record struct Quaternion(float degrees)
    {
        public static Quaternion identity => default;
        public static float Angle(Quaternion a, Quaternion b) => MathF.Abs(a.degrees - b.degrees);
    }
    static class Mathf { public static float Abs(float v) => MathF.Abs(v); }
    static class Time { public static float unscaledTime; }
    static class Debug
    {
        public static void Log(string message) { }
        public static void LogWarning(string message) => Warnings.Add(message);
        public static readonly List<string> Warnings = [];
    }
    enum QueryTriggerInteraction { Ignore }
    static class LayerMask { public static int GetMask(string layer) => 1; }
    static class Physics
    {
        public static bool CheckBox(Vector3 center, Vector3 extents, Quaternion q, int layer, QueryTriggerInteraction trigger) => false;
    }
}

namespace Assets.Scripts.GridSystem { enum GameState { Loading, Running } }
namespace Assets.Scripts.Objects.Entities { class Human { } }
namespace Assets.Scripts.Networking { static class NetworkManager { public static bool IsClient => !GameManager.RunSimulation; } }
namespace Assets.Scripts.Serialization { class NodeTransit { public SpaceMapNode From, Destination; } }

namespace Assets.Scripts
{
    static class GameManager
    {
        public static bool RunSimulation = true;
        public static GameState GameState = GameState.Running;
    }
    static class WorldManager { public static string CurrentWorldId = TidePlugin.WorldId; }
    static class GridController { public static object World = new(); }
    static class OcclusionManager
    {
        public static readonly Things AllThings = new();
        public sealed class Things : List<Thing> { public IEnumerable<Thing> Active() => this; }
    }
    static class DataCollection
    {
        public static readonly SpawnData Station = new();
        public static T Get<T>(string id) where T : class => id == Station.Id ? Station as T : null;
    }
    class SpawnData
    {
        public string Id { get; }
        public List<StructureSpawnData> Structures { get; } = [];
        public SpawnData()
        {
            var plan = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Endurance.xml")).Root.Element("Spawn");
            Id = (string)plan.Attribute("Id");
            foreach (var item in plan.Elements("Structure"))
            {
                var spawn = item.Element("SpawnPosition");
                var offset = spawn.Element("Offset");
                var point = new Vector3((float)offset.Attribute("x"), (float)offset.Attribute("y"), (float)offset.Attribute("z"));
                var rule = Enum.Parse<SpawnPositionRule>((string)spawn.Attribute("Rule"));
                Structures.Add(new StructureSpawnData((string)item.Attribute("Id"), new(rule, new(point))));
            }
        }
    }
    enum SpawnPositionRule { Explicit }
    record Offset(Vector3 Position) { public Vector3 ToVector3() => Position; }
    record SpawnPositionData(SpawnPositionRule SpawnPositionRule, Offset Offset);
    static class ThingSpawnData { public static readonly List<long> PreSpawnedThingIds = []; }
    class StructureSpawnData(string prefab, SpawnPositionData data)
    {
        public Thing Prefab { get; } = prefab.StartsWith("StructureLaunchMount", StringComparison.Ordinal)
            ? new LaunchMount { PrefabName = prefab } : new Structure { PrefabName = prefab };
        public SpawnPositionData SpawnPositionData => data;
        public bool Fail;
        public bool Execute(object context, Objects.Entities.Human human)
        {
            if (Fail) return false;
            var part = new Structure { PrefabName = prefab, Position = data.Offset.ToVector3() };
            OcclusionManager.AllThings.Add(part);
            ThingSpawnData.PreSpawnedThingIds.Add(part.ReferenceId);
            return true;
        }
    }
}

namespace Assets.Scripts.Objects
{
    class Thing
    {
        static long nextId;
        public long ReferenceId { get; } = ++nextId;
        public string PrefabName, CustomName;
        public int PrefabHash => StringComparer.Ordinal.GetHashCode(PrefabName);
        public Vector3 Position;
        public Vector3 CenterPosition => Position;
        public Quaternion Rotation { get; set; }
        public ulong OwnerClientId;
        public bool HasOccupiedSlot, IsBeingDestroyed, Removed;
        public static implicit operator bool(Thing t) => t != null && !t.Removed;
        public static Thing Find(long id) => OcclusionManager.AllThings.FirstOrDefault(t => t.ReferenceId == id);
    }
    class Structure : Thing { }
    static class OnServer
    {
        public static readonly List<Thing> Destroyed = [];
        public static void Destroy(Thing part)
        {
            if (part.IsBeingDestroyed || !GameManager.RunSimulation) throw new InvalidOperationException("Invalid destruction");
            part.IsBeingDestroyed = true;
            Destroyed.Add(part);
        }

        // As in Unity, the removal callback runs after the update that requested it.
        public static void EndFrame()
        {
            foreach (var part in OcclusionManager.AllThings.Where(t => t.IsBeingDestroyed).ToArray())
            {
                OcclusionManager.AllThings.Remove(part);
                part.Removed = true;
                if (part is LaunchMount mount && mount.SpaceMapNode?.Owner == mount)
                {
                    SpaceMapNode.AllSpaceMapNodes.Remove(mount.SpaceMapNode);
                    mount.SpaceMapNode = null;
                }
            }
        }
    }
}

namespace Objects.Rockets
{
    class LaunchMount : Structure
    {
        public bool IsOrbital = true;
        public SpaceMapNode SpaceMapNode;
    }
    class SpaceMap
    {
        public static SpaceMap Current = new();
        public SpaceMapNode LowOrbitHubNode = new();
    }
    class SpaceMapNode
    {
        public static readonly List<SpaceMapNode> AllSpaceMapNodes = [];
        public LaunchMount Owner;
        public bool BeingDestroyed;
        public readonly List<Rocket> RocketsHere = [];
    }
    class Rocket
    {
        public static readonly List<Rocket> AllRockets = [];
        public static Bounds LowOrbitPlayableBounds => new(new(0, 2000, 0), new(4096, 1000, 4096));
        public SpaceMapNode TargetNode, CurrentNode;
        public NodeTransit CurrentTransit;
        public List<NodeTransit> AllPaths;
    }
}
