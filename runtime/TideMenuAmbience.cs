using System;
using Assets.Scripts.Serialization;
using UnityEngine;

namespace MillersTide;

internal sealed class TideMenuAmbience : IDisposable
{
    // The longer menu recording contains its own breakers and gentle backwash.
    // Keep the spatial surf and approaching-wave warning exclusive to gameplay.
    private readonly TideCoastalAudio.Loop shore = new("MenuShore", spatialBlend: 0f);
    private const float ShoreVolume = 0.036f;
    private float nextUpdate;
    private float startedAt = -1f;

    internal void Tick()
    {
        float now = Time.unscaledTime;
        if (now < nextUpdate)
            return;
        nextUpdate = now + 0.05f;

        var settings = Settings.CurrentData;
        bool audible = settings != null && Settings.SoundOn;
        if (!audible)
            startedAt = -1f;
        else if (startedAt < 0f)
            startedAt = now;

        float elapsed = audible ? now - startedAt : 0f;
        float fade = Mathf.SmoothStep(0f, 1f, elapsed / 3f);
        float fallbackGain = audible
            ? Mathf.Clamp01(settings.MasterVolume / 100f) * Mathf.Clamp01(settings.SoundVolume / 100f)
            : 0f;

        shore.Update(Vector3.zero, ShoreVolume * fade, 22000f, fallbackGain);
    }

    public void Dispose() => shore.Dispose();
}
