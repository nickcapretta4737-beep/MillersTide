using System.Reflection;
using ComputeShaders;
using UnityEngine;

namespace Assets.Scripts
{
    internal static class CameraController { internal static Camera CurrentCamera; }
    internal static class OcclusionManager
    {
        internal static int MaxShadowedLights = 8;
        internal static ShadowQuality ShadowQualitySetting = ShadowQuality.All;
    }
}
namespace Assets.Scripts.Serialization
{
    internal struct ShadowQualitySetting
    {
        internal static ShadowQualitySetting Current;
        internal string GetName => "High";
    }
}
internal sealed class SSAOPro : UnityEngine.Object
{
    internal enum SampleCount { Low, Medium, High }
    internal bool isActiveAndEnabled;
    internal SampleCount Samples;
    internal int Downsampling;
}
namespace UnityEngine.Rendering
{
    internal static class GraphicsSettings { internal static UnityEngine.Object currentRenderPipeline; }
}
namespace UnityEngine
{
    internal enum CameraType { Game, Preview }
    internal enum HideFlags { HideAndDontSave }
    internal enum ColorSpace { Gamma, Linear }
    internal enum ShadowQuality { All, Disable }
    internal static class QualitySettings { internal static ColorSpace activeColorSpace; internal static int vSyncCount; }
    internal class MonoBehaviour : Object { internal bool enabled=true; }
    internal sealed class Camera : Object
    {
        internal Camera transform => this;
        internal Vector3 position, forward=new(0,0,1), up=new(0,1,0);
        internal float fieldOfView=60;
        internal bool isActiveAndEnabled=true, orthographic;
        internal CameraType cameraType;
        internal RenderTexture targetTexture;
        internal Camera gameObject => this;
        internal WorldColorFilter Filter;
        internal T GetComponent<T>() where T : class => null;
        internal T AddComponent<T>() where T : MonoBehaviour,new()
        {
            var component=new T();
            Filter=component as WorldColorFilter;
            return component;
        }
        internal void Render()
        {
            if (Filter && Filter.enabled) typeof(WorldColorFilter)
                .GetMethod("OnRenderImage", BindingFlags.NonPublic|BindingFlags.Instance)
                .Invoke(Filter,[new RenderTexture(),new RenderTexture()]);
        }
    }
    internal sealed class Texture3D : Object
    {
        internal HideFlags hideFlags;
        internal string name;
        internal TextureWrapMode wrapMode;
        internal FilterMode filterMode;
        internal byte mode;
        internal Texture3D(int x,int y,int z, TextureFormat format, bool mip)
        {
            if (x!=16 || y!=16 || z!=16 || mip) throw new Exception("Unexpected LUT layout");
        }
        internal void SetPixelData(byte[] bytes,int level)
        {
            if (level!=0 || bytes.Length!=16384) throw new Exception("Unexpected LUT upload");
            mode=bytes[0];
        }
        internal void Apply(bool mip,bool release) { }
    }
    internal sealed class Shader : Object
    {
        internal bool isSupported => true;
        internal static Shader Find(string name) => name=="CameraFilterPack/Lut_Simple" ? new Shader() : null;
    }
    internal sealed class RenderTexture : Object { }
    internal static class Graphics
    {
        internal static int pass, mode;
        internal static bool Fail;
        internal static void Blit(RenderTexture src, RenderTexture dst) => mode=0;
        internal static void Blit(RenderTexture src, RenderTexture dst,Material material,int index)
        {
            if (Fail) throw new InvalidOperationException("Test render fault");
            pass=index;
            mode=material.table.mode;
        }
    }
}
namespace ComputeShaders
{
    internal sealed class ComputeDevice : IDisposable
    {
        internal static int Main, Calls;
        internal void Open(int driver)
        {
            if (driver != 1 || Environment.CurrentManagedThreadId == Main)
                throw new Exception("Device work on game thread");
        }
        internal void Run(int pass,int quality,int w,int h,Vector4[] args,byte[] data)
        {
            if (pass!=50 || w!=256 || h!=16 || args.Length!=0) throw new Exception("Unexpected dispatch");
            data[0]=(byte)quality;
            Interlocked.Increment(ref Calls);
        }
        public void Dispose() { }
    }
}
