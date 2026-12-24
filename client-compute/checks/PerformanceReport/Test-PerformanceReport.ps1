# Exercise the actual report sampler and export in a private local test directory.
$ErrorActionPreference = 'Stop'
$client = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$scratch = Join-Path $client 'obj/performance-report-tests'
New-Item -ItemType Directory -Force -Path $scratch | Out-Null
@'
<configuration><packageSources><clear /></packageSources></configuration>
'@ | Set-Content -LiteralPath (Join-Path $scratch 'NuGet.Config') -Encoding utf8
@'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <AssemblyVersion>0.5.0.0</AssemblyVersion>
    <TargetFramework>net10.0</TargetFramework>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <NuGetAudit>false</NuGetAudit>
    <UseSharedCompilation>false</UseSharedCompilation>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="../../PerformanceReport.cs" />
  </ItemGroup>
</Project>
'@ | Set-Content -LiteralPath (Join-Path $scratch 'ReportChecks.csproj') -Encoding utf8
@'
using System;
using System.IO;
using System.Globalization;
using ComputeShaders;

namespace UnityEngine
{
    internal static class SystemInfo
    {
        public const int processorCount = 24, systemMemorySize = 32768, graphicsMemorySize = 16384;
        public const string processorType = "Example CPU", graphicsDeviceName = "Example GPU", graphicsDeviceType = "D3D11";
    }
    internal static class Screen { public const int width = 2560, height = 1440; }
    internal static class QualitySettings { public const int vSyncCount = 0; }
    internal static class Application { public const int targetFrameRate = -1; }
}
namespace BepInEx
{
    internal static class Paths { public const string ConfigPath = "test-private-config"; }
}
internal static class Program
{
    private static readonly PerformanceReport report = new();
    private static float clock;
    private static void Require(bool result, string label)
    {
        if (!result) throw new Exception(label + Environment.NewLine + report.Summary);
    }
    private static void Run(int frames, float dt, int profile = 1, bool standard = false, int goal = 120)
    {
        for (int i=0; i<frames; i++)
        {
            clock += dt;
            report.Tick(dt,clock,profile,goal,standard);
        }
    }
    private static void Main()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
        Require(report.Summary == "Waiting for gameplay", "Empty report");
        Run(100,.02f);
        Require(report.Summary.Contains("Warming up"), "Warmup frames counted");
        Run(500,.02f);
        Run(10,.2f);
        foreach(float dt in new[] {0f,-1f,float.NaN,float.PositiveInfinity}) report.Tick(dt,clock,1,120,false);
        clock += 7f;
        report.Tick(0,clock,1,120,false);
        Require(report.Summary.Contains("42.5 FPS • 510 frames / 12.0 s") && !report.Summary.Contains("p95"), "Mean, duration and pauses");
        Run(175,.04f,1,true);
        Require(report.Summary.Contains("25.0 FPS • 125 frames / 5.0 s") &&
            report.Summary.Contains("+17.5 FPS (+70.0%)") && report.Summary.Contains("-16.47 ms/frame"), "Independent standard comparison");
        Run(15,.01f);
        Require(report.Summary.Contains("previous run") && report.Summary.Contains("+17.5 FPS"), "Toggle back discarded result");
        Run(850,.01f,2);
        Require(report.Summary.Contains("Balanced") && !report.Summary.Contains("Profile minus"), "Mixed profiles");
        Run(1600,.005f,2,true);
        Require(report.Summary.Contains("-100.0 FPS (-50.0%)") && report.Summary.Contains("+5.00 ms/frame"), "Reported slowdown");
        const string extra = "Bottleneck estimate = GPU\nUser name = SECRET\nC:\\Users\\SECRET\\Stationeers\n" +
            "192.0.2.4:2345 SECRET\n2001:db8::1 SECRET\nSteamID 12345678901234567 SECRET\nserver SECRET\n" +
            "Device ID = SECRET\nMod list = SECRET\nGraphics API = D3D11\nMachine updates saved = 15";
        string path = report.Save(extra);
        var second = report.Save(null);
        Require(Path.IsPathFullyQualified(path) && path != second &&
            Path.GetDirectoryName(path) == Path.GetFullPath(Path.Combine(BepInEx.Paths.ConfigPath,"ComputeShaders-Reports")), "Unsafe report path");
        var content = File.ReadAllText(path);
        Require(content.Contains("Compute Shaders 0.5.0") && content.Contains("Example GPU") && content.Contains("2560 x 1440") &&
            content.Contains("p95 20.0 ms • p99 200.0 ms") && content.Contains("p95 5.0 ms") &&
            content.Contains("Bottleneck estimate = GPU") && content.Contains("Machine updates saved = 15") &&
            !content.Contains("SECRET") && !content.Contains(BepInEx.Paths.ConfigPath) && !File.ReadAllText(second).Contains("Bottleneck estimate"),
            "Saved percentiles, runtime diagnostics, version, privacy, or file replacement");
        Console.WriteLine("PASS warmup, pauses, averages, p95, p99, F8 return, profile isolation, signed shifts, local-only unique export");
        report.Reset();
        Run(2400,.01f);
        Require(report.Summary.Contains("1501 frames / 15.0 s") || report.Summary.Contains("1500 frames / 15.0 s"), "15 s ring retention");
        Run(20000,.001f);
        Require(report.Summary.Contains("4096 frames"), "Frame capacity");
        long start = GC.GetAllocatedBytesForCurrentThread();
        Run(100000,.002f);
        long delta = GC.GetAllocatedBytesForCurrentThread() - start;
        Require(delta == 0, "Frame path allocation");
        Require(report.Summary.Contains("500.0 FPS") && File.ReadAllText(report.Save("")).Contains("p99 2.0 ms"), "Ring percentile wrap");
        Run(200,.05f,1,true,90);
        Require(report.Summary.Contains("Different FPS targets") && !report.Summary.Contains("Profile minus"), "Mismatched targets");
        clock += 121;
        Run(420,1f/60,1);
        Require(!report.Summary.Contains("Profile minus") && !report.Summary.Contains("20.0 FPS"), "Stale baseline retained");
        Run(50,.2f,1,true);
        Require(!report.Summary.Contains("Profile minus"), "Too few frames");
        clock = 0;
        Run(1,.1f);
        Require(!report.Summary.Contains("5.0 FPS"), "Clock reset retained prior sample");
        report.Reset();
        Require(report.Summary == "Waiting for gameplay" && !File.ReadAllText(report.Save("")).Contains("p95 2.0 ms"), "World reset");
        Console.WriteLine("PASS bounded retention, wrap, target changes, expiry and unload. No managed allocation over 100,000 ticks.");
    }
}
'@ | Set-Content -LiteralPath (Join-Path $scratch 'Tests.cs') -Encoding utf8
Push-Location -LiteralPath $scratch
try {
    dotnet restore ReportChecks.csproj --configfile NuGet.Config --verbosity quiet
    if ($LASTEXITCODE) { throw 'Offline SDK restore failed.' }
    dotnet run --project ReportChecks.csproj -c Release --no-restore
    if ($LASTEXITCODE) { throw 'Performance report checks failed.' }
} finally { Pop-Location }
