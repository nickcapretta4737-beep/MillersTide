# Exercise the batch cache and instruction rewrite against simulated native draws.
$ErrorActionPreference = 'Stop'
$client = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$scratch = Join-Path $client 'obj/batchdetail-tests'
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
    <Compile Include="../../BatchDetail.cs" />
    <Compile Include="Tests.cs" />
  </ItemGroup>
</Project>
'@ | Set-Content -LiteralPath (Join-Path $scratch 'BatchDetailChecks.csproj') -Encoding utf8
@'
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using ComputeShaders;
using UnityEngine;
using HarmonyLib;

namespace UnityEngine
{
    internal class Camera
    {
        public bool isActiveAndEnabled = true;
        public static implicit operator bool(Camera c) => c != null;
    }
    internal record struct Vector4(float x, float y, float z, float w);
    internal struct Matrix4x4 {}
    internal static class Graphics { public static void DrawMeshInstanced(object mesh, int sub, object mat,
        object matrices, MaterialPropertyBlock block, int shadows) {} }
    internal class MaterialPropertyBlock
    {
        public int Writes;
        public bool Fault;
        public float Float, Last;
        public Vector4 Vector;
        public void SetFloatArray(int key, float[] values)
        {
            if (Fault) throw new InvalidOperationException();
            Float = values[0]; Last = values[^1]; ++Writes;
        }
        public void SetVectorArray(int key, Vector4[] values) { Vector = values[0]; ++Writes; }
    }
}
namespace Rendering
{
    internal class DrawCall
    {
        private static MaterialPropertyBlock _materialPropertyBlock = new();
        public void Draw() {}
        public void Register() {}
        public void Deregister() {}
        public void SetFloat(Matrix4x4 matrix, int propertyID, float value) {}
        public void SetVector(Matrix4x4 matrix, int propertyID, Vector4 value) {}
        public void UnexpectedSetter(Matrix4x4 matrix, long propertyID, Vector4 value) {}
        private float[] GetFloatPropertyList() => null;
        private Vector4[] GetVectorPropertyList() => null;
    }
}
namespace HarmonyLib
{
    internal static class AccessTools
    {
        public static MethodInfo Method(Type t, string name) => t.GetMethod(name,
            BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public);
    }
    internal class CodeInstruction(MemberInfo method)
    {
        public object operand = method;
        public OpCode opcode = OpCodes.Callvirt;
    }
    internal record HarmonyMethod(MethodInfo Method);
    internal record Patches(string[] Owners);
    internal class Harmony(string id)
    {
        public static bool Conflict, Unknown;
        public static int Removals, Inspections;
        public static readonly Dictionary<string, Action<int>> Hooks = new();
        public static Action<MaterialPropertyBlock,int,float[]> Floats;
        public static Action<MaterialPropertyBlock,int,Vector4[]> Vectors;
        public static Patches GetPatchInfo(MethodInfo method)
        {
            ++Inspections;
            return Conflict ? new(["another.mod"]) : null;
        }
        public void UnpatchSelf() { ++Removals; Hooks.Clear(); }
        public void Patch(MethodInfo method, HarmonyMethod prefix = null, HarmonyMethod transpiler = null)
        {
            if (id == "") throw new Exception();
            if (prefix != null)
            {
                if (method.Name.StartsWith("Set"))
                {
                    Tests.Check(prefix.Method.GetParameters()[0].Name == "__1", "native property argument");
                    Hooks.Add(method.Name, prefix.Method.CreateDelegate<Action<int>>());
                }
                else
                {
                    var change = prefix.Method.CreateDelegate<Action>();
                    Hooks.Add(method.Name, _ => change());
                }
                return;
            }
            var draw = AccessTools.Method(typeof(Graphics), "DrawMeshInstanced");
            var field = typeof(Rendering.DrawCall).GetField("_materialPropertyBlock", BindingFlags.NonPublic | BindingFlags.Static);
            var input = new List<CodeInstruction> {
                new(field) { opcode = OpCodes.Ldsfld },
                new(AccessTools.Method(typeof(MaterialPropertyBlock), "SetFloatArray")),
                new(field) { opcode = OpCodes.Ldsfld },
                new(AccessTools.Method(typeof(MaterialPropertyBlock), "SetVectorArray")),
                new(field) { opcode = OpCodes.Ldsfld },
                new(draw)
            };
            if (Unknown) input.Add(new(draw));
            var patch = transpiler.Method.CreateDelegate<Func<IEnumerable<CodeInstruction>,IEnumerable<CodeInstruction>>>();
            var result = new List<CodeInstruction>(patch(input));
            Tests.Check(result.Count == input.Count && ReferenceEquals(result[5].operand, draw), "original draw preserved");
            if (Unknown)
            {
                Tests.Check(result[1].opcode == OpCodes.Callvirt && result[3].opcode == OpCodes.Callvirt, "unknown IL untouched");
                return;
            }
            Tests.Check(result[1].opcode == OpCodes.Call && result[3].opcode == OpCodes.Call, "replace both array setters");
            Floats = ((MethodInfo)result[1].operand).CreateDelegate<Action<MaterialPropertyBlock,int,float[]>>();
            Vectors = ((MethodInfo)result[3].operand).CreateDelegate<Action<MaterialPropertyBlock,int,Vector4[]>>();
        }
    }
}
internal static class Tests
{
    private static int checks;
    public static void Check(bool ok, string name) { if (!ok) throw new Exception(name); ++checks; }
    private static void Main()
    {
        var camera = new Camera();
        var block = new MaterialPropertyBlock();
        var known = typeof(BatchDetail).GetMethod("KnownSetter", BindingFlags.NonPublic | BindingFlags.Static)
            .CreateDelegate<Func<MethodInfo,Type,bool>>();
        Check(!known(typeof(Rendering.DrawCall).GetMethod("UnexpectedSetter"), typeof(Vector4)), "unknown setter rejected");
        Harmony.Conflict = true;
        var cache = new BatchDetail();
        cache.Tick(camera, 1);
        Check(!cache.Active && Harmony.Hooks.Count == 0, "foreign patches keep native rendering");
        Harmony.Conflict = false;
        Harmony.Unknown = true;
        new BatchDetail().Tick(camera, 1);
        Check(Harmony.Removals == 1 && Harmony.Hooks.Count == 0, "unrecognized build cleaned up");
        Harmony.Unknown = false;
        cache = new BatchDetail();
        cache.Tick(camera, 1);
        Check(Harmony.Hooks.Count == 4 && !cache.Active, "four invalidators without false activity");
        var write = Harmony.Floats;
        var vector = Harmony.Vectors;
        float[] values = [1f,2f];
        Vector4[] vectors = [new(1,2,3,4)];
        write(block, 1, values);
        vector(block, 2, vectors);
        write(block, 1, values);
        vector(block, 2, vectors);
        Check(block.Writes == 2 && cache.Active && cache.Status.Contains("2"), "identity reuse per key");
        foreach (string name in new[] { "Register", "Deregister", "SetFloat", "SetVector" })
        {
            Harmony.Hooks[name](name == "SetFloat" ? 1 : 2);
            if (name != "SetVector") values[0] += 1f;
            if (name != "SetFloat") vectors[0].x += 3f;
            write(block, 1, values);
            vector(block, 2, vectors);
            Check(block.Float == values[0] && block.Vector == vectors[0], "fresh data after " + name);
        }
        int before = block.Writes;
        write(block, 1, [values[0], 1f]);
        Check(block.Writes == before + 1 && block.Last == 1f, "unused tails must match");
        write(block, 1, [0f]);
        write(block, 1, [-0f]);
        Check(BitConverter.SingleToInt32Bits(block.Float) == int.MinValue, "signed zero");
        write(block, 1, [float.NaN]);
        float otherNan = BitConverter.Int32BitsToSingle(0x7fc00001);
        write(block, 1, [otherNan]);
        Check(BitConverter.SingleToInt32Bits(block.Float) == 0x7fc00001, "NaN payloads");
        var other = new MaterialPropertyBlock();
        write(other, 1, values);
        Check(other.Writes == 1, "replacement native block");
        other.Fault = true;
        try { write(other, 3, values); } catch (InvalidOperationException) {}
        other.Fault = false;
        write(other, 3, values);
        Check(other.Writes == 2, "native failure never cached");
        cache.Reset();
        write(other, 3, values);
        write(other, 3, values);
        Check(other.Writes == 4 && !cache.Active, "disabled uses native writes");

        int inspections = Harmony.Inspections;
        long baseline = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 80; ++i)
        {
            cache.Tick(camera, 0);
            values[0] = i;
            write(block, 1, values);
            write(block, 1, values);
            values[0] = i + 1;
            cache.Tick(camera, 2);
            int old = block.Writes;
            write(block, 1, values);
            write(block, 1, values);
            if (block.Writes != old+1 || block.Float != i+1) throw new Exception("comparison left stale block");
        }
        long toggleBytes = GC.GetAllocatedBytesForCurrentThread() - baseline;
        Check(toggleBytes == 0 && Harmony.Inspections == inspections && Harmony.Removals == 1,
            "automatic comparisons caused allocations, inspection or detours");
        cache.Reset();

