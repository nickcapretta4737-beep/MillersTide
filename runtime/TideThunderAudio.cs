using System;
using System.IO;
using Assets.Scripts.Serialization;
using Assets.Scripts.Sound;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.Networking;
using Object = UnityEngine.Object;

namespace MillersTide;

internal sealed class TideThunderAudio : IDisposable
{
    private const string AudioDirectory = "GameData/Worlds/MillerTide/Audio";
    private const float NearDistance = 20f;
    private const float FarDistance = 285f;
    private const float IndoorGain = 0.56f;
    private const int VoiceCount = 4;
    private static readonly string[] Names = { "ThunderCrack", "ThunderDouble", "ThunderRoll", "ThunderRumble" };
    private static readonly int WorldMixer = Animator.StringToHash("World");

    private readonly UnityWebRequest[] requests = new UnityWebRequest[Names.Length];
    private readonly AudioClip[] clips = new AudioClip[Names.Length];
    private readonly Voice[] voices = new Voice[VoiceCount];
    private int previous = -1;
    private int pendingLoads = Names.Length;

    internal bool Ready => pendingLoads == 0;

    internal bool IsPlaying
    {
        get
        {
            foreach (Voice voice in voices)
                if (voice.Source.isPlaying)
                    return true;
            return false;
        }
    }

    internal TideThunderAudio()
    {
        try
        {
            for (int i = 0; i < voices.Length; i++)
                voices[i] = new Voice();

            string root = Path.GetDirectoryName(typeof(TideThunderAudio).Assembly.Location);
            for (int i = 0; i < Names.Length; i++)
            {
                string path = Path.Combine(root, AudioDirectory, Names[i] + ".ogg");
                requests[i] = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, AudioType.OGGVORBIS);
                requests[i].SendWebRequest();
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void Poll()
    {
        float fallbackGain = FallbackGain();
        AudioMixerGroup mixer = GetMixer();
        foreach (Voice voice in voices)
            if (voice.Source.isPlaying)
            {
                if (TideSound.Vacuum) voice.Source.Stop();
                else voice.RefreshVolume(mixer, fallbackGain);
            }

        for (int i = 0; i < requests.Length; i++)
        {
            var request = requests[i];
            if (request == null || !request.isDone)
                continue;

            try
            {
                if (request.result == UnityWebRequest.Result.Success)
                    clips[i] = DownloadHandlerAudioClip.GetContent(request);
                else
                    Debug.LogWarning($"Miller's Tide could not load {Names[i]}.ogg: {request.error}");
            }
            finally
            {
                requests[i] = null;
                request.Dispose();
                pendingLoads--;
            }
        }
    }

    internal void Play(Vector3 strikePosition, bool sheltered, System.Random random, float listenerDistance,
        float strikeGain)
    {
        int start = random.Next(clips.Length);
        int selected = previous;
        for (int i = 0; i < clips.Length; i++)
        {
            int index = (start + i) % clips.Length;
            if (index != previous && clips[index])
            {
                selected = index;
                break;
            }
        }
        if (selected < 0 || !Settings.SoundOn || TideSound.Vacuum)
            return;

        foreach (Voice voice in voices)
        {
            if (voice.Source.isPlaying)
                continue;

            float distanceBlend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(NearDistance, FarDistance, listenerDistance));
            voice.Play(clips[selected], strikePosition, 0.95f + (float)random.NextDouble() * 0.10f,
                distanceBlend, strikeGain, sheltered);
            previous = selected;
            return;
        }
    }

    private static AudioMixerGroup GetMixer() =>
        AudioManager.Instance?.MixerGroups.TryGetValue(WorldMixer, out var mixer) == true ? mixer : null;

    private static float FallbackGain()
    {
        var settings = Settings.CurrentData;
        return Mathf.Clamp01(settings.MasterVolume / 100f) * Mathf.Clamp01(settings.SoundVolume / 100f);
    }

    internal void Stop()
    {
        foreach (Voice voice in voices)
            voice.Source.Stop();
    }

    public void Dispose()
    {
        foreach (UnityWebRequest request in requests)
            request?.Dispose();
        foreach (AudioClip clip in clips)
            Object.Destroy(clip);
        foreach (Voice voice in voices)
            voice?.Dispose();
    }

    private sealed class Voice : IDisposable
    {
        internal readonly AudioSource Source;
        private readonly GameObject emitter;
        private readonly AudioLowPassFilter lowPass;
        private float gain, cutoff;

        internal Voice()
        {
            emitter = new GameObject("Miller's Tide thunder") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                Source = emitter.AddComponent<AudioSource>();
                Source.playOnAwake = false;
                Source.spatialBlend = 0.9f;
                Source.rolloffMode = AudioRolloffMode.Linear;
                Source.minDistance = 112f;
                Source.maxDistance = 520f;
                Source.dopplerLevel = 0f;
                lowPass = emitter.AddComponent<AudioLowPassFilter>();
                lowPass.enabled = false;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal void RefreshVolume(AudioMixerGroup mixer, float fallbackGain)
        {
            if (!Source.outputAudioMixerGroup && mixer)
                Source.outputAudioMixerGroup = mixer;
            Source.volume = Settings.SoundOn ? gain * TideSound.Gain * (Source.outputAudioMixerGroup ? 1f : fallbackGain) : 0f;
            float frequency = Math.Min(cutoff, TideSound.Cutoff);
            lowPass.enabled = frequency < 22000f;
            if (lowPass.enabled)
                lowPass.cutoffFrequency = frequency;
        }

        internal void Play(AudioClip clip, Vector3 position, float pitch, float distanceBlend, float strikeGain, bool sheltered)
        {
            emitter.transform.position = position;
            gain = Mathf.Clamp01(Mathf.Lerp(0.90f, 0.34f, distanceBlend) * strikeGain * (sheltered ? IndoorGain : 1f));
            cutoff = sheltered ? Mathf.Lerp(1100f, 650f, distanceBlend) :
                Mathf.Lerp(22000f, 2000f, distanceBlend);
            RefreshVolume(GetMixer(), FallbackGain());
            Source.pitch = pitch;
            Source.clip = clip;
            Source.Play();
        }

        public void Dispose() => Object.Destroy(emitter);
    }
}
