using UnityEngine;
using UnityEngine.Rendering;

internal sealed class SkyBoxController : UnityEngine.Object
{
    internal static readonly SkyBoxController Instance = new();
    internal readonly List<StarfieldSkybox> Starfields = new();
}
internal sealed class StarfieldSkybox
{
    internal MeshRenderer Renderer;
}

namespace Assets.Scripts
{
    internal static class CameraController { internal static bool IsUnderWater; }
    internal static class WorldManager { internal static int Seed = 6775582; }
    internal static class PlanetaryAtmosphereSimulation { internal const float SpaceHeight = 1000f; }
}

namespace MillersTide
{
    internal static class TideAsteroidView { internal static bool IsReady; }
    internal static class TideOceanPattern { internal static readonly Color StillWaterColor = new(0.1f, 0.2f, 0.3f); }
    internal static class TideDawnStorm { internal static bool IsActive; }
    internal static class TideRainVisuals
    {
        internal static bool IsWet;
        internal static bool IsRainingAt(float height) => IsWet && height < 450f;
    }
    internal static class TideWind
    {
        internal static bool TryGetCoastalAir(out Vector3 direction, out float speed)
        {
            direction = new Vector3(1f, 0f, 0f);
            speed = 12f;
            return true;
        }
        internal static bool TryGetDownwind(out Vector3 direction) => TryGetCoastalAir(out direction, out _);
    }
}

namespace UnityEngine.Rendering
{
    internal enum RenderQueue { Transparent = 3000 }
    internal enum MeshUpdateFlags { DontRecalculateBounds }
    internal enum ShadowCastingMode { Off }
    internal enum LightProbeUsage { Off }
}

namespace UnityEngine
{
    internal enum HideFlags { HideAndDontSave }
    internal enum TextureFormat { RGBA32 }
    internal enum FilterMode { Trilinear, Bilinear }
    internal enum LightType { Directional, Point }
    internal sealed class Light : Object
    {
        internal readonly Transform transform = new();
        internal LightType type = LightType.Directional;
        internal bool isActiveAndEnabled = true;
        internal float intensity = 1f, cookieSize = 10f;
        internal Texture2D cookie;
    }
    internal enum TextureWrapMode { Repeat, Clamp }
    internal static class Debug { internal static void LogWarning(string text) => throw new Exception(text); }
    internal enum ColorSpace { Linear, Gamma }

    internal class Object
    {
        internal static readonly List<Object> Destroyed = new();
        internal string name;
        internal HideFlags hideFlags;
        public static implicit operator bool(Object instance) => instance != null;
        internal static void Destroy(Object instance) { if (instance != null) Destroyed.Add(instance); }
    }

    internal static class Time
    {
        internal static float time;
        internal static float unscaledTime => time;
        internal static int frameCount = 0;
    }
    internal static class QualitySettings { internal static ColorSpace activeColorSpace = ColorSpace.Linear; }

    internal sealed class Shader : Object
    {
        internal bool isSupported = true;
        internal static Shader Find(string name) => new() { name = name };
    }
    internal sealed class Texture2D : Object
    {
        internal static readonly Texture2D whiteTexture = new(1, 1, TextureFormat.RGBA32, false);
        internal static Color32[] Rim;
        internal static int Uploads;
        internal int width, height, anisoLevel;
        internal FilterMode filterMode;
        internal TextureWrapMode wrapMode, wrapModeV;
        internal int mipmapCount => 2;
        internal Texture2D(int width, int height, TextureFormat format, bool mipChain)
        {
            this.width = width;
            this.height = height;
        }

        // Use an opaque square with known edges so both directions of rim lighting are testable.
        internal Color32[] Mip { get; set; }
        internal Color32[] GetPixels32(int mip)
        {
            if (Mip != null) return Mip;
            int side = width >> mip;
            var colors = new Color32[side * side];
            for (int y = 16; y < 48; y++)
            for (int x = 16; x < 48; x++)
                colors[y * side + x] = new Color32(255, 255, 255, 255);
            return colors;
        }

        internal void Apply(bool updateMipmaps = true, bool makeNoLongerReadable = false) { }
        internal Color32[] LastPixels;
        internal int Updates;
        internal void SetPixels32(Color32[] pixels)
        {
            LastPixels = pixels;
            Updates++;
            if (name == "Miller's Tide cloud rim") { Rim = pixels; Uploads++; }
        }
    }

