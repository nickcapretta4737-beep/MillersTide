using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Assets.Scripts;
using Assets.Scripts.UI;
using UnityEngine;
using Util.Commands;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace MillersTide;

// Pair a completed frame's real duration with the work submitted since the
// previous LateUpdate. Unity's optional GPU timings may arrive a few frames
// late, so report only their aggregate. Never estimate GPU time by subtraction.
internal sealed class TidePerformance : CommandBase
{
    internal enum Part { World, Host, Effects, Ocean, Water, Sky, Liquids }
    private static readonly string[] Names =
        { "world", "host", "effects", "ocean/wave", "glass/weather", "sky", "liquids" };
    private const string Key = "tideperf";
    private const float Seconds = 10f;
    private static TidePerformance capture;
    private readonly long[] ticks = new long[Names.Length];
    private readonly float[] frames = new float[4096];
    private readonly FrameTiming[] timing = new FrameTiming[1];
    private bool registered, attempted, queued, automatic = true, gpu;
    private int count, gc, gpuFrames;
    private double elapsed, gpuMs;
    private ulong gpuStamp;
    private float warmup;
    private string report;

    public override string HelpText => "Measure 10 seconds of local frame times and Miller's Tide work.";
    public override string[] Arguments => Array.Empty<string>();
    public override bool IsLaunchCmd => false;
    public override CommandScope Scope => CommandScope.InGame;

    public override string Execute(string[] args)
    {
        if (!TidePlugin.IsWorldSession() || !EnforceScope(Key)) return null;
        if (queued || capture != null) return "A frame sample is already running.";
        queued = true;
        return (report == null ? "" : report + "\n") +
            "Sampling the next 10 seconds of gameplay. Close the console and play normally.";
    }

    internal static long Stamp() => capture == null ? 0L : Stopwatch.GetTimestamp();

    internal static long Mark(Part part, long start)
    {
        if (start == 0 || capture == null) return 0;
        long now = Stopwatch.GetTimestamp();
        capture.ticks[(int)part] += now - start;
        return now;
    }

    internal void Tick(bool running)
    {
        if (!running)
        {
            if (capture == this) { capture = null; queued = true; }
            return;
        }
        if (!attempted)
        {
            attempted = true;
            if (!CommandLine.CommandsMap.ContainsKey(Key))
            {
                CommandLine.AddCommand(Key, this);
                registered = true;
            }
        }
        if (capture == null && !queued && !automatic) return;
        float delta = Time.unscaledDeltaTime;
        if (!(delta > 0f && float.IsFinite(delta))) return;
        if (capture == this)
        {
            frames[count++] = delta * 1000f;
            elapsed += delta;
            if (elapsed >= Seconds || count == frames.Length)
            {
                capture = null;
                report = Finish();
                Debug.Log(report);
                return;
            }
        }
        else
        {
            // Capture once after loading settles. Further runs are opt-in.
            warmup += Math.Min(.1f, delta);
            if (!queued && warmup < 20f) return;
            queued = automatic = false;
            count = gpuFrames = 0;
            elapsed = gpuMs = 0;
            gpuStamp = 0;
            Array.Clear(ticks, 0, ticks.Length);
            gc = GC.CollectionCount(0);
            gpu = FrameTimingManager.IsFeatureEnabled();
            capture = this;
        }
        if (gpu)
        {
            if (count > 0 && FrameTimingManager.GetLatestTimings(1, timing) != 0 &&
                timing[0].frameStartTimestamp > gpuStamp && timing[0].gpuFrameTime > 0)
            {
                gpuStamp = timing[0].frameStartTimestamp;
                gpuMs += timing[0].gpuFrameTime;
                gpuFrames++;
            }
            FrameTimingManager.CaptureFrameTimings();
        }
    }

    private string Finish()
    {
        int collections = GC.CollectionCount(0) - gc;
        Array.Sort(frames, 0, count);
        int within = 0;
        while (within < count && frames[within] <= 1000f / 90f) within++;
        var result = new StringBuilder(384);
        var inv = CultureInfo.InvariantCulture;
        result.AppendFormat(inv, "[Miller's Tide {0}] {1:F0} FPS over {2} frames, mean {3:F2} ms, p95 {4:F2} ms, p99 {5:F2} ms, {6:F1}% within 90 FPS budget, GC {7}, ",
            TidePlugin.Version, count / elapsed, count, elapsed * 1000 / count,
            frames[(int)Math.Ceiling(.95 * count) - 1], frames[(int)Math.Ceiling(.99 * count) - 1],
            100d * within / count, collections);
        if (gpuFrames > 0) result.AppendFormat(inv, "GPU {0:F2} ms", gpuMs / gpuFrames);
        else result.Append("GPU timing unavailable");
        result.Append(". Sampled mod CPU ms/frame");
        for (int i = 0; i < ticks.Length; i++)
            result.AppendFormat(inv, " {0} {1:F2}", Names[i], ticks[i] * 1000d / Stopwatch.Frequency / count);
        return result.ToString();
    }

    internal void Leave()
    {
        if (capture == this) capture = null;
        if (registered && CommandLine.CommandsMap is IDictionary<string, CommandBase> map &&
            map.TryGetValue(Key, out var current) && ReferenceEquals(current, this)) map.Remove(Key);
        registered = attempted = queued = false;
        automatic = true;
        warmup = 0;
        report = null;
    }
}
