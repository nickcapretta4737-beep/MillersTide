# Exercise the production sampler without an active Unity player, GPU or profiler.
$ErrorActionPreference = 'Stop'
$client = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$scratch = Join-Path $client 'obj/framediagnosis-tests'
New-Item -ItemType Directory -Force -Path $scratch | Out-Null
@'
<configuration><packageSources><clear /></packageSources></configuration>
'@ | Set-Content -LiteralPath (Join-Path $scratch 'NuGet.Config') -Encoding utf8
@'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <UseSharedCompilation>false</UseSharedCompilation>
    <NuGetAudit>false</NuGetAudit>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="../../FrameDiagnosis.cs" />
    <Compile Include="Tests.cs" />
  </ItemGroup>
</Project>
'@ | Set-Content -LiteralPath (Join-Path $scratch 'FrameDiagnosisChecks.csproj') -Encoding utf8
@'
using System;
using System.Globalization;
using ComputeShaders;
using Unity.Profiling;
using UnityEngine;

namespace UnityEngine
{
    public struct FrameTiming
    {
        public double cpuMainThreadFrameTime, gpuFrameTime, cpuMainThreadPresentWaitTime;
        public ulong frameStartTimestamp;
    }
    public static class FrameTimingManager
    {
        public static bool Enabled, Freeze, Throw;
        public static int Captures;
        public static FrameTiming Latest;
        public static bool IsFeatureEnabled() => Enabled;
        public static void CaptureFrameTimings()
        {
            ++Captures;
            if (Throw) throw new NotSupportedException();
            if (!Freeze) Latest.frameStartTimestamp++;
        }
        public static uint GetLatestTimings(uint count, FrameTiming[] output)
        {
            output[0] = Latest;
            return 1;
        }
    }
}
namespace Unity.Profiling
{
    public enum ProfilerMarkerDataUnit { Count, TimeNanoseconds }
    [Flags] public enum ProfilerRecorderOptions { Default = 2, StartImmediately = 1 }
    public struct ProfilerRecorder
    {
        private bool gpu, open;
        private int lastRead;
        public static int Active, Starts, Generation;
        public static bool Available, BadUnit, FailStart, FailRead;
        public ProfilerRecorder(string name, int count, ProfilerRecorderOptions options)
        {
            gpu = name == "GPU Frame Time";
            if (gpu && FailStart) throw new NotSupportedException();
            open = gpu || name == "CPU Main Thread Frame Time";
            lastRead = Generation;
            ++Starts;
            if (open) ++Active;
        }
        public bool Valid => open && Available;
        public bool IsRunning => Valid;
        public ProfilerMarkerDataUnit UnitType => gpu && BadUnit ?
            ProfilerMarkerDataUnit.Count : ProfilerMarkerDataUnit.TimeNanoseconds;
        public int Count => lastRead == Generation ? 0 : 1;
        public long LastValue => FailRead ? throw new InvalidOperationException() : gpu ? 29500000 : 4100000;
        public void Reset() => lastRead = Generation;
        public void Dispose() { if (open) --Active; open = false; }
    }
}
internal static class Tests
{
    private static readonly FrameDiagnosis diagnosis = new();
    private static int checks;
    private static void Require(bool ok, string description)
    {
        if (!ok) throw new Exception(description + " / " + diagnosis.Status);
        ++checks;
    }
    private static bool Unknown => !diagnosis.CpuBound && !diagnosis.GpuBound;
    private static void Frames(int frames, int fps = 30, int goal = 60, bool fresh = true)
    {
        for (int i = 0; i < frames; ++i)
        {
            if (fresh) ++ProfilerRecorder.Generation;
            diagnosis.Tick(1f / fps, goal);
        }
    }
    private static void Native(double main, double gpu, double wait = 0)
    {
        diagnosis.Reset();
        FrameTimingManager.Enabled = true;
        FrameTimingManager.Freeze = false;
        FrameTimingManager.Latest = new() { cpuMainThreadFrameTime = main, gpuFrameTime = gpu,
            cpuMainThreadPresentWaitTime = wait };
        Frames(100);
    }
    private static void Main()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Frames(200, 60);
        Require(Unknown && !diagnosis.UnderLoad && !diagnosis.TimingAvailable &&
            diagnosis.Status.Contains("unavailable"), "no timers");
        Require(ProfilerRecorder.Active == 0 && ProfilerRecorder.Starts == 2, "unavailable counters released once");
        diagnosis.Tick(1.5f, 60);
        Frames(39, 60);
        Require(!diagnosis.UnderLoad && diagnosis.Status.Contains("Worst 1500.0 ms") &&
            diagnosis.Status.Contains("p99 16.7 ms"), "one real hitch retained without triggering load");
        Frames(240, 60);
        Require(diagnosis.Status.Contains("Worst 16.7 ms (240 frames)"), "rolling history expires hitch");
        diagnosis.Reset();
        Frames(98, 100);
        diagnosis.Tick(.05f, 60);
        Require(diagnosis.Status.Contains("Sampling 99/100"), "short windows have no percentile");
        diagnosis.Tick(.1f, 60);
        Require(diagnosis.Status.Contains("p99 50.0 ms") && diagnosis.Status.Contains("Worst 100.0 ms"),
            "nearest-rank frame percentile");
        diagnosis.Reset();
        Frames(35);
        Require(!diagnosis.UnderLoad, "one slow window");
        Frames(40);
        Require(diagnosis.UnderLoad && Unknown, "sustained load without CPU or GPU claim");
        Frames(160, 60);
        Require(diagnosis.UnderLoad, "brief recovery");
        Frames(120, 60);
        Require(!diagnosis.UnderLoad, "sustained recovery");
        Frames(130, 30, 30);
        Require(!diagnosis.UnderLoad && Unknown, "caller supplied effective cap");
        Frames(60, 15, 15);
        Require(!diagnosis.UnderLoad && Unknown, "low frame cap");

