using System;
using Unity.Profiling;
using UnityEngine;

namespace ComputeShaders;

// Use unscaled frame durations for pacing. Only the player's own frame
// timers can identify a likely limit. Mod dispatch costs are unrelated.
internal sealed class FrameDiagnosis
{
    private enum Source { None, FrameTiming, Counters }
    private Source source;
    private readonly FrameTiming[] latest = new FrameTiming[1];
    private ProfilerRecorder mainCounter, gpuCounter;
    private ulong lastStamp;
    private float untilPoll, stale;
    private int pairs, mainHeavy, gpuHeavy;
    private double mainSum, gpuSum, mainMs, gpuMs;

    private readonly float[] history = new float[240], sorted = new float[240];
    private int cursor, count, target, frames, late, low, recovered;
    private double elapsed;
    internal bool UnderLoad { get; private set; }
    internal bool TimingAvailable { get; private set; }
    internal bool CpuBound { get; private set; }
    internal bool GpuBound { get; private set; }

    // Sort only when the HUD asks. Nearest-rank p99 is the duration at
    // the slowest 1% boundary, not an average of those frames.
    internal string Status
    {
        get
        {
            if (count == 0) return "Frame timing paused";
            Array.Copy(history, sorted, count);
            Array.Sort(sorted, 0, count);
            string pace = count >= 100 ? $"p99 {sorted[count - count / 100 - 1]:F1} ms" : $"Sampling {count}/100";
            string times = TimingAvailable ? $"CPU main {mainMs:F1} ms • GPU {gpuMs:F1} ms" :
                source == Source.None ? "CPU/GPU timing unavailable" : "Waiting for CPU/GPU timing";
            string load = CpuBound ? "CPU likely" : GpuBound ? "GPU likely" : UnderLoad ? "Under load" : "";
            return $"{pace} • Worst {sorted[count - 1]:F1} ms ({count} frames)\n{times}" +
                (load.Length == 0 ? "" : " • " + load);
        }
    }

    // The caller supplies the effective goal after VSync and any frame cap.
    // Pass zero time during pause or focus loss to drop stale measurements.
    internal void Tick(float dt, int goal)
    {
        if (!(dt > 0f && dt < 10f) || goal <= 0)
        {
            if (target != 0) Reset();
            return;
        }
        if (target != goal)
        {
            Reset();
            target = goal;
            try
            {
                if (FrameTimingManager.IsFeatureEnabled()) source = Source.FrameTiming;
            }
            catch (Exception) { }
            if (source == Source.None) StartCounters();
        }

        history[cursor] = dt * 1000f;
        cursor = (cursor + 1) % history.Length;
        if (count < history.Length) ++count;
        if (source != Source.None) Sample(dt);

        // Keep the real hitch in the HUD, but don't retune a whole scene
        // after one slow asset load. Require many late frames in two windows.
        elapsed += Math.Min(dt, .25f);
        ++frames;
        if (dt * goal > 1.05f) ++late;
        if (elapsed < 1d) return;
        double fps = frames / elapsed;
        bool slow = fps < target * .9 && late > frames / 10;
        low = slow ? Math.Min(low + 1, 2) : 0;
        recovered = fps >= target * .97 ? Math.Min(recovered + 1, 4) : 0;
        if (low == 2) UnderLoad = true;
        if (recovered == 4) UnderLoad = false;

        TimingAvailable = pairs >= 3;
        CpuBound = GpuBound = false;
        if (TimingAvailable)
        {
            mainMs = mainSum / pairs;
            gpuMs = gpuSum / pairs;
            // A single bad frame can skew the mean. Require two thirds of
            // the samples to agree and enough work to explain the slowdown.
            double floor = Math.Max(900d / target, 700d / fps);
            if (UnderLoad && slow)
            {
                CpuBound = mainMs >= floor && mainHeavy * 3 >= pairs * 2;
                GpuBound = gpuMs >= floor && gpuHeavy * 3 >= pairs * 2;
            }
        }
        elapsed = 0;
        frames = late = 0;
        ClearPairs();
    }

    private void Sample(float dt)
    {
        stale += dt;
        if (stale > .75f) Invalidate();
        untilPoll -= dt;
        if (untilPoll > 0) return;
        untilPoll = .1f;
        try
        {
            if (source == Source.FrameTiming)
            {
                FrameTimingManager.CaptureFrameTimings();
                if (FrameTimingManager.GetLatestTimings(1, latest) != 0)
                {
                    var timing = latest[0];
                    ulong stamp = timing.frameStartTimestamp;
                    // The first result may still belong to the previous map.
                    if (lastStamp != 0 && stamp > lastStamp)
                        Add(timing.cpuMainThreadFrameTime, timing.gpuFrameTime, timing.cpuMainThreadPresentWaitTime);
                    if (stamp > lastStamp) lastStamp = stamp;
                }
            }
            else
            {
                // Require new samples on both counters since the last poll.
                if (mainCounter.Count > 0 && gpuCounter.Count > 0)
                    Add(mainCounter.LastValue / 1e6, gpuCounter.LastValue / 1e6, 0);
                mainCounter.Reset();
                gpuCounter.Reset();
            }
            if (stale < 2f) return;
        }
        catch (Exception) { }
        Invalidate();
        if (source == Source.FrameTiming) StartCounters();
        else StopCounters();
    }

    private void Add(double main, double gpu, double wait)
    {
        if (!(main > 0 && main < 500 && gpu > 0 && gpu < 500 && wait >= 0 && wait < 500)) return;
        stale = 0;
        mainSum += main;
        gpuSum += gpu;
        // A long main-thread present wait isn't evidence of CPU pressure.
        // Keep the raw times for the HUD and use waiting only for inference.
        if (main >= 900d / target && main > gpu * 1.25 && wait < main * .15) ++mainHeavy;
        if (gpu >= 900d / target && gpu > (main - wait) * 1.25) ++gpuHeavy;
        ++pairs;
    }

    private void StartCounters()
    {
        // Release players may omit these counters even when the API exists.
        source = Source.Counters;
        stale = 0f;
        try
        {
            const ProfilerRecorderOptions options = ProfilerRecorderOptions.Default | ProfilerRecorderOptions.StartImmediately;
            mainCounter = new ProfilerRecorder("CPU Main Thread Frame Time", 1, options);
            gpuCounter = new ProfilerRecorder("GPU Frame Time", 1, options);
            if (mainCounter.Valid && gpuCounter.Valid && mainCounter.IsRunning && gpuCounter.IsRunning &&
                mainCounter.UnitType == ProfilerMarkerDataUnit.TimeNanoseconds &&
                gpuCounter.UnitType == ProfilerMarkerDataUnit.TimeNanoseconds) return;
        }
        catch (Exception) { }
        StopCounters();
    }

    private void StopCounters()
    {
        if (source == Source.Counters)
        {
            try { mainCounter.Dispose(); } catch (Exception) { }
            try { gpuCounter.Dispose(); } catch (Exception) { }
            mainCounter = gpuCounter = default;
        }
        source = Source.None;
    }

    private void ClearPairs()
    {
        mainSum = gpuSum = 0;
        pairs = mainHeavy = gpuHeavy = 0;
    }

    private void Invalidate()
    {
        TimingAvailable = CpuBound = GpuBound = false;
        ClearPairs();
    }

    internal void Reset()
    {
        StopCounters();
        Invalidate();
        UnderLoad = false;
        lastStamp = 0;
        stale = untilPoll = 0;
        elapsed = 0;
        target = count = cursor = frames = late = low = recovered = 0;
    }
}
