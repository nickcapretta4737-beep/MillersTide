# Run the production controller against a deterministic camera and frame clock.
$ErrorActionPreference = 'Stop'
$client = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$scratch = Join-Path $client 'obj/worldbudget-tests'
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
    <NuGetAudit>false</NuGetAudit>
    <UseSharedCompilation>false</UseSharedCompilation>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="../../WorldBudget.cs" />
    <Compile Include="Tests.cs" />
  </ItemGroup>
</Project>
'@ | Set-Content -LiteralPath (Join-Path $scratch 'WorldBudgetChecks.csproj') -Encoding utf8
@'
using System;
using ComputeShaders;
using UnityEngine;
using Assets.Scripts;
using Assets.Scripts.Serialization;

namespace UnityEngine
{
    internal enum ShadowQuality { Disable, HardOnly, All }
    internal class Behaviour
    {
        public bool Destroyed, isActiveAndEnabled = true;
        public static implicit operator bool(Behaviour obj) => obj != null && !obj.Destroyed;
    }
    internal sealed class Camera : Behaviour
    {
        internal SSAOPro Effect;
        internal int Lookups;
        public T GetComponent<T>() where T : class { ++Lookups; return Effect as T; }
    }
}
namespace Assets.Scripts
{
    internal static class OcclusionManager
    {
        public static int MaxShadowedLights;
        public static ShadowQuality ShadowQualitySetting = ShadowQuality.All;
    }
}
namespace Assets.Scripts.Serialization
{
    internal struct ShadowQualitySetting
    {
        public string GetName;
        public static ShadowQualitySetting Current;
    }
}
internal sealed class SSAOPro : Behaviour
{
    public enum SampleCount { VeryLow, Low, Medium, High, Ultra }
    public SampleCount Samples = SampleCount.Ultra;
    public int Downsampling = 1;
}
internal static class Tests
{
    private static readonly WorldBudget budget = new();
    private static Camera camera = new() { Effect = new() };
    private static int checks;
    private static int Lamps => OcclusionManager.MaxShadowedLights;
    private static void Require(bool ok, string description)
    {
        if (!ok) throw new Exception(description);
        ++checks;
    }
    private static void Preset(string name, int count)
    {
        ShadowQualitySetting.Current = new() { GetName = name };
        OcclusionManager.MaxShadowedLights = count;
    }
    private static void Run(int fps, double seconds, int quality = 2, int target = 60)
    {
        for (int i = 0; i < (int)(fps * seconds); ++i) budget.Tick(camera, quality, target, 1f / fps);
    }
    private static void Native(int lights, string label)
    {
        Require(!budget.UnderLoad && !budget.Reduced && Lamps == lights && budget.Status == "Native settings", label);
    }
    private static void Main()
    {
        Preset("High", 8);
        var ao = camera.Effect;
        foreach (float invalid in new[] { -1f, 0f, float.NaN, float.PositiveInfinity }) budget.Tick(camera, 2, 60, invalid);
        Run(60, 4);
        budget.Tick(camera, 2, 60, 2f);
        Run(60, 3);
        Run(56, 4);
        Native(8, "hitches, invalid readings, normal FPS and Balanced dead band");
        Require(camera.Lookups == 0, "no effect polling at normal FPS");
        budget.Reset();
        Run(20, 1.2);
        Require(!budget.UnderLoad, "one slow window");
        Run(20, 1.3);
        Require(budget.Reduced && budget.UnderLoad && Lamps == 4, "Balanced first step");
        Require(ao.Samples == SSAOPro.SampleCount.Medium && ao.Downsampling == 1, "Balanced AO");
        Run(20, 2.5);
        Require(Lamps == 2 && ao.Downsampling == 2 && camera.Lookups == 1, "Balanced second step and component cache");
        Require(budget.Status.Contains("8 → 2") && budget.Status.Contains("half resolution"), "effective status");
        budget.Suspend(true);
        Require(!budget.Reduced && Lamps==8 && ao.Downsampling==1 && budget.Stage==2,"baseline during a trial");
        Run(24,2);
        Require(!budget.Reduced && Lamps==8,"no silent reactivation while suspended");
        budget.Suspend(false);
        Require(budget.Reduced && Lamps==2 && ao.Downsampling==2,"instant reapply without another ramp");
        Run(57, 10);
        Require(Lamps == 2 && budget.UnderLoad, "recovery dead band");
        Run(60, 6);
        Require(Lamps == 2 && ao.Downsampling == 2, "brief recovery");
        Run(60, 3);
        Require(Lamps == 4 && ao.Downsampling == 1, "gradual recovery");
        Run(60, 9);
        Native(8, "capped 60 FPS can recover");
        Require(ao.Samples == SSAOPro.SampleCount.Ultra && ao.Downsampling == 1, "restores both AO properties");

        Run(56, 2.5, 1);
        Require(Lamps == 2 && ao.Samples == SSAOPro.SampleCount.Low && ao.Downsampling == 2, "Performance first step");
        Run(40, 3, 1);
        Require(Lamps == 1, "Performance second step");
        Run(30, .1, 1, 30);
        Native(8, "target change");
        Run(30, 5, 1, 30);
        Native(8, "30 FPS target");
        Run(72, 5, 1, 144);
        Require(Lamps == 1, "144 FPS target");
        Run(10, .1, 2);
        Native(8, "profile change");
        Run(10, 5, 3);
        Native(8, "Ultra leaves settings alone");
        Run(10, 5);
        Run(10, .1, 0);
        Native(8, "off restores settings");

        Run(30, 5);
        Preset("Low", 2);
        budget.Reset();
        budget.Reset();
        Native(2, "matching numeric cap from a new preset survives immediate reset");
        Preset("Extreme", 16);
        Run(30, 5);
        Preset("Medium", 4);
        Run(30, 2);
        Require(Lamps == 2, "rebase on new preset");
        ao.Samples = SSAOPro.SampleCount.VeryLow;
        ao.Downsampling = 4;
        budget.Reset();
        Native(4, "restore latest preset");
        Require(ao.Samples == SSAOPro.SampleCount.VeryLow && ao.Downsampling == 4, "external AO changes survive reset");
        Run(30, 5);
        Require(ao.Samples == SSAOPro.SampleCount.VeryLow && ao.Downsampling == 4, "preserve cheaper AO");
        OcclusionManager.MaxShadowedLights = 1;
        budget.Reset();
        Native(1, "external lamp change survives reset");
        Run(30, 5);
        Require(Lamps == 1 && budget.UnderLoad && !budget.Reduced, "lower native limits and accurate activity");
        budget.Reset();

        Preset("High", 8);
        ao.Samples = SSAOPro.SampleCount.High;
        ao.Downsampling = 1;
        Run(30, 5);
        ao.isActiveAndEnabled = false;
        Run(30, 2);
        Require(ao.Samples == SSAOPro.SampleCount.High && ao.Downsampling == 1 && !ao.isActiveAndEnabled,
            "inactive component restored without enabling");
        ao.isActiveAndEnabled = true;
        Run(30, 2);
        Require(ao.Downsampling == 2, "reacquire after enable");
        ao.Destroyed = true;
        camera.Effect = new() { Samples = SSAOPro.SampleCount.Medium, Downsampling = 2 };
        Run(30, 2);
        budget.Reset();
        Require(camera.Effect.Samples == SSAOPro.SampleCount.Medium && camera.Effect.Downsampling == 2,
            "replacement AO does not inherit destroyed component's originals");
        ao = camera.Effect = new();
        Run(30, 5);
        camera = new();
        Run(30, .1);
        Native(8, "camera swap");
        Require(ao.Samples == SSAOPro.SampleCount.Ultra && ao.Downsampling == 1, "prior camera restored");
        Run(30, 5);
        Require(Lamps == 2 && camera.Lookups <= 5 && budget.Status == "Lamp shadows 8 → 2", "camera without AO");
        camera.Destroyed = true;
        Run(30, .1);
        Native(8, "destroyed camera");
        camera = new();
        OcclusionManager.ShadowQualitySetting = ShadowQuality.Disable;
        Run(30, 5);
        Require(Lamps == 8 && !budget.Reduced && budget.UnderLoad, "shadows disabled");
        budget.Tick(null, 2, 60, .01f);
        Native(8, "no camera");
        Console.WriteLine($"{checks} world budget checks passed.");
    }
}
'@ | Set-Content -LiteralPath (Join-Path $scratch 'Tests.cs') -Encoding utf8
Push-Location -LiteralPath $scratch
try {
    dotnet restore WorldBudgetChecks.csproj --configfile NuGet.Config --verbosity quiet
    if ($LASTEXITCODE) { throw 'Offline SDK restore failed.' }
    dotnet run --project WorldBudgetChecks.csproj -c Release --no-restore
    if ($LASTEXITCODE) { throw 'World budget checks failed.' }
} finally { Pop-Location }
