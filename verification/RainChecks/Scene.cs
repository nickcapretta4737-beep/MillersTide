using Assets.Scripts.GridSystem;
using UnityEngine;

namespace MillersTide
{
    internal sealed class TideVisuals
    {
        public bool Wet = true, Calm = true;
        public const float Sea = 18f;
        public bool TryRainSurface(float x, float z, out float height, out bool calm)
        {
            calm = Calm;
            height = Sea + (calm ? 0f : 0.50f);
            return Wet;
        }
    }
}

namespace Assets.Scripts
{
    public class Room { }
    public class RoomController
    {
        public static RoomController World;
        public static int ValidityChecks;
        public readonly Dictionary<Grid3, Room> RoomLookup = new();
        public static bool IsRoomValid(Room room)
        {
            ValidityChecks++;
            return room != null;
        }
    }
}

namespace Assets.Scripts.GridSystem
{
    public record struct Grid3(int x, int y, int z);
    public record struct WorldGrid(Grid3 Value)
    {
        public WorldGrid(Vector3 p) : this(new Grid3(Snap(p.x), Snap(p.y), Snap(p.z))) { }
        private static int Snap(float p) => (int)MathF.Floor(p / 2f) * 20 + 10;
    }
}

namespace UnityEngine.Rendering
{
    public enum RenderQueue { Transparent = 3000 }
    public enum ShadowCastingMode { Off }
}

