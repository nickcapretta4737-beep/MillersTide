using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.UI;
using Unity.Profiling;
using UnityEngine;
using Util.Commands;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace MillersTide;

// Pair a completed frame's real duration with the work submitted since the
// previous LateUpdate. Unity's optional GPU timings may arrive a few frames
// late, so report only their aggregate. Never estimate GPU time by subtraction.
internal sealed class TidePerformance : CommandBase
{
    internal enum Part { World, Host, Sweep, Terrain, Effects, Ocean, Water, Sky, Liquids, Graphics, Wind, Turbines, Windows, Rooms, Travel }
    private static readonly string[] Names =
        { "world", "host", "wave impact", "terrain refill", "effects", "ocean/wave", "weather", "sky", "liquids",
          "graphics poll", "wind", "tidal turbines", "windows", "room clipping", "rocket services" };
    private const string Key = "tideperf";
    private const float Seconds = 10f;
    private static TidePerformance capture;
    private readonly long[] ticks = new long[Names.Length];
    private readonly long[] peak = new long[Names.Length];
    private RenderCounter draws, triangles;
    private readonly float[] frames = new float[4096];
    private readonly FrameTiming[] timing = new FrameTiming[1];
    private bool registered, attempted, queued, automatic = true, gpu;
    private int count, gc, gpuFrames, linkedFrames, outputFrames;
    private int networkWindFrames, surveyedRotors;
    private double elapsed, gpuMs;
    private ulong gpuStamp;
    private float warmup;
    private string report;
    private long sampledPass = long.MinValue;
    private bool afterWave;
    private bool dropSampled, duringDrop;
    private int windowFrames, slowWindows;
    private float windowTime, lastRate, referenceRate;
    private long serverStart, lastFrame, longestFrame, waterTicks, nextSlowReport;
    private uint firstTick;
    private bool sawWave;

    // Optional Unity counters cover the whole scene, including native base
    // geometry. Keep no recorder running outside a ten-second capture.
    private struct RenderCounter
    {
        private ProfilerRecorder recorder;
        private long sum;
        private int samples;
        private bool live;

        internal void Start(string name)
        {
            sum = samples = 0;
            try
            {
                recorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, name, 1);
                live = recorder.Valid;
            }
            catch (Exception) { Stop(); } // Some players expose no render counters.
        }

        internal void Read()
        {
            if (!live) return;
            try
            {
                if (recorder.Count == 0) return;
                sum += recorder.LastValue;
                samples++;
            }
            catch (Exception) { Stop(); }
        }

        internal void Stop()
        {
            if (!live) return;
            live = false;
            recorder.Dispose();
            recorder = default;
        }