        // A changing device must not evict unrelated static pipe/cable uploads.
        // The previous whole-block invalidation is also exercised as a control.
        var still = new Vector4[192][];
        for (int i = 0; i < still.Length; ++i) still[i] = new Vector4[1023];
        int DynamicRun(int frames, Action<int> changed, out long allocated)
        {
            int initial = block.Writes;
            long allocationStart = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < frames; ++i)
            {
                cache.Tick(camera, 2);
                changed(3);
                values[0] = i;
                write(block, 3, values);
                if (block.Float != i) throw new Exception("missed changed property");
                foreach (var data in still)
                {
                    vector(block, 8, data);
                    if (block.Vector != data[0]) throw new Exception("wrong static property");
                }
            }
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocationStart;
            return block.Writes - initial - frames;
        }
        int control = DynamicRun(120, Harmony.Hooks["Register"], out _);
        DynamicRun(24, Harmony.Hooks["SetFloat"], out _);
        int optimized = DynamicRun(120, Harmony.Hooks["SetFloat"], out long steadyBytes);
        Check(optimized * 10 < control && steadyBytes == 0, "changing float retained static aliases");
        Console.WriteLine($"Mixed scene over 120 frames: {control} → {optimized} static uploads, {steadyBytes} managed bytes after warmup.");
        Harmony.Hooks["SetVector"](8);
        still[1][0].x = 123;
        vector(block, 8, still[0]);
        vector(block, 8, still[1]);
        Check(block.Vector.x == 123, "a mutated alias must upload");
        int writes = block.Writes;
        write(block, 8, values);
        vector(block, 8, still[1]);
        Check(block.Writes == writes + 2, "kind changes on one property always upload");
        cache.Reset();

        // 192 distinct groups, each with its own 1,023-element vector array.
        // Every twelfth group uses a different value. Verify every single draw.
        var groups = new Vector4[192][];
        for (int i = 0; i < groups.Length; ++i)
        {
            groups[i] = new Vector4[1023];
            groups[i][0].x = i % 12 == 0 ? i + 1 : 0;
        }
        void Run(int frames)
        {
            for (int f = 0; f < frames; ++f)
            {
                cache.Tick(camera, 2);
                foreach (var group in groups)
                {
                    vector(block, 9, group);
                    if (block.Vector != group[0]) throw new Exception("incorrect upload");
                }
            }
        }
        Run(8);
        before = block.Writes;
        long start = GC.GetAllocatedBytesForCurrentThread();
        Run(150);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        int actual = block.Writes - before;
        Check(bytes == 0, "steady cache allocated " + bytes + " bytes");
        Check(actual < 150 * groups.Length / 2 && actual >= 32 * 150, "varied repeated groups");
        Console.WriteLine($"Repeated groups used {actual} of {150 * groups.Length} uploads, {bytes} managed bytes after warmup.");
        Harmony.Hooks["SetVector"](9);
        for (int i = 0; i < groups.Length; ++i) groups[i][0].x = i;
        before = block.Writes;
        Run(15);
        Check(block.Writes - before == groups.Length * 15, "different arrays all uploaded");
        for (int i = 0; i < 200; ++i) write(block, i, values);
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var slots = (System.Collections.IDictionary)typeof(BatchDetail).GetField("slots",flags).GetValue(cache);
        Check(slots.Count <= 64, "bounded slots");
        var countField = typeof(BatchDetail).GetField("aliasCount",flags);
        int Aliases() => (int)countField.GetValue(cache);
        for (int pass = 0; pass < 40; pass++)
        {
            cache.Tick(camera, 2);
            int count = Aliases();
            for (int n = 0; n < 100; ++n) write(block, 1, [15f]);
            Check(Aliases() - count <= 16, "Performance comparison budget");
        }
        Check(Aliases() == 512, "cache bounded across frames");
        for (int pass = 0; pass < 12; pass++)
        {
            cache.Tick(camera, 1);
            int count = Aliases();
            for (int n = 0; n < 100; ++n) write(block, 1, [15f]);
            Check(Aliases() - count <= 16, "Balanced comparison budget");
        }
        Check(Aliases() == 128, "moderate cache bounded across frames");
        var mutate = Harmony.Hooks["SetFloat"];
        before = block.Writes;
        cache.Tick(camera, 2);
        start = GC.GetAllocatedBytesForCurrentThread();
        for (int n = 0; n < 5000; ++n)
        {
            mutate(4);
            values[0] = n;
            write(block, 4, values);
            if (block.Float != n) throw new Exception("mutation not applied");
        }
        bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Check(bytes == 0 && block.Writes == before + 5000 && Aliases() == 128,
            "interleaved edits should preserve other properties without allocation");
        cache.Tick(camera, 2);
        before = block.Writes;
        write(block, 4, values);
        write(block, 4, values);
        Check(block.Writes == before + 1, "resume after interleaved edits");
        Run(62);
        Check(slots.Count==0 && Aliases()==0 && !cache.Active, "go idle after no reuse");
        before=block.Writes;
        write(block,1,values);
        write(block,1,values);
        Check(block.Writes==before+2,"pass through during cooldown");
        cache.Tick(camera, 0);
        cache.Tick(camera, 2);
        before = block.Writes;
        write(block, 1, values);
        write(block, 1, values);
        Check(block.Writes == before + 2, "comparison preserves the no-reuse cooldown");
        for (int n=0; n<310; ++n) cache.Tick(camera,1);
        write(block,1,values);
        write(block,1,values);
        Check(cache.Active,"retry after cooldown");
        camera.isActiveAndEnabled = false;
        cache.Tick(camera, 1);
        Check(!cache.Active && slots.Count == 0, "camera deactivation");
        camera.isActiveAndEnabled = true;
        cache.Tick(camera, 1);
        var thread = new Thread(() => Harmony.Hooks["Register"](0));
        thread.Start();
        thread.Join();
        before = block.Writes;
        write(block, 1, values);
        write(block, 1, values);
        Check(block.Writes == before + 2 && !cache.Active, "foreign thread fails open");
        BatchDetail.Unpatch();
        BatchDetail.Unpatch();
        Check(Harmony.Hooks.Count == 0 && Harmony.Removals == 2, "idempotent unpatch");
        Console.WriteLine($"{checks} batch detail checks passed.");
    }
}
'@ | Set-Content -LiteralPath (Join-Path $scratch 'Tests.cs') -Encoding utf8
Push-Location -LiteralPath $scratch
try {
    dotnet restore BatchDetailChecks.csproj --configfile NuGet.Config --verbosity quiet
    if ($LASTEXITCODE) { throw 'Offline SDK restore failed.' }
    dotnet run --project BatchDetailChecks.csproj -c Release --no-restore
    if ($LASTEXITCODE) { throw 'Batch detail checks failed.' }
} finally { Pop-Location }
