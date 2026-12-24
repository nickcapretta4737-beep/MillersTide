using System;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.UI;
using BepInEx.Configuration;
using InputSystem;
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
    private ConfigEntry<bool> adaptiveExtras;
    private ConfigEntry<bool> metrics, shortcuts;
    private KeyCode compareKey, monitorKey, reportKey;
    private bool optimizationOnly;
    private readonly PerformanceReport measurements = new();
    private string reportWorld;
    private bool recording;
    private WorldView worldView;
    private EffectRuntime runtime;
    private Link link;
    private float lastSample, nextNotice, inspectUntil;
    private int frames;
    private bool preview, inMap;
    private string summary = "", notice = "";
    private string waitingWorld, connection;
    private float retryAt, connectedAt;
    private int attempts;
    private GUIContent panel;

    partial void ConfigureViews()
    {
        worldView = new WorldView(Config);
        preset = Config.Bind("Graphics", "Profile", Profile.Balanced,
            "Performance runs client optimizations with no extra effects. Balanced adapts detail. Ultra keeps full detail. Custom uses individual settings.");
        adaptiveExtras = Config.Bind("Graphics", "Adaptive map effects", true,
            "Under sustained load, Balanced uses smaller map effects. Performance always leaves additional effects off.");
        metrics = Config.Bind("Graphics", "Monitor", false,
            "Show FPS, frame times, likely limits when measured, rendering adjustments and extra map effects.");
        shortcuts = Config.Bind("Graphics", "Shortcuts", true,
            "Enable the controls under Hotkeys for graphics comparison, the monitor and local reports.");
        var keys = new ClientControls.ClientHotkeys(Config);
        keys.Bind("Compare graphics", KeyCode.F8, "Switch between standard graphics and your profile.",
            key => compareKey = key);
        keys.Bind("Toggle monitor", KeyCode.F9, "Show or hide FPS and active effects.",
            key => monitorKey = key);
        keys.Bind("Save performance report", KeyCode.F10, "Write a local text report under BepInEx/config/ComputeShaders-Reports. Nothing is sent.",
            key => reportKey = key);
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
        PublishViews();
    }

    private void PublishViews()
    {
        link = new Link(Level, Poll, Leave);
        AppDomain.CurrentDomain.SetData(SlotKey, link);
    }

    partial void StopViews()
    {
        if (link != null && ReferenceEquals(AppDomain.CurrentDomain.GetData(SlotKey), link))
            AppDomain.CurrentDomain.SetData(SlotKey,null);
        link = null;
        worldView?.Reset();
        ResetConnection();
        Leave();
    }

    private void ResetConnection()
    {
        waitingWorld = connection = null;
        summary = "";
        attempts = 0;
        retryAt = 0;
    }

    // Only inspect assemblies already in memory, once after all retries.
    // A server can supply world data even if the local map DLL is missing.
    private static string MissingMap(string world)
    {
        try
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.IsDynamic || assembly.GetName().Name != "MillersTide") continue;
                var plugin = assembly.GetType("MillersTide.TidePlugin");
                if (plugin == null) continue;
                var version = plugin.GetField("Version")?.GetRawConstantValue() as string;
                if (plugin.GetField("WorldId")?.GetRawConstantValue() as string != world)
                    return $"Wrong map loaded for {world}. Check the client pack in LaunchPad.";
                if (assembly.GetType("MillersTide.TideGpu") == null)
                    return $"Map {version} lacks graphics support. Update the client map in LaunchPad.";
                return $"Map {version} isn't requesting effects. Check Player.log and toggle Lighting → Enabled off and on to retry.";
            }
            return $"No local map plugin found for {world}. Check the client pack in LaunchPad.";
        }
        catch (Exception e)
        {
            Debug.LogWarning("Compute Shaders could not identify the client map. " + e.Message);
            return $"No graphics requests from {world}. Check the client pack in LaunchPad.";
        }
    }

    // Older maps quarantine the exact tuple on any callback exception. A
    // fresh registration also repairs a lost slot without restarting Unity.
    // Retry only on a supported client, with a hard cap for persistent faults.
    private void CheckConnection(float now)
    {
        if (link == null) return;
        if (inMap)
        {
            if (attempts != 0 && now - connectedAt >= 30f) attempts = 0;
            return;
        }
        var state = GameManager.GameState;
        string world = state is GameState.Running or GameState.Paused ? WorldManager.CurrentWorldId : null;
        if (world is not ("MillerTide" or "MillerTideSphereAtlas"))
        {
            if (waitingWorld != null) ResetConnection();
            return;
        }
        if (world != waitingWorld)
        {
            ResetConnection();
            waitingWorld = world;
        }
        if (retryAt == 0)
        {
            retryAt = now + 2f; // Allow a normal join and the map's 0.5 s poll.
            connection = "Connecting to " + world;
            summary = "";
            return;
        }
        if (now < retryAt) return;
        object owner = AppDomain.CurrentDomain.GetData(SlotKey);
        if (owner != null && !ReferenceEquals(owner, link))
        {
            retryAt = now + 2f;
            const string conflict = "Another graphics provider is registered. Check for duplicate add-ons.";
            if (connection == conflict) return;
            connection = conflict;
        }
        else if (attempts < 3)
        {
            PublishViews();
            attempts++;
            retryAt = now + (1 << attempts);
            connection = $"{world} hasn't requested effects. Reconnecting ({attempts}/3).";
        }
        else
        {
            retryAt = float.PositiveInfinity;
            connection = MissingMap(world);
        }
        summary = "";
        Logger.LogInfo("Compute Shaders • " + connection);
    }

    private void Leave()
    {
        var old = runtime;
        runtime = null;
        inMap = false;
        retryAt = 0;
        connection = null;
        summary = "";
        notice = "";
        nextNotice = 0f;
        lastSample = Time.unscaledTime;
        frames = 0;
        old?.Dispose();
    }

    private int Level(int effect)
    {
        if (link == null || preset.Value == Profile.Performance || effect <= 0 || effect >= Names.Length) return 0;
        if (!inMap)
        {
            inMap = true;
            connectedAt = Time.unscaledTime;
            summary = "";
            connection = null;
            Logger.LogInfo("Compute Shaders connected to the local map renderer.");
        }
        var selected = preset.Value;
        if (selected == Profile.Balanced && adaptiveExtras.Value && worldView.Loaded) return 1;
        return selected == Profile.Custom ? (int)settings[effect].Value : (int)selected;
    }

    private object Poll(int effect, int pass, int width, int height, float hz, int flags, Vector4[] args)
    {
        int quality = Level(effect);
        if (quality == 0) return null;
        runtime ??= new EffectRuntime();
        return runtime.Request(effect,quality,pass,width,height,hz,flags,args);
    }

    private string Activity(float now, float elapsed)
    {
        if (generalOnly)
        {
            string local = worldView.Status;
            return local == null ? status : $"{worldView.State} — {preset.Value}\n{local}\n{status}";
        }
        if (link == null) return status;
        string world = worldView.Status;
        int count = 0;
        string detail = null;
        if (runtime != null)
        {
            detail = runtime.Summary(now, elapsed, Names, out count, out bool fallback);
            if (fallback && world == null) return detail;
            if (!fallback && count > 0 && worldView.Loaded && adaptiveExtras.Value && preset.Value == Profile.Balanced)
                detail += "\nMap effects • Reduced detail";
            if (fallback) detail = "Map extras • " + detail;
            else if (count == 0 && world != null) detail = null;
        }
        else if (!inMap && renderer?.Showing == true)
        {
            count = 1;
            detail = Names[11];
        }
        else if (connection != null) detail = "Map extras • " + connection;
        else if (!inMap && status != ComputeRenderer.Standby) detail = status;
        if (world != null && count == 0)
        {
            string extra = detail == null ? "" : "\n" + detail;
            return $"{worldView.State} — {preset.Value}\n{world}{extra}";
        }
        if (!inMap && count == 0) return detail ?? ComputeRenderer.Standby;
        string state = count > 0 ? "Active" : "Ready";
        string footer = world == null ? "" : "\n" + world;
        return $"{state} — {preset.Value} • {count} {(count == 1 ? "effect" : "effects")}\n{detail ?? "Waiting for a visible map effect"}{footer}";
    }

    partial void DrawViews(ref string display)
    {
        float now = Time.unscaledTime;
        inspectUntil = now + 1f;
        if (summary.Length == 0) summary = Activity(now, 0f);
        display = summary;
    }

    private void UpdateMeasurements(float now)
    {
        var state = GameManager.GameState;
        bool inWorld = state is GameState.Running or GameState.Paused;
        if (recording && (!inWorld || reportWorld != WorldManager.CurrentWorldId))
        {
            measurements.Reset();
            worldView.EndSession();
            reportWorld = null;
            recording = false;
        }
        if (!inWorld || !enabledSetting.Value) return;
        reportWorld = WorldManager.CurrentWorldId;
        recording = true;
        float dt = worldView.BeginFrame(out var camera);
        if (!camera) return;
        if (dt > 0 && (Cursor.visible || ConsoleWindow.IsOpen || InputWindowBase.IsInputWindow ||
            Stationpedia.IsOpenAndLocked || KeyManager.InputState != KeyInputState.Game)) dt = 0;
        worldView.ObserveLimit(dt);
        bool testing = worldView.Testing;
        if (link != null || generalOnly)
            worldView.Tick(camera, (int)preset.Value, !generalOnly, adaptiveExtras.Value, dt);
        if (preview || link != null || generalOnly)
        {
            // A frame's time describes the previous view. Exclude both edges
            // of each trial and start a fresh sample with the resulting settings.
            bool exclude = !preview && (testing || worldView.Testing);
            measurements.Tick(exclude ? 0f : dt, now, (int)preset.Value, worldView.EffectiveTarget, preview);
            if (exclude && !testing) measurements.RestartActive();
        }
    }

    private void SaveReport()
    {
        nextNotice = Time.unscaledTime + 6f;
        if (!recording || !enabledSetting.Value)
        {
            notice = "Join a world with Compute Shaders enabled to save a report.";
            return;
        }
        try
        {
            // Do not include map names, raw logs, paths, or connection messages.
            string context = $"Profile = {preset.Value}\nStandard comparison = {preview}\n" +
                $"Adaptive map effects = {adaptiveExtras.Value}\nMap effects connected = {inMap}\n" +
                worldView.Report;
            string path = measurements.Save(context);
            notice = "Report saved in BepInEx/config/ComputeShaders-Reports\n" + System.IO.Path.GetFileName(path);
            Logger.LogInfo("Local performance report saved at " + path);
        }
        catch (Exception ex)
        {
            notice = "Report could not be saved. Check the client log.";
            Debug.LogWarning("Compute Shaders report failed. " + ex.Message);
        }
    }

    private void Update()
    {
        if (!active || metrics == null) return;
        float now = Time.unscaledTime;
        // Letters are valid shortcuts too. Leave them to chat, search, the console
        // and the settings panel whenever the player is editing text or controls.
        if (preview && (!shortcuts.Value || !enabledSetting.Value))
        {
            preview = false;
            if (enabledSetting.Value) ApplySetting();
        }
        bool export = false;
        if (shortcuts.Value && (Input.GetKeyDown(compareKey) || Input.GetKeyDown(monitorKey) || Input.GetKeyDown(reportKey)) &&
            Application.isFocused && !Cursor.visible && !ConsoleWindow.IsOpen && !InputWindowBase.IsInputWindow &&
            !Stationpedia.IsOpenAndLocked && KeyManager.InputState == KeyInputState.Game)
        {
            if (Input.GetKeyDown(compareKey) && enabledSetting.Value)
            {
                preview = !preview;
                ApplySetting();
                notice = preview ? "Standard map graphics" : link == null ? status : "Compute Shaders • " + preset.Value;
                nextNotice = now + 2f;
                lastSample = now;
                frames = 0;
            }
            else if (Input.GetKeyDown(monitorKey)) metrics.Value = !metrics.Value;
            else if (Input.GetKeyDown(reportKey)) export = true;
        }
        CheckConnection(now);
        // Never use Level() for general graphics. It marks a successful
        // map callback and would mask a broken connection on a joining client.
        UpdateMeasurements(now);
        if (export) SaveReport();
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
        summary = $"Compute Shaders • {frames / elapsed:F0} FPS\n" + Activity(now, elapsed);
        if (recording && enabledSetting.Value && metrics.Value)
        {
            string comparison = worldView.Testing ? "FPS comparison paused during automatic testing" : measurements.Summary;
            summary += "\n" + comparison + "\n" + reportKey + " • Save local report";
        }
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
