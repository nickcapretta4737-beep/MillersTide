using System;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using HarmonyLib;
using UnityEngine;

namespace MillersTide;

internal static class TideDaylightLighting
{
    private const float DaytimeSunMultiplier = 2.35f;
    private const float DaylightAmbientFill = 0.26f;
    private const float CrestShadowOpacity = 0.72f;

    private static Light boostedSun;
    private static Light moonlight;
    private static float nightTransmission = 1f;
    private static float nativeSun, unshadowedSun, boostedSunIntensity;
    private static Color nativeSunColor, appliedSunColor;
    private static float waveShadow;
    private static bool ambientBoosted;
    private static float nativeAmbient, daylightFill, boostedAmbientIntensity;
    private static Material surfaceSky;
    private static float nativeExposure, appliedExposure;
    private static Color nativeTint, appliedTint;
    private static bool hasTint;
    internal static float WaterImmersion { get; set; }

    internal static void Register(Harmony harmony)
    {
        var sun = AccessTools.DeclaredMethod(typeof(OrbitalSimulation), "SetSolarIntensity", Type.EmptyTypes);
        var ambient = AccessTools.DeclaredMethod(typeof(AtmosphericScattering), nameof(AtmosphericScattering.ManagerUpdate), Type.EmptyTypes);
        if (sun == null || ambient == null)
            throw new MissingMethodException("Stationeers' surface lighting updates could not be found.");

        harmony.Patch(sun, postfix: new HarmonyMethod(typeof(TideDaylightLighting), nameof(BrightenSun)));
        harmony.Patch(ambient, postfix: new HarmonyMethod(typeof(TideDaylightLighting), nameof(FillDaylightShadows)));
    }

    internal static void Clear()
    {
        TideMoon.SetNight(1);
        WaterImmersion = 0f;
        nightTransmission = 1f;
        if (moonlight)
        {
            moonlight.enabled = false;
            UnityEngine.Object.Destroy(moonlight.gameObject);
            moonlight = null;
        }
        waveShadow = 0f;
        RestoreSun();
        RestoreAmbient();
        RestoreSky();
    }

    internal static void SetWaveShadow(float shadow)
    {
        if (Mathf.Approximately(shadow, waveShadow))
            return;
        waveShadow = shadow;
        if (boostedSun && Mathf.Approximately(boostedSun.intensity, boostedSunIntensity))
            ApplySunIntensity();
        if (ambientBoosted && Mathf.Approximately(RenderSettings.ambientIntensity, boostedAmbientIntensity))
            ApplyAmbientIntensity();
    }

    private static void BrightenSun()
    {
        if (WorldManager.IsGamePaused)
            return;

        Light sun = OrbitalSimulation.WorldSun;
        float intensity = OrbitalSimulation.SolarIntensity;
        if (!sun || !(intensity > 0f) || !TryGetSurfaceCycle(out _, out TideDayCycle cycle) || cycle.Daylight <= 0f)
        {
            RestoreSun();
            return;
        }

        if (boostedSun != sun)
            RestoreSun();
        boostedSun = sun;
        nativeSun = intensity;
        // The native light reaches its maximum within 0.4 degrees of sunrise.
        // Its freshly assigned color and intensity already include weather and eclipse.
        nativeSunColor = sun.color;
        appliedSunColor = nativeSunColor * cycle.SunTint;
        sun.color = appliedSunColor;
        unshadowedSun = intensity * DaytimeSunMultiplier * cycle.Direct;
        ApplySunIntensity();
    }

    private static void ApplySunIntensity()
    {
        boostedSunIntensity = unshadowedSun * (1f - CrestShadowOpacity * waveShadow);
        // This is only the rendered light. Solar irradiance, shadow direction and eclipse calculations still use the orbit.
        boostedSun.intensity = boostedSunIntensity;
    }

    private static void FillDaylightShadows()
    {
        if (WorldManager.IsGamePaused)
            return;

        if (!TryGetSurfaceCycle(out Vector3 observer, out TideDayCycle cycle) || !IsOutdoors(observer))
        {
            if (moonlight) moonlight.enabled = false;
            RestoreAmbient();
            return;
        }

        float ambient = RenderSettings.ambientIntensity;
        if (!ambientBoosted || !Mathf.Approximately(ambient, boostedAmbientIntensity))
            nativeAmbient = ambient;
        // The sky still lights the coast when the disk is below the horizon.
        // Blend into native weather attenuation once the sun has cleared it.
        float clearSun = WorldSetting.Current.MaxSunIntensity;
        float transmission = clearSun > 0f ? Mathf.Clamp01(OrbitalSimulation.SolarIntensity / clearSun) : 0f;
        float diffuse = Mathf.Lerp(1f - OrbitalSimulation.EclipseRatio, transmission,
            Mathf.SmoothStep(0f, 1f, cycle.Elevation / 0.10f));
        daylightFill = DaylightAmbientFill * cycle.Daylight * diffuse;
        Vector3 sun = OrbitalSimulation.WorldSunVector;
        float night = (1f - WaterImmersion) * TideMoon.Visibility(sun);
        float sky = TideDawnStorm.IsActive ? 0f : TideRainVisuals.IsRainingAt(TideSchedule.SeaLevel) ? 0.35f : 1f;
        nightTransmission = Mathf.MoveTowards(nightTransmission, sky, 0.25f * Time.deltaTime);
        daylightFill += night * (0.15f + 0.10f * TideMoon.Fraction * nightTransmission);
        UpdateMoonlight(sun, night * TideMoon.Fraction * nightTransmission);
        ambientBoosted = true;
        ApplyAmbientIntensity();
    }

