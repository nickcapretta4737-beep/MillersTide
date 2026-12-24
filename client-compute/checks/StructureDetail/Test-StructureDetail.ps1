# Exercise the real shadow policy against a simulated native occlusion worker.
$ErrorActionPreference = 'Stop'
$client = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$scratch = Join-Path $client 'obj/structure-tests'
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
    <Compile Include="../../StructureDetail.cs" />
    <Compile Include="Tests.cs" />
  </ItemGroup>
</Project>
'@ | Set-Content -LiteralPath (Join-Path $scratch 'StructureChecks.csproj') -Encoding utf8
@'
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using ComputeShaders;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace UnityEngine.Rendering { internal enum ShadowCastingMode { Off, On, TwoSided, ShadowsOnly } }
namespace UnityEngine
{
    internal enum ShadowQuality { Disable, All }
    internal sealed class Camera
    {
        internal bool isActiveAndEnabled = true;
        public static implicit operator bool(Camera c) => c != null;
    }
    internal readonly record struct Vector3(float x, float y, float z)
    {
        internal float sqrMagnitude => x*x + y*y + z*z;
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x-b.x, a.y-b.y, a.z-b.z);
    }
    internal static class Time
    {
        internal static float Now;
        internal static float unscaledTime => Tests.OnMain ? Now : throw new Exception("Time on worker");
    }
    internal static class Debug { internal static void LogWarning(string message) => Tests.Warning = message; }
}
namespace Assets.Scripts
{
    internal static class OcclusionManager { internal static ShadowQuality ShadowQualitySetting = ShadowQuality.All; }
    internal static class CameraController { internal static Vector3 CameraPosition; }
}
internal enum StructureRenderMode { Standard, Batched }
namespace Assets.Scripts.Objects
{
    internal interface IThingBatched { }
    internal class Structure
    {
        private bool alwaysCastShadows;
        internal bool Always { set => alwaysCastShadows = value; }
        internal bool IsCursor, IsBeingDestroyed, RenderUsingTerrainLod;
        internal StructureRenderMode structureRenderMode;
        internal object RocketData;
        internal List<object> RocketRenderers = new();
        internal List<object> BuildStates = [new object()];
        internal int CurrentBuildStateIndex;
        internal float CurrentCameraDistanceSquared = 121f, SurfaceArea = .6f;
        internal Vector3 Position = new(11, 0, 0);
        internal ShadowCastingMode Native = ShadowCastingMode.On;
        public virtual ShadowCastingMode GetShadowCastingMode()
        {
            var result = Native;
            Harmony.After?.Invoke(this, alwaysCastShadows, ref result);
            return result;
        }
    }
    internal class SmallGrid : Structure { }
    internal class SmallSingleGrid : SmallGrid { }
    internal class Cable : SmallSingleGrid { }
    internal class Batched : SmallSingleGrid, IThingBatched { }
}
namespace Assets.Scripts.Objects.Pipes
{
    internal class Pipe : SmallSingleGrid { }
    internal class DevicePipeMounted : SmallGrid { }
}
namespace HarmonyLib
{
    internal static class AccessTools
    {
        internal static bool Missing;
        public static MethodInfo DeclaredMethod(Type type, string name, Type[] args) => type.GetMethod(name, args);
        public static FieldInfo DeclaredField(Type type, string name) =>
            Missing ? null : type.GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
    }
    internal sealed class HarmonyMethod(Type type, string name)
    {
        internal readonly MethodInfo Method = type.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic);
    }
    internal sealed class Harmony
    {
        internal delegate void Hook(Structure item, bool required, ref ShadowCastingMode result);
        internal static Hook After;
        internal static int Installs, Removals;
        public Harmony(string id) { }
        public void Patch(MethodInfo target, HarmonyMethod postfix)
        {
            var p = postfix.Method.GetParameters();
            if (target.Name != "GetShadowCastingMode" || target.DeclaringType != typeof(Structure) ||
                p[0].Name != "__instance" || p[1].Name != "___alwaysCastShadows" || p[2].Name != "__result")
                throw new Exception("Unexpected hook");
            After = postfix.Method.CreateDelegate<Hook>();
            Installs++;
        }
        public void UnpatchSelf() { After = null; Removals++; }
    }
}
internal static class Tests
{
    private static readonly int MainId = Environment.CurrentManagedThreadId;
    internal static bool OnMain => MainId == Environment.CurrentManagedThreadId;
    internal static string Warning;
    private static int checks;
    private static void Require(bool ok, string description)
    {
        if (!ok) throw new Exception(description);
        checks++;
    }
    private static bool Casts(Structure item) => item.GetShadowCastingMode() == ShadowCastingMode.On;
    private static void Main()
    {
        Require(OnMain, "main thread");
        var camera = new Camera();
        var detail = new StructureDetail();
        var pipe = new Pipe();
        Require(Harmony.Installs == 1 && Warning == null && Casts(pipe), "dormant hook");
        detail.Tick(camera, 1);
        foreach (var native in new[] { ShadowCastingMode.Off, ShadowCastingMode.TwoSided, ShadowCastingMode.ShadowsOnly })
            Require(new Pipe { Native = native }.GetShadowCastingMode() == native, "preserve native mode");
        foreach (var item in new Structure[] {
            new Structure(), new Pipe { Always = true }, new Pipe { IsCursor = true },
            new Pipe { IsBeingDestroyed = true }, new Pipe { structureRenderMode = StructureRenderMode.Batched },
            new Batched(), new Pipe { RenderUsingTerrainLod = true }, new Pipe { RocketData = new() },
            new Pipe { RocketRenderers = [new()] }, new Pipe { BuildStates = null },
            new Pipe { CurrentBuildStateIndex = -1 }, new Pipe { BuildStates = [new(), new()] },
            new SmallGrid { SurfaceArea = 5 }, new Pipe { SurfaceArea = float.NaN },
            new Pipe { CurrentCameraDistanceSquared = float.NaN }, new Pipe { CurrentCameraDistanceSquared = 36 },
            new Pipe { Position = new(0, 6, 0) }, new SmallGrid { CurrentCameraDistanceSquared = 100 }
        }) Require(Casts(item), "native protection " + item.GetType().Name);
        CameraController.CameraPosition = new(11, 1, 0);
        Require(Casts(pipe) && !detail.Active, "near third-person camera and inactive monitor");
        CameraController.CameraPosition = default;
        Require(!Casts(pipe) && !Casts(new Cable()) && !Casts(new DevicePipeMounted()), "far small parts");
        Require(!Casts(new SmallGrid()) && detail.Active && detail.Status.Contains("6 m") &&
            detail.Status.Contains("10 m"), "moderate device threshold and monitor");
        Time.Now += .6f;
        detail.Tick(camera, 1);
        Require(detail.Active, "keep latest sample");
        Time.Now += .6f;
        detail.Tick(camera, 1);
        Require(!detail.Active, "no eligible work in last interval");
        pipe.CurrentCameraDistanceSquared = 25;
        var device = new SmallGrid { CurrentCameraDistanceSquared = 64 };
        Require(Casts(pipe) && Casts(device), "moderate near shadows");
        detail.Tick(camera, 2);
        Require(!Casts(pipe) && !Casts(device) && detail.Status.Contains("4 m") &&
            detail.Status.Contains("7 m"), "aggressive limits");
        Require(Casts(new Pipe { CurrentCameraDistanceSquared = 16 }) &&
            Casts(new SmallGrid { CurrentCameraDistanceSquared = 49 }), "aggressive near shadows");

        long allocated = Task.Run(() =>
        {
            for (int i = 0; i < 1000; i++) Casts(pipe);
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 50000; i++)
                if (Casts(pipe)) throw new Exception("missed eligible shadow");
            return GC.GetAllocatedBytesForCurrentThread() - start;
        }).GetAwaiter().GetResult();
        Require(allocated == 0, "no per-structure worker allocations");
        detail.Reset();
        detail.Reset();
        Require(Casts(pipe) && !detail.Active, "F8 restores native shadow decision");
        foreach (var disabled in new[] { 0, -1, 3 })
        {
            detail.Tick(camera, 2);
            detail.Tick(camera, disabled);
            Require(Casts(pipe), "disabled or invalid level");
        }
        detail.Tick(camera, 2);
        camera.isActiveAndEnabled = false;
        detail.Tick(camera, 2);
        Require(Casts(pipe), "disabled camera");
        camera.isActiveAndEnabled = true;
        detail.Tick(camera, 2);
        detail.Tick(null, 2);
        Require(Casts(pipe), "no camera");
        OcclusionManager.ShadowQualitySetting = ShadowQuality.Disable;
        detail.Tick(camera, 2);
        Require(Casts(pipe) && !detail.Active, "native shadows disabled");
        OcclusionManager.ShadowQualitySetting = ShadowQuality.All;
        detail.Tick(camera, 2);
        StructureDetail.Unpatch();
        StructureDetail.Unpatch();
        Require(Casts(pipe) && !detail.Active && Harmony.Installs == 1 && Harmony.Removals == 1, "single scoped unload");
        AccessTools.Missing = true;
        detail = new StructureDetail();
        detail.Tick(camera, 2);
        Require(Warning != null && Casts(pipe) && !detail.Active && detail.Status.Contains("unavailable"),
            "changed native controls fail open");
        Console.WriteLine($"{checks} structure shadow checks passed.");
    }
}
'@ | Set-Content -LiteralPath (Join-Path $scratch 'Tests.cs') -Encoding utf8
Push-Location -LiteralPath $scratch
try {
    dotnet restore StructureChecks.csproj --configfile NuGet.Config --verbosity quiet
    if ($LASTEXITCODE) { throw 'Offline SDK restore failed.' }
    dotnet run --project StructureChecks.csproj -c Release --no-restore
    if ($LASTEXITCODE) { throw 'Structure shadow checks failed.' }
} finally { Pop-Location }
