using System.Reflection;
using UnityEngine;

namespace MillersTide
{
    internal static class TidePlugin
    {
        internal const string ModId = "nativeaudio.tests";
        internal static bool OnMap = true;
        internal static bool IsWorldSession() => OnMap;
    }
}

internal static class WorldManager { internal static bool IsGamePaused; }

namespace Assets.Scripts.GridSystem
{
    internal enum GameState { Running, Paused, None }
}

namespace Assets.Scripts
{
    internal static class GameManager { internal static GridSystem.GameState GameState; }
    internal static class CameraController { internal static bool IsUnderWater; }
}

namespace Assets.Scripts.Inventory
{
    internal readonly record struct Pressure(float KPa) { internal float ToFloat() => KPa; }
    internal sealed class Cell
    {
        internal bool BeingDestroyed;
        internal Pressure PressureGasses;
    }
    internal sealed class Player : UnityEngine.Object { internal Cell WorldAtmosphere; }
    internal static class InventoryManager { internal static Player Parent; }
}

namespace UnityEngine
{
    internal enum FindObjectsSortMode { None }
    internal class Object
    {
        internal bool Destroyed;
        public static implicit operator bool(Object obj) => obj is { Destroyed: false };
        internal static int Scans { get; private set; }
        internal static T[] FindObjectsByType<T>(FindObjectsSortMode mode)
        {
            Scans++;
            return AudioSource.All.Where(s => s).Cast<T>().ToArray();
        }
    }

    internal sealed class AudioMixerGroup(string groupName) : Object { internal string name => groupName; }

    internal sealed class AudioSource : Object
    {
        internal static readonly List<AudioSource> All = new();
        internal AudioMixerGroup outputAudioMixerGroup;
        internal bool isPlaying;
        internal float spatialBlend;
        internal bool mute
        {
            get => field;
            set => field = Destroyed ? throw new InvalidOperationException("Wrote a destroyed source") : value;
        }
        internal AudioSource(string group, bool playing = true, bool muted = false, float blend = 1f)
        {
            outputAudioMixerGroup = group == null ? null : new(group);
            isPlaying = playing;
            mute = muted;
            spatialBlend = blend;
            All.Add(this);
        }
    }
}

namespace Assets.Scripts.Sound
{
    internal sealed class AtmosphericAudioHandler
    {
        private void ManageWindAudio() { }

        internal static bool ShouldPoll() => HarmonyLib.Harmony.InvokePrefix(
            typeof(AtmosphericAudioHandler).GetMethod(nameof(ManageWindAudio), BindingFlags.NonPublic | BindingFlags.Instance));
    }

    internal sealed class GameAudioClipsData;

    // Mirror the native overloads, including the public wrapper we must not hook.
    internal sealed class GameAudioSource(AudioSource source)
    {
        public AudioSource AudioSource = source;
        public void Play(GameAudioClipsData clip, float volume, float pitch, float fade, bool pregame) { }
        private void Play(float fade, float volume, float pitch) { }
        public void PlayScheduled(GameAudioClipsData clip, double start, double end, float volume, float pitch,
            int attack, int release) { }

        internal bool MutedAtStart(bool scheduled = false)
        {
            var method = scheduled
                ? typeof(GameAudioSource).GetMethod(nameof(PlayScheduled))
                : typeof(GameAudioSource).GetMethod(nameof(Play), BindingFlags.NonPublic | BindingFlags.Instance);
            HarmonyLib.Harmony.InvokePrefix(method, this);
            AudioSource.isPlaying = true;
            return AudioSource.mute;
        }
    }

    internal sealed class ListenerEffectManager
    {
        private static float ExternalLowpass { get; set; }
        private static float LocalPlayerLowpass { get; set; }
        private static float LocalPlayerInternalLowpass { get; set; }

        internal static float Filter(string channel, float value)
        {
            var setter = typeof(ListenerEffectManager).GetProperty(channel + "Lowpass",
                BindingFlags.NonPublic | BindingFlags.Static).SetMethod;
            object[] args = [value];
            HarmonyLib.Harmony.InvokePrefix(setter, args);
            return (float)args[0];
        }
    }
}

namespace HarmonyLib
{
    // Register the production prefixes by their actual targets. Dispatch at the
    // simulated playback boundary instead of detouring the .NET test process.
    internal static class AccessTools
    {
        private const BindingFlags Flags = BindingFlags.DeclaredOnly | BindingFlags.Public |
            BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        internal static MethodInfo DeclaredMethod(Type type, string name, Type[] args = null) =>
            args == null ? type.GetMethod(name, Flags) : type.GetMethod(name, Flags, args);
        internal static MethodInfo DeclaredPropertySetter(Type type, string name) =>
            type.GetProperty(name, Flags).SetMethod;
    }

    internal sealed class HarmonyMethod(Type type, string name)
    {
        internal readonly MethodInfo Method = AccessTools.DeclaredMethod(type, name);
    }

    internal sealed class Harmony(string id)
    {
        private static readonly Dictionary<MethodInfo, MethodInfo> Prefixes = new();
        internal static int Count => Prefixes.Count;
        internal void Patch(MethodInfo original, HarmonyMethod prefix)
        {
            if (original.Name == "ManageWindAudio")
            {
                if (prefix.Method.GetParameters().Length != 0 || prefix.Method.ReturnType != typeof(bool))
                    throw new InvalidOperationException("Expected a bool guard for wind polling.");
                Prefixes.Add(original, prefix.Method);
                return;
            }
            var parameter = prefix.Method.GetParameters().Single();
            if (original.IsStatic
                ? parameter.Name != "__0" || parameter.ParameterType != typeof(float).MakeByRefType()
                : parameter.Name != "__instance" || parameter.ParameterType != original.DeclaringType)
                throw new InvalidOperationException($"Incompatible {id} prefix for {original}");
            Prefixes.Add(original, prefix.Method);
        }
        internal void UnpatchSelf() => Prefixes.Clear();
        internal static bool InvokePrefix(MethodInfo target, params object[] args)
        {
            return !Prefixes.TryGetValue(target, out var prefix) || prefix.Invoke(null, args) is not false;
        }
    }
}
