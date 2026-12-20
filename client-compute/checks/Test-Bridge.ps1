# Exercise the real map adapters without any game, shader DLL, GPU or package feed.
[CmdletBinding()]
param([string[]]$AdditionalMapPath = @())

$ErrorActionPreference = 'Stop'
$client = Split-Path -Parent $PSScriptRoot
# Resolve any extra checkouts before changing the working directory.
$maps = @((Split-Path -Parent $client)) + @(
    foreach ($path in $AdditionalMapPath) { (Resolve-Path -LiteralPath $path).Path }
)
$scratch = Join-Path $client 'obj/bridge-check'
New-Item -ItemType Directory -Force -Path $scratch | Out-Null
@'
<configuration>
  <packageSources><clear /></packageSources>
</configuration>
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
    <Compile Include="Program.cs" />
    <Compile Include="TideGpu.cs" />
  </ItemGroup>
</Project>
'@ | Set-Content -LiteralPath (Join-Path $scratch 'Probe.csproj') -Encoding utf8
@'
using System;
using MillersTide;
using UnityEngine;
using Link = System.Tuple<System.Func<int, int>, System.Func<int, int, int, int, float, int, UnityEngine.Vector4[], object>, System.Action>;

namespace UnityEngine
{
    internal struct Vector4 { }
    internal sealed class Texture2D { }
    internal static class Debug
    {
        public static int Warnings;
        public static void LogWarning(string text) => Warnings++;
    }
    internal static class Time { public static int frameCount; public static float unscaledTime; }
}

internal static class Program
{
    private const string Slot = "local.millerstide.sphere.compute/views/v2";
    private static readonly Vector4[] input = new Vector4[64];
    private static int checks;

    private static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        checks++;
    }
    private static void Tick(float dt = .55f)
    {
        Time.frameCount++;
        Time.unscaledTime += dt;
        TideGpu.Begin();
    }
    private static void Set(object value) => AppDomain.CurrentDomain.SetData(Slot, value);
    private static uint[] Data(int id = 9) => TideGpu.Data(id, 30, 128, 16, 24f, input);
    private static Texture2D Texture(int flags) => TideGpu.Texture(1, 3, 45, 12, 1f,
        (flags & 1) != 0, (flags & 2) != 0, (flags & 4) != 0, input);
    private static void Offline()
    {
        Check(TideGpu.Level(-1) == 0 && TideGpu.Level(99) == 0, "out-of-range levels");
        for (int i = 0; i < 12; ++i) Check(TideGpu.Level(i) == 0 && Data(i) == null, "disabled " + i);
        Check(Texture(0) == null, "disabled texture");
    }
    public static void Main()
    {
        Tick();
        Offline();
        Set("incompatible provider");
        Tick();
        Offline();
        int level = 2, queries = 0, calls = 0, releases = 0, flags = -1;
        var raw = new uint[2048];
        var tex = new Texture2D();
        Link healthy = new(
            id => { queries++; return id == 9 ? level : id == 1 ? 3 : 0; },
            (id, pass, w, h, hz, bits, vector) =>
            {
                calls++;
                flags = bits;
                if (vector != input) return null;
                if (id == 9 && pass == 30 && w == 128 && h == 16 && hz == 24f && bits == 8) return raw;
                if (id == 1 && pass == 3 && w == 45 && h == 12 && hz == 1f && bits < 8) return tex;
                return null;
            },
            () => releases++);
        Set(healthy);
        Tick(.05f);
        Check(queries == 0, "backoff while missing");
        Tick();
        Check(TideGpu.Level(1) == 3 && TideGpu.Level(9) == 2, "attach");
        int once = queries;
        TideGpu.Begin();
        Check(queries == once, "one poll per rendered frame");
        Check(Data(10) == null && calls == 0, "inactive effect");
        Check(Data() == raw && flags == 8, "unchanged raw data arguments");
        for (int i = 0; i < 8; ++i) Check(Texture(i) == tex && flags == i, "texture flags " + i);
        level = 0;
        Tick(.01f);
        int before = calls;
        Check(Data() == null && calls == before && Texture(0) == tex, "disable one effect");
        level = 1;
        Tick(.01f);
        Check(Data() == raw && TideGpu.Level(9) == 1, "re-enable");
        Set(null);
        Tick(.01f);
        Offline();
        Check(releases == 1, "provider removed");
        Set(healthy);
        Tick();
        Check(Data() == raw, "provider restored");
        int failedQueries = 0, cleanup = 0;
        Set(new Link(id => { failedQueries++; return id < 4 ? 1 : throw new Exception("level"); },
            healthy.Item2, () => cleanup++));
        Tick();
        Offline();
        Tick();
        Check(failedQueries == 4 && cleanup == 1 && releases == 2 && Debug.Warnings == 1,
            "level failure clears partial state and quarantines failed link");
        Set(new Link(healthy.Item1, (a,b,c,d,e,f,g) => throw new Exception("data"),
            () => { cleanup++; throw new Exception("cleanup"); }));
        Tick();
        Check(Data() == null, "render failure falls back");
        Offline();
        Tick();
        Check(cleanup == 2 && Debug.Warnings == 3, "failed cleanup isolated, no repeated logs");
        Set(new Link(healthy.Item1, (a,b,c,d,e,f,g) => "invalid data", () => cleanup++));
        Tick();
        Check(Data() == null && Texture(0) == null, "unexpected payload type");
        Set(healthy);
        Tick();
        Check(Data() == raw && cleanup == 3, "replacement recovers");
        TideGpu.End();
        TideGpu.End();
        Offline();
        Check(releases == 3, "idempotent world exit");
        Set(null);
        Console.WriteLine($"{checks} offline bridge checks passed.");
    }
}
'@ | Set-Content -LiteralPath (Join-Path $scratch 'Program.cs') -Encoding utf8

Push-Location -LiteralPath $scratch
try {
    dotnet restore Probe.csproj --configfile NuGet.Config --verbosity quiet
    if ($LASTEXITCODE -ne 0) { throw 'Offline SDK restore failed.' }
    foreach ($map in $maps) {
        $source = Join-Path $map 'runtime/TideGpu.cs'
        Get-Content -LiteralPath $source -Raw | Set-Content -LiteralPath 'TideGpu.cs' -Encoding utf8
        Write-Host $map
        dotnet build Probe.csproj -c Release --no-restore --verbosity quiet
        if ($LASTEXITCODE -ne 0) { throw "Bridge compilation failed for $map." }
        dotnet bin/Release/net10.0/Probe.dll
        if ($LASTEXITCODE -ne 0) { throw "Bridge tests failed for $map." }
    }
}
finally {
    Pop-Location
}
