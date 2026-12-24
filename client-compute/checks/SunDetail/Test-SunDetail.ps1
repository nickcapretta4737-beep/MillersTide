# Exercise live caps separately from Stationeers' saved graphics preferences.
$ErrorActionPreference = 'Stop'
$client = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$scratch = Join-Path $client 'obj/sun-tests'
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
    <Compile Include="../../SunDetail.cs" />
    <Compile Include="Tests.cs" />
  </ItemGroup>
</Project>
'@ | Set-Content -LiteralPath (Join-Path $scratch 'SunChecks.csproj') -Encoding utf8
@'
using System;
using Assets.Scripts.Serialization;
using ComputeShaders;
using UnityEngine;
using static UnityEngine.QualitySettings;
using static UnityEngine.ShadowResolution;

namespace UnityEngine
{
    internal enum ShadowQuality { Disable, HardOnly, All }
    internal enum ShadowResolution { Low, Medium, High, VeryHigh }
    internal static class QualitySettings
    {
        internal static int Level, Writes;
        internal static int GetQualityLevel() => Level;
        internal static ShadowQuality shadows = ShadowQuality.All;
        private static ShadowResolution resolution;
        internal static ShadowResolution shadowResolution
        {
            get => resolution;
            set { Writes++; resolution = value; }
        }
        private static int cascades;
        internal static int shadowCascades
        {
            get => cascades;
            set { Writes++; cascades = value; }
        }
    }
    internal sealed class Camera
    {
        internal bool Destroyed, isActiveAndEnabled = true;
        public static implicit operator bool(Camera obj) => obj != null && !obj.Destroyed;
    }
}
namespace Assets.Scripts.Serialization
{
    internal struct ShadowQualitySetting
    {
        internal static ShadowQualitySetting Current;
        internal string GetName;
    }
    internal static class Settings
    {
        internal sealed class SettingData
        {
            internal int ShadowCascades;
            internal string ShadowResolution;
        }
        internal static SettingData CurrentData;
    }
}
internal static class Tests
{
    private static readonly Camera view = new();
    private static readonly SunDetail sun = new();
    private static int checks;
    private static void Require(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        ++checks;
    }
    private static void Expect(int count, ShadowResolution map, bool active, string label)
    {
        Require(shadowCascades == count && shadowResolution == map && sun.Active == active, label);
    }
    private static void Preset(string name, int count, ShadowResolution map)
    {
        ShadowQualitySetting.Current = new() { GetName = name };
        Settings.CurrentData = new() { ShadowCascades = count, ShadowResolution = map.ToString() };
        shadowCascades = count;
        shadowResolution = map;
        Writes = 0;
    }
    private static void Main()
    {
        Preset("Extreme", 4, VeryHigh);
        sun.Tick(view, 0);
        Expect(4, VeryHigh, false, "off");
        for (int i = 0; i < 100; ++i) sun.Tick(view, 1);
        Expect(2, High, true, "moderate");
        Require(Writes == 2 && sun.Status.Contains("4 → 2") && sun.Status.Contains("VeryHigh → High"), "stable caps");
        sun.Tick(view, 2);
        Expect(2, Medium, true, "high load");
        sun.Tick(view, 1);
        Expect(2, High, true, "partial recovery");
        Require(Writes == 4 && Settings.CurrentData.ShadowCascades == 4 &&
            Settings.CurrentData.ShadowResolution == "VeryHigh", "saved settings intact");
        sun.Reset();
        sun.Reset();
        Expect(4, VeryHigh, false, "reset");
        Require(Writes == 6 && sun.Status == "Native shadow maps", "restore once");

        Preset("Low", 2, High);
        sun.Tick(view, 1);
        Expect(2, High, false, "no change to low preset");
        sun.Tick(view, 2);
        Expect(2, Medium, true, "resolution only");
        Require(!sun.Status.Contains("cascades"), "monitor only shows changed controls");
        sun.Tick(view, 1);
        Expect(2, High, false, "level recovery restores resolution");
        sun.Reset();
        Preset("Custom", 0, Low);
        sun.Tick(view, 2);
        Expect(0, Low, false, "respect cheaper values");
        Require(Writes == 0, "no redundant writes");
        sun.Reset();
        Preset("Custom", 4, Medium);
        sun.Tick(view, 2);
        Expect(2, Medium, true, "cascades only");
        Require(!sun.Status.Contains("maps"), "monitor only shows cascades");
        sun.Tick(view, -1);
        Expect(4, Medium, false, "invalid level");

        Preset("Extreme", 4, VeryHigh);
        sun.Tick(view, 1);
        Preset("Low", 2, High);
        sun.Reset();
        Expect(2, High, false, "new preset identical to caps survives immediate F8");
        Require(Writes == 0, "old preset does not write back");
        sun.Tick(view, 2);
        Preset("High", 4, VeryHigh);
        sun.Tick(view, 1);
        Expect(2, High, true, "adopt latest preset");
        sun.Reset();
        Expect(4, VeryHigh, false, "restore latest preset");
        sun.Tick(view, 1);
        ++Level;
        sun.Reset();
        Expect(2, High, false, "overall quality level changed");

        Preset("High", 4, VeryHigh);
        sun.Tick(view, 1);
        Settings.CurrentData.ShadowCascades = 2;
        sun.Tick(view, 2);
        sun.Reset();
        Expect(2, VeryHigh, false, "same-value manual cascade choice");
        Preset("High", 4, VeryHigh);
        sun.Tick(view, 1);
        Settings.CurrentData.ShadowResolution = "High";
        sun.Reset();
        Expect(4, High, false, "same-value manual map choice before F8");
        Preset("High", 4, VeryHigh);
        sun.Tick(view, 1);
        shadowResolution = VeryHigh;
        sun.Tick(view, 2);
        Expect(2, VeryHigh, true, "do not fight a manual increase");
        sun.Reset();
        Expect(4, VeryHigh, false, "only restore controlled cascades");
        sun.Tick(view, 2);
        shadowCascades = 0;
        shadowResolution = Low;
        sun.Tick(view, 1);
        sun.Reset();
        Expect(0, Low, false, "manual reduction persists");

        Preset("High", 4, VeryHigh);
        sun.Tick(view, 2);
        shadows = ShadowQuality.Disable;
        sun.Tick(view, 2);
        Expect(4, VeryHigh, false, "native shadows disabled");
        Require(shadows == ShadowQuality.Disable, "do not turn shadows on");
        shadows = ShadowQuality.HardOnly;
        sun.Tick(view, 1);
        view.Destroyed = true;
        sun.Tick(view, 2);
        Expect(4, VeryHigh, false, "destroyed camera");
        view.Destroyed = false;
        sun.Tick(view, 1);
        view.isActiveAndEnabled = false;
        sun.Tick(view, 2);
        Expect(4, VeryHigh, false, "inactive camera");
        view.isActiveAndEnabled = true;
        sun.Tick(view, 2);
        sun.Tick(null, 2);
        Expect(4, VeryHigh, false, "lost camera");
        Console.WriteLine($"{checks} sun shadow checks passed.");
    }
}
'@ | Set-Content -LiteralPath (Join-Path $scratch 'Tests.cs') -Encoding utf8
Push-Location -LiteralPath $scratch
try {
    dotnet restore SunChecks.csproj --configfile NuGet.Config --verbosity quiet
    if ($LASTEXITCODE) { throw 'Offline SDK restore failed.' }
    dotnet run --project SunChecks.csproj -c Release --no-restore
    if ($LASTEXITCODE) { throw 'Sun shadow checks failed.' }
} finally { Pop-Location }
