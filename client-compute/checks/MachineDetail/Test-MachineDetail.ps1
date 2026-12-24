# Verify the installed game's IL and run the production draw path with offline camera / transform doubles.
[CmdletBinding()]
param([string]$GamePath = (Join-Path ${env:ProgramFiles(x86)} 'Steam\steamapps\common\Stationeers'))
$ErrorActionPreference = 'Stop'
$client = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$scratch = Join-Path $client 'obj/machine-detail-tests'
New-Item -ItemType Directory -Force -Path $scratch | Out-Null
@'
<configuration><packageSources><clear /></packageSources></configuration>
'@ | Set-Content -LiteralPath (Join-Path $scratch 'NuGet.Config') -Encoding utf8
@'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <NuGetAudit>false</NuGetAudit>
    <UseSharedCompilation>false</UseSharedCompilation>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="../../MachineDetail.cs" />
    <Compile Include="../../MachineFrustum.cs" />
    <Reference Include="$(BepCore)\0Harmony.dll" />
    <Reference Include="$(BepCore)\Mono.Cecil.dll" />
  </ItemGroup>
</Project>
'@ | Set-Content -LiteralPath (Join-Path $scratch 'MachineDetailChecks.csproj') -Encoding utf8
@'
using System;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Collections.Generic;
using Mono.Cecil;
using HarmonyLib;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using Objects;
using ComputeShaders;
using UnityEngine;