namespace UnityEngine
{
    public class Object
    {
        public bool Destroyed;
        public static void Destroy(Object source) => source.Destroyed = true;
    }
    public enum HideFlags { HideAndDontSave }
    public enum TextureFormat { RGBA32 }
    public enum FilterMode { Bilinear, Trilinear }
    public enum TextureWrapMode { Clamp }
    public record struct Color(float r, float g, float b, float a)
    {
        public static Color white => new(1f, 1f, 1f, 1f);
        public static Color Lerp(Color x, Color y, float t) => new(
            float.Lerp(x.r, y.r, t), float.Lerp(x.g, y.g, t), float.Lerp(x.b, y.b, t), float.Lerp(x.a, y.a, t));
    }
    public record struct GradientColorKey(Color color, float time);
    public record struct GradientAlphaKey(float alpha, float time);
    public class Gradient
    {
        public GradientAlphaKey[] Alpha;
        public void SetKeys(GradientColorKey[] colors, GradientAlphaKey[] alpha) => Alpha = alpha;
    }
    public static class AnimationCurve
    {
        public static (float, float) Linear(float t0, float a, float t1, float b) => (a, b);
    }
    public record struct Color32(byte r, byte g, byte b, byte a);
    public record struct Vector2Int(int x, int y);
    public record struct Vector3(float x, float y, float z)
    {
        public static Vector3 zero => default;
        public static Vector3 up => new(0f, 1f, 0f);
        public static Vector3 down => new(0f, -1f, 0f);
        public float sqrMagnitude => x * x + y * y + z * z;
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 operator *(Vector3 a, float b) => new(a.x * b, a.y * b, a.z * b);
    }
    public static class Mathf
    {
        public const float PI = MathF.PI;
        public static float Min(float a, float b) => MathF.Min(a, b);
        public static float Max(float a, float b) => MathF.Max(a, b);
        public static float Sqrt(float a) => MathF.Sqrt(a);
        public static float Abs(float a) => MathF.Abs(a);
        public static int FloorToInt(float a) => (int)MathF.Floor(a);
        public static int RoundToInt(float a) => (int)MathF.Round(a);
        public static float SmoothStep(float from, float to, float value)
        {
            float t = Math.Clamp(value, 0f, 1f);
            return from + (to - from) * t * t * (3f - 2f * t);
        }
    }
    public class Transform
    {
        public Vector3 position;
        public ParticleSystem System;
        public Transform Child;
        public void SetParent(Transform parent, bool worldPositionStays) => parent.Child = this;
    }
    public class Camera { public Transform transform = new(); }
    public class Shader : Object
    {
        public bool isSupported = true;
        public static Shader Find(string name) => new();
    }
    public class Material(Shader shader) : Object
    {
        public readonly Shader shader = shader;
        public string name;
        public HideFlags hideFlags;
        public Texture2D mainTexture;
        public int renderQueue;
    }
    public class Texture2D(int width, int height, TextureFormat format, bool mipChain) : Object
    {
        public string name;
        public HideFlags hideFlags;
        public FilterMode filterMode;
        public int anisoLevel;
        public Color32[] Pixels;
        public TextureWrapMode wrapMode;
        public void SetPixels32(Color32[] all)
        {
            if (all.Length != width * height || format != TextureFormat.RGBA32)
                throw new ArgumentException();
            Pixels = all;
        }
        public void Apply(bool mipMaps, bool nonReadable)
        {
            if (mipMaps != mipChain) throw new ArgumentException();
        }
    }
    public class GameObject(string name) : Object
    {
        public readonly string name = name;
        public HideFlags hideFlags;
        public int layer;
        public bool activeSelf;
        public Transform transform = new();
        public void SetActive(bool value) => activeSelf = value;
        public ParticleSystemRenderer Renderer = new();
        public T AddComponent<T>() where T : new()
        {
            T component = new T();
            transform.System = (ParticleSystem)(object)component;
            transform.System.Owner = this;
            return component;
        }
        public T GetComponent<T>() => (T)(object)Renderer;
    }
    public enum ParticleSystemSimulationSpace { World }
    public enum ParticleSystemCullingMode { AlwaysSimulate }
    public enum ParticleSystemRenderMode { Stretch, HorizontalBillboard }
    public enum ParticleSystemStopBehavior { StopEmittingAndClear }
    public class ParticleSystem
    {
        public GameObject Owner;
        public static readonly List<ParticleSystem> All = [];
        public ParticleSystem() => All.Add(this);
        public readonly Main main = new();
        public readonly Module emission = new(), shape = new(), sizeOverLifetime = new(), colorOverLifetime = new();
        public readonly List<EmitParams> Drops = new();
        public int Clears;
        public void Play() { }
        public void Clear()
        {
            Drops.Clear();
            Clears++;
            Owner.transform.Child?.System.Clear();
        }
        public void Stop(bool recursive, ParticleSystemStopBehavior behavior) => Clear();
        public void Emit(EmitParams drop, int count)
        {
            for (int i = 0; i < count; i++)
                Drops.Add(drop with { Frame = Time.frameCount });
        }
        public record struct MinMaxCurve(float Minimum, float Maximum)
        {
            public MinMaxCurve(float scale, (float a, float b) curve) : this(scale * curve.a, scale * curve.b) { }
        }
        public record struct MinMaxGradient(Color Minimum, Color Maximum)
        {
            public Gradient Keys;
            public MinMaxGradient(Gradient keys) : this(default, default) => Keys = keys;
        }
        public record struct EmitParams(Vector3 position, Vector3 velocity, float startLifetime, Color startColor, int Frame);
        public class Module
        {
            public bool enabled;
            public MinMaxCurve size;
            public MinMaxGradient color;
        }
        public class Main
        {
            public bool loop, playOnAwake;
            public ParticleSystemSimulationSpace simulationSpace;
            public int maxParticles;
            public MinMaxCurve startSize, startRotation;
            public MinMaxGradient startColor;
            public ParticleSystemCullingMode cullingMode;
        }
    }
    public class ParticleSystemRenderer
    {
        public Material sharedMaterial;
        public ParticleSystemRenderMode renderMode;
        public float lengthScale, velocityScale, cameraVelocityScale;
        public Rendering.ShadowCastingMode shadowCastingMode;
        public bool receiveShadows;
    }
    public static class Time
    {
        public static int frameCount;
        public static float deltaTime, unscaledTime;
    }
    public enum QueryTriggerInteraction { Ignore }
    public struct RaycastHit { public Vector3 point; }
    public static class Physics
    {
        public const int DefaultRaycastLayers = -1;
        public record struct Ray(Vector3 Origin, float Distance);
        public static readonly List<Ray> Probes = new();
        public static Func<Vector3, float> Cover = _ => float.NegativeInfinity;
        public static bool Raycast(Vector3 start, Vector3 vector, out RaycastHit hit, float distance,
            int mask, QueryTriggerInteraction ignore)
        {
            Probes.Add(new Ray(start, distance));
            float cover = Cover(start);
            hit = new RaycastHit { point = new Vector3(start.x, cover, start.z) };
            return start.y >= cover && start.y - distance <= cover;
        }
    }
}

namespace Weather
{
    public static class WeatherManager
    {
        public static bool IsWeatherEventRunning = true;
        public static readonly WeatherEvent CurrentWeatherEvent = new(1);
        public const int RainWeatherEvent = 1;
        public static bool IsAboveStormHeight(float height) => height > 500f;
    }
    public record WeatherEvent(int IdHash);
}
