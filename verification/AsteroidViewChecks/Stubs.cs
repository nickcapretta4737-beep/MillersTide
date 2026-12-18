using System.Reflection;
using Assets.Scripts.GridSystem;
using UnityEngine;

namespace HarmonyLib
{
    // Capture the callbacks the mod registers. Native terrain supplies the arguments in game.
    internal static class AccessTools
    {
        internal static MethodInfo DeclaredMethod(Type type, string name, Type[] args = null) =>
            type.GetMethod(name, BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic);
        internal static IEnumerable<CodeInstruction> MethodReplacer(this IEnumerable<CodeInstruction> code,
            MethodInfo original, MethodInfo replacement) => code;
    }
    internal class CodeInstruction;
    internal sealed record HarmonyMethod(Type Type, string Name);
    internal sealed class Harmony
    {
        internal static readonly Dictionary<string, MethodInfo> After = new();
        internal Harmony(string id) { }
        internal void Patch(MethodInfo target, HarmonyMethod prefix = null, HarmonyMethod postfix = null,
            HarmonyMethod transpiler = null, HarmonyMethod finalizer = null)
        {
            if (postfix != null)
                After.Add(target.Name, AccessTools.DeclaredMethod(postfix.Type, postfix.Name));
        }
        internal void UnpatchSelf() => After.Clear();
    }
}