        Native(30, 8);
        Require(diagnosis.CpuBound && !diagnosis.GpuBound && diagnosis.TimingAvailable &&
            diagnosis.Status.Contains("CPU main 30.0 ms"), "CPU main pressure");
        Require(FrameTimingManager.Captures < 40 && ProfilerRecorder.Active == 0, "throttled timing reads");
        Native(30, 29, 24);
        Require(diagnosis.GpuBound && !diagnosis.CpuBound, "GPU pressure with present wait");
        Native(30, 8, 25);
        Require(Unknown && diagnosis.TimingAvailable, "present stalls are not CPU pressure");
        Native(30, 29);
        Require(Unknown && diagnosis.TimingAvailable, "similar measurements are ambiguous");
        Native(5, 2);
        Require(Unknown && diagnosis.TimingAvailable, "timers far below frame duration");
        FrameTimingManager.Latest.gpuFrameTime = 340;
        Frames(3);
        FrameTimingManager.Latest.gpuFrameTime = 2;
        Frames(19);
        Require(Unknown && diagnosis.TimingAvailable, "one timing outlier cannot identify a bottleneck");
        Native(30, 0);
        Require(Unknown && !diagnosis.TimingAvailable, "zero GPU time");
        Native(double.NaN, 30);
        Require(Unknown && !diagnosis.TimingAvailable, "invalid CPU data");
        Native(5, 30);
        FrameTimingManager.Freeze = true;
        Frames(26);
        Require(!diagnosis.TimingAvailable && Unknown, "stale timestamps invalidate the limit");
        Frames(70);
        Require(!diagnosis.TimingAvailable && Unknown, "duplicate samples never establish a limit");
        Native(30, 5);
        Frames(1, 30, 30);
        Require(Unknown && !diagnosis.TimingAvailable && !diagnosis.UnderLoad, "changed target clears old load");
        Frames(120, 30, 30);
        Require(Unknown && diagnosis.TimingAvailable, "timings at frame cap do not imply pressure");

        diagnosis.Reset();
        FrameTimingManager.Throw = true;
        ProfilerRecorder.Available = true;
        Frames(100);
        Require(diagnosis.GpuBound && !diagnosis.CpuBound && diagnosis.Status.Contains("GPU 29.5 ms") &&
            diagnosis.Status.Contains("CPU main 4.1 ms"), "fallback counters and nanoseconds");
        Require(ProfilerRecorder.Active == 2, "two owned counters");
        Frames(30, fresh:false);
        Require(Unknown && !diagnosis.TimingAvailable, "counters without new samples expire");
        Frames(65, fresh:false);
        Require(ProfilerRecorder.Active == 0, "inactive counters released");
        FrameTimingManager.Throw = FrameTimingManager.Enabled = false;
        diagnosis.Reset();
        ProfilerRecorder.FailStart = true;
        Frames(90);
        Require(ProfilerRecorder.Active == 0 && Unknown, "partial startup cleanup");
        ProfilerRecorder.FailStart = false;
        diagnosis.Reset();
        ProfilerRecorder.BadUnit = true;
        Frames(90);
        Require(ProfilerRecorder.Active == 0 && Unknown, "unsupported units rejected");
        ProfilerRecorder.BadUnit = false;
        diagnosis.Reset();
        Frames(90);
        ProfilerRecorder.FailRead = true;
        Frames(10);
        Require(ProfilerRecorder.Active == 0 && Unknown, "read errors release counters");
        ProfilerRecorder.FailRead = false;
        diagnosis.Reset();
        Frames(90);
        long start = GC.GetAllocatedBytesForCurrentThread();
        Frames(4000);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Require(bytes == 0, "steady sampler allocated " + bytes + " bytes");
        foreach (float gap in new[] { 0f, -1f, 15f, float.NaN, float.PositiveInfinity })
        {
            Frames(90);
            diagnosis.Tick(gap, 60);
            Require(Unknown && !diagnosis.UnderLoad && !diagnosis.TimingAvailable &&
                diagnosis.Status.Contains("paused") && ProfilerRecorder.Active == 0, "pause or invalid duration");
        }
        Frames(90);
        diagnosis.Reset();
        diagnosis.Reset();
        Require(ProfilerRecorder.Active == 0 && Unknown && !diagnosis.UnderLoad, "idempotent unload");
        Console.WriteLine($"{checks} frame diagnosis checks passed.");
    }
}
'@ | Set-Content -LiteralPath (Join-Path $scratch 'Tests.cs') -Encoding utf8
Push-Location -LiteralPath $scratch
try {
    dotnet restore FrameDiagnosisChecks.csproj --configfile NuGet.Config --verbosity quiet
    if ($LASTEXITCODE) { throw 'Offline SDK restore failed.' }
    dotnet run --project FrameDiagnosisChecks.csproj -c Release --no-restore
    if ($LASTEXITCODE) { throw 'Frame diagnosis checks failed.' }
} finally { Pop-Location }
