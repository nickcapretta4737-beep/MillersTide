using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace ComputeShaders;

// One recent, contiguous run per profile and comparison mode. The frame path
// only records durations. Compute percentiles only when saving a report.
internal sealed class PerformanceReport
{
    private const int Capacity = 4096;
    private const float Window = 15f, Lifetime = 120f, Warmup = 2f;
    private static readonly string[] Names = { "", "Performance", "Balanced", "Ultra", "Custom" };
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private sealed class Run
    {
        private readonly float[] seconds = new float[Capacity];
        private int head;
        internal int Count, Goal;
        internal double Duration;
        internal float Last;
        internal double Fps => Count / Duration;
        internal bool Enough => Count >= 60 && Duration >= 4.999999;
        internal bool Recent(float now) => Count != 0 && now - Last <= Lifetime;

        internal void Clear(int goal)
        {
            Goal = goal;
            head = Count = 0;
            Duration = Last = 0;
        }

        internal void Add(float dt, float now)
        {
            while (Count == Capacity || Count > 0 && Duration + dt - seconds[head] >= Window)
            {
                Duration -= seconds[head];
                head = (head + 1) % Capacity;
                --Count;
            }
            seconds[(head + Count++) % Capacity] = dt;
            Duration += dt;
            Last = now;
        }

        internal void Describe(StringBuilder text, float[] scratch)
        {
            text.AppendFormat(Invariant, "{0:F1} FPS • {1} frames / {2:F1} s", Fps, Count, Duration);
            if (scratch == null) return;
            int first = Math.Min(Count, Capacity - head);
            Array.Copy(seconds, head, scratch, 0, first);
            if (Count > first) Array.Copy(seconds, 0, scratch, first, Count - first);
            Array.Sort(scratch, 0, Count);
            double Percentile(int rank) => 1000d * scratch[(Count * rank + 99) / 100 - 1];
            text.AppendFormat(Invariant, " • p95 {0:F1} ms • p99 {1:F1} ms • target {2} FPS",
                Percentile(95), Percentile(99), Goal);
        }
    }

    private readonly Run[] runs = new Run[8];
    private readonly float[] scratch = new float[Capacity];
    private Run recording = new();
    private int active = -1;
    private float clock;
    private double warming;

    internal PerformanceReport()
    {
        for (int i = 0; i < runs.Length; ++i) runs[i] = new Run();
    }

    internal void Reset()
    {
        foreach (var run in runs) run.Clear(0);
        recording.Clear(0);
        active = -1;
        clock = 0;
        warming = 0;
    }

    internal void RestartActive()
    {
        if (active < 0) return;
        runs[active].Clear(recording.Goal);
        recording.Clear(recording.Goal);
        warming = Warmup;
    }

    internal void Tick(float dt, float now, int profile, int goal, bool standard)
    {
        if (profile < 1 || profile > 4 || !(now >= 0f && now < float.PositiveInfinity)) return;
        if (now < clock || now - clock > Lifetime) Reset();
        clock = now;
        int slot = (profile - 1) * 2 + (standard ? 1 : 0);
        if (active != slot || goal != recording.Goal || recording.Count != 0 && !recording.Recent(now))
        {
            // Returning from Standard should not discard the completed profile
            // measurement while its replacement is still warming up.
            if (active >= 0 && (recording.Enough || !runs[active].Enough || !runs[active].Recent(now)))
                (runs[active], recording) = (recording, runs[active]);
            active = slot;
            recording.Clear(goal);
            warming = Warmup;
        }
        if (!(dt > 0 && dt < float.PositiveInfinity)) return;
        if (warming > .000001d)
        {
            warming -= dt;
            return;
        }
        recording.Add(dt, now);
    }

    private Run Sample(int slot)
    {
        var previous = runs[slot];
        if (slot != active || !recording.Enough && previous.Enough &&
            previous.Goal == recording.Goal && previous.Recent(clock)) return previous;
        return recording;
    }

    private void Describe(StringBuilder text, int slot, Run run, bool detailed)
    {
        text.Append((slot & 1) == 0 ? Names[slot / 2 + 1] : "Standard").Append("   ");
        if (run.Recent(clock))
        {
            run.Describe(text, detailed ? scratch : null);
            if (slot == active && run != recording) text.Append(" (previous run)");
        }
        else text.Append(active == slot ? "Warming up" : "No recent sample");
        text.AppendLine();
    }

