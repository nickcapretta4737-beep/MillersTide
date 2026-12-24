using System;
using BepInEx.Configuration;
using UnityEngine;
using Trial = ComputeShaders.OptimizerTrials;

namespace ComputeShaders;

// No authority over simulation. Run only on the client with a normal gameplay
// camera. Each part can stand down independently if the game changes.
internal sealed class AdaptiveDetail
{
    private readonly FrameDiagnosis timing = new();
    private readonly StructureDetail structures = new();
    private readonly MachineDetail machines = new();
    private readonly BatchDetail batches = new();
    private readonly SunDetail sun = new();
    private readonly VisibilityGrid visibility = new();
    private readonly ConfigEntry<bool> parts, motion, repeated, sunlight, occlusion;
    private readonly ConfigEntry<bool> benchmark;
    private readonly Trial[] history = new Trial[5];
    private Trial trial;
    private int lastProfile, previousSettings;
    private Vector3 origin, forward, up;
    private float fov;
    private int width, height;
    private bool anchored;
    private int failures;
    private float holdUntil, graphicsUntil, cpuUntil;
    private int lastGoal;
    private bool loaded;
    private readonly Func<Vector3, bool> covered;

    internal AdaptiveDetail(ConfigFile config)
    {
        parts = config.Bind("All maps", "Small part shadows", true,
            "Shorten distant shadow range on small completed parts when FPS stays low.");
        motion = config.Bind("All maps", "Machine animations", true,
            "Combine visual updates on distant hidden machinery. Production, logic and sounds stay at full speed.");
        repeated = config.Bind("All maps", "Repeated structures", true,
            "Reuse identical rendering data for repeated structures under load.");
        sunlight = config.Bind("All maps", "Adaptive sun shadows", true,
            "Reduce shadow resolution and cascades when paired CPU and GPU timings indicate GPU pressure.");
        occlusion = config.Bind("All maps", "GPU visibility", true,
            "Balanced and Custom can check for hidden machinery with the GPU at large bases.");
        benchmark = config.Bind("All maps", "Automatic benchmarking", true,
            "While standing still under load, briefly compare individual adjustments on and off. Shadow detail may change. Results stay local to this profile and world session.");
        covered = visibility.Hidden;
    }

    internal bool Active => machines.Active || structures.Active || sun.Active || batches.Active;
    internal bool Testing => trial?.Testing == true;
    internal bool Loaded => loaded;
    internal string Report
    {
        get
        {
            string result = $"Automatic benchmarking = {benchmark.Value}\nMachine animations = {motion.Value}\n" +
                $"Repeated structures = {repeated.Value}\nSmall part shadows = {parts.Value}\n" +
                $"Adaptive sun shadows = {sunlight.Value}\nGPU visibility setting = {occlusion.Value}";
            for (int i = 1; i < history.Length; ++i)
                if (history[i] != null)
                    result += "\n\n" + (i == 1 ? "Performance" : i == 2 ? "Balanced" : "Custom") + " tests\n" + history[i].Report;
            return result;
        }
    }
    internal string Status
    {
        get
        {
            string result = timing.Status;
            if (batches.Active) result += "\n" + batches.Status;
            if (machines.Active) result += "\n" + machines.Status;
            if (visibility.Active) result += "\n" + visibility.Status;
            if (structures.Active) result += "\n" + structures.Status;
            if (sun.Active) result += "\n" + sun.Status;
            if (trial != null && benchmark.Value) result += "\n" + trial.Status;
            if (failures != 0) result += "\nSome adjustments unavailable • see client log";
            return result;
        }
    }

    // Compare the whole window against the same starting pose so a slow pan
    // cannot accumulate across frames. The caller filters menus and pauses.
    private bool Steady(Camera camera)
    {
        var pose = camera.transform;
        Vector3 eye = pose.position, direction = pose.forward, vertical = pose.up;
        if (anchored && (origin - eye).sqrMagnitude < .09f &&
            Vector3.Dot(direction, forward) > .99965f && Vector3.Dot(vertical, up) > .99965f &&
            Math.Abs(camera.fieldOfView - fov) < .25f && width == Screen.width && height == Screen.height) return true;
        anchored = true;
        origin = eye;
        forward = direction;
        up = vertical;
        fov = camera.fieldOfView;
        width = Screen.width;
        height = Screen.height;
        return false;
    }

