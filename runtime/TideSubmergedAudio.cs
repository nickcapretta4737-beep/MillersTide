using System;
using Assets.Scripts;
using Assets.Scripts.Serialization;
using Assets.Scripts.Sound;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MillersTide;

// A quiet, non-directional wash at the listener, independent of the nearest coast.
internal sealed class TideSubmergedAudio : IDisposable
{
    private const int Rate = 8000;
    private const int Seconds = 29;
    private GameObject emitter;
    private AudioSource source;
    private AudioClip clip;
    private int worldMixer;
    private bool unavailable;

    internal void Tick(float immersion, float surge)
    {
        if (unavailable || Application.isBatchMode || GameManager.IsBatchMode)
            return;
        var settings = Settings.CurrentData;
        if (!(immersion > 0f) || settings == null || !Settings.SoundOn)
        {
            Stop();
            return;
        }

        try
        {
            if (!source)
                Prepare();
            if (!source.outputAudioMixerGroup &&
                AudioManager.Instance?.MixerGroups.TryGetValue(worldMixer, out var mixer) == true)
                source.outputAudioMixerGroup = mixer;

            float gain = Mathf.Clamp01(immersion) * Mathf.Lerp(0.12f, 0.18f, surge);
            if (!source.outputAudioMixerGroup)
                gain *= Mathf.Clamp01(settings.MasterVolume / 100f) * Mathf.Clamp01(settings.SoundVolume / 100f);
            source.volume = gain;
            if (!source.isPlaying)
            {
                // Repeated dips shouldn't trigger the same sequence of bubbles.
                source.timeSamples = (int)((Time.unscaledTime % Seconds) * Rate);
                source.Play();
            }
        }
        catch (Exception error)
        {
            Dispose();
            Debug.LogWarning($"Miller's Tide could not play underwater ambience. {error.Message}");
        }
    }

    private void Prepare()
    {
        if (!clip)
        {
            float[] samples = BuildLoop();
            clip = AudioClip.Create("Miller's Tide submerged wash", samples.Length, 1, Rate, false);
            if (!clip || !clip.SetData(samples, 0))
                throw new InvalidOperationException("Failed to create the underwater loop.");
        }
        worldMixer = Animator.StringToHash("World");
        emitter = new GameObject("Miller's Tide underwater ambience") { hideFlags = HideFlags.HideAndDontSave };
        source = emitter.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.clip = clip;
        source.loop = true;
        source.spatialBlend = 0f;
        source.priority = 160;
    }

    private static float[] BuildLoop()
    {
        const int length = Seconds * Rate, overlap = Rate / 2;
        var samples = new float[length];
        var random = new System.Random(7903);
        float fast = 0f, mid = 0f, low = 0f, rumble = 0f;
        float wash = 0.8f, target = 0.8f;
        for (int i = -overlap; i < length; i++)
        {
            // Vary the upper band slowly over a deeper current. Cascaded poles
            // roll off the hiss and subtract the sub-bass below about 35 Hz.
            if (i % (3 * Rate / 4) == 0)
                target = 0.4f + 0.85f * (float)random.NextDouble();
            wash += 0.00038f * (target - wash);
            fast += 0.34f * (2f * (float)random.NextDouble() - 1f - fast);
            mid += 0.20f * (fast - mid);
            low += 0.095f * (mid - low);
            rumble += 0.027f * (low - rumble);
            float sample = 0.85f * (low - rumble) + 0.6f * wash * (mid - low);
            if (i < 0)
            {
                samples[length + i] = sample;
                continue;
            }
            // End on the filter history immediately preceding the first sample.
            if (i >= length - overlap)
                sample += (samples[i] - sample) * ((i - length + overlap + 1f) / overlap);
            samples[i] = sample;
        }

        // Small groups of bubbles ring briefly and rise in pitch as they shrink.
        for (int start = Rate * 2; start < length - Rate; start += random.Next(3 * Rate, 6 * Rate))
        {
            int count = random.Next(2, 5);
            for (int n = 0; n < count; n++)
            {
                int at = start + n * random.Next(Rate / 14, Rate / 5);
                double step = 2d * Math.PI * random.Next(190, 515) / Rate;
                double decay = Math.Exp(-1d / random.Next(Rate / 60, Rate / 25));
                double amplitude = 0.10d + 0.07d * random.NextDouble();
                for (int j = 0; j < Rate / 4; j++)
                {
                    double phase = step * j * (1d + 1.1d * j / Rate);
                    samples[at + j] += (float)(Math.Sin(phase) * amplitude * Math.Min(1d, j / 24d));
                    amplitude *= decay;
                }
            }
        }
        return samples;
    }

    internal void Stop()
    {
        if (source && source.isPlaying)
            source.Stop();
    }

    public void Dispose()
    {
        unavailable = true;
        Stop();
        if (emitter) Object.Destroy(emitter);
        if (clip) Object.Destroy(clip);
    }
}
