# Exercise the production scheduler with a deterministic clock and an independently
# gated device. No Unity installation, game process, GPU or network access required.
$ErrorActionPreference = 'Stop'
$client = Split-Path -Parent $PSScriptRoot
$scratch = Join-Path $client 'obj/runtime-tests'
New-Item -ItemType Directory -Path $scratch -Force | Out-Null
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
    <NuGetAudit>false</NuGetAudit>
    <UseSharedCompilation>false</UseSharedCompilation>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="../../EffectRuntime.cs"/>
    <Compile Include="Stubs.cs"/>
    <Compile Include="Tests.cs"/>
  </ItemGroup>
</Project>
'@ | Set-Content -LiteralPath (Join-Path $scratch 'RuntimeTests.csproj') -Encoding utf8
@'
using System;
using System.Collections.Concurrent;
using System.Threading;
using UnityEngine;

internal static class Probe
{
    internal static readonly int Main = Environment.CurrentManagedThreadId;
    internal static int Opens, Jobs, Stops, Created, Destroyed, Uploads, Worker;
    internal static readonly ManualResetEventSlim Continue = new(true);
    internal static readonly ConcurrentQueue<string> Violations = new();
    internal static readonly ConcurrentQueue<string> Warnings = new();
    internal static volatile int BadPass;
    internal static volatile bool NoDevice, BadUpload, NoTiming;
    internal static void Unity()
    {
        if (Environment.CurrentManagedThreadId != Main) Violations.Enqueue("Unity API on worker");
    }
    internal static void Device()
    {
        int current = Environment.CurrentManagedThreadId;
        if (current != Worker || current == Main || !Thread.CurrentThread.IsBackground)
            Violations.Enqueue("device ownership");
    }
}
namespace UnityEngine
{
    internal struct Vector4 { public float x, y; public float z { get; set; } public float w { get; set; } }
    internal static class Time
    {
        private static int frame;
        private static float now;
        public static int frameCount { get { Probe.Unity(); return frame; } }
        public static float unscaledTime { get { Probe.Unity(); return now; } }
        public static void Tick(float dt = 0f) { Probe.Unity(); frame++; now += dt; }
    }
    internal static class Debug
    {
        public static void LogWarning(string message) { Probe.Unity(); Probe.Warnings.Enqueue(message); }
    }
    internal class Object
    {
        internal bool Destroyed { get; private set; }
        public static implicit operator bool(Object o)
        {
            Probe.Unity();
            return o != null && !o.Destroyed;
        }
        public static void Destroy(Object o)
        {
            Probe.Unity();
            if (o.Destroyed) Probe.Violations.Enqueue("double destroy");
            o.Destroyed = true;
            Probe.Destroyed++;
        }
    }
    internal enum TextureFormat { RGBA32 }
    internal enum TextureWrapMode { Repeat, Clamp }
    internal enum FilterMode { Bilinear, Trilinear }
    internal sealed class Texture2D : Object
    {
        internal string name { get; set; }
        internal TextureWrapMode wrapModeU { get; set; }
        internal TextureWrapMode wrapModeV { get; set; }
        internal FilterMode filterMode { get; set; }
        internal int anisoLevel { get; set; }
        internal readonly int width, height;
        internal readonly bool mip, linear;
        internal byte Tag;
        internal Texture2D(int w, int h, TextureFormat format, bool mip, bool linear)
        {
            Probe.Unity();
            Probe.Created++;
            width = w; height = h; this.mip = mip; this.linear = linear;
        }
        internal void SetPixelData(byte[] values, int level)
        {
            Probe.Unity();
            if (Destroyed || level != 0 || values.Length != width * height * 4)
                Probe.Violations.Enqueue("invalid texture upload");
            Tag = values[0];
        }
        internal void Apply(bool generate, bool unreadable)
        {
            Probe.Unity();
            if (generate != mip || unreadable) Probe.Violations.Enqueue("mipmap mismatch");
            if (Probe.BadUpload) throw new InvalidOperationException("upload failed");
            Probe.Uploads++;
        }
    }
}
namespace ComputeShaders
{
    internal sealed class ComputeDevice : IDisposable
    {
        internal void Open(int driver)
        {
            Probe.Worker = Environment.CurrentManagedThreadId;
            Probe.Device();
            Interlocked.Increment(ref Probe.Opens);
            if (Probe.NoDevice) throw new InvalidOperationException("no device");
        }
        internal double Run(int pass, int quality, int width, int height, Vector4[] inputs, byte[] pixels)
        {
            Probe.Device();
            Interlocked.Increment(ref Probe.Jobs);
            if (!Probe.Continue.Wait(4000)) Probe.Violations.Enqueue("blocked worker");
            if (pass == Probe.BadPass) throw new InvalidOperationException("kernel failed");
            if (pixels.Length != width * height * 4) Probe.Violations.Enqueue("wrong buffer size");
            // Read inputs after the gate to test snapshot isolation from the caller.
            pixels[0] = (byte)inputs[0].x;
            pixels[1] = (byte)quality;
            pixels[2] = (byte)pass;
            pixels[3] = (byte)inputs.Length;
            return Probe.NoTiming ? -1 : .125;
        }
        public void Dispose() { Probe.Device(); Interlocked.Increment(ref Probe.Stops); }
    }
}
'@ | Set-Content -LiteralPath (Join-Path $scratch 'Stubs.cs') -Encoding utf8
@'
using System;
using System.Globalization;
using System.Threading;
using ComputeShaders;
using UnityEngine;
using static Probe;

