using System;
using System.Threading;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace ComputeShaders;

// Stationeers checks each structure's shadow eligibility on its occlusion
// thread. Let it own batching, visibility, and the main-thread renderer update.
internal sealed class StructureDetail
{
    private sealed class Limits
    {
        internal readonly int Level, Parts, Devices;
        internal int Used;
        internal bool LastInterval;
        internal float NextSample;

        internal Limits(int level, float now)
        {
            Level = level;
            Parts = level == 1 ? 6 : 4;
            Devices = level == 1 ? 10 : 7;
            NextSample = now + .55f;
        }
    }

    private static volatile Limits current;
    private static Harmony patches;
    private static bool failed;

    // Install once at client startup. Never patch/unpatch an active worker
    // just because the frame budget changed or the player pressed F8.
    internal StructureDetail()
    {
        if (patches != null || failed) return;
        try
        {
            var target = AccessTools.DeclaredMethod(typeof(Structure), nameof(Structure.GetShadowCastingMode), Type.EmptyTypes);
            if (target?.ReturnType != typeof(ShadowCastingMode) ||
                AccessTools.DeclaredField(typeof(Structure), "alwaysCastShadows")?.FieldType != typeof(bool))
                throw new MissingMemberException("Unrecognized structure shadow controls.");
            patches = new Harmony("local.millerstide.sphere.compute.structure");
            patches.Patch(target, postfix: new HarmonyMethod(typeof(StructureDetail), nameof(LimitShadows)));
        }
        catch (Exception error)
        {
            Unpatch();
            failed = true;
            Debug.LogWarning("Compute Shaders kept native structure shadows. " + error.Message);
        }
    }

    internal bool Active => current is { } limits && (limits.LastInterval || Volatile.Read(ref limits.Used) != 0);
    internal string Status => failed ? "Structure shadows unavailable" :
        Active ? $"Small part shadows {current.Parts} m • Device shadows {current.Devices} m" : "Native structure shadows";

    internal void Tick(Camera camera, int level)
    {
        if (failed || patches == null || level is not (1 or 2) || !camera || !camera.isActiveAndEnabled ||
            OcclusionManager.ShadowQualitySetting == ShadowQuality.Disable)
        {
            Reset();
            return;
        }
        float now = Time.unscaledTime;
        var limits = current;
        if (limits == null || limits.Level != level)
            current = new Limits(level, now);
        else if (now >= limits.NextSample)
        {
            limits.LastInterval = Interlocked.Exchange(ref limits.Used, 0) != 0;
            limits.NextSample = now + .55f;
        }
    }

    // The game's own distance and surface area tests run first. This worker
    // callback only reads cached data, with no scene queries or renderer calls.
    private static void LimitShadows(Structure __instance, bool ___alwaysCastShadows, ref ShadowCastingMode __result)
    {
        var limits = current;
        if (limits == null || __result != ShadowCastingMode.On || ___alwaysCastShadows ||
            __instance is not SmallGrid part) return;

        int radius = part is SmallSingleGrid or DevicePipeMounted ? limits.Parts : limits.Devices;
        int squared = radius * radius;
        if (!(part.CurrentCameraDistanceSquared > squared) || part.IsCursor || part.IsBeingDestroyed ||
            part.structureRenderMode != StructureRenderMode.Standard || part.RenderUsingTerrainLod ||
            part.RocketData != null || part.RocketRenderers?.Count > 0 || part is IThingBatched ||
            !(part.SurfaceArea > 0f && part.SurfaceArea <= 4f) || part.BuildStates == null ||
            part.CurrentBuildStateIndex < 0 || part.CurrentBuildStateIndex != part.BuildStates.Count - 1) return;

        // CurrentCameraDistanceSquared is normally measured from the player.
        // Protect nearby detail at the actual third-person camera as well.
        if (!((part.Position - CameraController.CameraPosition).sqrMagnitude > squared)) return;
        __result = ShadowCastingMode.Off;
        if (Volatile.Read(ref limits.Used) == 0) Volatile.Write(ref limits.Used, 1);
    }

    // The next native occlusion check restores the current game settings.
    internal void Reset() => current = null;

    internal static void Unpatch()
    {
        current = null;
        try { patches?.UnpatchSelf(); }
        catch (Exception error) { Debug.LogWarning("Compute Shaders could not remove its inactive structure hook. " + error.Message); }
        patches = null;
    }
}
