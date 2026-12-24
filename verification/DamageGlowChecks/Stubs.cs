// Use Unity's own value types. Capture draw submissions without starting a player.
extern alias engine;
global using Bounds = engine::UnityEngine.Bounds;
global using Color32 = engine::UnityEngine.Color32;
global using HideFlags = engine::UnityEngine.HideFlags;
global using Matrix4x4 = engine::UnityEngine.Matrix4x4;
global using MeshTopology = engine::UnityEngine.MeshTopology;
global using Quaternion = engine::UnityEngine.Quaternion;
global using Vector3 = engine::UnityEngine.Vector3;
global using engine::UnityEngine.Rendering;
using UnityEngine;

namespace MillersTide
{
    internal static class TidePlugin { internal const string WorldId = "MillerTide"; }
    internal static class TideVisuals { internal static int WorldLayer(int mask) => (mask & 1) != 0 ? 0 : -1; }
}

namespace Assets.Scripts
{
    internal static class WorldManager { internal static string CurrentWorldId = MillersTide.TidePlugin.WorldId; }
    internal static class GameManager { internal static bool IsBatchMode; }
    internal class GridController
    {
        internal static GridController World = new();
        internal static readonly Registry AllStructuresPool = new();
        internal class Registry : List<Objects.Structure>
        {
            internal int Scans;
            internal Registry Active() { ++Scans; return this; }
        }
    }
}

namespace Assets.Scripts.Objects
{
    internal class Damage
    {
        internal float Total = .001f, MaxDamage = 100;
        internal bool Indestructable;
    }
    internal class Structure : UnityEngine.Object
    {
        internal long ReferenceId = 1;
        internal GridController GridController = GridController.World;
        internal Damage DamageState = new();
        internal bool IsInstantiated = true, IsCursor, IsBeingDestroyed, Indestructable, ThingTransform = true;
        internal bool IsBroken => DamageState.Total >= DamageState.MaxDamage;
        internal Vector3 RegisteredPosition;
        internal Vector3 ThingTransformPosition => RegisteredPosition;
        internal Quaternion ThingTransformRotation = Quaternion.identity;
        internal Bounds Bounds;
    }
}

namespace UnityEngine.Rendering { }
namespace UnityEngine
{
    internal static class Application { internal static bool isBatchMode; }
    internal static class Time { internal static float unscaledTime; }
    internal static class Debug { internal static void LogWarning(string text) => throw new Exception(text); }
    internal class Object
    {
        internal string name;
        internal HideFlags hideFlags;
        internal bool destroyed;
        public static void Destroy(Object obj) => obj.destroyed = true;
        public static implicit operator bool(Object obj) => obj is { destroyed: false };
    }
    internal class Camera : Object
    {
        internal int cullingMask = 1;
        internal bool isActiveAndEnabled = true, orthographic;
        internal Camera transform => this;
        internal Vector3 position;
    }
    internal class Shader : Object
    {
        internal static bool ColorShader = true;
        internal static Shader Find(string name) => ColorShader || name == "Sprites/Default" ? new() { name = name } : null;
        internal bool isSupported => true;
    }
    internal class Material(Shader shader) : Object
    {
        internal string ShaderName => shader.name;
        internal int renderQueue;
        internal readonly Dictionary<string, int> Values = new();
        internal void SetInt(string key, int value) => Values[key] = value;
    }
    internal class Mesh : Object
    {
        internal int subMeshCount, uploads;
        internal Vector3[] vertices;
        internal Color32[] colors;
        internal Dictionary<MeshTopology, int[]> indices = new();
        internal void MarkDynamic() { }
        internal void Clear() => indices.Clear();
        internal void SetVertices(List<Vector3> v) { uploads++; vertices = v.ToArray(); }
        internal void SetColors(List<Color32> c) => colors = c.ToArray();
        internal void SetIndices(List<int> list, MeshTopology type, int index) => indices.Add(type, list.ToArray());
    }
    internal static class Graphics
    {
        internal static int Draws;
        internal static Mesh Last;
        internal static Material Material;
        internal static Camera Camera;
        internal static void DrawMesh(Mesh mesh, Matrix4x4 matrix, Material mat, int layer, Camera camera, int index,
            object options, ShadowCastingMode shadows, bool receiveShadows, object probeAnchor, LightProbeUsage lightProbeUsage)
        {
            if (index != Draws % 2 || shadows != ShadowCastingMode.Off || receiveShadows || mesh.subMeshCount != 2)
                throw new InvalidDataException("Unexpected mesh submission");
            Draws++;
            Last = mesh;
            Material = mat;
            Camera = camera;
        }
    }
}
