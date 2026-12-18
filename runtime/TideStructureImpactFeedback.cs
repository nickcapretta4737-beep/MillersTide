using System;
using System.IO;
using Assets.Scripts.Serialization;
using Assets.Scripts.Sound;
using UnityEngine;
using UnityEngine.Networking;
using Object = UnityEngine.Object;

namespace MillersTide;

internal sealed class TideStructureImpactFeedback : IDisposable
{
    private const string AudioPath = "GameData/Worlds/MillerTide/Audio/WaveStructureImpact.ogg";
    private const float FullStrengthDistance = 14f;
    private const float MaximumDistance = 84f;
    private const float ShakeDuration = 1.35f;
    private const float MaximumAudioDelay = 0.45f;
    private static readonly int WorldMixer = Animator.StringToHash("World");

    private Vector3 contact;
    private float hitAt = float.NegativeInfinity;
    private float impactLoad;
    private float direction;
    private bool pendingAudio;
    private AudioClip clip;
    private UnityWebRequest request;
    private GameObject emitter;
    private AudioSource speaker;
    private AudioLowPassFilter muffle;
    private bool attemptedAudio;
    private float soundLevel;

    internal readonly record struct Shake(float Amplitude, float Kick);
    internal readonly record struct SprayContact(Vector3 Point, float Age, float Load, float Direction);

    internal void Hit(Vector3 point, float pressurePsi, long pass)
    {
        if (!float.IsFinite(point.sqrMagnitude) || !float.IsFinite(pressurePsi) || pressurePsi <= 0f)
            return;

        contact = point;
        impactLoad = Mathf.Lerp(0.72f, 1f, Mathf.Clamp01(pressurePsi / TideSchedule.PressurePsi));
        direction = (pass & 1L) == 0 ? 1f : -1f;
        hitAt = Time.time;
        pendingAudio = true;
    }

    internal SprayContact? GetSprayContact()
    {
        float age = Time.time - hitAt;
        return age >= 0f && age < TideWaveMist.SprayDuration
            ? new SprayContact(contact, age, impactLoad, direction)
            : null;
    }

    internal Shake Update(Vector3 listener, bool preload, bool sheltered)
    {
        if (preload || pendingAudio)
            PrepareAudio();
        PollAudio();

        // An impact can keep ringing after the camera shake has ended.
        // Silence that tail without cancelling its spray or motion.
        if (TideSound.Vacuum || !Settings.SoundOn)
        {
            pendingAudio = false;
            StopSound();
        }
        else if (speaker && soundLevel > 0f)
        {
            if (speaker.isPlaying) ApplySound(sheltered);
            else soundLevel = 0f;
        }

        float age = Time.time - hitAt;
        if (!(age >= 0f && age < ShakeDuration))
        {
            pendingAudio = false;
            return default;
        }

        float distance = Vector3.Distance(listener, contact);
        float fade = Mathf.InverseLerp(FullStrengthDistance, MaximumDistance, distance);
        float strength = impactLoad * (1f - fade * fade * (3f - 2f * fade));
        if (pendingAudio)
        {
            if (age > MaximumAudioDelay || strength <= 0.001f || !Settings.SoundOn)
                pendingAudio = false;
            else if (clip)
            {
                pendingAudio = false;
                PlayBoom(strength, sheltered);
            }
        }

        return MeasureShake(age, strength, direction);
    }

    internal static Shake MeasureShake(float age, float strength, float direction)
    {
        if (!(age >= 0f && age < ShakeDuration) || !(strength > 0f))
            return default;

        float decay = Mathf.Exp(-3.9f * age) * (1f - Mathf.InverseLerp(0.85f, ShakeDuration, age));
        float rebound = Mathf.Cos(2f * Mathf.PI * 3.8f * age) * Mathf.Exp(-7.2f * age);
        return new Shake(strength * decay, strength * direction * rebound);
    }

    private void PrepareAudio()
    {
        if (attemptedAudio)
            return;
        attemptedAudio = true;
        try
        {
            emitter = new GameObject("Miller's Tide structural impact") { hideFlags = HideFlags.HideAndDontSave };
            speaker = emitter.AddComponent<AudioSource>();
            speaker.playOnAwake = false;
            speaker.spatialBlend = 0.86f;
            speaker.rolloffMode = AudioRolloffMode.Linear;
            speaker.minDistance = 18f;
            speaker.maxDistance = 110f;
            speaker.dopplerLevel = 0f;
            muffle = emitter.AddComponent<AudioLowPassFilter>();
            muffle.cutoffFrequency = 1850f;
            muffle.enabled = false;

            string root = Path.GetDirectoryName(typeof(TideStructureImpactFeedback).Assembly.Location);
            request = UnityWebRequestMultimedia.GetAudioClip(new Uri(Path.Combine(root, AudioPath)).AbsoluteUri, AudioType.OGGVORBIS);
            request.SendWebRequest();
        }
        catch (Exception error)
        {
            DisposeAudio();
            Debug.LogWarning($"Miller's Tide could not prepare its structural impact audio. {error.Message}");
        }
    }

    private void PollAudio()
    {
        if (request == null || !request.isDone)
            return;
        try
        {
            if (request.result == UnityWebRequest.Result.Success)
                clip = DownloadHandlerAudioClip.GetContent(request);
            else
                Debug.LogWarning($"Miller's Tide could not load its structural impact sound. {request.error}");
        }
        catch (Exception error)
        {
            Debug.LogWarning($"Miller's Tide could not decode its structural impact sound. {error.Message}");
        }
        finally
        {
            request.Dispose();
            request = null;
        }
    }

    private void PlayBoom(float strength, bool sheltered)
    {
        try
        {
            emitter.transform.position = contact;
            if (!speaker.outputAudioMixerGroup && AudioManager.Instance?.MixerGroups.TryGetValue(WorldMixer, out var mixer) == true)
                speaker.outputAudioMixerGroup = mixer;

            soundLevel = strength;
            ApplySound(sheltered);
            speaker.PlayOneShot(clip);
        }
        catch (Exception error)
        {
            DisposeAudio();
            Debug.LogWarning($"Miller's Tide could not play its structural impact sound. {error.Message}");
        }
    }

    private void ApplySound(bool sheltered)
    {
        float frequency = Math.Min(sheltered ? 1850f : 22000f, TideSound.Cutoff);
        muffle.enabled = frequency < 20000f;
        if (muffle.enabled) muffle.cutoffFrequency = frequency;
        float gain = soundLevel * TideSound.Gain * (sheltered ? 0.82f : 1f);
        if (!speaker.outputAudioMixerGroup)
        {
            var settings = Settings.CurrentData;
            gain *= Mathf.Clamp01(settings.MasterVolume / 100f) * Mathf.Clamp01(settings.SoundVolume / 100f);
        }
        speaker.volume = gain;
    }

    private void StopSound()
    {
        if (speaker && soundLevel > 0f)
            speaker.Stop();
        soundLevel = 0f;
    }

    internal void Stop()
    {
        if (float.IsNegativeInfinity(hitAt))
            return;
        hitAt = float.NegativeInfinity;
        pendingAudio = false;
        StopSound();
    }

    private void DisposeAudio()
    {
        request?.Dispose();
        request = null;
        Object.Destroy(clip);
        clip = null;
        Object.Destroy(emitter);
        emitter = null;
        speaker = null;
    }

    public void Dispose()
    {
        Stop();
        DisposeAudio();
    }
}
