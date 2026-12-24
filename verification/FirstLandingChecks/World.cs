using System.IO.Compression;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Objects.Rockets;
using Objects.Structures;
using UnityEngine;

namespace MillersTide
{
    internal static class TidePlugin { internal const string WorldId = "MillerTide", ModId = "Test"; }
    internal static class TideLunarSite { internal static bool Legacy; }
    internal static class TideLunarRoute
    {
        internal static bool Inside(Vector3 point) =>
            MathF.Abs(point.y - (TideLunarSite.Legacy ? 2361 : 3385)) < 90 &&
            (point.x + 768) * (point.x + 768) + (point.z + 768) * (point.z + 768) < 1000 * 1000;
    }
}
namespace UnityEngine
{
    internal readonly record struct Vector3(float x, float y, float z)
    {
        public float sqrMagnitude => x * x + y * y + z * z;
        public float magnitude => MathF.Sqrt(sqrMagnitude);
        public static Vector3 right => new(1, 0, 0);
        public static Vector3 left => new(-1, 0, 0);
        public static Vector3 forward => new(0, 0, 1);
        public static Vector3 back => new(0, 0, -1);
        public static Vector3 up => new(0, 1, 0);
        public static Vector3 one => new(1, 1, 1);
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x+b.x, a.y+b.y, a.z+b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x-b.x, a.y-b.y, a.z-b.z);
        public static Vector3 operator *(Vector3 a, float f) => new(a.x*f, a.y*f, a.z*f);
    }
    internal readonly record struct Vector3Int(int x, int y, int z);
    internal readonly record struct Bounds(Vector3 center, Vector3 size)
    {
        public Vector3 extents => size * 0.5f;
        public bool Intersects(Bounds other)
        {
            var diff = center - other.center;
            var span = extents + other.extents;
            return MathF.Abs(diff.x) <= span.x && MathF.Abs(diff.y) <= span.y && MathF.Abs(diff.z) <= span.z;
        }
    }
    internal readonly struct Quaternion { public static Quaternion identity => default; }
    internal enum QueryTriggerInteraction { Ignore }
    internal static class Mathf { internal static float Max(float a,float b) => Math.Max(a,b); }
    internal static class Animator { internal static int StringToHash(string name) => name.GetHashCode(); }
    internal static class Debug
    {
        internal static void Log(string message) { }
        internal static void LogWarning(string message) => throw new Exception(message);
    }
    internal static class Physics
    {
        internal const int DefaultRaycastLayers = -1;
        internal static bool CheckBox(Vector3 center, Vector3 extent, Quaternion q, int layers, QueryTriggerInteraction trigger) => false;
    }
}
namespace HarmonyLib
{
    internal class Harmony
    {
        internal Harmony(string id) { }
        internal void Patch(string name, HarmonyMethod prefix = null, HarmonyMethod postfix = null) { }
        internal void UnpatchSelf() { }
    }
    internal class HarmonyMethod { internal HarmonyMethod(Type type, string method) { } }
    internal static class AccessTools
    {
        internal static string DeclaredMethod(Type type, string name, Type[] args) => name;
    }
}
namespace Assets.Scripts
{
    internal enum GameState { Running, Loading }
    internal static class GameManager
    {
        internal static bool RunSimulation = true;
        internal static GameState GameState = GameState.Running;
    }
    internal static class WorldManager
    {
        internal static string CurrentWorldId = "MillerTide";
        internal static bool Creative;
        internal static bool IsCreative() => Creative;
    }
    internal enum Layers { Terrain }
    internal static class OcclusionManager
    {
        internal static readonly Things AllThings = new();
        internal sealed class Things : List<Thing> { internal IEnumerable<Thing> Active() => this; }
    }
    internal sealed class GridController
    {
        internal static readonly GridController World = new();
        internal readonly RoomController RoomController = new();
        internal T Get<T>(WorldGrid cell) where T : Structure =>
            OcclusionManager.AllThings.OfType<T>().SingleOrDefault(s => s.Position == cell.Point);
    }
}
namespace Assets.Scripts.GridSystem
{
    internal readonly record struct WorldGrid(Vector3 Point);
    internal class RoomController
    {
        internal object GetRoom(Vector3 point) => null;
        internal static bool IsRoomValid(object room) => room != null;
    }
}
namespace Assets.Scripts.Networking { internal static class NetworkManager { internal static bool IsClient; } }
namespace Assets.Scripts.Objects
{
    internal class Thing
    {
        private static long nextId;
        internal Vector3 Position;
        internal string PrefabName, CustomName;
        internal long ReferenceId;
        internal Vector3 CenterPosition => Position;
        internal Bounds Bounds => new(Position, Vector3.one * 2f);
        internal bool IsBeingDestroyed;
        internal Vector3 ThingTransformPosition => Position;
        internal bool IsCursor => false;
        internal int PrefabHash => PrefabName.GetHashCode();
        public static implicit operator bool(Thing t) => t != null;
        internal static T Create<T>(int hash, Vector3 position, Quaternion q, long id) where T : Structure, new()
        {
            string name = new[] { "StructureFrame", "StructureLaunchMount", "StructureLaunchMountOrbital" }
                .Single(s => hash == s.GetHashCode());
            var part = new T { Position = position, PrefabName = name, ReferenceId = ++nextId };
            OcclusionManager.AllThings.Add(part);
            if (part is LaunchMount mount)
            {
                mount.SpaceMapNode = new SpaceMapNode { Owner = mount };
                SpaceMapNode.AllSpaceMapNodes.Add(mount.SpaceMapNode);
            }
            return part;
        }
    }
    internal class DynamicThing : Thing { internal object ParentSlot => null; }
    internal class Structure : Thing
    {
        internal int CurrentBuildStateIndex;
        internal bool IsBroken;
        internal int Updates;
        internal bool IsStructureCompleted => CurrentBuildStateIndex > 0;
        internal List<int> BuildStates => PrefabName.EndsWith("Orbital") ? [0, 1] : [0, 1, 2];
        internal void UpdateBuildStateAndVisualizer(int stage, int _)
        {
            Updates++;
            CurrentBuildStateIndex = stage;
        }
    }
    internal static class Prefab
    {
        internal static T Find<T>(string name) where T : Structure, new() => new() { PrefabName = name };
    }
    internal static class OnServer
    {
        internal static void Destroy(Structure part)
        {
            OcclusionManager.AllThings.Remove(part);
            if (part is LaunchMount m) SpaceMapNode.AllSpaceMapNodes.Remove(m.SpaceMapNode);
        }
    }
}
namespace Objects.Structures
{
    internal sealed class Frame : Structure { internal bool AllowMounting => IsStructureCompleted; }
}
namespace Objects.Rockets
{
    internal enum RocketState { None, OnLaunchMount, Landing, Launching }
    internal class RocketNetwork { internal Structure Anchor; }
    internal class NodeTransit { internal SpaceMapNode Destination; }
    internal class Rocket
    {
        internal static readonly List<Rocket> AllRockets = new();
        internal RocketNetwork RocketNetwork;
        internal NodeTransit CurrentTransit;
        internal float Velocity;
        internal LaunchMount SizedTo;
        internal void SetRocketSizeToLaunchMount(LaunchMount pad) => SizedTo = pad;
        internal void SetCurrentNode(SpaceMapNode node)
        {
            CurrentNode?.RocketsHere.Remove(this);
            CurrentNode = node;
            node?.RocketsHere.Add(this);
        }
        internal RocketState RocketState;
        internal SpaceMapNode TargetNode, CurrentNode;
        internal float Progress;
        internal bool BeingDestroyed;
        internal void PhysicsUpdate() { }
        internal void ChangeTarget(SpaceMapNode node) => TargetNode = node == CurrentNode ? null : node;
    }
    internal class LaunchMount : Structure
    {
        internal bool IsOrbital => PrefabName.EndsWith("Orbital");
        internal SpaceMapNode SpaceMapNode;
        internal Vector3 RocketTransformPosition => Position + Vector3.up * 2f;
    }
    internal class SpaceMapNode
    {
        internal static readonly List<SpaceMapNode> AllSpaceMapNodes = new();
        internal int OtherNodes;
        internal bool BeingDestroyed;
        internal readonly List<Rocket> RocketsHere = new();
        internal object Owner;
        internal int DynamicNodeCount() => OtherNodes;
    }
    internal class SpaceMap
    {
        internal static readonly SpaceMap Current = new();
        internal readonly SpaceMapNode EntryNode = new(), LowOrbitHubNode = new();
    }
}
namespace TerrainSystem
{
    internal sealed class VoxelTerrain
    {
        internal static readonly VoxelTerrain Instance = new();
        public static implicit operator bool(VoxelTerrain terrain) => terrain != null;
        internal static readonly object ReadOnlyOctree = new(), Octree = new();
        internal static bool Excavated;
        internal static readonly Dictionary<Vector3Int, byte> Samples = new();
        internal static float GetDensityWorldSpace(Vector3Int p) => Excavated ? 0f : Samples[p] / 255f;
        internal bool OctreeRaycast(Vector3 from, Vector3 dir, out Vector3? rock)
        {
            rock = null;
            return false;
        }

