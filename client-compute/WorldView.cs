using System;
using System.Threading.Tasks;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering;

namespace ComputeShaders;

// This path only needs the local gameplay camera. It never polls a map's
// graphics bridge or uses the presence of a local server to detect play.
internal sealed class WorldView
{
    private enum Grade { Automatic, Natural, ShadowDetail, Vivid, Off }
    private readonly ConfigEntry<Grade> color;
    private readonly ConfigEntry<bool> adaptive;
    private readonly ConfigEntry<int> target;
    private readonly WorldBudget budget = new();
    private readonly AdaptiveDetail detail;
    private Camera camera;
    private string world;
    private string lastReading;
    private bool live, managing, budgetFailed, autoPaused;
    private int goal, requested, syncCount, syncLimit, gameLimit, cap;
    private int capFrames, fastFrames, fastWindows, exceeded;
    private double capTime, fastRate;
    private Grade selected;
    private string unavailable;
    private float started, nextCapCheck;
    private Task<byte[][]> tables;
    private WorldColorFilter filter;

    internal WorldView(ConfigFile config)
    {
        // Inspect the previous BepInEx header before the first Bind rewrites it.
        // A later explicit choice of 90 must survive the next launch.
        bool priorDefault = false;
        try
        {
            if (System.IO.File.Exists(config.ConfigFilePath))
            {
                using var file = System.IO.File.OpenText(config.ConfigFilePath);
                priorDefault = file.ReadLine() == "## Settings file was created by plugin Compute Shaders v0.3.0";
            }
        }
        catch (System.IO.IOException) { }
        catch (UnauthorizedAccessException) { }
        target = config.Bind("All maps", "Target FPS", 120, new ConfigDescription(
            "Adaptive detail responds to sustained drops below this target. This does not limit FPS.",
            new AcceptableValueRange<int>(30, 144)));
        if (priorDefault && target.Value == 90) target.Value = 120;
        detail = new AdaptiveDetail(config);
        adaptive = config.Bind("All maps", "Adaptive shadows", true,
            "Reduce the number of lamps casting shadows and the cost of active ambient occlusion when FPS stays low. Ultra keeps game settings.");
        color = config.Bind("All maps", "World color", Grade.Automatic,
            "Automatic skips color under load on Balanced and Custom. Performance always uses the original colors. Other profiles can choose a look or Off.");
    }

    internal string State => live && (detail.Active || budget.Reduced || (filter && filter.Visible)) ? "Active" :
        live ? "Monitoring" : "Ready";
    internal bool Loaded => live && detail.Loaded;
    internal bool Testing => live && detail.Testing;
    internal int EffectiveTarget => goal;
    internal string Report =>
        $"Configured target = {target.Value}\nEffective target = {goal}\n" +
        $"VSync estimate = {syncLimit} FPS\n" +
        (exceeded > 0 ? $"Sustained gameplay exceeded reported {exceeded} FPS limit\n" : "") +
        $"Adaptive shadows = {adaptive.Value}\n" +
        $"Configured color = {color.Value}\n{(live ? Status : lastReading)}\n{detail.Report}";

    internal void EndSession()
    {
        if (live) Reset();
        lastReading = null;
        goal = requested = exceeded = cap = 0;
        ClearSamples();
        detail.EndSession();
    }

    // Only called at monitor refresh rate. Don't count a background job or a
    // pending color upload as an effect that the player has actually seen.
    internal string Status
    {
        get
        {
            if (!live) return null;
            string lights = budgetFailed ? "Adaptive shadows unavailable" :
                managing ? budget.Status : "Native lamp shadows";
            string look = selected == Grade.Off ? (autoPaused
                ? "Automatic color paused" : "Color off") :
                unavailable != null ? "Color unavailable" :
                filter && filter.Visible ? "GPU color • " + (selected == Grade.ShadowDetail ? "Shadow detail" : selected.ToString()) :
                "Color pending";
            string reason = goal < requested ? (cap == syncLimit ? " (VSync)" : " (game limit)") : "";
            return $"{lights} • {goal} FPS target{reason}\n{look}\n{detail.Status}";
        }
    }

    // Determine the capped target even during the F8 baseline so both
    // measurements carry the same target and can be compared safely.
    internal float BeginFrame(out Camera next)
    {
        var state = GameManager.GameState;
        next = state is GameState.Running or GameState.Paused ? CameraController.CurrentCamera : null;
        if (!next || !next.isActiveAndEnabled || next.cameraType != CameraType.Game || next.orthographic)
        {
            if (live) Reset();
            ClearSamples();
            next = null;
            return 0;
        }
        if (Time.unscaledTime >= nextCapCheck || goal == 0)
        {
            int desired = Math.Max(30, Math.Min(144, target.Value));
            int sync = QualitySettings.vSyncCount;
            int vsync = sync > 0 ? (int)Math.Round(Screen.currentResolution.refreshRateRatio.value / sync) : 0;
            int game = Application.targetFrameRate;
            if (sync != syncCount || vsync != syncLimit || game != gameLimit || desired != requested)
            {
                if (sync != syncCount || vsync != syncLimit || game != gameLimit) exceeded = 0;
                syncCount = sync;
                syncLimit = vsync;
                gameLimit = game;
                requested = desired;
                ResolveTarget();
            }
            nextCapCheck = Time.unscaledTime + 1f;
        }
        return state == GameState.Running && !WorldManager.IsGamePaused && Application.isFocused && !next.targetTexture
            ? Time.unscaledDeltaTime : 0f;
    }

