using UnityEngine.Rendering;

namespace Assets.Scripts { internal static class GameManager { internal static bool IsBatchMode; } }
namespace UnityEngine.Rendering { internal enum GraphicsDeviceType { Direct3D11, Vulkan } }
namespace UnityEngine
{
    internal static class OrbitalSimulation
    {
        internal static Vector3 WorldSunVector = Vector3.up;
        internal static float EclipseRatio;
    }
    internal enum RuntimePlatform { WindowsPlayer, LinuxPlayer }
    internal static class Application
    {
        internal static bool isBatchMode;
        internal static RuntimePlatform platform = RuntimePlatform.WindowsPlayer;
    }
    internal static class SystemInfo
    {
        internal static GraphicsDeviceType graphicsDeviceType = GraphicsDeviceType.Direct3D11;
        internal static bool supportsComputeShaders = true;
        internal static int graphicsShaderLevel = 50;
        internal static string graphicsDeviceName => "Test GPU";
    }
    internal static class Time { internal static float unscaledTime; internal static int frameCount; }
    internal static class Debug
    {
        internal static string Warning;
        internal static void LogWarning(string message) => Warning = message;
    }
    internal static class Mathf
    {
        internal const float PI = MathF.PI;
        internal static float Min(float a, float b) => Math.Min(a, b);
        internal static float Cos(float v) => MathF.Cos(v);
        internal static float Sin(float v) => MathF.Sin(v);
        internal static float Abs(float v) => MathF.Abs(v);
        internal static float Sqrt(float v) => MathF.Sqrt(v);
        internal static float Clamp01(float v) => Math.Clamp(v, 0, 1);
    }
    internal record struct Vector3(float x, float y, float z)
    {
        internal static Vector3 zero => default;
        internal static Vector3 up => new(0, 1, 0);
        internal float sqrMagnitude => Dot(this, this);
        internal static float Dot(Vector3 a, Vector3 b) => a.x*b.x + a.y*b.y + a.z*b.z;
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x+b.x, a.y+b.y, a.z+b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x-b.x, a.y-b.y, a.z-b.z);
        public static Vector3 operator *(Vector3 a, float b) => new(a.x*b, a.y*b, a.z*b);
        public static Vector3 operator /(Vector3 a, float b) => a * (1f/b);
    }
    internal struct Quaternion
    {
        internal static Quaternion Inverse(Quaternion q) => q;
        public static Vector3 operator *(Quaternion q, Vector3 v) => v;
    }
    internal struct Color32 { }
    internal enum TextureFormat { RGBA32 }
    internal enum TextureWrapMode { Repeat, Clamp }
    internal enum FilterMode { Bilinear }
    internal class Object
    {
        internal static int Destroyed;
        bool disposed;
        public static implicit operator bool(Object value) => value != null && !value.disposed;
        internal static void Destroy(Object value) { value.disposed=true; Destroyed++; }
    }
    internal sealed class Texture2D : Object
    {
        internal int width, height, Uploads;
        internal string name;
        internal TextureWrapMode wrapModeU, wrapModeV;
        internal FilterMode filterMode;
        internal Texture2D(int w, int h, TextureFormat format, bool mipChain, bool linear)
        {
            if (!linear || mipChain) throw new Exception("Incorrect color space or mip chain");
            width = w;
            height = h;
        }
        internal void SetPixels32(Color32[] pixels)
        {
            if (pixels.Length != width * height) throw new Exception("Wrong pixel count");
        }
        internal void Apply(bool updateMipmaps, bool makeNoLongerReadable) => Uploads++;
    }
    internal sealed class Material { internal Texture2D mainTexture; }
}