    private void Compare(StringBuilder text, int first, bool detailed)
    {
        var on = Sample(first);
        var off = Sample(first + 1);
        Describe(text, first, on, detailed);
        Describe(text, first + 1, off, detailed);
        if (!on.Recent(clock) || !off.Recent(clock) || !on.Enough || !off.Enough)
        {
            text.Append("Allow 2 s to settle, then record at least 5 s and 60 frames per mode.");
            return;
        }
        if (on.Goal != off.Goal)
        {
            text.AppendFormat(Invariant, "Different FPS targets ({0} and {1}). Retest with the same target.", on.Goal, off.Goal);
            return;
        }
        text.AppendFormat(Invariant, "Profile minus standard   {0:+0.0;-0.0;0.0} FPS ({1:+0.0;-0.0;0.0}%) • {2:+0.00;-0.00;0.00} ms/frame",
            on.Fps - off.Fps, (on.Fps / off.Fps - 1d) * 100d, 1000d * (on.Duration / on.Count - off.Duration / off.Count));
    }

    internal string Summary
    {
        get
        {
            if (active < 0) return "Waiting for gameplay";
            var text = new StringBuilder(256);
            Compare(text, active & ~1, false);
            return text.ToString();
        }
    }

    // The caller supplies local renderer metrics only. Drop suspicious lines
    // rather than including raw exceptions, network details or filesystem paths.
    private static void Details(StringBuilder text, string info)
    {
        if (string.IsNullOrWhiteSpace(info)) return;
        const string sensitive = @"[a-z]:[\\/]|[/\\]{2}|/(home|users|mnt|var|tmp)/|\b(\d{1,3}\.){3}\d{1,3}\b|::|(\b[0-9a-f]{1,4}:){3,}|\d{14,}|\b[0-9a-f]{8}-[0-9a-f]{4}-|\b(ip|address|host(name)?|server|mod list|user(name)?|account|player|device\s*id|machine\s*(name|id)|steam\s*id)\b";
        text.AppendLine().AppendLine("Current rendering diagnostics");
        using var lines = new StringReader(info);
        int remaining = 8192;
        while (remaining > 0 && lines.ReadLine() is string line)
        {
            remaining -= line.Length + 1;
            if (remaining < 0 || line.Length > 512 || Regex.IsMatch(line, sensitive,
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)) continue;
            text.AppendLine(line);
        }
    }

    internal string Save(string runtimeInfo)
    {
        var local = DateTime.Now;
        var text = new StringBuilder(2048);
        text.Append("Compute Shaders ").Append(typeof(PerformanceReport).Assembly.GetName().Version.ToString(3))
            .AppendLine(" • Local FPS report");
        text.Append("Local time   ").AppendLine(local.ToString("yyyy-MM-dd HH:mm:ss", Invariant));
        text.AppendFormat(Invariant, "CPU   {0} • {1} logical processors • {2} MB RAM\n",
            SystemInfo.processorType, SystemInfo.processorCount, SystemInfo.systemMemorySize);
        text.AppendFormat(Invariant, "GPU   {0} • {1} • {2} MB graphics memory\n",
            SystemInfo.graphicsDeviceName, SystemInfo.graphicsDeviceType, SystemInfo.graphicsMemorySize);
        text.AppendFormat(Invariant, "View   {0} x {1} • VSync count {2} • game frame limit {3}\n",
            Screen.width, Screen.height, QualitySettings.vSyncCount, Application.targetFrameRate);
        if (active < 0) text.AppendLine("Waiting for gameplay");
        else
        {
            text.Append("Current profile   ").Append(Names[active / 2 + 1])
                .Append((active & 1) == 0 ? " enabled" : " • standard graphics")
                .Append(" • FPS target ").AppendLine(recording.Goal.ToString(Invariant));
            for (int i = 0; i < runs.Length; i += 2)
            {
                if (i != (active & ~1) && !runs[i].Recent(clock) && !runs[i+1].Recent(clock)) continue;
                text.AppendLine().AppendLine(Names[i / 2 + 1]);
                Compare(text, i, true);
                text.AppendLine();
            }
        }
        text.AppendLine().AppendLine("Each row covers the latest run in this world, up to 15 seconds or 4096 frames.")
            .AppendLine("Individual automatic tests, the first 2 seconds, paused frames and unfocused frames are excluded. Samples expire after 2 minutes.")
            .AppendLine("FPS is frames divided by elapsed sample time. p95 and p99 are frame times. Lower is smoother.")
            .AppendLine("Keep position, view, weather and settings fixed. Differences are observations and can include scene changes.");
        Details(text, runtimeInfo);

        var folder = Path.GetFullPath(Path.Combine(BepInEx.Paths.ConfigPath, "ComputeShaders-Reports"));
        Directory.CreateDirectory(folder);
        string stem = "FPS-" + local.ToString("yyyyMMdd-HHmmss-fff", Invariant);
        for (int i = 0; ; i++)
        {
            string path = Path.Combine(folder, stem + (i == 0 ? "" : "-" + i.ToString(Invariant)) + ".txt");
            FileStream output;
            try { output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None); }
            catch (IOException) when (i < 999 && File.Exists(path)) { continue; }
            using (output)
            using (var writer = new StreamWriter(output, new UTF8Encoding(false))) writer.Write(text.ToString());
            return path;
        }
    }
}