namespace UnityEngine
{
    internal class Object
    {
        public bool Gone;
        public static implicit operator bool(Object obj) => obj != null && !obj.Gone;
    }
    internal sealed class Camera : Object
    {
        public bool isActiveAndEnabled = true;
        public int Reads;
        private readonly Transform pose = new();
        public Transform transform { get { ++Reads; return pose; } }
        public int Matrices;
        public bool stereoEnabled;
        public float Extent = 10f;
        public float cullingMatrix { get { ++Matrices; return Extent; } }
    }
    internal readonly record struct Plane(Vector3 normal, float distance)
    {
        public float GetDistanceToPoint(Vector3 pt) => Vector3.Dot(pt,normal)+distance;
    }
    internal static class GeometryUtility
    {
        // Box with equal horizontal and vertical extent, centered on Z.
        public static void CalculateFrustumPlanes(float d, Plane[] planes)
        {
            planes[0] = new(new(1,0,0), d);
            planes[1] = new(new(-1,0,0), d);
            planes[2] = new(new(0,1,0), d);
            planes[3] = new(new(0,-1,0), d);
        }
    }
    internal readonly record struct Vector3(float X, float Y, float Z)
    {
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.X-b.X, a.Y-b.Y, a.Z-b.Z);
        public static float Dot(Vector3 a, Vector3 b) => a.X*b.X+a.Y*b.Y+a.Z*b.Z;
        public float sqrMagnitude => Dot(this,this);
    }
    internal sealed class Transform : Object
    {
        public Vector3 position = default, forward = new(0,0,1);
        public int Calls;
        public float Turn;
        public void Rotate(Vector3 axis, float degrees) { ++Calls; Turn += degrees; }
    }
    internal sealed class Animator
    {
        public float Speed;
        public int Writes;
        public void SetFloat(int id, float speed) { Speed = speed; ++Writes; }
    }
    internal static class Time { public static float unscaledTime; }
    internal static class Debug { public static int Warnings; public static void LogWarning(string label) => ++Warnings; }
}
namespace Assets.Scripts.Objects
{
    internal class Thing : UnityEngine.Object
    {
        public bool IsCursor, IsOccluded, IsBeingDestroyed;
        public long ReferenceId = 1;
        public Vector3 Position = new(0,0,30);
        public float CurrentCameraDistanceSquared = 900;
    }
}
namespace Objects
{
    internal class WindTurbineGenerator : Thing
    {
        private float _turbineRotationSpeed;
        public void SetTurbineRotationSpeed(float speed) { _turbineRotationSpeed = speed; }
    }
}
namespace Assets.Scripts.Objects.Pipes
{
    internal class IceCrusher : Thing { public void UpdateEachFrame() {} }
    internal class Centrifuge : Thing { public void UpdateEachFrame() {} }
    internal class PoweredVent : Thing { public void UpdateEachFrame() {} }
}
internal static class Tests
{
    private const BindingFlags Flags = BindingFlags.Static | BindingFlags.NonPublic;
    private static readonly Type Detail = typeof(MachineDetail);
    private static T Get<T>(string name) where T : Delegate => Detail.GetMethod(name, Flags).CreateDelegate<T>();
    private static readonly Action<Transform,Vector3,float,Thing> Rotate =
        Get<Action<Transform,Vector3,float,Thing>>("Rotate");
    private static readonly Action<Animator,int,float,Thing,float> Speed =
        Get<Action<Animator,int,float,Thing,float>>("Speed");
    private static readonly Vector3 Axis = new(0,1,0);
    private static readonly Camera Camera = new();
    private static MachineDetail detail;
    private static void Check(bool value, string text) { if (!value) throw new Exception(text); }
    private static void Tick(int level = 2)
    {
        Time.unscaledTime += 1f/60f;
        detail.Tick(Camera, level);
    }
    private static void Native(string assembly)
    {
        // Transpile a snapshot of all four native methods, without patching or launching the client.
        using var game = ModuleDefinition.ReadModule(assembly);
        var codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => (OpCode)f.GetValue(null)).ToDictionary(c => c.Value);
        var edit = Get<Func<IEnumerable<CodeInstruction>,MethodBase,IEnumerable<CodeInstruction>>>("VisualCalls");
        foreach(var type in new[] { typeof(WindTurbineGenerator), typeof(PoweredVent), typeof(Centrifuge), typeof(IceCrusher) })
        {
            bool wind = type == typeof(WindTurbineGenerator);
            var name = wind ? "SetTurbineRotationSpeed" : "UpdateEachFrame";
            var native = game.GetType(type.FullName).Methods.Single(m => m.Name == name);
            var original = type.GetMethod(name);
            var code = native.Body.Instructions.Select(i =>
                new CodeInstruction(codes[i.OpCode.Value], i.Operand switch
                {
                    MethodReference m when m.FullName == "System.Void UnityEngine.Transform::Rotate(UnityEngine.Vector3,System.Single)" =>
                        typeof(Transform).GetMethod("Rotate"),
                    MethodReference m when m.FullName == "System.Void UnityEngine.Animator::SetFloat(System.Int32,System.Single)" =>
                        typeof(Animator).GetMethod("SetFloat"),
                    _ => i.Operand
                })).ToList();
            var keep = code.Where(i => i.operand is not MethodInfo).Select(i => (i.opcode, i.operand)).ToArray();
            var adjusted = edit(code, original).ToList();
            int spins = type == typeof(IceCrusher) ? 2 : 1;
            Check(adjusted.Count == code.Count+spins+(wind ? 3 : 0), "Unexpected native method layout");
            Check(adjusted.Count(i => i.Calls(Rotate.Method)) == spins &&
                adjusted.Count(i => i.Calls(Speed.Method)) == (wind ? 1 : 0), "Wrong call sites");
            if (wind)
            {
                int speed = adjusted.FindIndex(i => i.Calls(Speed.Method));
                Check(adjusted[speed-1].operand is FieldInfo { Name: "_turbineRotationSpeed" } &&
                    adjusted[speed-2].opcode == OpCodes.Dup && adjusted[speed-3].opcode == OpCodes.Ldarg_0 &&
                    adjusted.Skip(speed).Any(i => i.opcode == OpCodes.Stfld && i.operand is FieldReference { Name: "_turbineRotationSpeed" }),
                    "Turbine speed state not preserved");
            }
            int k = 0;
            foreach (var i in adjusted)
                if (k < keep.Length && i.opcode == keep[k].opcode && ReferenceEquals(i.operand, keep[k].operand)) ++k;
            Check(k == keep.Length, "Other native instruction changed");
            var odd = new[] { new CodeInstruction(OpCodes.Ret) };
            Check(edit(odd, original).Single().opcode == OpCodes.Ret, "Unknown layout edited");
        }
        Console.WriteLine("PASS native wind, vent, drum and ice cutter IL. Only five spins and one speed write wrapped.");
    }
    private static void SideViews()
    {
        var blades = Enumerable.Range(0,64).Select(_ => new Transform()).ToArray();
        var parts = Enumerable.Range(0,64).Select(i => {
            // Half well offscreen, half touching the 12 m allowance.
            int d = i < 32 ? 40 : 22;
            return new WindTurbineGenerator { Position = (i%4) switch {
                0 => new(-d,0,30), 1 => new(d,0,30), 2 => new(0,-d,30), _ => new(0,d,30)
            }};
        }).ToArray();
        void Run(int frames, int count = 64)
        {
            for (int i = 0; i < frames; ++i)
            {
                Tick();
                for (int j = 0; j < count; ++j) Rotate(blades[j],Axis,1,parts[j]);
            }
        }
        Run(120, 15);
        Check(Camera.Matrices == 0, "Sparse scene read culling matrix");
        Run(64);
        int reads = Camera.Matrices;
        int before = blades.Take(32).Sum(b => b.Calls);
        long begin = GC.GetAllocatedBytesForCurrentThread();
        Run(256);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - begin;
        int turns = blades.Take(32).Sum(b => b.Calls) - before;
        Check(Camera.Matrices == reads + 256 && bytes == 0, "Multiple reads or allocated plane data");
        Check(turns <= 1024 && blades.Skip(32).All(b => b.Calls == 320), "Offscreen cadence or edge clipped");
        Camera.Extent = 90;
        Run(1);
        Check(blades.Select((b,i) => b.Turn == (i<15 ? 441 : 321)).All(ok => ok), "Camera reveal lost pending angle");
        reads = Camera.Matrices;
        Run(60);
        Check(Camera.Matrices == reads, "Unproductive frustum check failed to back off");
        Camera.Extent = 10;
        Run(2);
        Camera.stereoEnabled = true;
        Run(1);
        Check(blades.Select((b,i) => b.Turn == (i<15 ? 504 : 384)).All(ok => ok), "Stereo camera used mono hints");
        Camera.stereoEnabled = false;
        Camera.Extent = float.NaN;
        Run(64);
        Check(blades.Select((b,i) => b.Turn == (i<15 ? 568 : 448)).All(ok => ok), "Invalid camera reduced animation");
        Tick(0);
        Console.WriteLine($"PASS side views {turns}/8192 rotation writes, 8192/8192 at the margin, {bytes} managed bytes.");
    }
    static void Main(string[] args)
    {
        Native(args[0]);
        // No game or Harmony detours in the test process.
        Detail.GetField("attempted", Flags).SetValue(null,true);
        Detail.GetField("ready", Flags).SetValue(null,true);
        detail = new();
        var machine = new WindTurbineGenerator();
        var blade = new Transform();
        for(int i = 0; i < 100; i++) Tick();
        Check(Camera.Reads == 0 && !detail.Active, "Empty map read camera pose");
        for(int i = 0; i < 120; i++) { Tick(); Rotate(blade,Axis,10,machine); }
        Check(blade.Calls == 120 && blade.Turn == 1200 && !detail.Active, "Visible blade cadence");
        machine.IsOccluded = true;
        machine.Position = new(0,0,15);
        for(int i = 0; i < 120; i++) { Tick(1); Rotate(blade,Axis,10,machine); }
        Check(blade.Calls == 240, "Near hand controls reduced");
        machine.Position = new(0,0,30);
        int start = blade.Calls;
        for(int i = 0; i < 120; i++) { Tick(1); Rotate(blade,Axis,10,machine); }
        Check(blade.Calls-start <= 31 && detail.Active, "Moderate hidden coalescing");
        machine.IsOccluded = false;
        Tick();
        Rotate(blade,Axis,10,machine);
        Check(blade.Turn == 3610, "Visibility transition lost rotation");
        machine.Position = new(0,0,-30);
        start = blade.Calls;
        for(int i = 0; i < 120; i++) { Tick(); Rotate(blade,Axis,-5,machine); }
        Check(blade.Calls-start <= 16 && detail.Active, "Aggressive rear coalescing");
        Camera.transform.forward = new(0,0,-1);
        Tick();
        Rotate(blade,Axis,-5,machine);
        Check(blade.Turn == 3005, "Turn-around did not flush");
        MachineDetail.HiddenDetail = pos => pos.Z < -20;
        start = blade.Calls;
        for(int i = 0; i < 120; i++) { Tick(); Rotate(blade,Axis,10,machine); }
        Check(blade.Calls-start <= 16, "Visibility callback");
        Tick(0);
        Check(blade.Turn == 4205 && !detail.Active, "Disabled with a pending turn");
        Rotate(blade,Axis,10,machine);
        Check(blade.Turn == 4215, "Off is not pass-through");
        Tick();
        machine.IsCursor = true;
        Rotate(blade,Axis,10,machine);
        Check(blade.Turn == 4225, "Placement preview");
        machine.IsCursor = false;
        Rotate(blade,Axis,10,machine);
        ++machine.ReferenceId;
        detail.Reset();
        Check(blade.Turn == 4225, "Pooled machine got stale rotation");
        Tick();
        Rotate(blade,Axis,10,machine);
        machine.IsBeingDestroyed = true;
        detail.Reset();
        Check(blade.Turn == 4225, "Dismantled machine received a pending turn");
        machine.IsBeingDestroyed = false;
        Tick();
        Rotate(blade,Axis,10,machine);
        blade.Gone = true;
        detail.Tick(null, 2);
        Check(blade.Turn == 4225 && !detail.Active, "Destroyed blade on camera unload");
        var animator = new Animator();
        Tick();
        Speed(animator, 1234, .5f, machine, 0);
        for(int i = 0; i < 120; i++) { Tick(); Speed(animator,1234,.5f,machine,.5f); }
        Check(animator.Writes <= 17 && animator.Writes >= 15 && animator.Speed == .5f && detail.Active, "Animator refresh");
        Speed(animator,1234,0,machine,.5f);
        Check(animator.Speed == 0, "Stop discarded");
        detail.Reset();
        int n = animator.Writes;
        Speed(animator,1234,0,machine,0);
        Check(animator.Writes == n+1, "Animator not restored");
        Tick();
        int probes = 0;
        MachineDetail.HiddenDetail = pos => { ++probes; throw new InvalidOperationException(); };
        var fan = new Transform();
        var worker = new System.Threading.Thread(() => Rotate(fan,Axis,10,machine));
        worker.Start();
        worker.Join();
        Check(probes == 0 && fan.Calls == 1, "Worker used visibility callback");
        Rotate(fan,Axis,10,machine);
        Rotate(fan,Axis,10,machine);
        Check(probes == 1 && Debug.Warnings == 1 && fan.Calls == 3, "Faulty probe escaped or repeated");
        detail.Reset();
        probes = 0;
        MachineDetail.HiddenDetail = pos => { ++probes; return pos.Z < -20; };
        var fans = Enumerable.Range(0,256).Select(_ => new Transform()).ToArray();
        void Run(int count)
        {
            for(int f = 0; f < count; f++)
            {
                Tick();
                foreach(var rotor in fans) Rotate(rotor, Axis, 5f, machine);
            }
        }
        Run(64);
        int reads = Camera.Reads;
        var begin = GC.GetAllocatedBytesForCurrentThread();
        Run(256);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - begin;
        Check(bytes == 0 && Camera.Reads - reads == 256 && probes == 320, "Allocation or duplicate camera/owner probe");
        detail.Reset();
        Check(fans.All(f => f.Turn == 1600f), "Staggered rotation lost motion");
        var cutter = fans[0];
        MachineDetail.HiddenDetail = null;
        Camera.transform.forward = new(0,0,1);
        machine.Position = new(0,0,30);
        machine.IsOccluded = true;
        Tick();
        Rotate(cutter,Axis,5,machine);
        machine.IsOccluded = false;
        Rotate(cutter,Axis,7,machine);
        Check(cutter.Turn == 1612, "same-frame reveal failed to apply the pending turn");
        machine.IsOccluded = true;
        Rotate(cutter,Axis,5,machine);
        machine.Position = new(0,0,1);
        Rotate(cutter,Axis,7,machine);
        Check(cutter.Turn == 1624, "same-frame movement failed to apply the pending turn");
        machine.Position = new(0,0,30);
        Tick(0);
        reads = Camera.Reads;
        begin = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 256; ++i)
        {
            Tick(2);
            Rotate(cutter,Axis,5,machine);
            Rotate(cutter,Axis,7,machine);
            Tick(0);
            Tick(0);
            Rotate(cutter,Axis,1,machine);
        }
        bytes = GC.GetAllocatedBytesForCurrentThread() - begin;
        Check(bytes == 0 && Camera.Reads == reads + 256 && cutter.Turn == 1624 + 256*13 && !detail.Active,
            "comparison windows changed motion, camera reads or allocations");
        Check((bool)Detail.GetField("ready", Flags).GetValue(null), "comparison unpatched the wrappers");
        SideViews();
        Console.WriteLine($"PASS 65,536 steady hidden fan requests, {bytes} managed bytes. Main-thread GPU hints, fail-open probe.");
        Console.WriteLine("PASS visible, near, rear, occluded, pooled, dismantled, F8, recovery and unload.");
        Console.WriteLine("PASS hidden rotation ≤31/120 moderate, ≤16/120 aggressive, full angle conserved. Visible 120/120.");
    }
}
'@ | Set-Content -LiteralPath (Join-Path $scratch 'Tests.cs') -Encoding utf8
Push-Location -LiteralPath $scratch
try {
    dotnet restore MachineDetailChecks.csproj --configfile NuGet.Config --verbosity quiet
    if ($LASTEXITCODE) { throw 'Offline SDK restore failed.' }
    dotnet run --project MachineDetailChecks.csproj -c Release --no-restore "-p:BepCore=$GamePath\BepInEx\core" -- "$GamePath\rocketstation_Data\Managed\Assembly-CSharp.dll"
    if ($LASTEXITCODE) { throw 'Machine detail checks failed.' }
} finally { Pop-Location }
