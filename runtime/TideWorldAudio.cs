using System;
using Assets.Scripts;
using Assets.Scripts.Sound;
using Sound;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MillersTide;

internal static class TideWorldAudio
{
    // Thing.OnDestroy allows sounds to fade, but the parent hierarchy can be
    // gone before the fade returns its borrowed emitter to the audio pool.
    internal static void ReleaseOnExit()
    {
        if (GameManager.IsBatchMode || GameManager.IsQuitting || GameManager.IsThread ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId)
            return;

        // A paused or scheduled source can be inactive. Snapshot once on exit
        // since stopping a sound also removes it from the owner's source list.
        foreach (var source in Object.FindObjectsByType<PooledAudioSource>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            try
            {
                if (!source || source.GamePool == null || source.GameAudioSource is not { } voice ||
                    voice.ParentPooledAudioSource != source || voice.Parent is not { } owner)
                    continue;
                var root = owner.Transform;
                if (!root || !source.transform.IsChildOf(root)) continue;

                source.Stop(true);
                // Stop does nothing for an idle voice without clips. In that
                // case the native release also clears parent and playback state.
                if (source && ReferenceEquals(voice.Parent, owner) && voice.ParentPooledAudioSource == source &&
                    source.transform.IsChildOf(root))
                    AudioManager.RemoveFromPlayingAudioSources(voice);
            }
            catch (Exception error)
            {
                Debug.LogWarning($"Miller's Tide could not release a world sound on exit. {error}");
            }
        }
    }
}
