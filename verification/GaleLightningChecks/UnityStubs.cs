// Capture the renderer's actual output buffers in a stand-alone test process.
namespace UnityEngine.Rendering
{
    internal enum RenderQueue { Transparent = 3000 }
    internal enum ShadowCastingMode { Off }
    internal enum LightProbeUsage { Off }
    internal enum MeshUpdateFlags { DontRecalculateBounds }
}

namespace UnityEngine
{
    internal class Object
    {
        public string name;
        public HideFlags hideFlags;
        public bool destroyed;
        public static void Destroy(Object obj) { if (obj != null) obj.destroyed = true; }
        public static implicit operator bool(Object obj) => obj is { destroyed: false };
    }
    internal enum HideFlags { HideAndDontSave }
    internal enum TextureFormat { RGBA32 }
    internal enum FilterMode { Bilinear }
    internal enum TextureWrapMode { Clamp }
    internal sealed class Mesh : Object
    {
        public Vector3[] vertices;
        public Vector2[] uv;
        public int[] triangles;
        public Color32[] colors;
        public int rebuilds;
        public void MarkDynamic() { }
        public void RecalculateBounds() => rebuilds++;
        public void SetColors(Color32[] values, int start, int count, Rendering.MeshUpdateFlags flags) => colors = values;
    }
    internal sealed class Camera : Object
    {
        public readonly Transform transform = new();
        public bool orthographic;
    }
    internal sealed class Transform { public Vector3 position; }
    internal sealed class Shader : Object
    {
        public bool isSupported => true;
        public static Shader Find(string name) => new() { name = name };
    }
    internal sealed class Material : Object
    {
        public Material(Shader shader) { }
        public Texture2D mainTexture;
        public int renderQueue;
    }
    internal sealed class Texture2D : Object
    {
        public Texture2D(int width, int height, TextureFormat format, bool mipChain) { }
        public TextureWrapMode wrapMode;
        public FilterMode filterMode;
        public void SetPixels32(Color32[] pixels) { }
        public void Apply(bool updateMipmaps, bool makeNoLongerReadable) { }
    }
    internal static class Graphics
    {
        public static Mesh Last;
        public static int Draws;
        public static void DrawMesh(Mesh mesh, Matrix4x4 pose, Material mat, int layer, Camera camera, int submesh,
            object options, Rendering.ShadowCastingMode shadows, bool receiveShadows, object probeAnchor,
            Rendering.LightProbeUsage lightProbeUsage)
        {
            Last = mesh;
            Draws++;
        }
    }
    internal readonly record struct Matrix4x4(Vector3 origin)
    {
        public static Matrix4x4 Translate(Vector3 p) => new(p);
    }
    internal record struct Color(float r, float g, float b, float a = 1f)
    {
        public static Color white => new(1, 1, 1);
        public static Color Lerp(Color a, Color b, float fraction) => new(Mathf.Lerp(a.r,b.r,fraction),
            Mathf.Lerp(a.g,b.g,fraction), Mathf.Lerp(a.b,b.b,fraction), Mathf.Lerp(a.a,b.a,fraction));
        public static implicit operator Color32(Color c) =>
            new((byte)(c.r * 255), (byte)(c.g * 255), (byte)(c.b * 255), (byte)(c.a * 255));
    }
    internal readonly record struct Color32(byte r, byte g, byte b, byte a);
    internal readonly record struct Vector2(float x, float y);
    internal record struct Vector3(float x, float y, float z)
    {
        public static Vector3 right => new(1, 0, 0);
        public static Vector3 back => new(0, 0, -1);
        public static Vector3 up => new(0, 1, 0);
        public float sqrMagnitude => x*x + y*y + z*z;
        public float magnitude => MathF.Sqrt(sqrMagnitude);
        public Vector3 normalized => magnitude > 1e-5f ? this * (1f/magnitude) : default;
        public static Vector3 Cross(Vector3 a, Vector3 b) => new(a.y*b.z - a.z*b.y, a.z*b.x - a.x*b.z, a.x*b.y - a.y*b.x);
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x+b.x,a.y+b.y,a.z+b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x-b.x,a.y-b.y,a.z-b.z);
        public static Vector3 operator -(Vector3 a) => new(-a.x,-a.y,-a.z);
        public static Vector3 operator *(Vector3 a, float f) => new(a.x*f,a.y*f,a.z*f);
    }
    internal static class Mathf
    {
        public static float Clamp01(float x) => Math.Clamp(x, 0f, 1f);
        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        public static float InverseLerp(float a,float b,float x) => Clamp01((x - a) / (b - a));
        public static float SmoothStep(float a, float b, float t) => Lerp(a, b, t*t*(3f-2f*t));
        public static float Min(float a,float b) => Math.Min(a,b);
        public static float Max(float a,float b) => Math.Max(a,b);
        public static float Abs(float x) => Math.Abs(x);
        public static float Pow(float x, float e) => MathF.Pow(x,e);
    }
}
