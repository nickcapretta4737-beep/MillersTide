using System;
using System.Collections.Generic;
using Assets.Scripts;
using BepInEx;
using BepInEx.Configuration;
using ImGuiNET;
using MillerLighting;
using UnityEngine;

namespace ComputeShaders;

[BepInPlugin(Id, "Compute Shaders", "0.5.1")]
public sealed partial class SphereComputePlugin : BaseUnityPlugin
{
    // The existing ID keeps LaunchPad and BepInEx settings across the rename.
    private const string Id = "local.millerstide.sphere.compute";
    private ConfigEntry<bool> enabledSetting;
    private ComputeRenderer renderer;
    private string status = "Off";
    private string device;
    private bool active;
    private bool generalOnly;
    partial void ConfigureViews();
    partial void StartViews();
    partial void StopViews();
    partial void DrawViews(ref string display);
    partial void UseStandard(ref bool standard);
    partial void CheckNewMap(ref bool modern);

    private void Awake()
    {
        if (Application.isBatchMode || GameManager.IsBatchMode) return;
        ConfigureViews();
        enabledSetting = Config.Bind("Lighting", "Enabled", true,
            "Enable client graphics on any world. See Hotkeys to compare standard graphics.");
        // LaunchPad renders the current value through the drawer. No frame
        // or idle-state changes need to be serialized to a config file.
        var drawer = new KeyValuePair<string, Func<ConfigEntryBase, bool>>("CustomDrawer", DrawStatus);
        Config.Bind("Lighting", "GPU status", "Automatic",
            new ConfigDescription("Active graphics profile, recent GPU effects and graphics device.", null, drawer));
        enabledSetting.SettingChanged += SettingChanged;
        preset.SettingChanged += ProfileChanged;
    }

    private void OnEnable()
    {
        if (enabledSetting == null) return;
        active = true;
        ApplySetting();
    }

    private void SettingChanged(object sender, EventArgs args)
    {
        if (active) ApplySetting();
    }

    private void ProfileChanged(object sender, EventArgs args)
    {
        // A performance-only client must never publish an effects provider.
        // Other profiles share one provider and can change level in place.
        if (active && enabledSetting.Value && !preview &&
            ((preset.Value == Profile.Performance) != optimizationOnly))
            ApplySetting();
    }

    private void ApplySetting()
    {
        Disconnect();
        bool standard = !enabledSetting.Value;
        UseStandard(ref standard);
        if (standard)
        {
            SetStatus("Off. Standard map graphics.");
            return;
        }

        if (preset.Value == Profile.Performance)
        {
            generalOnly = optimizationOnly = true;
            SetStatus("Client optimizations only. Added visual effects off.");
            return;
        }
        string reason = ComputeRenderer.UnsupportedReason();
        if (reason != null)
        {
            // Do not advertise GPU capabilities or load D3D11. Shadow
            // budgets, timing and animation savings can still help here.
            generalOnly = true;
            SetStatus("Client optimizations only. GPU effects unavailable. " + reason);
            return;
        }
        device = SystemInfo.graphicsDeviceName;
        renderer = new ComputeRenderer(SetStatus);
        if (!SphereLightingLink.Publish(PollLegacy, renderer.IsPending, renderer.Release))
        {
            renderer = null;
            SetStatus("Unavailable. Another orbital lighting provider is enabled.");
            return;
        }
        SetStatus(ComputeRenderer.Standby);
        StartViews();
    }

    private Texture2D PollLegacy(Vector3 sun, Vector3 view, float eclipse, float now)
    {
        bool modern = false;
        CheckNewMap(ref modern);
        return modern ? null : renderer?.Poll(sun, view, eclipse, now);
    }

    private void SetStatus(string value)
    {
        if (status == value) return;
        status = value;
        Logger.LogInfo(status);
    }

    private bool DrawStatus(ConfigEntryBase entry)
    {
        ImGui.PushTextWrapPos();
        try
        {
            string display = status;
            DrawViews(ref display);
            ImGui.TextUnformatted(display);
            if (!string.IsNullOrEmpty(device)) ImGui.TextUnformatted(device);
        }
        finally { ImGui.PopTextWrapPos(); }
        return false;
    }

    private void Disconnect()
    {
        optimizationOnly = generalOnly = false;
        device = null;
        StopViews();
        if (renderer == null) return;
        SphereLightingLink.Withdraw(renderer.Release);
        renderer.Stop();
        renderer = null;
    }

    private void OnDisable()
    {
        active = false;
        Disconnect();
    }

    private void OnDestroy()
    {
        OnDisable();
        if (enabledSetting != null) AdaptiveDetail.Unpatch();
        if (enabledSetting != null) enabledSetting.SettingChanged -= SettingChanged;
        if (preset != null) preset.SettingChanged -= ProfileChanged;
    }
}
