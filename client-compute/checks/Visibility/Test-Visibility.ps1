# Run the production visibility scheduler with an isolated camera, raycasts and
# a gated worker. The shader itself is exercised by the D3D11 kernel checks.
$ErrorActionPreference = 'Stop'
$client = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$scratch = Join-Path $client 'obj/visibility-tests'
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
    <Compile Include="../../VisibilityGrid.cs" />
    <Compile Include="Tests.cs" />
  </ItemGroup>
</Project>
'@ | Set-Content -LiteralPath (Join-Path $scratch 'VisibilityChecks.csproj') -Encoding utf8
@'
using System;
using System.Collections.Concurrent;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Assets.Scripts.Objects;
using ComputeShaders;
using Objects.Structures;
using UnityEngine;

internal static class Probe
{
    private static readonly int Main = Environment.CurrentManagedThreadId;
    internal static readonly ManualResetEventSlim Continue = new(true);
    internal static readonly ConcurrentQueue<string> Errors = new();
    internal static int Opens, Runs, Disposals, Rays, CameraReads;
    internal static volatile bool Fail;
    internal static Vector4[] Last;
    internal static void OnThread(bool main)
    {
        if (main != (Environment.CurrentManagedThreadId == Main))
            Errors.Enqueue(main ? "Unity access on worker" : "GPU access on main thread");
    }
}
namespace UnityEngine
{
    internal readonly record struct Vector3(float x, float y, float z)
    {
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x+b.x, a.y+b.y, a.z+b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x-b.x, a.y-b.y, a.z-b.z);
        public static Vector3 operator *(Vector3 a, float n) => new(a.x*n, a.y*n, a.z*n);
        public static float Dot(Vector3 a, Vector3 b) => a.x*b.x + a.y*b.y + a.z*b.z;
        public float sqrMagnitude => Dot(this, this);
    }
    internal record struct Vector4(float x, float y, float z, float w)
    {
        public static implicit operator Vector4(Vector3 v) => new(v.x,v.y,v.z,0);
        public float this[int i]
        {
            get => i switch { 0 => x, 1 => y, 2 => z, 3 => w, _ => throw new IndexOutOfRangeException() };
            set
            {
                switch (i) {
                    case 0: x = value; break;
                    case 1: y = value; break;
                    case 2: z = value; break;
                    case 3: w = value; break;
                    default: throw new IndexOutOfRangeException();
                }
            }
        }
    }
    internal static class Time
    {
        internal static float Now;
        internal static float unscaledTime { get { Probe.OnThread(true); return Now; } }
    }
    internal static class Mathf { internal static float Tan(float n) => MathF.Tan(n); }
    internal class Transform
    {
        internal Vector3 position = new(5, 2, -7), right = new(1,0,0), up = new(0,1,0), forward = new(0,0,1);
    }
    internal sealed class Camera : Transform
    {
        internal float fieldOfView = 90, aspect = 1.5f;
        internal Transform transform { get { Probe.OnThread(true); Probe.CameraReads++; return this; } }
    }
    internal sealed class Collider
    {
        internal int layer;
        internal Thing Item;
        internal Collider gameObject => this;
        public static implicit operator bool(Collider item) => item != null;
    }
    internal enum QueryTriggerInteraction { Ignore }
    internal record struct RaycastHit(Collider collider, Vector3 point);
    internal static class Physics
    {
        internal const int DefaultRaycastLayers = -5;
        internal static bool Open;
        internal static readonly Vector3[] Directions = new Vector3[48];
        internal static bool Raycast(Vector3 eye, Vector3 ray, out RaycastHit hit, float range, int mask,
            QueryTriggerInteraction triggers)
        {
            Probe.OnThread(true);
            if (range != 60 || mask != DefaultRaycastLayers || triggers != QueryTriggerInteraction.Ignore)
                throw new Exception("unexpected raycast settings");
            int i = Probe.Rays++ % 48;
            Directions[i] = ray;
            Thing item = i switch {
                0 => null,
                1 => new Frame { PrefabName = "StructureFrameIron" },
                2 => new Wall { PrefabName = "StructureWallIron" },
                3 => new Wall { PrefabName = "StructureWallGlass" },
                4 => new Wall { IsCursor = true },
                5 => new Wall { IsBeingDestroyed = true },
                6 => new Wall { IsStructureCompleted = false },
                7 => new Structure { PrefabName = "StructureWall" },
                8 => new Thing(),
                9 => null,
                12 => new Frame { PrefabName = "StructureFrame" },
                13 => new Wall { PrefabName = "StructureWallSteel" },
                _ => new Wall()
            };
            var collider = i == 10 ? null : new Collider { Item = item, layer = i == 0 ? (int)Layers.Terrain : 0 };
            hit = new(collider, eye + ray * 10);
            // A gap in just one of the four central samples should reveal the cell.
            return i != 11 && !(Open && i == 19);
        }
    }
}
namespace Assets.Scripts.Objects
{
    internal enum Layers { Terrain = 12 }
    internal class Thing
    {
        internal static bool TryFind(Collider hit, out Thing item)
        {
            Probe.OnThread(true);
            item = hit.Item;
            return item != null;
        }
    }
    internal class Structure : Thing
    {
        internal bool IsCursor, IsBeingDestroyed, IsStructureCompleted = true;
        internal string PrefabName = "StructureWall";
    }
    internal sealed class Wall : Structure { }
}
namespace Assets.Scripts.Objects.Structures { }
namespace Objects.Structures { internal sealed class Frame : Structure { } }
namespace ComputeShaders
{
    internal sealed class ComputeDevice : IDisposable
    {
        private int busy, disposed;
        internal void Open(int driver)
        {
            Probe.OnThread(false);
            if (driver != 1) Probe.Errors.Enqueue("unexpected driver");
            Interlocked.Increment(ref Probe.Opens);
        }
        internal double Run(int pass, int quality, int width, int height, Vector4[] args, byte[] bytes)
        {
            Probe.OnThread(false);
            if (Interlocked.Exchange(ref busy, 1) != 0 || disposed != 0) Probe.Errors.Enqueue("device overlap");
            try
            {
                if (pass != 60 || quality != 1 || width != 128 || height != 64 ||
                    bytes.Length != 32768 || args.Length != 15) throw new Exception("visibility dispatch layout");
                Array.Clear(bytes);
                Interlocked.Increment(ref Probe.Runs);
                if (!Probe.Continue.Wait(5000)) Probe.Errors.Enqueue("main thread blocked on visibility");
                if (Probe.Fail) throw new InvalidOperationException("delayed visibility failure");
                Probe.Last = (Vector4[])args.Clone();
                // Test two known cells and both nonzero classifications. One
                // is behind the four central depth samples, the other offscreen.
                if (args[7].w > 0 && args[8].x > 0 && args[9].w > 0 && args[10].x > 0)
                    bytes[16 + 32*16 + 1024*24] = 2;
                bytes[1 + 32*14 + 1024*17] = 1;
                return .1;
            }
            finally { Volatile.Write(ref busy, 0); }
        }
        public void Dispose()
        {
            Probe.OnThread(false);
            if (Volatile.Read(ref busy) != 0 || Interlocked.Exchange(ref disposed, 1) != 0)
                Probe.Errors.Enqueue("early or duplicate disposal");
            Interlocked.Increment(ref Probe.Disposals);
        }
    }
}
internal static class Tests
{
    private static readonly Camera camera = new();
    private static readonly VisibilityGrid grid = new();
    private static readonly Vector3 home = camera.position, hidden = home + new Vector3(2,2,34);
    private static int checks;
    private static void Require(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        ++checks;
    }
    private static void Until(Func<bool> ready, string name) => Require(SpinWait.SpinUntil(ready, 3000), name);
    private static void Step(int requests = 24, float dt = .01f, bool enabled = true)
    {
        int before = Probe.Rays;
        Time.Now += dt;
        for (int i = 0; i < requests; ++i) grid.Hidden(default);
        grid.Tick(camera, enabled);
        if (Probe.Rays - before > 4) throw new Exception("exceeded per-frame probe budget");
    }
    private static void Frames(int count, int requests = 24)
    {
        for (int i = 0; i < count; ++i) Step(requests);
    }
    // Synchronize the test with the actual production task, without a
    // wall-clock sleep or increasing the simulated age of its result.
    private static Task Pending()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var job = typeof(VisibilityGrid).GetField("job", flags).GetValue(grid);
        return (Task)job.GetType().GetField("Pending", flags).GetValue(job);
    }
    private static void Complete(float dt = 0)
    {
        var pending = Pending();
        Probe.Continue.Set();
        Until(() => pending.IsCompleted, "worker finished");
        Step(dt:dt);
    }
    private static void Clean()
    {
        grid.Reset();
        grid.Reset();
        Until(() => Volatile.Read(ref Probe.Disposals) == Volatile.Read(ref Probe.Opens), "all devices disposed");
        Require(!grid.Active && !grid.Hidden(hidden), "reset drops lookup");
        grid.Reset();
        Require(Probe.Errors.IsEmpty, string.Join(", ", Probe.Errors));
    }
    private static void DemandAndReveal()
    {
        Frames(100, 23);
        Frames(5);
        Step(0);
        Require(Probe.Rays == 0 && Probe.Opens == 0 && Probe.CameraReads == 0, "sparse and interrupted demand");
        Probe.Continue.Reset();
        Frames(6);
        Require(Probe.Rays == 0 && Probe.CameraReads == 1, "sustained demand starts camera sample");
        Frames(11);
        Require(Probe.Rays == 44 && Probe.Runs == 0, "incomplete probe set");
        Step();
        Until(() => Volatile.Read(ref Probe.Runs) == 1, "first dispatch");
        Frames(5);
        Require(Probe.Rays == 48 && Probe.Opens == 1 && !grid.Hidden(hidden), "no queue or incomplete data");
        Complete();
        var args = Probe.Last;
        Require(Math.Abs(args[0].w - 1.5f) < .001f && Math.Abs(args[1].w - 1) < .001f &&
            args[0].x == 1 && args[1].y == 1 && args[2].z == 1, "camera basis and aspect");
        for (int i = 0; i < 48; ++i)
        {
            var ray = Physics.Directions[i];
            Require(Math.Abs(ray.x - (i%8 * 3f/7 - 1.5f)) < .001f &&
                Math.Abs(ray.y - (i/8 * .4f - 1)) < .001f && ray.z == 1, "ray order " + i);
            Require(args[3 + i/4][i%4] == (i is >= 3 and <= 11 ? 0 : 10), "solid classification " + i);
        }
        Require(!grid.Active && grid.Hidden(hidden) && grid.Active, "only count applied hints");
        Require(grid.Hidden(home + new Vector3(-58,-6,6)) && !grid.Hidden(home + new Vector3(6,2,34)),
            "offscreen marker and adjacent clear cell");
        foreach (var p in new[] { new Vector3(64,2,34), new Vector3(2,-64,34), new Vector3(2,2,64),
            new Vector3(float.NaN,2,34), new Vector3(2,2,float.PositiveInfinity) })
            Require(!grid.Hidden(home + p), "outside grid");
        camera.position = home + new Vector3(.81f,0,0);
        Step(dt:0);
        Require(!grid.Hidden(hidden) && !grid.Active, "translation invalidates grid");
        camera.position = home;
        camera.forward = new(1,0,0);
        Step(dt:0);
        Require(!grid.Hidden(hidden), "turn invalidates grid");
        camera.forward = new(0,0,1);
        camera.up = new(1,0,0);
        Step(dt:0);
        Require(!grid.Hidden(hidden), "roll invalidates grid");
        camera.up = new(0,1,0);
        camera.fieldOfView = 70;
        Step(dt:0);
        Require(!grid.Hidden(hidden), "FOV invalidates grid");
        camera.fieldOfView = 90;
        camera.aspect = 2;
        Step(dt:0);
        Require(!grid.Hidden(hidden), "aspect invalidates grid");
        camera.aspect = 1.5f;
        Physics.Open = true;
        Probe.Continue.Reset();
        Step(dt:.31f);
        Frames(12);
        Until(() => Volatile.Read(ref Probe.Runs) == 2, "second dispatch");
        Require(Probe.Opens == 1 && grid.Hidden(hidden), "front buffer survives in-flight refresh");
        Complete();
        Require(Probe.Last[7].w == 0 && !grid.Hidden(hidden), "doorway revealed by new grid");
        Physics.Open = false;
        Step(0);
        Require(!grid.Active && !grid.Hidden(home + new Vector3(-58,-6,6)), "sparse demand stops hints");
        Require(Probe.Disposals == 0, "brief idle keeps device");
        Step(0, 3.1f);
        Until(() => Volatile.Read(ref Probe.Disposals) == 1, "long idle releases device");
        Clean();
    }
    private static void SurveyPacing()
    {
        int rays = Probe.Rays, runs = Probe.Runs, reads = Probe.CameraReads, opens = Probe.Opens;
        // At 17 FPS the 12th group would fit but its first possible readback would not.
        foreach (int fps in new[] { 15, 17 })
            for (int i = 0; i < 180; ++i) Step(dt:1f/fps);
        Require(Probe.Rays == rays && Probe.CameraReads == reads && Probe.Opens == opens &&
            Probe.Runs == runs && !grid.Active, "skip surveys that cannot finish before expiry");

        for (int i = 0; i < 18; ++i) Step(dt:1f/120);
        Complete(1f/120);
        Require(Probe.Rays == rays + 48 && Probe.Runs == runs + 1 && grid.Hidden(hidden) && grid.Active,
            "120 FPS recovery publishes a fresh grid");
        Clean();

        foreach (int fps in new[] { 15, 17 })
        {
            rays = Probe.Rays;
            runs = Probe.Runs;
            Frames(6);
            // Force a drop just after the camera sample. Expiry can happen
            // while collecting rays (15) or after submitting work (17).
            for (int i = 0; i < 12; ++i) Step(dt:1f/fps);
            if (fps == 17) Complete(1f/fps);
            for (int i = 0; i < 180; ++i) Step(dt:1f/fps);
            Require(Probe.Rays <= rays + 48 && Probe.Runs == runs + (fps == 17 ? 1 : 0) &&
                !grid.Hidden(hidden) && !grid.Active, "expired first survey stops further work at " + fps + " FPS");
            Until(() => Volatile.Read(ref Probe.Opens) == Volatile.Read(ref Probe.Disposals),
                "release an idle device after frame rate drops");
            Clean();
        }
    }
    private static void Stale()
    {
        int runs = Probe.Runs, rays = Probe.Rays;
        Frames(7);
        camera.position = home + new Vector3(0,1,0);
        Step();
        Require(Probe.Rays == rays + 4 && Probe.Runs == runs, "discard mixed pose before dispatch");
        camera.position = home;
        Clean();
        Probe.Continue.Reset();
        Frames(18);
        Until(() => Volatile.Read(ref Probe.Runs) == runs + 1, "delayed dispatch");
        Step(dt:.8f);
        Complete();
        Require(!grid.Hidden(hidden), "stale completion ignored");
        Clean();
        Frames(18);
        Complete();
        Require(grid.Hidden(hidden), "fresh grid");
        Step(dt:.8f);
        Require(!grid.Hidden(hidden) && !grid.Active, "expire published grid");
        Clean();
        Probe.Continue.Reset();
        Frames(18);
        camera.position = home + new Vector3(0,2,0);
        Complete();
        Require(!grid.Hidden(hidden), "moved completion ignored");
        camera.position = home;
        Clean();
    }
    private static void DelayedCleanup()
    {
        int runs = Probe.Runs, disposed = Probe.Disposals;
        Probe.Continue.Reset();
        Frames(18);
        Until(() => Volatile.Read(ref Probe.Runs) == runs + 1, "dispatch pending on disable");
        var task = Pending();
        Step(enabled:false);
        grid.Reset();
        Require(!task.IsCompleted && Probe.Disposals == disposed && !grid.Hidden(hidden), "disable never waits or disposes early");
        Probe.Fail = true;
        Probe.Continue.Set();
        Until(() => Volatile.Read(ref Probe.Disposals) == disposed + 1, "late failure safely disposed");
        Require(task.IsFaulted && !grid.Active, "late failed result not published");
        Probe.Fail = false;
        Clean();
        Frames(18);
        Complete();
        Require(grid.Hidden(hidden), "new scene can start after delayed cleanup");
        Step(enabled:false);
        Require(!grid.Hidden(hidden) && !grid.Active, "disable clears published data");
        Clean();
    }
    private static void Main()
    {
        Probe.OnThread(true);
        try
        {
            DemandAndReveal();
            SurveyPacing();
            Stale();
            DelayedCleanup();
            Frames(18);
            Complete();
            Step(dt:1.1f);
            Step(dt:1.1f);
            int rays=Probe.Rays;
            Frames(100);
            Require(Probe.Rays==rays && !grid.Active,"no hits pauses surveys");
            Step(dt:5.1f);
            Frames(7);
            Require(Probe.Rays>rays,"retry after idle backoff");
            Clean();
            Console.WriteLine($"{checks} visibility checks passed, {Probe.Runs} dispatches and {Probe.Disposals} device releases.");
        }
        finally { Probe.Continue.Set(); grid.Reset(); }
    }
}
'@ | Set-Content -LiteralPath (Join-Path $scratch 'Tests.cs') -Encoding utf8
Push-Location -LiteralPath $scratch
try {
    dotnet restore VisibilityChecks.csproj --configfile NuGet.Config --verbosity quiet
    if ($LASTEXITCODE) { throw 'Offline SDK restore failed.' }
    dotnet run --project VisibilityChecks.csproj -c Release --no-restore
    if ($LASTEXITCODE) { throw 'Visibility checks failed.' }
} finally { Pop-Location }
