using UnityEngine;

namespace Assets.Scripts
{
    internal static class GameManager { public static bool IsBatchMode; }
    namespace Serialization
    {
        internal static class Settings
        {
            internal sealed class Data { public int MasterVolume, SoundVolume; }
            public static Data CurrentData;
            public static bool SoundOn => CurrentData.MasterVolume > 0 && CurrentData.SoundVolume > 0;
        }
    }
    namespace Sound
    {
        internal class AudioManager
        {
            public static AudioManager Instance;
            public readonly Dictionary<int, UnityEngine.Object> MixerGroups = new();
        }
    }
}

namespace UnityEngine
{
    internal static class Application { public static bool isBatchMode; }
    internal static class Time { public static float unscaledTime; }
    internal static class Animator { public static int StringToHash(string name) => name.GetHashCode(); }
    internal static class Debug
    {
        public static int Warnings;
        public static void LogWarning(string text) => Warnings++;
    }
    internal static class Mathf
    {
        public static float Clamp01(float t) => Math.Clamp(t, 0f, 1f);
        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
    }
    internal enum HideFlags { HideAndDontSave }
    internal class Object
    {
        public bool Destroyed;
        public static implicit operator bool(Object o) => o is { Destroyed: false };
        public static void Destroy(Object o) => o.Destroyed = true;
    }
    internal class GameObject : Object
    {
        public static GameObject Last;
        public HideFlags hideFlags;
        public GameObject(string name) => Last = this;
        public T AddComponent<T>() where T : new() => new();
    }
    internal class AudioClip : Object
    {
        public static bool Fail;
        public static AudioClip Last;
        public int Rate;
        public float[] Samples;
        public static AudioClip Create(string name, int size, int channels, int rate, bool stream)
        {
            if (channels != 1 || stream) throw new InvalidOperationException("Expected mono PCM");
            return Last = new AudioClip { Rate = rate, Samples = new float[size] };
        }
        public bool SetData(float[] data, int offset)
        {
            data.CopyTo(Samples, offset);
            return !Fail;
        }
    }
    internal class AudioSource : Object
    {
        public static AudioSource Last;
        public AudioSource() => Last = this;
        public bool playOnAwake = true, loop, isPlaying;
        public AudioClip clip;
        public Object outputAudioMixerGroup;
        public float volume, spatialBlend = 1f;
        public int priority, timeSamples, Plays;
        public void Play() { Plays++; isPlaying = true; }
        public void Stop() => isPlaying = false;
    }
}
