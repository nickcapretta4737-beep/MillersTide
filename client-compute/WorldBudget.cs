using System;
using Assets.Scripts;
using Assets.Scripts.Serialization;
using UnityEngine;

namespace ComputeShaders;

// Client rendering only. Stationeers still picks the nearest eligible lamps
// on its own occlusion thread. No light lists or saved settings are changed.
internal sealed class WorldBudget
{
    private Camera view;
    private int profile, target, stage, frames, slow, recovered;
    private float elapsed;
    private string lampPreset;
    private int originalLamps, appliedLamps;
    private SSAOPro ao;
    private SSAOPro.SampleCount originalSamples, appliedSamples;
    private bool halfResolution, suspended;

    // A new shadow preset can have exactly the same cap we last wrote.
    // Never undo that change, even if the user presses F8 before the next sample.
    private bool LampsChanged => originalLamps != appliedLamps &&
        lampPreset == ShadowQualitySetting.Current.GetName && OcclusionManager.MaxShadowedLights == appliedLamps;
    private bool SamplesChanged => originalSamples != appliedSamples && ao && ao.Samples == appliedSamples;
    private bool ResolutionChanged => halfResolution && ao && ao.Downsampling == 2;

    internal bool UnderLoad => stage != 0;
    internal bool Ramping => slow > 0;
    internal int Stage => stage;
    internal bool Reduced => LampsChanged || SamplesChanged || ResolutionChanged;

    internal string Status
    {
        get
        {
            string lamps = LampsChanged ? $"Lamp shadows {originalLamps} → {appliedLamps}" : "";
            string detail = SamplesChanged ? appliedSamples.ToString() : "";
            if (ResolutionChanged) detail += detail.Length > 0 ? ", half resolution" : "half resolution";
            if (detail.Length > 0) return (lamps.Length > 0 ? lamps + " • " : "") + "AO " + detail;
            return lamps.Length > 0 ? lamps : "Native settings";
        }
    }

    // Keep the same stage on both sides of an A/B measurement. Sampling
    // the original view should not trigger another four-second ramp.
    internal void Suspend(bool value)
    {
        if (value == suspended) return;
        suspended = value;
        if (value) Restore();
        else if (stage > 0 && view && view.isActiveAndEnabled) Apply();
    }

    internal void Tick(Camera camera, int quality, int targetFps, float frameSeconds)
    {
        if (!camera || !camera.isActiveAndEnabled || quality is not (1 or 2))
        {
            Reset();
            return;
        }
        targetFps = Math.Max(30, Math.Min(144, targetFps));
        if (!ReferenceEquals(view, camera) || profile != quality || target != targetFps)
        {
            Reset();
            view = camera;
            profile = quality;
            target = targetFps;
        }

        // Two consecutive slow seconds per step. Ignore bad clock readings
        // and limit the weight of a single load or alt-tab hitch.
        if (!(frameSeconds > 0f && frameSeconds < float.PositiveInfinity)) return;
        elapsed += Math.Min(.25f, frameSeconds);
        ++frames;
        if (elapsed < 1f) return;
        float fps = frames / elapsed;
        frames = 0;
        elapsed = 0f;
        slow = stage < 2 && fps < target * (profile == 1 ? .95f : .90f) ? slow + 1 : 0;
        recovered = stage > 0 && fps >= target * .98f ? recovered + 1 : 0;
        if (slow >= 2)
        {
            ++stage;
            slow = 0;
        }
        else if (recovered >= 8)
        {
            --stage;
            recovered = 0;
        }

        if (stage == 0 || suspended) Restore();
        else Apply();
    }

    private void Apply()
    {
        if (!LampsChanged)
        {
            lampPreset = ShadowQualitySetting.Current.GetName;
            originalLamps = OcclusionManager.MaxShadowedLights;
        }
        int cap = (profile == 1 ? 2 : 4) / stage;
        appliedLamps = OcclusionManager.ShadowQualitySetting == ShadowQuality.Disable
            ? originalLamps : Math.Min(originalLamps, cap);
        if (OcclusionManager.MaxShadowedLights != appliedLamps)
            OcclusionManager.MaxShadowedLights = appliedLamps;

        // Some clients have no active ambient occlusion. Only touch an
        // existing, enabled component attached to the live gameplay camera.
        if (!ao)
        {
            RestoreAo();
            ao = view.GetComponent<SSAOPro>();
        }
        if (!ao || !ao.isActiveAndEnabled)
        {
            RestoreAo();
            return;
        }
        if (!SamplesChanged) originalSamples = ao.Samples;
        var limit = profile == 1 ? SSAOPro.SampleCount.Low : SSAOPro.SampleCount.Medium;
        appliedSamples = originalSamples > limit ? limit : originalSamples;
        if (ao.Samples != appliedSamples) ao.Samples = appliedSamples;

        bool half = profile == 1 || stage == 2;
        if (!half && ResolutionChanged) ao.Downsampling = 1;
        halfResolution = half && (ao.Downsampling == 1 || ResolutionChanged);
        if (halfResolution && ao.Downsampling == 1) ao.Downsampling = 2;
    }

    private void RestoreAo()
    {
        if (SamplesChanged) ao.Samples = originalSamples;
        if (ResolutionChanged) ao.Downsampling = 1;
        originalSamples = appliedSamples = default;
        halfResolution = false;
        ao = null;
    }

    private void Restore()
    {
        if (LampsChanged) OcclusionManager.MaxShadowedLights = originalLamps;
        originalLamps = appliedLamps = 0;
        lampPreset = null;
        RestoreAo();
    }

    internal void Reset()
    {
        Restore();
        view = null;
        suspended = false;
        profile = target = stage = frames = slow = recovered = 0;
        elapsed = 0f;
    }
}
