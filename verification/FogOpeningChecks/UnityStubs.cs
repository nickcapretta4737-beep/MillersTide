using UnityEngine.Rendering;

namespace UnityEngine.Rendering
{
    internal enum RenderQueue { Transparent = 3000 }
    internal enum ShadowCastingMode { Off }
    internal enum LightProbeUsage { Off }
    internal enum IndexFormat { UInt16, UInt32 }
}

namespace UnityEngine
{
    internal enum HideFlags { HideAndDontSave }
    internal class Object
    {
        internal string name;
        internal HideFlags hideFlags;
        internal bool Destroyed;
        public static implicit operator bool(Object o) => o is { Destroyed: false };
        internal static void Destroy(Object o) { if (o != null) o.Destroyed = true; }
    }
    internal static class Time { internal static float unscaledTime; }
    internal sealed class Camera : Object
    {
        internal readonly Transform transform = new();
        internal float nearClipPlane = .05f, farClipPlane = 500f;
    }
    internal sealed class Transform { internal Vector3 position, forward = Vector3.right; }
    internal sealed class Shader : Object
    {
        internal bool isSupported => true;
        internal static Shader Find(string name) => new() { name = name };
    }
    internal sealed class Material(Shader shader) : Object
    {
        internal readonly Shader shader = shader;
        internal int renderQueue;
        internal Texture2D mainTexture;
    }
    internal sealed class Texture2D : Object { internal static readonly Texture2D whiteTexture = new(); }
    internal readonly record struct Matrix4x4 { internal static Matrix4x4 identity => default; }
    internal readonly record struct Bounds(Vector3 center, Vector3 size);
    internal readonly record struct Plane(Vector3 normal, float distance)
    {
        internal static int Checks;
        internal float GetDistanceToPoint(Vector3 point)
        {
            ++Checks;
            return Vector3.Dot(point, normal) + distance;
        }
    }
    internal static class GeometryUtility
    {
        internal static bool InView = true;
        internal static void CalculateFrustumPlanes(Camera camera, Plane[] planes) =>
            planes[0] = new Plane(Vector3.right, InView ? 100f : -100f);
    }
    internal sealed class Mesh : Object
    {
        internal IndexFormat indexFormat;
        internal Vector3[] Vertices;
        internal Color[] Colors;
        internal int[] Triangles;
        internal void MarkDynamic() { }
        internal void Clear(bool keepVertexLayout = true) { Vertices = []; Colors = []; Triangles = []; }
        internal void SetVertices(List<Vector3> vertices) => Vertices = vertices.ToArray();
        internal void SetColors(List<Color> colors) => Colors = colors.ToArray();
        internal void SetTriangles(List<int> indices, int submesh, bool calculateBounds = true) => Triangles = indices.ToArray();
    }
    internal static class Graphics
    {
        internal static Mesh Last;
        internal static Material Material;
        internal static Camera Camera;
        internal static int Draws, Layer;
        internal static void DrawMesh(Mesh mesh, Matrix4x4 pose, Material material, int layer, Camera camera, int submesh,
            object options, ShadowCastingMode shadows, bool receiveShadows, object probeAnchor, LightProbeUsage lightProbeUsage)
        {
            (Last, Material, Camera, Layer) = (mesh, material, camera, layer);
            Draws++;
        }
    }
    internal record struct Vector3(float x, float y, float z)
    {
        internal static Vector3 one => new(1, 1, 1);
        internal static Vector3 up => new(0, 1, 0);
        internal static Vector3 right => new(1, 0, 0);
        internal static Vector3 forward => new(0, 0, 1);
        internal float sqrMagnitude => Dot(this, this);
        internal float magnitude => MathF.Sqrt(sqrMagnitude);
        internal Vector3 normalized => magnitude > 1e-5f ? this * (1f / magnitude) : default;
        internal static float Dot(Vector3 a, Vector3 b) => a.x*b.x + a.y*b.y + a.z*b.z;
        internal static Vector3 Cross(Vector3 a, Vector3 b) => new(a.y*b.z-a.z*b.y, a.z*b.x-a.x*b.z, a.x*b.y-a.y*b.x);
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x+b.x, a.y+b.y, a.z+b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => a + -b;
        public static Vector3 operator -(Vector3 v) => new(-v.x, -v.y, -v.z);
        public static Vector3 operator *(Vector3 a, float f) => new(a.x*f, a.y*f, a.z*f);
        public static Vector3 operator *(float f, Vector3 a) => a*f;
        public static Vector3 operator /(Vector3 a, float f) => a * (1f/f);
    }
    internal record struct Color(float r, float g, float b, float a = 1f)
    {
        internal static Color white => new(1, 1, 1);
        internal static Color Lerp(Color a, Color b, float t) => new(Mathf.Lerp(a.r,b.r,t), Mathf.Lerp(a.g,b.g,t),
            Mathf.Lerp(a.b,b.b,t), Mathf.Lerp(a.a,b.a,t));
    }
    internal static class Mathf
    {
        internal static float Clamp(float v, float min, float max) => Math.Clamp(v, min, max);
        internal static float Clamp01(float v) => Clamp(v, 0f, 1f);
        internal static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        internal static float InverseLerp(float a, float b, float v) => a == b ? 0f : Clamp01((v - a) / (b - a));
        internal static float SmoothStep(float a, float b, float t)
        {
            t = Clamp01(t);
            return Lerp(a, b, t * t * (3f - 2f * t));
        }
        internal static float Max(float a, float b) => MathF.Max(a, b);
        internal static float Min(float a, float b) => MathF.Min(a, b);
        internal static float Pow(float a, float b) => MathF.Pow(a, b);
        internal static float Abs(float v) => MathF.Abs(v);
        internal static float Exp(float v) => MathF.Exp(v);
    }
}