internal static class Tests
{
    private static readonly Vector4[] inputs = new Vector4[8];
    private static readonly string[] names = {"", "Ocean", "Crest", "Reflection", "Glow", "Cloud", "Air",
        "Shadow", "Light", "Spray", "Asteroid", "Planet"};
    private static int checks;
    private static void Require(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        checks++;
    }
    private static void Until(Func<bool> condition, string name) =>
        Require(SpinWait.SpinUntil(condition, 2500), name);
    private static object Ask(EffectRuntime runtime, int pass = 10, int q = 2, int w = 16, int h = 8,
        int flags = 0, float hz = 10, Vector4[] args = null)
    {
        Time.Tick();
        int effect = pass switch { 11 => 2, 12 => 3, 30 => 9, 31 => 10, 40 => 11, _ => 1 };
        return runtime.Request(effect, q, pass, w, h, hz, flags, args ?? inputs);
    }
    private static object Loaded(Func<object> read)
    {
        object result = null;
        Until(() => (result = read()) != null, "expected completed payload");
        return result;
    }
    private static void Stop(EffectRuntime runtime)
    {
        runtime.Dispose();
        runtime.Dispose();
        Until(() => Volatile.Read(ref Stops) == Volatile.Read(ref Opens), "worker stopped");
        Require(Created == Destroyed, "all textures destroyed exactly once");
        Require(Ask(runtime) == null, "closed runtime rejects requests");
        Require(Violations.IsEmpty, string.Join(", ", Violations));
    }
    private static void Invalid()
    {
        var runtime = new EffectRuntime();
        Require(Ask(runtime, q:0) == null && Ask(runtime, q:4) == null, "disabled, invalid quality");
        Require(Ask(runtime, w:0) == null && Ask(runtime, h:1025) == null, "bad dimensions");
        Require(Ask(runtime, hz:float.NaN) == null && Ask(runtime, hz:61) == null, "bad rates");
        Require(Ask(runtime, -1) == null && Ask(runtime, 32) == null, "unknown modes");
        Require(Ask(runtime, 31) == null && Ask(runtime, 10, flags:8) == null, "wrong result kind");
        Require(runtime.Request(1, 1, 10, 1, 1, 1, 0, null) == null &&
            Ask(runtime, args:new Vector4[65]) == null, "invalid inputs");
        Stop(runtime);
        Require(Opens == 0 && Jobs == 0 && Created == 0, "invalid requests never wake device");
    }
    private static void Backlog()
    {
        var runtime = new EffectRuntime();
        Continue.Reset();
        inputs[0].x = 17;
        Require(Ask(runtime, flags:3) == null, "first request asynchronous");
        Until(() => Volatile.Read(ref Jobs) == 1, "worker started");
        inputs[0].x = 81;
        for (int i = 0; i < 2000; ++i)
        {
            if (Ask(runtime, flags:3) != null || Ask(runtime, 30, flags:8) != null ||
                Ask(runtime, 10, q:3, w:32) != null) throw new Exception("busy upload");
        }
        Require(Jobs == 1 && Opens == 1 && Created == 0, "one writer, main thread stays responsive");
        inputs[0].x = 96;
        Continue.Set();
        var first = (Texture2D)Loaded(() => Ask(runtime, flags:3));
        var raw = (uint[])Loaded(() => Ask(runtime, 30, flags:8));
        Require(Jobs == 2 && first.Tag == 17 && raw[0] == 0x081E0251u, "one snapshot per busy pass");
        Require(first.linear && first.mip && first.anisoLevel == 4 && first.wrapModeU == TextureWrapMode.Repeat &&
            first.wrapModeV == TextureWrapMode.Clamp && first.filterMode == FilterMode.Trilinear, "sampler flags");
        Require(raw.Length == 128 && Uploads == 1 && Created == 1, "raw buffers avoid Unity");
        Time.Tick(.05f);
        Require(Ask(runtime, flags:3) == first && Jobs == 2, "cadence throttled");
        Time.Tick(.06f);
        Continue.Reset();
        Require(Ask(runtime, flags:3) == first && Ask(runtime, 30, flags:8) == raw, "previous frame during readback");
        Until(() => Volatile.Read(ref Jobs) == 3, "refresh started");
        Require(Ask(runtime, q:3, flags:3) == null && !first.Destroyed, "busy quality swap deferred");
        Continue.Set();
        Until(() => Ask(runtime, flags:3) == first && first.Tag == 96, "texture reused");
        Until(() => Ask(runtime, 30, flags:8) == raw && raw[0] == 0x081E0260u, "raw data reused");
        Require(Jobs == 4 && Created == 1 && Uploads == 2, "no backlog or allocations on reuse");
        var second = (Texture2D)Loaded(() => Ask(runtime, q:3, flags:3));
        Require(first.Destroyed && !second.Destroyed && second.anisoLevel == 8, "quality replacement");
        var third = (Texture2D)Loaded(() => Ask(runtime, q:3, w:25, h:9, flags:3));
        Require(second.Destroyed && third.width == 25 && third.height == 9, "size replacement");
        var fourth = (Texture2D)Loaded(() => Ask(runtime, q:3, w:25, h:9, flags:4));
        Require(third.Destroyed && !fourth.linear && fourth.wrapModeV == TextureWrapMode.Repeat, "flags replacement");
        Stop(runtime);
    }
    private static void Stale()
    {
        var runtime = new EffectRuntime();
        int baseline = Jobs;
        var tex = (Texture2D)Loaded(() => Ask(runtime));
        Time.Tick(.11f);
        Continue.Reset();
        inputs[0].x = 7;
        Ask(runtime);
        Until(() => Volatile.Read(ref Jobs) == baseline + 2, "late job started");
        Time.Tick(.60f);
        Require(Ask(runtime) == null, "expired frame hidden");
        inputs[0].x = 8;
        Continue.Set();
        var restored = (Texture2D)Loaded(() => Ask(runtime));
        Require(restored == tex && restored.Tag == 8 && Jobs == baseline + 3, "late result discarded and retried");
        Time.Tick(.7f);
        Require(Ask(runtime) == null, "return after absence awaits fresh frame");
        Loaded(() => Ask(runtime));
        Stop(runtime);
    }
    private static void Failures()
    {
        var runtime = new EffectRuntime();
        int startWarnings = Warnings.Count;
        BadPass = 30;
        Until(() => { Ask(runtime, 30, flags:8); return Warnings.Count > startWarnings; }, "kernel failure");
        BadPass = 0;
        int jobs = Jobs;
        Time.Tick(.5f);
        Require(Ask(runtime, 30, q:3, flags:8) == null && Jobs == jobs, "disabled pass quarantined");
        BadUpload = true;
        Until(() => { Ask(runtime, 11); return Warnings.Count > startWarnings + 1; }, "upload failure");
        BadUpload = false;
        Require(Created == Destroyed, "half-created texture released");
        Loaded(() => Ask(runtime, 10));
        Require(runtime.Summary(Time.unscaledTime, 1f, names, out int count, out bool fallback).Contains("2 failed passes") &&
            count == 1 && !fallback, "other pass continues");
        Time.Tick(.6f);
        runtime.Summary(Time.unscaledTime, 1f, names, out count, out fallback);
        Require(count == 0 && fallback, "failed passes alone cannot display Active or Ready");
        Stop(runtime);

        runtime = new EffectRuntime();
        NoDevice = true;
        Until(() => { Ask(runtime); return Warnings.Count > startWarnings + 2; }, "device unavailable");
        Require(Ask(runtime) == null && Ask(runtime, 11) == null &&
            Warnings.Count == startWarnings + 3, "fatal logged once");
        Require(runtime.Summary(Time.unscaledTime, 1f, names, out count, out fallback).Contains("no device") &&
            count == 0 && fallback, "fatal status");
        Stop(runtime);
        NoDevice = false;
    }
    private static void TimeoutAndExit()
    {
        var runtime = new EffectRuntime();
        int jobs = Jobs, warnings = Warnings.Count;
        Continue.Reset();
        Ask(runtime);
        Until(() => Volatile.Read(ref Jobs) == jobs + 1, "timeout started");
        Time.Tick(5.1f);
        Require(Ask(runtime, q:3, w:512, h:512) == null && Warnings.Count == warnings + 1, "timeout during resize");
        Require(Ask(runtime) == null && Warnings.Count == warnings + 1, "single timeout");
        Continue.Set();
        Loaded(() => Ask(runtime, 11));
        Stop(runtime);
        runtime = new EffectRuntime();
        jobs = Jobs;
        Continue.Reset();
        Ask(runtime);
        Until(() => Volatile.Read(ref Jobs) == jobs + 1, "in-flight work");
        Ask(runtime, 11);
        Ask(runtime, 31, flags:8);
        runtime.Dispose();
        Require(Stops < Opens && Violations.IsEmpty, "exit does not wait on blocked driver");
        Continue.Set();
        Stop(runtime);
        Require(Jobs == jobs + 1, "exit cancelled queued work");
    }
    private static void Metrics()
    {
        var runtime = new EffectRuntime();
        int count = -1;
        string Read(float elapsed = 1f) => runtime.Summary(Time.unscaledTime, elapsed, names, out count, out _);
        inputs[5].x = inputs[5].y = 1;
        Ask(runtime, 12, w:512, h:512);
        Require(Read().Contains("Waiting") && count == 0, "queued work cannot display Active");
        var tex = (Texture2D)Loaded(() => Ask(runtime, 12, w:512, h:512));
        Require(!tex.mip && tex.anisoLevel == 1 && tex.filterMode == FilterMode.Bilinear, "dynamic sampler");
        Require(Read(0).Contains("Glow") && count == 2, "settings snapshot counts both visible effects");
        string both = Read();
        Require(both.Contains("0.125 ms GPU/dispatch") && both.Contains("1 uploads/s") &&
            both.Contains("1.0 MiB/s") && both.Contains("Reflection") && both.Contains("Glow"), "timing, bytes, shared pass");
        Require(Read().Contains("0 uploads/s"), "sampling resets counters");
        NoTiming = true;
        inputs[5].x = 0;
        Time.Tick(.11f);
        Ask(runtime, 12, w:512, h:512);
        Require(Read().Contains("Reflection") && count == 2, "pending job must not change the displayed mask");
        Time.Tick(.6f);
        Loaded(() => Ask(runtime, 12, w:512, h:512));
        string glow = Read();
        Require(!glow.Contains("Reflection") && glow.Contains("Glow") && glow.Contains("GPU time unavailable") &&
            count == 1, "mask and untimed upload");
        NoTiming = false;
        Time.Tick(.6f);
        Require(!Read().Contains("Glow") && count == 0, "inactive slot omitted");
        Loaded(() => Ask(runtime, 12, w:512, h:512));
        runtime.ResetMetrics();
        string reset = Read();
        Require(reset.Contains("Glow") && reset.Contains("0 uploads/s") && reset.Contains("GPU time unavailable"),
            "explicit reset drops old timing and counts, keeps visible mask");
        Loaded(() => Ask(runtime, 10));
        Loaded(() => Ask(runtime, 13));
        Require(Read().Contains("Ocean") && count == 2, "two ocean passes plus glow count as two effects");
        Time.Tick(.36f);
        Require(Read().Contains("Waiting") && count == 0, "unrequested effects expire");
        Stop(runtime);
    }
    internal static void Main()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Require(Probe.Main == Environment.CurrentManagedThreadId, "test owner");
        Invalid();
        Backlog();
        Stale();
        Failures();
        TimeoutAndExit();
        Metrics();
        Console.WriteLine($"{checks} runtime checks passed. {Jobs} jobs, {Opens} devices, {Created} textures. No thread or lifecycle violations.");
    }
}
'@ | Set-Content -LiteralPath (Join-Path $scratch 'Tests.cs') -Encoding utf8
Push-Location -LiteralPath $scratch
try {
    dotnet restore RuntimeTests.csproj --configfile NuGet.Config --verbosity quiet
    if ($LASTEXITCODE -ne 0) { throw 'Offline SDK restore failed.' }
    dotnet build RuntimeTests.csproj -c Release --no-restore --verbosity quiet
    if ($LASTEXITCODE -ne 0) { throw 'Runtime tests failed to compile.' }
    dotnet bin/Release/net10.0/RuntimeTests.dll
    if ($LASTEXITCODE -ne 0) { throw 'Runtime tests failed.' }
}
finally {
    Pop-Location
}