    internal void Tick(Camera camera, int profile, int goal, float dt, bool allowGpu, WorldBudget budget, int appearance)
    {
        if ((failures & 1) == 0)
        {
            try { timing.Tick(dt, goal); }
            catch (Exception e) { Disable(1, "Frame timing", e); timing.Reset(); }
        }
        // Hold the cheaper view across brief recoveries and do not oscillate
        // between tiers as individual CPU/GPU measurements change.
        bool enabled = profile != 3 && goal >= 30 && !camera.targetTexture;
        float now = Time.unscaledTime;
        if (profile != lastProfile || goal != lastGoal || !enabled)
        {
            if (profile != lastProfile || goal != lastGoal)
            {
                trial?.Tick(0, 0, 0, 0, false);
                trial = null;
                anchored = false;
                lastProfile = profile;
            }
            holdUntil = graphicsUntil = cpuUntil = 0;
            loaded = false;
            lastGoal = goal;
        }
        if (enabled && dt > 0f && timing.UnderLoad && !Testing)
        {
            holdUntil = now + 4f;
            if (timing.CpuBound) { cpuUntil = now + 4f; graphicsUntil = 0; }
            if (timing.GpuBound) { graphicsUntil = now + 4f; cpuUntil = 0; }
        }
        loaded = enabled && (Testing || (dt > 0f ? now < holdUntil : loaded));
        int level = !loaded ? 0 : profile == 1 ? 2 : 1;
        if (Testing)
        {
            // Don't let the trial itself change the selected detail tier.
            holdUntil = now + 1;
            if (cpuUntil > 0) cpuUntil = now + 1;
            if (graphicsUntil > 0) graphicsUntil = now + 1;
        }
        else
        {
            if (now >= cpuUntil) cpuUntil = 0;
            if (now >= graphicsUntil) graphicsUntil = 0;
        }
        int settings = (motion.Value ? Trial.Machines : 0) | (repeated.Value ? Trial.Batches : 0) |
            (parts.Value ? Trial.Parts : 0) | (sunlight.Value ? Trial.Sun : 0) | (occlusion.Value ? Trial.Visibility : 0);
        int eligible = level == 0 ? 0 : settings;
        if (cpuUntil > 0) eligible &= ~(Trial.Parts | Trial.Sun);
        if (graphicsUntil == 0) eligible &= ~Trial.Sun;
        if (graphicsUntil > 0 || !allowGpu || (eligible & Trial.Machines) == 0) eligible &= ~Trial.Visibility;
        if (loaded && budget.UnderLoad) eligible |= Trial.Lamps;
        int mask = eligible;
        if (benchmark.Value && (failures & 64) == 0 && profile != 3)
        {
            try
            {
                if (previousSettings != settings)
                {
                    EndSession();
                    previousSettings = settings;
                }
                trial ??= history[profile] ??= new Trial();
                int evidence = 0;
                if (dt > 0 && mask != 0 && trial.WantsSample(mask))
                {
                    if (machines.Active) evidence |= Trial.Machines;
                    if (batches.Active) evidence |= Trial.Batches;
                    if (structures.Active) evidence |= Trial.Parts;
                    if (sun.Active) evidence |= Trial.Sun;
                    if (visibility.Active) evidence |= Trial.Visibility;
                    if (budget.Reduced) evidence |= Trial.Lamps;
                }
                if (Testing || trial.WantsSample(mask & evidence))
                {
                    int context = goal | (appearance << 8) | (budget.Stage << 16);
                    trial.Tick(dt, mask, evidence, context, dt > 0 && mask != 0 && !budget.Ramping && Steady(camera), goal);
                }
                else anchored = false;
                mask &= ~trial.Suppressed;
            }
            catch (Exception e) { Disable(64, "Automatic benchmarking", e); EndSession(); }
        }
        else if (trial != null) EndSession();
        try { budget.Suspend(trial != null && (trial.Suppressed & Trial.Lamps) != 0); }
        catch (Exception e) { Disable(64, "Lamp comparison", e); budget.Reset(); EndSession(); }
        if ((failures & 2) == 0)
        {
            try { sun.Tick(camera, (mask & Trial.Sun) != 0 ? level : 0); }
            catch (Exception e) { Disable(2, "Sun shadows", e); sun.Reset(); }
        }
        if ((failures & 4) == 0)
        {
            try { structures.Tick(camera, (mask & Trial.Parts) != 0 ? level : 0); }
            catch (Exception e) { Disable(4, "Structure shadows", e); structures.Reset(); }
        }
        if ((failures & 8) == 0)
        {
            try { batches.Tick(camera, (mask & Trial.Batches) != 0 ? level : 0); }
            catch (Exception e) { Disable(8, "Repeated parts", e); batches.Reset(); }
        }
        if ((failures & 16) == 0)
        {
            try { machines.Tick(camera, (mask & Trial.Machines) != 0 ? level : 0); }
            catch (Exception e) { Disable(16, "Machine animation", e); machines.Reset(); }
        }
        if ((failures & 32) == 0)
        {
            try
            {
                bool sample = (mask & Trial.Visibility) != 0 && dt > 0f && (failures & 16) == 0;
                MachineDetail.HiddenDetail = sample ? covered : null;
                visibility.Tick(camera, sample);
            }
            catch (Exception e)
            {
                Disable(32, "GPU visibility", e);
                MachineDetail.HiddenDetail = null;
                visibility.Reset();
            }
        }
    }

    private void Disable(int bit, string name, Exception e)
    {
        failures |= bit;
        Debug.LogWarning("Compute Shaders • " + name + " unavailable. " + e.Message);
    }

    internal void Reset()
    {
        trial?.Tick(0, 0, 0, 0, false);
        trial = null;
        anchored = false;
        if (MachineDetail.HiddenDetail == covered) MachineDetail.HiddenDetail = null;
        visibility.Reset();
        machines.Reset();
        structures.Reset();
        sun.Reset();
        batches.Reset();
        timing.Reset();
        holdUntil = graphicsUntil = cpuUntil = 0f;
        lastGoal = 0;
        loaded = false;
        failures = 0;
    }

    internal void EndSession()
    {
        trial = null;
        anchored = false;
        Array.Clear(history, 0, history.Length);
    }

    internal static void Unpatch()
    {
        MachineDetail.Unpatch();
        StructureDetail.Unpatch();
        BatchDetail.Unpatch();
    }
}