    private void ClearSamples()
    {
        capFrames = fastFrames = fastWindows = 0;
        capTime = 0;
    }

    private void ResolveTarget()
    {
        ClearSamples();
        // Unity normally gives VSync priority. A higher game limit can still
        // be real when a driver overrides VSync. Never reapply a disproved cap
        // just because the player entered a slower scene or toggled F8.
        cap = syncLimit > exceeded ? syncLimit : gameLimit > exceeded ? gameLimit : 0;
        goal = cap > 0 ? Math.Min(requested, cap) : requested;
        fastRate = cap + Math.Max(3d, cap * .06);
    }

    // Observe the same focused gameplay frames on both sides of an F8 test.
    // A short burst or rounding around a real 59.94 Hz limit is insufficient.
    internal void ObserveLimit(float dt)
    {
        if (goal >= requested) return;
        if (!(dt > 0f && dt < 1f)) { ClearSamples(); return; }
        capTime += dt;
        ++capFrames;
        if (dt * fastRate < 1d) ++fastFrames;
        if (capTime < 1d) return;
        fastWindows = fastFrames * 2 > capFrames && capFrames > capTime * fastRate ? fastWindows + 1 : 0;
        capTime = 0;
        capFrames = fastFrames = 0;
        if (fastWindows < 2) return;
        exceeded = cap;
        ResolveTarget();
    }

    internal void Tick(Camera next, int profile, bool allowGpu, bool adaptiveExtras, float dt)
    {
        if (!live || next != camera || world != WorldManager.CurrentWorldId)
        {
            if (live) Reset();
            camera = next;
            world = WorldManager.CurrentWorldId;
            live = true;
        }
        managing = adaptive.Value && profile != 3 && goal >= 30;
        if (!budgetFailed)
        {
            try
            {
                budget.Tick(camera, !managing ? 0 : profile == 1 ? 1 : 2, goal, detail.Testing ? 0 : dt);
            }
            catch (Exception ex)
            {
                budgetFailed = true;
                budget.Reset();
                Debug.LogWarning("Compute Shaders restored game shadows. " + ex.Message);
            }
        }
        detail.Tick(camera, profile, goal, dt, allowGpu, budget, (int)color.Value + (adaptiveExtras ? 16 : 0));
        var desired = allowGpu && profile != 1 ? color.Value : Grade.Off;
        autoPaused = desired == Grade.Automatic && (budget.UnderLoad || (profile != 3 && detail.Loaded));
        if (desired == Grade.Automatic) desired = autoPaused ? Grade.Off : Grade.Natural;
        if (selected != desired)
        {
            RemoveFilter();
            selected = desired;
            unavailable = null;
            started = Time.unscaledTime;
        }
        if (desired == Grade.Off || unavailable != null) return;
        try
        {
            if (filter)
            {
                if (filter.Failure != null) FailColor(filter.Failure);
                return;
            }
            if (camera.targetTexture) return;
            if (!SystemInfo.supports3DTextures || GraphicsSettings.currentRenderPipeline)
            {
                FailColor("The current renderer does not support the built-in color filter.");
                return;
            }
            tables ??= Task.Run(BuildTables);
            if (!tables.IsCompleted)
            {
                if (Time.unscaledTime - started > 8f) FailColor("Color table timeout.");
                return;
            }
            byte[][] colors = tables.GetAwaiter().GetResult();
            filter = camera.gameObject.AddComponent<WorldColorFilter>();
            filter.Setup(camera, colors[(int)desired - 1]);
        }
        catch (Exception ex) { FailColor(ex.Message); }
    }

    // One short GPU job per client. Only the three 16 KiB lookup tables
    // cross back to Unity. No frame reads or full-screen copies to the CPU.
    private static byte[][] BuildTables()
    {
        using var gpu = new ComputeDevice();
        gpu.Open(1);
        var data = new byte[3][];
        for (int i = 0; i < data.Length; ++i)
        {
            data[i] = new byte[16 * 16 * 16 * 4];
            gpu.Run(50, i + 1, 256, 16, Array.Empty<Vector4>(), data[i]);
        }
        return data;
    }

    private void FailColor(string reason)
    {
        unavailable = reason;
        RemoveFilter();
        Debug.LogWarning("Compute Shaders kept standard world color. " + reason);
    }

    private void RemoveFilter()
    {
        if (filter)
        {
            filter.enabled = false;
            UnityEngine.Object.Destroy(filter);
        }
        filter = null;
    }

    internal void Reset()
    {
        if (live) lastReading = "Last active view\n" + Status;
        RemoveFilter();
        budget.Reset();
        detail.Reset();
        live = managing = budgetFailed = false;
        nextCapCheck = 0;
        camera = null;
        world = unavailable = null;
        selected = Grade.Off;
        if (tables?.IsFaulted == true) tables = null;
    }
}