        // Read real .dat ground and clearance voxels for all fallback sites.
        internal static void Sample(Vector3[] sites)
        {
            var query = new HashSet<Vector3Int>();
            foreach (var p in sites)
            for (int x = (int)p.x - 4; x < p.x + 4; x++)
            for (int z = (int)p.z - 4; z < p.z + 4; z++)
            for (int y = (int)p.y - 2; y <= p.y + 10; y++)
                query.Add(new Vector3Int(x,y,z));
            foreach (var tile in query.GroupBy(p => (X:(p.x + 2048) >> 10, Y:p.y >> 10, Z:(p.z + 2048) >> 10)))
            {
                var (a,b,c) = tile.Key;
                int id = 8 * ((a >> 1) | ((b >> 1) << 1) | ((c >> 1) << 2)) + (a & 1) + 2*(b & 1) + 4*(c & 1);
                var path = Path.Combine(AppContext.BaseDirectory, "../../../../../Mod/GameData/Worlds/MillerTide/Terrain", $"Terrain{id}.dat");
                using var stream = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
                using var decoded = new MemoryStream();
                stream.CopyTo(decoded);
                var data = decoded.GetBuffer();
                int cursor = 4;
                void Read(int x, int y, int z, int size)
                {
                    if (data[cursor++] == 0)
                    {
                        int half = size / 2;
                        for (int i = 0; i < 8; i++)
                            Read(x+(i&1)*half, y+((i>>1)&1)*half, z+((i>>2)&1)*half, half);
                        return;
                    }
                    if (size == 1 && query.Contains(new Vector3Int(x,y,z))) Samples[new Vector3Int(x,y,z)] = data[cursor];
                    cursor += 2;
                }
                Read(1024*a - 2048, 1024*b, 1024*c - 2048, 1024);
            }
        }
    }
}
