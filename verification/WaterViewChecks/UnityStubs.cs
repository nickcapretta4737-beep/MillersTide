using System.Reflection;
using UnityEngine;

internal sealed class CameraFilterPack_Light_Water : Behaviour
{
    internal GameObject gameObject;
    internal float Alpha, Size, Speed;
}

namespace Assets.Scripts
{
    internal sealed class CameraController : UnityEngine.Object
    {
        internal static CameraController Instance = new();
        internal static bool IsUnderWater;
        internal static bool IsThirdPerson;
        internal CameraFilterPack_Light_Water WaterVisionFX;
    }
}

namespace UnityEngine
{
    internal static class Time
    {
        internal static float unscaledTime;
        internal static float time => unscaledTime;
    }
    internal static class Debug
    {
        internal static int Warnings;
        internal static void LogWarning(string message) => Warnings++;
    }
    internal class Object
    {
        internal bool Destroyed;
        public static implicit operator bool(Object value) => value != null && !value.Destroyed;
        protected static void Destroy(Object value) => value.Destroyed = true;
    }
    internal class Behaviour : Object
    {
        private bool active = true;
        internal bool enabled
        {
            get => active;
            set
            {
                if (active == value) return;
                active = value;
                if (!active) GetType().GetMethod("OnDisable", BindingFlags.NonPublic | BindingFlags.Instance)?.Invoke(this, null);
            }
        }
    }
    internal class MonoBehaviour : Behaviour { }
    internal sealed class GameObject : Object
    {
        internal T AddComponent<T>() where T : new() => new T();
    }
    internal readonly record struct Vector4(float x, float y, float z, float w);
    internal sealed class RenderTexture(int width = 1280, int height = 720, int format = 1) : Object
    {
        internal readonly int width = width, height = height, format = format;
        internal static readonly HashSet<RenderTexture> Active = [];
        internal static RenderTexture GetTemporary(int w, int h, int depth, int format)
        {
            var temp = new RenderTexture(w, h, format);
            Active.Add(temp);
            return temp;
        }
        internal static void ReleaseTemporary(RenderTexture texture)
        {
            if (!Active.Remove(texture)) throw new InvalidOperationException("Invalid temporary release");
        }
    }
    internal sealed class Camera : Object
    {
        internal readonly GameObject gameObject = new();
        internal readonly Transform transform = new();
        internal bool orthographic;
        internal float nearClipPlane = 0.1f, farClipPlane = 800f;
        internal DepthTextureMode depthTextureMode;
    }
    [Flags] internal enum DepthTextureMode { None = 0, Depth = 1, DepthNormals = 2 }
    internal enum HideFlags { HideAndDontSave }
    internal sealed class Shader(string name) : Object
    {
        internal static string Missing, Unsupported;
        internal readonly string name = name;
        internal bool isSupported => name != Unsupported;
        internal static Shader Find(string name) => name == Missing ? null : new(name);
        internal static int PropertyToID(string name) => name.GetHashCode();
    }
    internal sealed class Material : Object
    {
        private readonly Dictionary<int, float> floats = new();
        internal static readonly List<Material> Created = [];
        internal readonly Shader shader;
        internal RenderTexture Second;
        internal Color LastColor;
        internal HideFlags hideFlags;
        internal Material(Shader shader)
        {
            this.shader = shader;
            Created.Add(this);
        }
        internal void SetVector(int id, Vector4 value) { }
        internal void SetTexture(int id, RenderTexture value)
        {
            if (id == Shader.PropertyToID("_MainTex2")) Second = value;
        }
        internal void SetFloat(int id, float value) => floats[id] = value;
        internal void SetColor(int id, Color value) => LastColor = value;
        internal float this[string key] => floats[Shader.PropertyToID(key)];
    }
    internal static class Graphics
    {
        internal static readonly List<(RenderTexture Source, RenderTexture Destination, Material Effect, RenderTexture Second)> Calls = [];
        internal static void Blit(RenderTexture source, RenderTexture destination, Material material = null, int pass = 0) =>
            Calls.Add((source, destination, material, material?.Second));
    }
    internal record struct Vector3(float x, float y, float z)
    {
        internal static Vector3 up => new(0f, 1f, 0f);
        internal static Vector3 zero => default;
        internal static Vector3 one => new(1f, 1f, 1f);
        internal static Vector3 right => new(1f, 0f, 0f);
        internal static Vector3 Lerp(Vector3 a, Vector3 b, float t) => a + (b - a) * Mathf.Clamp01(t);
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
        internal float sqrMagnitude => x * x + y * y + z * z;
        internal float magnitude => MathF.Sqrt(sqrMagnitude);
        internal Vector3 normalized => sqrMagnitude > 0f ? this * (1f / MathF.Sqrt(sqrMagnitude)) : default;
        public static Vector3 operator *(Vector3 v, float k) => new(v.x * k, v.y * k, v.z * k);
    }
    internal record struct Color(float r, float g, float b, float a = 1f)
    {
        internal static Color white => new(1, 1, 1);
        public static Color operator +(Color x, Color y) => new(x.r + y.r, x.g + y.g, x.b + y.b, x.a + y.a);
        public static Color operator *(Color x, float k) => new(x.r * k, x.g * k, x.b * k, x.a * k);
        internal static Color Lerp(Color first, Color second, float t) => new(
            Mathf.Lerp(first.r, second.r, t), Mathf.Lerp(first.g, second.g, t),
            Mathf.Lerp(first.b, second.b, t), Mathf.Lerp(first.a, second.a, t));
    }
    internal static class Mathf
    {
        internal const float PI = MathF.PI;
        internal static float Sin(float x) => MathF.Sin(x);
        internal static float Cos(float x) => MathF.Cos(x);
        internal static float Asin(float x) => MathF.Asin(x);
        internal static float Atan2(float x, float z) => MathF.Atan2(x, z);
        internal static float Sqrt(float x) => MathF.Sqrt(x);
        internal static int FloorToInt(float x) => (int)MathF.Floor(x);
        internal static int CeilToInt(float x) => (int)MathF.Ceiling(x);
        internal static int RoundToInt(float x) => (int)MathF.Round(x);
        internal static float Repeat(float x, float n) => x - MathF.Floor(x / n) * n;
        internal static float LerpUnclamped(float a, float b, float t) => a + (b - a) * t;
        internal static float Exp(float x) => MathF.Exp(x);
        internal static float Min(float a, float b) => MathF.Min(a, b);
        internal static float Max(float a, float b) => MathF.Max(a, b);
        internal static float Abs(float x) => MathF.Abs(x);
        internal static float Clamp(float x, float min, float max) => Math.Clamp(x, min, max);
        internal static float Clamp01(float t) => Clamp(t, 0f, 1f);
        internal static float InverseLerp(float a, float b, float t) => a == b ? 0f : Clamp01((t - a) / (b - a));
        internal static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        internal static float SmoothStep(float a, float b, float t)
        {
            t = Clamp01(t);
            return Lerp(a, b, t * t * (3f - 2f * t));
        }
        internal static float MoveTowards(float value, float target, float delta) =>
            MathF.Abs(target - value) <= delta ? target : value + MathF.CopySign(delta, target - value);
    }
}
