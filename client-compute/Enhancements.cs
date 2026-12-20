using System;
using BepInEx.Configuration;
using ImGuiNET;
using UnityEngine;
using Link = System.Tuple<System.Func<int, int>, System.Func<int, int, int, int, float, int, UnityEngine.Vector4[], object>, System.Action>;

namespace ComputeShaders;

public sealed partial class SphereComputePlugin
{
    private enum Profile { Performance = 1, Balanced, Ultra, Custom }
    private enum Detail { Off, Performance, Balanced, Ultra }
    private const string SlotKey = Id + "/views/v2";
    private static readonly string[] Names = { "", "Ocean", "Wave", "Reflections", "Bioluminescence", "Clouds",
        "Atmosphere", "Cloud shadows", "Underwater light", "Particles", "Asteroid detail", "Orbital lighting" };
    private readonly ConfigEntry<Detail>[] settings = new ConfigEntry<Detail>[Names.Length];
    private ConfigEntry<Profile> preset;
    private ConfigEntry<bool> metrics, shortcuts;
    private EffectRuntime runtime;
    private Link link;
    private float lastSample, nextNotice, inspectUntil;
    private int frames;
    private bool preview, inMap;
    private string summary = "", notice = "";
    private GUIContent panel;

    partial void ConfigureViews()
    {
        preset = Config.Bind("Graphics", "Profile", Profile.Balanced,
            "Choose Custom to set quality or disable individual effects below.");
        metrics = Config.Bind("Graphics", "Monitor", false,
            "Show FPS, mean GPU time per dispatch, upload rate and active effects. F9 toggles this.");
        shortcuts = Config.Bind("Graphics", "Shortcuts", true,
            "F8 compares this profile with standard map graphics. F9 shows performance.");
        for (int i = 1; i < Names.Length; ++i)
            settings[i] = Config.Bind("Custom", Names[i], Detail.Balanced, "Quality when Graphics profile is Custom.");
    }

    partial void UseStandard(ref bool standard) => standard |= preview;
    partial void CheckNewMap(ref bool modern) => modern = inMap;
    partial void StartViews()
    {
        if (AppDomain.CurrentDomain.GetData(SlotKey) != null)
        {
            SetStatus("Graphics already supplied by another instance.");
            return;
        }
        link = new Link(Level, Poll, Leave);
        AppDomain.CurrentDomain.SetData(SlotKey, link);
    }

    partial void StopViews()
    {
        if (link != null && ReferenceEquals(AppDomain.CurrentDomain.GetData(SlotKey), link))
            AppDomain.CurrentDomain.SetData(SlotKey,null);
        link = null;
        Leave();
    }

    private void Leave()
    {
        runtime?.Dispose();
        runtime = null;
        inMap = false;
        summary = "";
    }

    private int Level(int effect)
    {
        if (link == null || effect <= 0 || effect >= Names.Length) return 0;
        inMap = true;
        var selected = preset.Value;
        return selected == Profile.Custom ? (int)settings[effect].Value : (int)selected;
    }

    private object Poll(int effect, int pass, int width, int height, float hz, int flags, Vector4[] args)
    {
        int quality = Level(effect);
        if (quality == 0) return null;
        runtime ??= new EffectRuntime();
        return runtime.Request(effect,quality,pass,width,height,hz,flags,args);
    }

    partial void DrawViews()
    {
        inspectUntil = Time.unscaledTime + 1f;
        if (!string.IsNullOrEmpty(summary)) ImGui.TextUnformatted(summary);
    }

    private void Update()
    {
        if (!active || metrics == null) return;
        float now = Time.unscaledTime;
        if (shortcuts.Value)
        {
            if (Input.GetKeyDown(KeyCode.F8) && enabledSetting.Value)
            {
                preview = !preview;
                ApplySetting();
                notice = preview ? "Standard map graphics" : link == null ? status : "Compute Shaders • " + preset.Value;
                nextNotice = now + 2f;
                lastSample = now;
                frames = 0;
            }
            if (Input.GetKeyDown(KeyCode.F9)) metrics.Value = !metrics.Value;
        }
        if (!metrics.Value && inspectUntil < now)
        {
            runtime?.ResetMetrics();
            summary = "";
            lastSample = now;
            frames = 0;
            return;
        }
        ++frames;
        float elapsed = now - lastSample;
        if (elapsed < .55f) return;
        string detail = runtime?.Summary(now,elapsed,Names) ?? (inMap ? "Standard graphics • no active effects" : status);
        summary = $"Compute Shaders • {(link == null ? "Off" : preset.Value.ToString())} • {frames / elapsed:F0} FPS\n" + detail;
        frames = 0;
        lastSample = now;
    }

    private void OnGUI()
    {
        if (!active || metrics == null || Event.current.type != EventType.Repaint) return;
        string message = Time.unscaledTime < nextNotice ? notice : metrics.Value ? summary : "";
        if (string.IsNullOrEmpty(message)) return;
        float w = Mathf.Min(475f, Screen.width - 32f);
        panel ??= new GUIContent();
        if (!ReferenceEquals(panel.text, message)) panel.text = message;
        float h = GUI.skin.box.CalcHeight(panel,w) + 14f;
        GUI.Box(new Rect(Screen.width - w - 16f,70f,w,h),panel);
    }
}
