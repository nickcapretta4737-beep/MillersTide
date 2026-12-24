using System;
using System.IO;
using Assets.Scripts.Serialization;
using Assets.Scripts.Sound;
using UnityEngine;
using UnityEngine.Networking;
using Object = UnityEngine.Object;

namespace MillersTide;

internal sealed class TideCoastalAudio : IDisposable
{
    internal const float UpdateInterval = 0.2f;
    internal const float ApproachSeconds = 42f;
    private const float WakeSeconds = (float)TideSchedule.TailSeconds;
    private static readonly int WorldMixer = Animator.StringToHash("World");

    private readonly Loop surf;
    private readonly Loop roar;

    internal TideCoastalAudio()
    {
        try
        {
            surf = new Loop("CoastalSurf", 11f, 70f);
            roar = new Loop("TidalApproach", 70f, 210f);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void Tick(Vector3 listener, Vector3 coastSource, float surfGain, float crestEtaSeconds,
        int crestSourceBearing, bool sheltered, bool king = false)
    {
        if (TideSound.Vacuum)
        {
            Stop();
            return;
        }
        var settings = Settings.CurrentData;
        bool enabled = Settings.SoundOn;
        float fallbackGain = Mathf.Clamp01(settings.MasterVolume / 100f) * Mathf.Clamp01(settings.SoundVolume / 100f);
        float cutoff = Math.Min(sheltered ? 1500f : 22000f, TideSound.Cutoff);
        float surfTransmission = (sheltered ? 0.35f : 1f) * TideSound.Gain * (1f - 0.45f * TideSound.Immersion);
        float roarTransmission = (sheltered ? 0.49f : 1f) * TideSound.Gain;

        surf.Update(coastSource, enabled ? 0.45f * surfGain * surfTransmission : 0f, cutoff, fallbackGain);
        float crestGain = CrestGain(crestEtaSeconds, king);
        float direction = crestSourceBearing == 90 ? -1f : 1f;
        float offset = crestGain > 0f ? Mathf.Clamp(crestEtaSeconds * 1.65f, -22f, 70f) : 0f;
        Vector3 front = new(listener.x + direction * offset, TideSchedule.SeaLevel + 5f, listener.z);
        roar.Update(front, enabled ? (king ? 0.96f : 0.74f) * crestGain * roarTransmission : 0f, king ? Math.Min(2300f, cutoff) : cutoff, fallbackGain);
    }

    internal static float CrestGain(float localEtaSeconds, bool king = false)
    {
        float wake = king ? WakeSeconds * 2f : WakeSeconds;
        if (!float.IsFinite(localEtaSeconds) || localEtaSeconds >= ApproachSeconds || localEtaSeconds <= -wake)
            return 0f;

        return localEtaSeconds >= 0f
            ? Mathf.SmoothStep(1f, 0f, localEtaSeconds / ApproachSeconds)
            : Mathf.SmoothStep(1f, 0f, -localEtaSeconds / wake);
    }

    internal void Stop()
    {
        surf.Stop();
        roar.Stop();
    }

    public void Dispose()
    {
        surf?.Dispose();
        roar?.Dispose();
    }

    internal sealed class Loop : IDisposable
    {
        private readonly GameObject emitter;
        private readonly AudioSource source;
        private readonly AudioLowPassFilter lowPass;
        private readonly string name;
        private UnityWebRequest request;
        private float level;

        internal Loop(string name, float nearDistance = 1f, float farDistance = 500f, float spatialBlend = 0.9f)
        {
            this.name = name;
            emitter = new GameObject("Miller's Tide " + name) { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                source = emitter.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.loop = true;
                source.spatialBlend = spatialBlend;
                source.rolloffMode = AudioRolloffMode.Linear;
                source.minDistance = nearDistance;
                source.maxDistance = farDistance;
                source.dopplerLevel = 0f;
                source.priority = 140;
                lowPass = emitter.AddComponent<AudioLowPassFilter>();
                lowPass.enabled = false;

                string root = Path.GetDirectoryName(typeof(TideCoastalAudio).Assembly.Location);
                string path = Path.Combine(root, "GameData", "Worlds", "MillerTide", "Audio", name + ".ogg");
                request = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, AudioType.OGGVORBIS);
                request.SendWebRequest();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal void Update(Vector3 target, float gain, float cutoff, float fallbackGain)
        {
            LoadClip();
            if (!source.clip || (level == 0f && gain <= 0.001f))
                return;

            if (!source.outputAudioMixerGroup &&
                AudioManager.Instance?.MixerGroups.TryGetValue(WorldMixer, out var mixer) == true)
                source.outputAudioMixerGroup = mixer;

            if (gain > 0.001f && source.spatialBlend > 0f)
                emitter.transform.position = level == 0f ? target : Vector3.Lerp(emitter.transform.position, target, 0.55f);

            level = Mathf.MoveTowards(level, gain, 0.13f);
            source.volume = level * (source.outputAudioMixerGroup ? 1f : fallbackGain);
            lowPass.enabled = cutoff < 20000f;
            if (lowPass.enabled)
                lowPass.cutoffFrequency = cutoff;

            if (level <= 0.001f)
                Stop();
            else if (!source.isPlaying)
                source.Play();
        }

        private void LoadClip()
        {
            if (request == null || !request.isDone)
                return;

            try
            {
                if (request.result == UnityWebRequest.Result.Success)
                    source.clip = DownloadHandlerAudioClip.GetContent(request);
                else
                    Debug.LogWarning($"Miller's Tide could not load {name}.ogg: {request.error}");
            }
            finally
            {
                request.Dispose();
                request = null;
            }
        }

        internal void Stop()
        {
            if (level > 0f || source.isPlaying)
                source.Stop();
            level = 0f;
        }

        public void Dispose()
        {
            request?.Dispose();
            if (source && source.clip)
            {
                source.Stop();
                Object.Destroy(source.clip);
            }
            Object.Destroy(emitter);
        }
    }
}
