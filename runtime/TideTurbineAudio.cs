using System;
using Assets.Scripts;
using Assets.Scripts.Serialization;
using Assets.Scripts.Sound;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MillersTide;

// One spatial voice for the closest flowing turbine, independent of the size of the grid.
internal sealed class TideTurbineAudio : IDisposable
{
    internal const float AudibleRange = 12f;
    private GameObject emitter;
    private AudioSource source;
    private AudioLowPassFilter lowPass;
    private AudioClip clip;
    private int worldMixer;
    private float speed;
    private bool unavailable;

    internal void Tick(Vector3 position, float flowFraction)
    {
        if (unavailable || Application.isBatchMode || GameManager.IsBatchMode)
            return;
        if (!(flowFraction > 0f) || !float.IsFinite(position.sqrMagnitude) || !Settings.SoundOn || TideSound.Vacuum)
        {
            Stop();
            return;
        }

        if (!source && !Prepare())
            return;
        if (!source.outputAudioMixerGroup &&
            AudioManager.Instance?.MixerGroups.TryGetValue(worldMixer, out var mixer) == true)
            source.outputAudioMixerGroup = mixer;

        float gain = 0.27f;
        if (!source.outputAudioMixerGroup)
        {
            var settings = Settings.CurrentData;
            gain *= Mathf.Clamp01(settings.MasterVolume / 100f) * Mathf.Clamp01(settings.SoundVolume / 100f);
        }
        speed = Mathf.MoveTowards(speed, Mathf.Sqrt(Mathf.Clamp01(flowFraction)), 5f * Time.unscaledDeltaTime);
        emitter.transform.position = position;
        source.pitch = 0.7f + 0.3f * speed;
        source.volume = gain * speed * TideSound.Gain;
        lowPass.enabled = TideSound.Cutoff < 20000f;
        if (lowPass.enabled)
            lowPass.cutoffFrequency = TideSound.Cutoff;
        if (!source.isPlaying)
            source.Play();
    }

    private bool Prepare()
    {
        try
        {
            const int rate = 16000;
            if (!clip)
            {
                float[] samples = BuildLoop(rate);
                clip = AudioClip.Create("Miller's Tide turbine flow", samples.Length, 1, rate, false);
                if (!clip || !clip.SetData(samples, 0))
                    throw new InvalidOperationException("Failed to create the turbine loop.");
            }
            worldMixer = Animator.StringToHash("World");
            emitter = new GameObject("Miller's Tide turbine") { hideFlags = HideFlags.HideAndDontSave };
            source = emitter.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.clip = clip;
            source.loop = true;
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = 2f;
            source.maxDistance = AudibleRange;
            source.dopplerLevel = 0f;
            source.priority = 145;
            lowPass = emitter.AddComponent<AudioLowPassFilter>();
            lowPass.enabled = false;
            return true;
        }
        catch (Exception error)
        {
            Dispose();
            Debug.LogWarning($"Miller's Tide could not play the tidal turbine sound. {error.Message}");
            return false;
        }
    }

    private static float[] BuildLoop(int rate)
    {
        // Crossfade the tail into the filter's lead-in so the rush of water loops cleanly.
        int length = 2 * rate, overlap = rate / 8;
        var samples = new float[length];
        var noise = new System.Random(7251);
        float fast = 0f, slow = 0f;
        for (int i = -overlap; i < length; i++)
        {
            fast += 0.42f * ((float)noise.NextDouble() * 2f - 1f - fast);
            slow += 0.075f * (fast - slow);
            float rush = fast - slow;
            if (i < 0)
            {
                samples[length + i] = rush;
                continue;
            }
            if (i >= length - overlap)
                rush += (samples[i] - rush) * (1f - (length - 1 - i) / (float)overlap);

            // Whole cycles in two seconds keep the bearing hum and blade tones in phase.
            double t = i * (2d * Math.PI / rate);
            double rotor = 92d * t + 0.24d * Math.Sin(0.5d * t);
            double whir = 0.135d * Math.Sin(rotor) + 0.070d * Math.Sin(2d * rotor) +
                0.044d * Math.Sin(4d * rotor);
            samples[i] = (float)(whir + rush * (0.42d + 0.06d * Math.Sin(23d * t)));
        }
        return samples;
    }

    internal void Stop()
    {
        if (source && source.isPlaying)
            source.Stop();
        speed = 0f;
    }

    public void Dispose()
    {
        unavailable = true;
        Stop();
        if (emitter) Object.Destroy(emitter);
        if (clip) Object.Destroy(clip);
    }
}
