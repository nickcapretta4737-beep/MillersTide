using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using UnityEngine;

namespace Assets.Scripts
{
    internal static class CameraController { internal static Camera CurrentCamera; }
    internal static class GameManager { internal static bool RunSimulation = true, IsBatchMode = false; }
    internal static class WorldManager
    {
        internal static int Seed = 422;
        internal static string CurrentWorldId = MillersTide.TidePlugin.WorldId;
    }
    internal sealed class GridController
    {
        internal static readonly GridController World = new();
        internal static GridController AllStructuresPool => World;
        internal readonly Dictionary<Grid3, Structure> Parts = new();
        internal readonly Dictionary<(Grid3, Vector3), Structure> Faces = new();
        internal int Scans;
        internal IEnumerable<Structure> Active()
        {
            ++Scans;
            return Parts.Values.Concat(Faces.Values);
        }
        internal T Get<T>(WorldGrid cell) where T : Structure => Parts.GetValueOrDefault(cell.Value) as T;
        internal Structure GetFaceStructure(Grid3 cell, Vector3 direction) => Faces.GetValueOrDefault((cell, direction));
    }
}
namespace Assets.Scripts.Networking
{
    internal static class NetworkManager { internal static bool IsClient; }
}
namespace Assets.Scripts.GridSystem
{
    internal readonly record struct Grid3(int x, int y, int z)
    {
        internal static Grid3 Up => new(0, 20, 0);
        internal Vector3 ToVector3() => new(x * 0.1f, y * 0.1f, z * 0.1f);
        public static Grid3 operator -(Grid3 a, Grid3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
    }
    internal readonly record struct WorldGrid(Grid3 Value)
    {
        internal WorldGrid(Vector3 p) : this(new Grid3(Axis(p.x), Axis(p.y), Axis(p.z))) { }
        private static int Axis(float v) => 10 + 20 * (int)MathF.Floor(v / 2f);
    }
}
namespace Assets.Scripts.Objects
{
    internal class Thing : UnityEngine.Object
    {
        public static bool TryFind(Collider collider, out Thing owner) => owner = collider?.Owner;
    }
    internal class Structure : Thing
    {
        internal string PrefabName;
        internal long ReferenceId = 1;
        internal bool IgnoreSave;
        internal Bounds Bounds = new(new Vector3(1f, 1f, 1f));
        internal Quaternion Rotation;
        internal GridController GridController = GridController.World;
        internal Vector3 CenterPosition;
        internal bool IsCursor = false, IsBeingDestroyed = false, IsBroken = false, Indestructable = false;
        internal int CurrentBuildStateIndex = 2;
        internal readonly State CurrentBuildState = new();
        internal readonly Health DamageState = new();
    }
    internal sealed class State { internal Collider[] Colliders; }
    internal enum ChangeDamageType { Increment }
    internal enum DamageUpdateType { Brute }
    internal sealed class Health
    {
        internal float Total, MaxDamage = 100;
        internal bool Defend = false, Indestructable = false;
        internal int Hits;
        internal void Damage(ChangeDamageType change, float amount, DamageUpdateType type)
        {
            Hits++;
            Total += amount;
        }
    }
}
namespace Assets.Scripts.Objects.Structures
{
    internal sealed class StructureSpawnPoint : Structure { }
    internal sealed class TutorialSpawnPoint : Structure { }
}
namespace Assets.Scripts.Objects.Electrical
{
    internal sealed class CableRuptured : Structure { }
}
namespace Objects.Structures
{
    internal sealed class Frame : Structure { }
    internal sealed class Geyser : Structure { }
}
namespace TerrainSystem
{
    internal static class VoxelConstants { internal static readonly Vector3 TerrainMeshOffset = new(0.5f, 0.5f, 0.5f); }
    internal sealed class VoxelTerrain : UnityEngine.Object
    {
        internal static readonly VoxelTerrain Instance = new();
        internal static readonly object Octree = new();
        internal static readonly Dictionary<(float, float), float> Heights = new();
        internal static readonly Dictionary<Vector3Int, float> Densities = new();
        internal static float GetDensityWorldSpace(Vector3Int p) => Densities.GetValueOrDefault(p);
        internal bool OctreeRaycast(Vector3 from, Vector3 direction, out Vector3? hit)
        {
            hit = Heights.TryGetValue((from.x, from.z), out float h) ? new Vector3(from.x, h - 0.5f, from.z) : null;
            return hit.HasValue;
        }
    }
}
namespace UnityEngine
{
    internal readonly record struct Vector3Int(int x, int y, int z);
    internal enum Layers { Terrain = 8 }
    internal readonly record struct Bounds(Vector3 extents);
    internal readonly record struct Quaternion(bool QuarterTurn)
    {
        public static Vector3 operator *(Quaternion rotation, Vector3 v) =>
            rotation.QuarterTurn ? new Vector3(v.z, v.y, -v.x) : v;
    }
    internal static class Debug { public static void LogWarning(string text) => throw new Exception(text); }
    internal static class Application { internal static bool isBatchMode; }
    internal enum QueryTriggerInteraction { Ignore }
    internal sealed class Collider : Object
    {
        internal bool enabled = true, isTrigger = false;
        internal int Layer;
        internal readonly GameObject gameObject = new();
        internal Thing Owner;
    }
    internal sealed class GameObject { internal bool activeInHierarchy = true; }
    internal readonly record struct RaycastHit(Collider collider, Vector3 point);
    internal static class Physics
    {
        internal const int DefaultRaycastLayers = -5;
        internal static readonly Dictionary<(float, float), RaycastHit> Hits = new();
        internal static bool Raycast(Vector3 p, Vector3 d, out RaycastHit hit, float distance,
            int mask, QueryTriggerInteraction q) => Hits.TryGetValue((p.x, p.z), out hit) &&
                (mask & (1 << hit.collider.Layer)) != 0;
    }
}
namespace MillersTide
{
    internal static class TidePlugin { internal const string WorldId = "MillerTide"; }
    internal static class TideFirstLanding
    {
        internal static Structure Ghost;
        internal static bool IsUnfinishedStarter(Structure part) => part == Ghost;
    }
    internal static class TideLunarSite
    {
        internal const float Radius = 1000f;
        internal static Vector3 Center => new(-768f, 2220f, -768f);
        internal static bool Contains(Vector3 p) => p.y is >= 2050f and <= 2500f &&
            (p.x - Center.x) * (p.x - Center.x) + (p.z - Center.z) * (p.z - Center.z) <= (Radius + 64f) * (Radius + 64f);
        internal static float SurfaceY(float x, float z) => 2360f;
    }
}