        internal void Append(StringBuilder result, string name)
        {
            if (samples > 0 && sum > 0)
                result.AppendFormat(CultureInfo.InvariantCulture, ", {0:F0} {1}/frame", (double)sum / samples, name);
        }
    }

    private void StopCounters()
    {
        draws.Stop();
        triangles.Stop();
    }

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

    internal static void RecordWind(bool remote, int surveyed)
    {
        var sample = capture;
        if (sample == null) return;
        if (remote) ++sample.networkWindFrames;
        sample.surveyedRotors += surveyed;
    }

    // A player may recross the wake. Never restart a sample or take over a
    // manual request. Allow a few seconds for slow frames at the crossing.
    internal void ObserveWake(long pass, double secondsClear)
    {
        if (sampledPass == pass || !(secondsClear >= 0d && secondsClear <= 4d) ||
            queued || capture != null) return;
        sampledPass = pass;
        afterWave = queued = true;
    }

    internal static long Mark(Part part, long start)
    {
        if (start == 0 || capture == null) return 0;
        long now = Stopwatch.GetTimestamp();
        int index = (int)part;
        long span = now - start;
        capture.ticks[index] += span;
        if (span > capture.peak[index]) capture.peak[index] = span;
        return now;
    }

    // Ask the game's network monitor for existing counters only when a log
    // is eligible. Keep player identities out of logs and retained state.
    private struct ServerLinks
    {
        internal int Count, Lowest, Highest, BackedUp;
        internal ulong LargestQueue;
        internal float WorstLoss;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static ServerLinks SampleLinks()
    {
        var samples = new NetworkManager.NetClientSample[NetworkManager.MaxConnections];
        var result = new ServerLinks { Lowest = int.MaxValue, Highest = -1 };
        result.Count = NetworkManager.SampleConnections(samples);
        for (int i = 0; i < result.Count; ++i)
        {
            ref var link = ref samples[i];
            if (link.AvgPing >= 0)
            {
                result.Lowest = Math.Min(result.Lowest, link.AvgPing);
                result.Highest = Math.Max(result.Highest, link.AvgPing);
            }
            if (link.Loss > result.WorstLoss) result.WorstLoss = link.Loss;
            result.LargestQueue = Math.Max(result.LargestQueue, link.SendQueueBytes);
            // Stationeers' own SENDQ warning thresholds in network stats.
            if (link.SendQueueMsgs > 32 || link.SendQueueBytes >= 262144) ++result.BackedUp;
        }
        return result;
    }

    // Dedicated hosts have no active camera or render counters. Compare the actual
    // simulation cadence to the game's own target, separately from LateUpdate.
    // The only cross-thread measurement is the drained, atomic room-water sum.
    internal void TickServer(bool running, long now, uint tick, int targetMs, long mixTicks, bool wave)
    {
        if (!running || targetMs <= 0)
        {
            if (capture == this) capture = null;
            return;
        }
        if (capture == this && tick >= firstTick && now > lastFrame)
        {
            ++count;
            longestFrame = Math.Max(longestFrame, now - lastFrame);
            lastFrame = now;
            waterTicks += mixTicks;
            sawWave |= wave;
            if (now - serverStart < 30L * Stopwatch.Frequency) return;

            double ms = 1000d / Stopwatch.Frequency;
            double windowMs = (now - serverStart) * ms;
            uint completed = tick - firstTick;
            double expected = windowMs / targetMs;
            bool slow = completed < expected * .85 || longestFrame * ms > 250;
            ServerLinks links = default;
            if (now >= nextSlowReport)
            {
                try { links = SampleLinks(); }
                catch (Exception) { /* Transport statistics are optional on headless builds. */ }
            }
            if (now >= nextSlowReport && (nextSlowReport == 0 || slow || links.BackedUp > 0 || links.WorstLoss >= .02f))
            {
                long total = 0;
                int busiest = 0;
                for (int i = 0; i < ticks.Length; i++)
                {
                    total += ticks[i];
                    if (ticks[i] > ticks[busiest]) busiest = i;
                }
                var text = new StringBuilder(300);
                text.AppendFormat(CultureInfo.InvariantCulture,
                    "[Miller's Tide {0}] Server timing over {1:F1}s, {2} of ~{3:F0} expected simulation ticks ({4} ms target), longest frame gap {5:F1} ms, GC {6}, wave {7}. ",
                    TidePlugin.Version, windowMs / 1000, completed, expected, targetMs,
                    longestFrame * ms, GC.CollectionCount(0) - gc, sawWave ? "yes" : "no");
                text.AppendFormat(CultureInfo.InvariantCulture,
                    "Measured map work {0:F2} ms/frame, busiest {1} {2:F2} ms/frame (peak {3:F2} ms), room water {4:F1} ms total, {5} rotor surveys.",
                    total * ms / count, Names[busiest], ticks[busiest] * ms / count, peak[busiest] * ms,
                    waterTicks * ms, surveyedRotors);
                if (links.Count > 0)
                {
                    text.AppendFormat(CultureInfo.InvariantCulture,
                        " RocketNet snapshot, {0}/{1} links backed up, largest send queue {2} B, highest 1s loss {3:F1}%.",
                        links.BackedUp, links.Count, links.LargestQueue, links.WorstLoss * 100f);
                    if (links.Highest >= 0)
                        text.AppendFormat(CultureInfo.InvariantCulture, " Average ping range {0}-{1} ms.", links.Lowest, links.Highest);
                }
                else text.Append(" No RocketNet link sample.");
                Debug.Log(text.ToString());
                nextSlowReport = now + 120L * Stopwatch.Frequency;
            }
        }
        serverStart = lastFrame = now;
        longestFrame = waterTicks = 0;
        count = surveyedRotors = 0;
        sawWave = false;
        firstTick = tick;
        gc = GC.CollectionCount(0);
        Array.Clear(ticks, 0, ticks.Length);
        Array.Clear(peak, 0, peak.Length);
        capture = this;
    }

    // One diagnostic per visit, even on a server where only the client sees
    // the slowdown. Establish two fast seconds before looking for two slower
    // ones. The idle path does no scene searches or profiler reads.
    private bool CheckForDrop(float delta)
    {
        if (!(delta > 0 && delta < .25f))
        {
            windowTime = lastRate = referenceRate = 0;
            windowFrames = slowWindows = 0;
            return false;
        }
        windowTime += delta;
        ++windowFrames;
        if (windowTime < 1f) return false;
        float fps = windowFrames / windowTime;
        windowFrames = 0;
        windowTime = 0;
        referenceRate = Math.Max(referenceRate, Math.Min(lastRate, fps));
        lastRate = fps;
        slowWindows = fps < referenceRate * .8f ? slowWindows + 1 : 0;
        return slowWindows >= 2;
    }

    internal void Tick(bool running, bool linked = false, bool output = false)
    {
        if (!running)
        {
            CheckForDrop(0);
            if (duringDrop)
            {
                queued = duringDrop = dropSampled = false;
                StopCounters();
                capture = null;
            }
            if (capture == this) { StopCounters(); capture = null; queued = true; }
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
        if (capture == null && !queued && !automatic)
        {
            if (dropSampled || !CheckForDrop(Time.unscaledDeltaTime)) return;
            queued = duringDrop = dropSampled = true;
        }
        float delta = Time.unscaledDeltaTime;
        if (!(delta > 0f && float.IsFinite(delta))) return;
        if (capture == this)
        {
            draws.Read();
            triangles.Read();
            if (linked) ++linkedFrames;
            if (output) ++outputFrames;
            frames[count++] = delta * 1000f;
            elapsed += delta;
            if (elapsed >= Seconds || count == frames.Length)
            {
                capture = null;
                StopCounters();
                report = Finish();
                afterWave = duringDrop = false;
                CheckForDrop(0);
                Debug.Log(report);
                return;
            }
        }
        else
        {
            // Unless requested by the player or a passing wake, let loading settle.
            warmup += Math.Min(.1f, delta);
            if (!queued && warmup < 20f) return;
            queued = automatic = false;
            count = gpuFrames = linkedFrames = outputFrames = networkWindFrames = surveyedRotors = 0;
            elapsed = gpuMs = 0;
            gpuStamp = 0;
            Array.Clear(ticks, 0, ticks.Length);
            Array.Clear(peak, 0, peak.Length);
            draws.Start("Draw Calls Count");
            triangles.Start("Triangles Count");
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
        if (afterWave) result.AppendFormat(inv, " (after wave {0})", sampledPass);
        if (duringDrop) result.AppendFormat(inv, " (sustained drop from {0:F0} FPS)", referenceRate);
        draws.Append(result, "draw calls");
        triangles.Append(result, "triangles");
        result.AppendFormat(inv, ". Optional graphics linked {0}/{2} frames, output {1}/{2}", linkedFrames, outputFrames, count);
        result.AppendFormat(inv, ". Server wind {0}/{1} frames, local rotor surveys {2}", networkWindFrames, count, surveyedRotors);
        result.Append(". Sampled mod CPU ms/frame");
        for (int i = 0; i < ticks.Length; i++)
        {
            result.AppendFormat(inv, " {0} {1:F2}", Names[i], ticks[i] * 1000d / Stopwatch.Frequency / count);
            if (peak[i] >= Stopwatch.Frequency / 1000)
                result.AppendFormat(inv, " (peak {0:F2})", peak[i] * 1000d / Stopwatch.Frequency);
        }
        return result.ToString();
    }

    internal void Leave()
    {
        StopCounters();
        if (capture == this) capture = null;
        if (registered && CommandLine.CommandsMap is IDictionary<string, CommandBase> map &&
            map.TryGetValue(Key, out var current) && ReferenceEquals(current, this)) map.Remove(Key);
        registered = attempted = queued = afterWave = false;
        duringDrop = dropSampled = false;
        CheckForDrop(0);
        sampledPass = long.MinValue;
        nextSlowReport = 0;
        automatic = true;
        warmup = 0;
        report = null;
    }
}
