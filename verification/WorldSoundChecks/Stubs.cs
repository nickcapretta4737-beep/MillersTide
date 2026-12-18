using UnityEngine.Audio;

namespace MillersTide
{
    internal static class TideWaveMist { internal const float SprayDuration = 2.3f; }
}

namespace Assets.Scripts
{
    internal static class GameManager { internal static bool IsBatchMode => false; }
}

namespace Assets.Scripts.Serialization
{
    internal sealed class Settings
    {
        internal static readonly Settings CurrentData = new();
        internal float MasterVolume = 100f, SoundVolume = 100f;
        internal static bool SoundOn => CurrentData.MasterVolume > 0f && CurrentData.SoundVolume > 0f;
    }
}

namespace Assets.Scripts.Sound
{
    internal sealed class AudioManager
    {
        internal static AudioManager Instance;
        internal readonly Dictionary<int, AudioMixerGroup> MixerGroups = new();
    }
}

namespace UnityEngine.Audio
{
    internal sealed class AudioMixerGroup : Object;
}

namespace UnityEngine
{
    internal class Object
    {
        internal bool Destroyed;
        public static implicit operator bool(Object value) => value is { Destroyed: false };
        internal static void Destroy(Object value)
        {
            if (value != null) value.Destroyed = true;
        }
    }

    internal enum HideFlags { HideAndDontSave }
    internal enum AudioType { OGGVORBIS }
    internal enum AudioRolloffMode { Linear }
    internal static class Animator { internal static int StringToHash(string name) => name.GetHashCode(); }
    internal static class Debug { internal static void LogWarning(string message) => throw new Exception(message); }
    internal static class Application { internal static bool isBatchMode => false; }
    internal static class Time
    {
        internal static float time;
        internal static float unscaledTime => time;
        internal const float unscaledDeltaTime = 0.05f;
    }

    internal static class Mathf
    {
        internal const float PI = MathF.PI;
        internal static float Exp(float f) => MathF.Exp(f);
        internal static float Cos(float f) => MathF.Cos(f);
        internal static float Sqrt(float f) => MathF.Sqrt(f);
        internal static float Min(float a, float b) => MathF.Min(a, b);
        internal static float Clamp(float f, float min, float max) => Math.Clamp(f, min, max);
        internal static float Clamp01(float f) => Clamp(f, 0f, 1f);
        internal static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        internal static float InverseLerp(float a, float b, float f) => Clamp01((f - a) / (b - a));
        internal static float MoveTowards(float a, float b, float step) => a + Clamp(b - a, -step, step);
        internal static float SmoothStep(float a, float b, float t)
        {
            t = Clamp01(t);
            return Lerp(a, b, t * t * (3f - 2f * t));
        }
    }

    internal readonly record struct Vector3(float x, float y, float z)
    {
        internal static Vector3 zero => default;
        internal float sqrMagnitude => x * x + y * y + z * z;
        internal static float Distance(Vector3 a, Vector3 b) =>
            MathF.Sqrt(new Vector3(a.x - b.x, a.y - b.y, a.z - b.z).sqrMagnitude);
        internal static Vector3 Lerp(Vector3 a, Vector3 b, float t) =>
            new(Mathf.Lerp(a.x, b.x, t), Mathf.Lerp(a.y, b.y, t), Mathf.Lerp(a.z, b.z, t));
    }

    internal class Component : Object { internal GameObject Owner; }
    internal sealed class GameObject(string name) : Object
    {
        internal string Name => name;
        internal HideFlags hideFlags;
        internal GameObject transform => this;
        internal Vector3 position;
        internal AudioLowPassFilter Filter;

        internal T AddComponent<T>() where T : Component, new()
        {
            var component = new T { Owner = this };
            if (component is AudioSource source) AudioSource.All.Add(source);
            if (component is AudioLowPassFilter filter) Filter = filter;
            return component;
        }
    }

    internal sealed class AudioClip(string name) : Object
    {
        internal string Name => name;
        internal static AudioClip Create(string name, int length, int channels, int rate, bool stream) => new(name);
        internal bool SetData(float[] samples, int offset) => samples.Any(s => s != 0f) && samples.All(float.IsFinite);
    }

    internal sealed class AudioLowPassFilter : Component
    {
        internal bool enabled = true;
        internal float cutoffFrequency = 22000f;
    }

    internal sealed class AudioSource : Component
    {
        internal static readonly List<AudioSource> All = new();
        internal AudioMixerGroup outputAudioMixerGroup;
        internal AudioRolloffMode rolloffMode;
        internal AudioClip clip;
        internal bool playOnAwake, loop, isPlaying;
        internal float spatialBlend, minDistance, maxDistance, dopplerLevel, volume, pitch;
        internal int priority, Plays;
        internal float Cutoff => Owner.Filter is { enabled: true } filter ? filter.cutoffFrequency : 22000f;
        internal float AudibleGain => isPlaying && Owner ? volume : 0f;
        internal void Play() => PlayOneShot(clip);
        internal void PlayOneShot(AudioClip sound)
        {
            if (!sound || !Owner) throw new Exception($"Invalid playback on {Owner.Name}.");
            isPlaying = true;
            Plays++;
        }
        internal void Stop() => isPlaying = false;
    }
}

namespace UnityEngine.Networking
{
    internal sealed class UnityWebRequest(string uri) : IDisposable
    {
        internal enum Result { Success }
        internal string Name => Path.GetFileNameWithoutExtension(new Uri(uri).LocalPath);
        internal bool isDone;
        internal Result result => Result.Success;
        internal string error => "";
        internal void SendWebRequest() => isDone = true;
        public void Dispose() { }
    }
    internal static class UnityWebRequestMultimedia
    {
        internal static UnityWebRequest GetAudioClip(string path, AudioType type) => new(path);
    }
    internal static class DownloadHandlerAudioClip
    {
        internal static AudioClip GetContent(UnityWebRequest request) => new(request.Name);
    }
}
