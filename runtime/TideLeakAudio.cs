using System;
using Assets.Scripts.Serialization;
using Assets.Scripts.Sound;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MillersTide;

// Keep voices attached to their outlets when two sources swap distance order.
internal sealed class TideLeakAudio : IDisposable
{
    private sealed class Voice
    {
        internal AudioSource Source;
        internal AudioLowPassFilter Filter;
        internal long Id;
        internal float Phase;

        internal void Stop()
        {
            if (Source && Source.isPlaying) Source.Stop();
            Id = 0;
        }
    }

    private readonly Voice[] voices = { new(), new(), new() };
    private readonly AudioClip[] clips = new AudioClip[4];
    private bool unavailable;

    internal void Tick(TideLeakSource[] nearby, float[] distances, int count, float clock)
    {
        if (unavailable) return;
        try
        {
            if (!Settings.SoundOn || TideSound.Vacuum) { Stop(); return; }
            int audible = 0;
            while (audible < count && audible < voices.Length && distances[audible] < 100f) ++audible;
            foreach (var voice in voices)
            {
                if (voice.Id == 0) continue;
                int i = 0;
                while (i < audible && nearby[i].Id != voice.Id) i++;
                if (i == audible) voice.Stop();
            }
            for (int i = 0; i < audible; i++)
            {
                Voice slot = null;
                foreach (var voice in voices)
                {
                    if (voice.Id == nearby[i].Id) { slot = voice; break; }
                    if (voice.Id == 0) slot = voice;
                }
                if (slot != null) Play(slot, nearby[i], clock);
            }
        }
        catch (Exception error)
        {
            Stop();
            unavailable = true;
            Debug.LogWarning($"Miller's Tide disabled leak sounds for this session. {error.Message}");
        }
    }

    private void Play(Voice slot, in TideLeakSource leak, float clock)
    {
        int stage = leak.Stage;
        if (!clips[stage])
        {
            var samples = TideLeakSamples.Create(stage);
            var clip = AudioClip.Create("Miller's Tide leak " + stage, samples.Length, 1, TideLeakSamples.Rate, false);
            clips[stage] = clip;
            if (!clip || !clip.SetData(samples, 0)) throw new InvalidOperationException("Missing leak clip.");
        }
        if (!slot.Source)
        {
            var emitter = new GameObject("Miller's Tide leak") { hideFlags = HideFlags.HideAndDontSave };
            slot.Source = emitter.AddComponent<AudioSource>();
            slot.Source.playOnAwake = false;
            slot.Source.spatialBlend = 1f;
            slot.Source.dopplerLevel = 0f;
            slot.Source.minDistance = 1f;
            slot.Source.rolloffMode = AudioRolloffMode.Linear;
            slot.Filter = emitter.AddComponent<AudioLowPassFilter>();
        }
        var source = slot.Source;
        if (!source.outputAudioMixerGroup &&
            AudioManager.Instance?.MixerGroups.TryGetValue(Animator.StringToHash("World"), out var mixer) == true)
            source.outputAudioMixerGroup = mixer;
        float gain = stage switch { 0 => .32f, 1 => .24f, 2 => .29f, _ => .4f };
        if (leak.IsGroundwater) gain *= .13f + .28f * Mathf.Sqrt(leak.Strength * .1f);
        if (!source.outputAudioMixerGroup)
        {
            var settings = Settings.CurrentData;
            gain *= Mathf.Clamp01(settings.MasterVolume / 100f) * Mathf.Clamp01(settings.SoundVolume / 100f);
        }

        float phase = TideLeakGeometry.Phase(leak.Id, clock);
        if (slot.Id != leak.Id || source.clip != clips[stage])
        {
            slot.Stop();
            slot.Id = leak.Id;
            slot.Phase = phase;
            source.loop = stage != 0;
            source.maxDistance = leak.IsGroundwater ? 6f : 10f;
            source.clip = clips[stage];
            source.pitch = .94f + .12f * TideWaterfallAtlas.Hash((int)leak.Id, 26);
        }
        source.transform.position = leak.Face + leak.Direction * .08f;
        source.volume = gain * TideSound.Gain;
        slot.Filter.enabled = TideSound.Cutoff < 20000f;
        if (slot.Filter.enabled) slot.Filter.cutoffFrequency = TideSound.Cutoff;
        if (stage == 0 ? phase < slot.Phase : !source.isPlaying) source.Play();
        slot.Phase = phase;
    }

    internal void Stop()
    {
        foreach (var voice in voices)
            if (voice.Id != 0) voice.Stop();
    }

    public void Dispose()
    {
        Stop();
        foreach (var voice in voices)
        {
            if (voice.Source) Object.Destroy(voice.Source.gameObject);
            voice.Source = null;
            voice.Filter = null;
        }
        for (int i = 0; i < clips.Length; i++)
        {
            if (clips[i]) Object.Destroy(clips[i]);
            clips[i] = null;
        }
        unavailable = false;
    }
}