    internal static class ImageConversion
    {
        internal static int MoonLoads;
        internal static bool LoadImage(Texture2D image, byte[] bytes, bool markNonReadable)
        {
            if (image.name == "Miller's Tide moon") MoonLoads++;
            image.width = image.height = 128;
            return bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        }
    }
    internal sealed class Material : Object
    {
        internal readonly Shader shader;
        internal Material(Shader shader) => this.shader = shader;
        private Color tint = Color.white;
        internal static int ColorWrites;
        internal Color color { get => tint; set { tint = value; ColorWrites++; } }
        internal Texture2D mainTexture;
        internal int renderQueue;
    }
    internal sealed class Camera : Object
    {
        internal object component = null;
        internal T GetComponent<T>() where T : class => component as T;
        internal static event Action<Camera> onPostRender;
        internal void Finish() => onPostRender?.Invoke(this);
        internal readonly Transform transform = new();
        internal bool orthographic;
        internal float farClipPlane;
    }
    internal sealed class MeshRenderer : Object { internal bool forceRenderingOff; }
    internal sealed class Transform
    {
        internal Vector3 position;
        internal Vector3 forward = new(1, 0, 0), right = new(1, 0, 0), up = new(0, 0, 1);
    }
    internal readonly record struct Quaternion
    {
        internal static Quaternion identity => default;
        internal static Quaternion AngleAxis(float angle, Vector3 up) => default;
        internal static Quaternion LookRotation(Vector3 direction, Vector3 up) => default;
    }
    internal readonly record struct Bounds(Vector3 center, Vector3 size)
    {
        internal Vector3 extents => size * 0.5f;
    }
    internal struct Plane;
    internal static class GeometryUtility
    {
        internal static bool InView = true;
        internal static Bounds LastBounds;
        internal static void CalculateFrustumPlanes(Camera view, Plane[] planes) { }
        internal static bool TestPlanesAABB(Plane[] planes, Bounds bounds)
        {
            LastBounds = bounds;
            return InView;
        }
    }
    internal readonly record struct Matrix4x4(Vector3 Position, Vector3 Scale)
    {
        internal static Matrix4x4 TRS(Vector3 position, Quaternion rotation, Vector3 scale) => new(position, scale);
    }
    internal readonly record struct Vector2(float x, float y)
    {
        public static Vector2 operator +(Vector2 first, Vector2 second) => new(first.x + second.x, first.y + second.y);
        public static Vector2 operator -(Vector2 first, Vector2 second) => new(first.x - second.x, first.y - second.y);
        public static Vector2 operator *(Vector2 value, float factor) => new(value.x * factor, value.y * factor);
        public static Vector2 operator /(Vector2 value, float factor) => new(value.x / factor, value.y / factor);
        internal float sqrMagnitude => x * x + y * y;
        internal Vector2 normalized => sqrMagnitude == 0 ? default : this / MathF.Sqrt(sqrMagnitude);
        internal static Vector2 MoveTowards(Vector2 value, Vector2 target, float delta)
        {
            var difference = target - value;
            float length = MathF.Sqrt(difference.x * difference.x + difference.y * difference.y);
            return length <= delta ? target : value + difference * (delta / length);
        }
    }
    internal readonly record struct Vector2Int(int x, int y)
    {
        internal static Vector2Int RoundToInt(Vector2 v) => new((int)MathF.Round(v.x), (int)MathF.Round(v.y));
    }
    internal readonly record struct Vector3(float x, float y, float z)
    {
        internal static Vector3 one => new(1, 1, 1);
        internal static Vector3 up => new(0, 1, 0);
        internal static Vector3 zero => default;
        internal static Vector3 Lerp(Vector3 a, Vector3 b, float t) => a + (b-a)*t;
        internal static Vector3 Slerp(Vector3 a, Vector3 b, float t) => Lerp(a,b,t).normalized;
        internal float sqrMagnitude => Dot(this, this);
        internal static float Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
        internal static Vector3 Cross(Vector3 a, Vector3 b) =>
            new(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
        internal Vector3 normalized => sqrMagnitude == 0 ? default : this * (1f / MathF.Sqrt(sqrMagnitude));
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 operator *(Vector3 a, float b) => new(a.x * b, a.y * b, a.z * b);
    }
    internal record struct Color(float r, float g, float b, float a = 1f)
    {
        internal static Color white => new(1, 1, 1);
        internal static Color Lerp(Color first, Color second, float t) => new(
            Mathf.Lerp(first.r, second.r, t), Mathf.Lerp(first.g, second.g, t),
            Mathf.Lerp(first.b, second.b, t), Mathf.Lerp(first.a, second.a, t));
        internal Color linear => new(Lin(r), Lin(g), Lin(b), a);
        private static float Lin(float x) => x <= 0.04045f ? x / 12.92f : MathF.Pow((x + 0.055f) / 1.055f, 2.4f);
    }
    internal readonly record struct Color32(byte r, byte g, byte b, byte a)
    {
        public static implicit operator Color32(Color value) => new(Byte(value.r), Byte(value.g), Byte(value.b), Byte(value.a));
        private static byte Byte(float value) => (byte)MathF.Round(Math.Clamp(value, 0f, 1f) * 255f);
    }
    internal sealed class Mesh : Object
    {
        internal void UploadMeshData(bool markNoLongerReadable) { }
        internal Vector3[] vertices;
        internal int[] triangles;
        internal Bounds bounds;
        internal Vector2[] uv;
        internal Color32[] Colors;
        internal void SetVertices(Vector3[] v, int start, int count, MeshUpdateFlags flags) => vertices = v[start..(start + count)];
        internal void MarkDynamic() { }
        internal static int UvUploads;
        internal void SetUVs(int channel, Vector2[] uv, int start, int count, MeshUpdateFlags flags)
        {
            UvUploads++;
            this.uv = uv[start..(start + count)];
        }
        internal void SetTriangles(int[] indices, int start, int count, int submesh, bool calculateBounds) =>
            triangles = indices[start..(start + count)];
        internal void SetColors(Color32[] colors, int start, int count, MeshUpdateFlags flags) => Colors = colors[start..(start + count)];
    }
    internal sealed record Draw(Camera Camera, int Layer, int Queue, Matrix4x4 Transform, Vector3[] Points,
        int[] Indices, Vector2[] Uvs, Color32[] Colors, bool Shadows, float Opacity);
    internal static class Graphics
    {
        internal static readonly List<Draw> Calls = new();
        internal static void DrawMesh(Mesh mesh, Matrix4x4 world, Material material, int layer, Camera camera,
            int subMeshIndex, object properties, ShadowCastingMode castShadows, bool receiveShadows,
            Transform probeAnchor, LightProbeUsage lightProbeUsage) =>
                Calls.Add(new Draw(camera, layer, material.renderQueue, world, mesh.vertices, mesh.triangles,
                    mesh.uv, mesh.Colors, receiveShadows, material.color.a));
    }
    internal static class Mathf
    {
        internal const float PI = MathF.PI;
        internal static float Clamp01(float x) => Clamp(x, 0, 1);
        internal static float Clamp(float value, float minimum, float maximum) => Math.Clamp(value, minimum, maximum);
        internal static float Min(float first, float second) => MathF.Min(first, second);
        internal static float Max(float first, float second) => MathF.Max(first, second);
        internal static float Abs(float value) => MathF.Abs(value);
        internal static float Sqrt(float value) => MathF.Sqrt(value);
        internal static float Cos(float value) => MathF.Cos(value);
        internal static float Sin(float value) => MathF.Sin(value);
        internal static float Lerp(float first, float second, float t) => first + (second - first) * Clamp(t, 0f, 1f);
        internal static float InverseLerp(float first, float second, float value) => first == second ? 0f : Clamp((value - first) / (second - first), 0f, 1f);
        internal static float SmoothStep(float first, float second, float t)
        {
            float c = Clamp(t, 0f, 1f);
            return Lerp(first, second, c * c * (3f - 2f * c));
        }
        internal static float MoveTowards(float value, float target, float delta) =>
            Abs(target - value) <= delta ? target : value + MathF.CopySign(delta, target - value);
        internal static float Repeat(float value, float size) => Clamp(value - MathF.Floor(value / size) * size, 0f, size);
    }
}
