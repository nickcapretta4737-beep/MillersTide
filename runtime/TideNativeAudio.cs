using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Inventory;
using Assets.Scripts.Sound;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MillersTide;

// Stationeers already handles pressure at the emitter. At the receiving
// end it normally applies a low-pass, which still lets bass through in vacuum.
internal sealed class TideNativeAudio : IDisposable
{
    private static TideNativeAudio active;
    private readonly Harmony patches = new(TidePlugin.ModId + ".listener");
    private readonly HashSet<AudioSource> muted = new();
    private bool vacuum;

    internal TideNativeAudio()
    {
        try
        {
            var play = new HarmonyMethod(typeof(TideNativeAudio), nameof(BeforePlay));
            patches.Patch(AccessTools.DeclaredMethod(typeof(GameAudioSource), "Play",
                new[] { typeof(float), typeof(float), typeof(float) }), prefix: play);
            patches.Patch(AccessTools.DeclaredMethod(typeof(GameAudioSource), "PlayScheduled"), prefix: play);

            // Let the game keep computing the helmet, stun, room and pressure
            // response. Never touch Internal, InternalNoFx or the master gain.
            var filter = new HarmonyMethod(typeof(TideNativeAudio), nameof(LimitCutoff));
            patches.Patch(AccessTools.DeclaredPropertySetter(typeof(ListenerEffectManager), "ExternalLowpass"),
                prefix: filter);
            patches.Patch(AccessTools.DeclaredPropertySetter(typeof(ListenerEffectManager), "LocalPlayerLowpass"),
                prefix: filter);
            var wind = AccessTools.DeclaredMethod(typeof(AtmosphericAudioHandler), "ManageWindAudio", Type.EmptyTypes);
            if (wind != null)
                patches.Patch(wind, prefix: new HarmonyMethod(typeof(TideNativeAudio), nameof(BeforeWindUpdate)));
            // Joining clients can enter GameState.None while sounds are still
            // queued. Release them at the start of actual world teardown.
            var clear = AccessTools.DeclaredMethod(typeof(GameManager), "ClearGameAll", Type.EmptyTypes);
            if (clear != null)
                patches.Patch(clear, prefix: new HarmonyMethod(typeof(TideWorldAudio), nameof(TideWorldAudio.ReleaseOnExit)));
            active = this;
        }
        catch
        {
            patches.UnpatchSelf();
            throw;
        }
    }

    // The player's surrounding air follows sealed vehicles and crew modules.
    // Helmet breathing pressure would mask a vacuum outside. A missing player
    // is distinct from a player standing in a cell with no atmosphere yet.
    internal static float? ListenerPressure()
    {
        var player = InventoryManager.Parent;
        if (!player) return null;
        var atmosphere = player.WorldAtmosphere;
        return atmosphere != null && !atmosphere.BeingDestroyed ? atmosphere.PressureGasses.ToFloat() : 0f;
    }

    private static bool BeforeWindUpdate()
    {
        // Native wind polls before LateUpdate and stops both weather loops on
        // the first empty sample. Hold only those polls during the same grace.
        if (!TideSound.HasRecentAir || !TidePlugin.IsWorldSession() || GameManager.GameState != GameState.Running ||
            WorldManager.IsGamePaused || CameraController.IsUnderWater) return true;
        return ListenerPressure() is not float pressure || TideSound.HasAir(pressure);
    }

    private static void LimitCutoff(ref float __0)
    {
        if (TideSound.Immersion > 0f)
            __0 = Math.Min(__0, TideSound.Cutoff);
    }

    private static void BeforePlay(GameAudioSource __instance)
    {
        // Runs after the pooled voice has been assigned its new mixer and
        // before Unity starts it, including one-shot and scheduled playback.
        if (active?.vacuum == true)
            active.Apply(__instance.AudioSource);
    }

    private void Apply(AudioSource source)
    {
        if (!source)
            return;
        var group = source.outputAudioMixerGroup;
        bool external = group
            ? group.name is "External" or "Occluded" or "OccludedStorm" or "LocalPlayer" or "World" or "Vacuum"
            : source.spatialBlend > 0f;
        if (!external)
        {
            // The pool can reuse an external emitter for a suit or UI sound.
            if (muted.Remove(source))
                source.mute = false;
        }
        else if (!source.mute)
        {
            source.mute = true;
            muted.Add(source);
        }
    }

    internal void Tick()
    {
        if (vacuum == TideSound.Vacuum)
            return;
        if (!TideSound.Vacuum)
        {
            Reset();
            return;
        }
        vacuum = true;
        // Include existing loops and parentless ambient emitters that do not
        // appear in the native playing-source set. Only scan on vacuum entry.
        foreach (AudioSource source in Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None))
            if (source.isPlaying)
                Apply(source);
    }

    internal void Reset()
    {
        foreach (AudioSource source in muted)
            if (source) source.mute = false;
        muted.Clear();
        vacuum = false;
    }

    public void Dispose()
    {
        active = null;
        Reset();
        patches.UnpatchSelf();
    }
}