namespace MillersTide
{
    internal static class TidePlugin { internal const string WorldId = "MillerTide", ModId = "test"; }
    internal static class TideVisuals { internal static int WorldLayer(int mask) => mask == 0 ? -1 : 0; }
    internal sealed class TideLunarGlobe : IDisposable
    {
        internal static int Draws;
        internal static bool Broken;
        internal void Draw(Camera camera, int layer, Vector3 center, float radius, Vector3 sun, bool linear, float opacity)
        {
            if (Broken) throw new Exception("Unavailable lunar material");
            Draws++;
        }
        public void Dispose() { }
    }
}
namespace Assets.Scripts.GridSystem { internal enum GameState { Running, Loading, Paused } }
namespace Assets.Scripts.Inventory { internal static class InventoryManager { internal static Vector3 WorldPosition => default; } }
namespace Assets.Scripts
{
    internal static class GameManager
    {
        internal static bool IsBatchMode;
        internal static GameState GameState = GameState.Running;
    }
    internal static class PlanetaryAtmosphereSimulation { internal const float SpaceHeight = 1000f; }
    internal static class OrbitalSimulation { internal static Vector3 WorldSunVector => Vector3.up; }
    internal static class CameraController { internal static Camera CurrentCamera = new(); }
    internal sealed class WorldSetting
    {
        internal static readonly WorldSetting Current = new();
        internal string Id = MillersTide.TidePlugin.WorldId;
    }
    internal static class OrbitalViewController
    {
        internal static float RecenterX => 0f;
        internal static float RecenterZ => 0f;
        internal static void Update() { }
    }
}
namespace TerrainSystem
{
    internal static class VoxelConstants
    {
        internal static int Size = 4096;
        internal static int Offset => Size / 2;
    }
    internal class ReadonlyVoxelOctree { internal int CheckSum; }
    internal class VoxelTerrain
    {
        internal static VoxelTerrain ReadOnlyOctree = new();
        internal readonly ReadonlyVoxelOctree[] Octrees = Enumerable.Range(0, 64).Select(i => new ReadonlyVoxelOctree()).ToArray();
        internal bool IsChecksumValid(int[] checksums) => false;
        internal static byte GetReadonlyDensityWorldSpace(Vector3Int position) => throw new NotSupportedException();
    }
    internal class InstancedIndirectDrawCall { internal void Draw() { } }
    internal class MinableVisualizerDrawCallBlock { internal void Render() { } }
    internal class MinableDrawCallBlock { internal void Render() { } }
}
namespace TerrainSystem.Lods
{
    internal class LodMeshRenderer
    {
        internal readonly Cache CacheObject = new();
        internal sealed class Cache { internal Vector3Int Key; }
        internal void SetMesh() { }
        internal void SetShouldRender() { }
        internal void Clear() { }
    }
    internal class LodMeshRendererWithCollision : LodMeshRenderer;
    internal static class LodManager
    {
        internal static void CalculateLods(ILodRequester r, List<LodGroup> l) { }
        internal static bool OutOfBounds(Vector3Int index, int size) => true;
    }
    internal record LodGroup(int Level, HashSet<Vector3Int> Indices);
    internal class LodInfo;
    internal interface ILodRequester
    {
        bool ShouldRender { get; }
        Vector3 CenterPosition { get; }
        HashSet<Vector3Int>[] RequestedLods { get; set; }
        LodInfo LodInfo { get; }
        string DisplayName { get; }
        ushort NetworkUpdateFlags { get; set; }
        long ReferenceId { get; set; }
        bool BeingDestroyed { get; set; }
        void PrintDebugInfo(bool children);
        void OnAssignedReference();
        int ThreadCost { get; }
        bool CanThread();
        string DebugName();
    }
}
namespace UnityEngine.Rendering
{
    internal enum LightProbeUsage { Off }
    internal enum ShadowCastingMode { Off }
}
namespace UnityEngine
{
    internal static class Application { internal static bool isBatchMode => Assets.Scripts.GameManager.IsBatchMode; }
    internal enum ColorSpace { Linear }
    internal static class QualitySettings { internal static ColorSpace activeColorSpace => ColorSpace.Linear; }
    internal static class Debug { internal static void LogWarning(string text) { } }
    internal static class Shader { internal static int PropertyToID(string name) => name.GetHashCode(); }
    internal static class Graphics
    {
        internal static void DrawMeshInstancedIndirect(params object[] args) { }
    }
    internal class Mesh;
    internal class Material;
    internal class ComputeBuffer;
    internal sealed class MaterialPropertyBlock
    {
        internal bool isEmpty = true;
        internal void SetFloat(int key, float value) => isEmpty = false;
    }
    internal sealed class Transform
    {
        internal Vector3 position;
        internal Vector3 localScale = Vector3.one;
    }
    internal class Camera
    {
        internal static Camera main { get; set; }
        internal bool isActiveAndEnabled = true;
        internal int cullingMask = -1;
        internal bool orthographic = false;
        internal readonly Transform transform = new();
        public static implicit operator bool(Camera value) => value != null;
    }
    internal class MeshRenderer
    {
        internal bool forceRenderingOff;
        internal readonly Transform transform = new();
        internal bool HasProperties;
        internal void SetPropertyBlock(MaterialPropertyBlock block) => HasProperties = block?.isEmpty == false;
        internal void GetPropertyBlock(MaterialPropertyBlock block) => block.isEmpty = !HasProperties;
        public static implicit operator bool(MeshRenderer value) => value != null;
    }
    internal readonly record struct Vector3Int(int x, int y, int z);
    internal readonly record struct Vector3(float x, float y, float z)
    {
        internal static Vector3 one => new(1, 1, 1);
        internal static Vector3 up => new(0, 1, 0);
        internal static Vector3 down => new(0, -1, 0);
        internal Vector3 normalized => this * (1f / MathF.Sqrt(x*x + y*y + z*z));
        internal static Vector3 Lerp(Vector3 a, Vector3 b, float t) => a + (b - a) * Math.Clamp(t, 0f, 1f);
        public static Vector3 operator -(Vector3 a) => new(-a.x, -a.y, -a.z);
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 operator *(Vector3 a, float n) => new(a.x * n, a.y * n, a.z * n);
    }
    internal readonly record struct Bounds(Vector3 center, Vector3 size)
    {
        internal Vector3 min => center - size * 0.5f;
        internal Vector3 max => center + size * 0.5f;
        internal bool Intersects(Bounds b) => min.x <= b.max.x && min.y <= b.max.y && min.z <= b.max.z &&
            b.min.x <= max.x && b.min.y <= max.y && b.min.z <= max.z;
    }
    internal static class Mathf
    {
        internal static float Sqrt(float value) => MathF.Sqrt(value);
        internal static float Max(float a, float b) => MathF.Max(a, b);
        internal static float Abs(float value) => MathF.Abs(value);
        internal static float InverseLerp(float a, float b, float v) => Math.Clamp((v - a) / (b - a), 0f, 1f);
        internal static float SmoothStep(float a, float b, float t) => a + t * t * (3f - 2f * t) * (b - a);
    }
}