    private static void ApplyAmbientIntensity()
    {
        float fill = daylightFill * (1f - 0.4f * waveShadow);
        boostedAmbientIntensity = Mathf.Min(1f, nativeAmbient + fill);
        RenderSettings.ambientIntensity = boostedAmbientIntensity;
    }

    // Keep the orbital sun and its irradiance untouched. The extra light is
    // scoped to the outdoor view and never becomes RenderSettings.sun.
    private static void UpdateMoonlight(Vector3 sun, float strength)
    {
        Light worldSun = OrbitalSimulation.WorldSun;
        if (strength < 0.001f || !worldSun)
        {
            if (moonlight) moonlight.enabled = false;
            return;
        }
        if (!moonlight)
        {
            var source = new GameObject("Miller's Tide moonlight") { hideFlags = HideFlags.HideAndDontSave };
            moonlight = source.AddComponent<Light>();
            moonlight.type = LightType.Directional;
            moonlight.shadows = LightShadows.None;
            moonlight.color = new Color(0.60f, 0.77f, 1f);
        }
        moonlight.cullingMask = worldSun.cullingMask;
        moonlight.transform.rotation = Quaternion.LookRotation(TideMoon.Direction(sun) * -1f, Vector3.up);
        moonlight.intensity = 0.38f * strength;
        moonlight.enabled = true;
    }

    private static bool TryGetSurfaceCycle(out Vector3 observer, out TideDayCycle cycle)
    {
        observer = default;
        cycle = default;
        if (GameManager.IsBatchMode || GameManager.GameState != GameState.Running ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId || !OrbitalSimulation.IsValid)
            return false;

        Camera camera = CameraController.CurrentCamera;
        if (!camera || !camera.isActiveAndEnabled || camera.orthographic)
            return false;
        observer = camera.transform.position;
        if (!WorldManager.HasGravityAtHeight(observer.y))
            return false;

        cycle = TideDayCycle.Sample(OrbitalSimulation.WorldSunVector);
        return OrbitalSimulation.WorldSunVector.sqrMagnitude > 0.5f;
    }

    internal static void UpdateSky(bool nearSurface, Vector3 sun)
    {
        // Only touch the active surface instance. The world asset is shared
        // with other planets and orbit has its own starfield material.
        Material sky = RenderSettings.skybox;
        Material template = WorldSetting.Current?.SkyBox;
        if (!nearSurface || !sky || !template || sky == template || sky.shader != template.shader ||
            !sky.HasProperty("_Exposure") || !(sun.sqrMagnitude > 0.5f))
        {
            RestoreSky();
            return;
        }
        if (surfaceSky != sky)
        {
            RestoreSky();
            surfaceSky = sky;
            nativeExposure = sky.GetFloat("_Exposure");
            hasTint = sky.HasProperty("_SkyTint");
            if (hasTint)
                nativeTint = sky.GetColor("_SkyTint");
        }

        TideDayCycle cycle = TideDayCycle.Sample(sun);
        float exposure = nativeExposure > 0f && TideSchedule.IsFinite(nativeExposure) ? nativeExposure : 1f;
        appliedExposure = exposure * Mathf.Lerp(0.68f, 1f, cycle.Daylight);
        sky.SetFloat("_Exposure", appliedExposure);
        if (hasTint)
        {
            // Keep the zenith cool. The stronger local glow is drawn behind the clouds.
            appliedTint = Color.Lerp(nativeTint, cycle.Horizon, 0.22f * cycle.Twilight);
            sky.SetColor("_SkyTint", appliedTint);
        }
    }

    private static bool IsOutdoors(Vector3 observer)
    {
        var grid = GridController.World;
        return grid?.RoomController != null && !RoomController.IsRoomValid(grid.RoomController.GetRoom(observer)) &&
            !(Cell.IsInCrewModule(new WorldGrid(observer), out var cabin) && !cabin.IsOpen);
    }

    private static void RestoreSun()
    {
        if (boostedSun && boostedSun.color == appliedSunColor)
            boostedSun.color = nativeSunColor;
        if (boostedSun && Mathf.Approximately(boostedSun.intensity, boostedSunIntensity))
            boostedSun.intensity = nativeSun;
        boostedSun = null;
    }

    private static void RestoreSky()
    {
        if (surfaceSky && Mathf.Approximately(surfaceSky.GetFloat("_Exposure"), appliedExposure))
            surfaceSky.SetFloat("_Exposure", nativeExposure);
        if (surfaceSky && hasTint && surfaceSky.GetColor("_SkyTint") == appliedTint)
            surfaceSky.SetColor("_SkyTint", nativeTint);
        surfaceSky = null;
    }

    private static void RestoreAmbient()
    {
        if (ambientBoosted && Mathf.Approximately(RenderSettings.ambientIntensity, boostedAmbientIntensity))
            RenderSettings.ambientIntensity = nativeAmbient;
        ambientBoosted = false;
    }
}
