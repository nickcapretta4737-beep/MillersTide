using MillersTide;
using Assets.Scripts.Networking;
using UnityEngine;
using Util.Commands;
using Unity.Profiling;

static void Require(bool ok, string message)
{
    if (!ok) throw new Exception(message);
}

var sampler = new TidePerformance();
Time.unscaledDeltaTime = .025f;
for (int i = 0; i < 790; i++) sampler.Tick(true);
Require(TidePerformance.Stamp() == 0 && Debug.Reports.Count == 0, "Included startup");
for (int i = 0; i < 430; i++) sampler.Tick(true);
Require(Debug.Reports.Count == 1 && Debug.Reports[0].Contains("40 FPS") &&
    Debug.Reports[0].Contains("p99 25.00 ms, 0.0% within 90 FPS budget") &&
    Debug.Reports[0].Contains("p95 25.00 ms") && Debug.Reports[0].Contains("GPU timing unavailable"), "Timing accuracy");
for (int i = 0; i < 5000; i++) sampler.Tick(true);
Require(Debug.Reports.Count == 1 && TidePerformance.Stamp() == 0, "Unexpected extra capture");
Require(!Debug.Reports[0].Contains("draw calls"), "Reported missing render statistics as zero");
var command = CommandLine.CommandsMap["tideperf"];
ProfilerRecorder.Available = true;
FrameTimingManager.Available = true;
Time.unscaledDeltaTime = .01f;
Require(command.Execute([]).Contains("40 FPS") && command.Execute([]).Contains("already"), "Repeat request");
sampler.Tick(true);
Require(TidePerformance.Stamp() != 0 && ProfilerRecorder.Live == 2, "Missing CPU probe or render counters");
sampler.Tick(false);
Require(TidePerformance.Stamp() == 0 && ProfilerRecorder.Live == 0, "Paused probe");
sampler.Tick(true); // The first frame after unpausing starts a fresh sample.
for (int i = 0; i < 1010; i++)
{
    sampler.Tick(true, i < 200, i < 75);
    TidePerformance.RecordWind(i < 480, i >= 480 && i < 540 ? 1 : 0);
    TidePerformance.Mark(TidePerformance.Part.Sky, TidePerformance.Stamp());
}
Require(Debug.Reports.Count == 2 && Debug.Reports[1].Contains("100 FPS") &&
    Debug.Reports[1].Contains("514 draw calls/frame, 230000 triangles/frame") && ProfilerRecorder.Live == 0 &&
    Debug.Reports[1].Contains("linked 200/") && Debug.Reports[1].Contains("output 75/") &&
    Debug.Reports[1].Contains("Server wind 480/") && Debug.Reports[1].Contains("local rotor surveys 60") &&
    Debug.Reports[1].Contains("p99 10.00 ms, 100.0% within 90 FPS budget") &&
    Debug.Reports[1].Contains("GPU 7.50 ms") && Debug.Reports[1].Contains("sky "), "GPU timing or pause");
command.Execute([]);
sampler.Tick(true);
for (int i = 0; i < 1000; i++)
{
    Time.unscaledDeltaTime = i % 50 == 0 ? .05f : .01f;
    sampler.Tick(true);
}
Require(Debug.Reports.Count == 3 && Debug.Reports[2].Contains("p95 10.00 ms, p99 50.00 ms, 97.9% within 90 FPS budget"), "Missed periodic stalls");
sampler.ObserveWake(41, -.01);
sampler.ObserveWake(41, 5);
sampler.Tick(true);
Require(TidePerformance.Stamp() == 0, "Sampled before or too far after the wake");
for (int i = 0; i < 2100; i++)
{
    sampler.ObserveWake(41, .1);
    sampler.Tick(true);
    TidePerformance.Mark(TidePerformance.Part.Sweep, TidePerformance.Stamp());
}
Require(Debug.Reports.Count == 4 && Debug.Reports[3].Contains("after wave 41") &&
    Debug.Reports[3].Contains("linked 0/") && Debug.Reports[3].Contains("output 0/") &&
    Debug.Reports[3].Contains("wave impact ") && Debug.Reports[3].Contains("terrain refill "), "Wake sampling or duplicate pass");
command.Execute([]);
sampler.ObserveWake(42, .02);
for (int i = 0; i < 1010; i++) sampler.Tick(true);
Require(Debug.Reports.Count == 5 && !Debug.Reports[4].Contains("after wave"), "Manual capture overwritten");
sampler.ObserveWake(43, 2.5);
sampler.Tick(true);
sampler.Tick(false);
for (int i = 0; i < 1010; i++) sampler.Tick(true);
Require(Debug.Reports.Count == 6 && Debug.Reports[5].Contains("after wave 43"), "Interrupted wake capture");
void Play(int frames, int fps)
{
    Time.unscaledDeltaTime = 1f / fps;
    for (int i = 0; i < frames; ++i) sampler.Tick(true);
}
Play(350,106);
Play(70,69);
Play(300,106);
Require(TidePerformance.Stamp()==0, "Transient dip triggered a capture");
Play(250,69);
Require(TidePerformance.Stamp()!=0 && ProfilerRecorder.Live==2, "Missed drop while approaching a base");
sampler.Tick(false);
Require(TidePerformance.Stamp()==0 && ProfilerRecorder.Live==0, "Stale counters on interrupted dip");
Play(300,69);
Require(TidePerformance.Stamp()==0, "Compared different focus states");
Play(380,106);
Play(100,90);
Play(100,80);
Play(950,69);
Require(Debug.Reports.Count==7 && Debug.Reports[6].Contains("sustained drop from 106 FPS") &&
    Debug.Reports[6].Contains("69 FPS over") && Debug.Reports[6].Contains("rocket services ") &&
    ProfilerRecorder.Live==0, "Missing settled base sample");
Play(350,106);
Play(1400,56);
Require(Debug.Reports.Count==7 && TidePerformance.Stamp()==0, "Repeated base captures");
Console.WriteLine("PASS sustained base drop, single dip, focus loss, recorder cleanup, one sample per visit");
command.Execute([]);
sampler.Tick(true);
sampler.Leave();
Require(TidePerformance.Stamp() == 0 && CommandLine.CommandsMap.Count == 0 && ProfilerRecorder.Live == 0, "World exit");
sampler.ObserveWake(43, .01);
sampler.Tick(true);
Require(TidePerformance.Stamp() != 0, "Same pass in another save");
sampler.Leave();
CommandLine.CommandsMap.Add("tideperf", command);
var other = new TidePerformance();
other.Tick(true);
other.Leave();
Require(CommandLine.CommandsMap["tideperf"] == command, "Overwrote third-party command");
Console.WriteLine("PASS warmup, wake, 40 and 100 FPS, optional GPU timing, pause, manual sample, unload and command ownership");

var server = new TidePerformance();
var reports = Debug.Reports.Count;
long hz = System.Diagnostics.Stopwatch.Frequency;
void Frame(int frame, uint tick, bool wave = false)
{
    server.TickServer(true, frame * hz / 20, tick, 500, hz / 1000, wave);
    TidePerformance.RecordWind(false, 5);
}
NetworkManager.Samples = [
    new() { Name = "PrivatePlayer", AvgPing = 61, SendQueueBytes = 262144, Loss = .031f },
    new() { AvgPing = -1, SendQueueMsgs = 33 },
    new() { AvgPing = 35, SendQueueMsgs = 32 }
];
Frame(0, 0);
for (int i = 1; i <= 600; i++) Frame(i, (uint)(i / 10), i == 120);
Require(Debug.Reports.Count == reports + 1 && Debug.Reports[^1].Contains("60 of ~60") &&
    Debug.Reports[^1].Contains("room water 600.0 ms") && Debug.Reports[^1].Contains("wave yes") &&
    Debug.Reports[^1].Contains("3000 rotor surveys") && ProfilerRecorder.Live == 0,
    "Headless baseline included wrong process, interval or count");
Require(Debug.Reports[^1].Contains("2/3 links backed up") && Debug.Reports[^1].Contains("35-61 ms") &&
    Debug.Reports[^1].Contains("262144 B") && Debug.Reports[^1].Contains("3.1%") &&
    !Debug.Reports[^1].Contains("PrivatePlayer") && NetworkManager.Calls == 1, "Network sample or privacy");
NetworkManager.Samples = null;
for (int i = 601; i <= 3000; i++) Frame(i, 60 + (uint)((i-600) / 20));
Require(Debug.Reports.Count == reports + 2 && Debug.Reports[^1].Contains("30 of ~60") &&
    Debug.Reports[^1].Contains("wave no") && Debug.Reports[^1].Contains("No RocketNet") &&
    NetworkManager.Calls == 2, "Slow server interval, missing transport or log throttling");
NetworkManager.Samples = [];
for (int i = 3001; i <= 6000; i++) Frame(i, 180 + (uint)((i-3000) / 10));
Require(Debug.Reports.Count == reports + 2, "Healthy dedicated host spammed the log");
NetworkManager.Samples = [new() { AvgPing = -1, SendQueueBytes = 300000 }];
for (int i = 6001; i <= 6600; i++) Frame(i, 480 + (uint)((i-6000) / 10));
Require(Debug.Reports.Count == reports + 3 && Debug.Reports[^1].Contains("60 of ~60") &&
    Debug.Reports[^1].Contains("1/1 links backed up") && !Debug.Reports[^1].Contains("ping range"),
    "Delayed sends with normal simulation and no ping reading");
server.TickServer(false, 331*hz, 540, 500, 0, false);
Require(TidePerformance.Stamp() == 0, "Pause left server recording");
Frame(9000, 480);
Frame(9010, 1);
server.Leave();
Require(TidePerformance.Stamp() == 0 && ProfilerRecorder.Live == 0 && Debug.Reports.Count == reports + 3,
    "Pause, counter reset or exit reported false delay");
Console.WriteLine("PASS dedicated server baseline, slow simulation, rate limit, pause, tick reset and no graphics capture");

Require(!TideMistCulling.ClearOfWake(542 + 46 * 7.5f) && TideMistCulling.ClearOfWake(901), "Shore foam range");
Require(!TideMistCulling.ClearOfWake(1084 + 46 * 7.5f, 300f) && TideMistCulling.ClearOfWake(1443, 300f),
    "King Tide shore foam clipped or kept alive after receding");
foreach (float sign in new[] { -1f, 1f })
{
    Vector3 forward = new(sign,0,0), a = new(-sign,1,1), b = new(-sign,1,-1), c = new(-sign,-1,1), d = new(-sign,-1,-1);
    Require(TideMistCulling.LookingAway(forward,a,b,c,d), "Missed fully receding crest");
    Require(!TideMistCulling.LookingAway(forward,a,b,c,new(0,-1,-1)), "Clipped grazing ray");
    Require(!TideMistCulling.LookingAway(forward,a,b,forward,d), "Clipped wide camera");
    Require(!TideMistCulling.LookingAway(forward,forward,b,c,d), "Clipped off-centre camera");
    Require(!TideMistCulling.LookingAway(forward,a,forward,c,d), "Clipped corner");
}

// Side planes of a 90-degree view. The far plane should never cull
// distant spray, which is brought closer along the same rays.
Plane[] planes = [new(new(1,0,1),0), new(new(-1,0,1),0), new(new(0,1,1),0),
    new(new(0,-1,1),0), new(new(0,0,1),-.1f), new(new(0,0,-1),500)];
Require(!TideMistCulling.Outside(planes, new(0,0,4000), new(100,0,0), new(0,30,0)), "Compressed wave");
Require(!TideMistCulling.Outside(planes, new(110,0,100), new(22,0,0), new(0,10,0)), "Straddling plume");
Random rng = new(317);
float R(float scale) => scale * (rng.NextSingle() * 2 - 1);
Vector3 V(float scale) => new(R(scale), R(scale), R(scale));
int culled = 0;
for (int i = 0; i < 100000; ++i)
{
    Vector3 center = V(2200), w = V(110), h = V(31);
    if (!TideMistCulling.Outside(planes, center, w, h)) continue;
    culled++;
    bool rejected = false;
    for (int j = 0; j < 4; j++)
    {
        var p = planes[j];
        if (p.GetDistanceToPoint(center + w*.5f + h*.5f) < 0 &&
            p.GetDistanceToPoint(center + w*.5f - h*.5f) < 0 &&
            p.GetDistanceToPoint(center - w*.5f + h*.5f) < 0 &&
            p.GetDistanceToPoint(center - w*.5f - h*.5f) < 0) rejected = true;
    }
    Require(rejected, "Clipped a potentially visible quad");
}
Require(culled > 50000, "Ineffective mist culling");
Console.WriteLine($"PASS conservative side-plane test, {culled} of 100,000 random spray cards outside");
WaveCullChecks.Run();

namespace MillersTide
{
    internal static class TidePlugin
    {
        internal const string Version = "test";
        internal static bool IsWorldSession() => true;
    }
}
namespace Assets.Scripts { }
namespace Assets.Scripts.Networking
{
    internal static class NetworkManager
    {
        public const int MaxConnections = 64;
        public static int Calls;
        public struct NetClientSample
        {
            public int AvgPing;
            public string Name;
            public float Loss;
            public uint SendQueueMsgs;
            public ulong SendQueueBytes;
        }
        public static NetClientSample[] Samples;
        public static int SampleConnections(NetClientSample[] dst)
        {
            ++Calls;
            if (Samples == null) throw new NotSupportedException();
            Samples.CopyTo(dst, 0);
            return Samples.Length;
        }
    }
}
namespace Assets.Scripts.UI { }
namespace Util.Commands
{
    internal enum CommandScope { InGame }
    internal abstract class CommandBase
    {
        public abstract CommandScope Scope { get; }
        public abstract string HelpText { get; }
        public abstract string[] Arguments { get; }
        public abstract bool IsLaunchCmd { get; }
        public abstract string Execute(string[] args);
        protected bool EnforceScope(string key) => Scope == CommandScope.InGame;
    }
    internal static class CommandLine
    {
        internal static Dictionary<string, CommandBase> CommandsMap = new();
        internal static void AddCommand(string key, CommandBase cmd) => CommandsMap.Add(key, cmd);
    }
}
namespace UnityEngine.Rendering { internal enum RenderQueue { Transparent = 3000 } }
namespace Unity.Profiling
{
    internal enum ProfilerCategory { Render }
    internal record struct ProfilerRecorder(bool Valid, long LastValue)
    {
        internal static bool Available;
        internal static int Live;
        internal int Count => Valid ? 1 : throw new Exception("Inactive counter");
        internal static ProfilerRecorder StartNew(ProfilerCategory category, string name, int capacity)
        {
            if (!Available) return default;
            ++Live;
            return new(true, name switch { "Draw Calls Count" => 514, "Triangles Count" => 230000, _ => throw new Exception() });
        }
        internal void Dispose() => --Live;
    }
}
namespace UnityEngine
{
    internal static class Debug
    {
        internal static List<string> Reports = [];
        internal static void Log(string line) => Reports.Add(line);
    }
    internal static class Time { internal static float unscaledDeltaTime; }
    internal record struct FrameTiming(ulong frameStartTimestamp, double gpuFrameTime);
    internal static class FrameTimingManager
    {
        internal static bool Available;
        private static ulong id;
        internal static bool IsFeatureEnabled() => Available;
        internal static void CaptureFrameTimings() => id++;
        internal static uint GetLatestTimings(uint count, FrameTiming[] data)
        {
            data[0] = new(id, 7.5);
            return 1;
        }
    }
    internal static class Mathf { internal static float Abs(float value) => MathF.Abs(value); }
    internal readonly record struct Vector3(float x, float y, float z)
    {
        internal static Vector3 up => new(0,1,0);
        internal static Vector3 Cross(Vector3 a, Vector3 b) =>
            new(a.y*b.z - a.z*b.y, a.z*b.x - a.x*b.z, a.x*b.y - a.y*b.x);
        internal static float Dot(Vector3 a, Vector3 b) => a.x*b.x + a.y*b.y + a.z*b.z;
        public static Vector3 operator *(Vector3 a, float b) => new(a.x*b,a.y*b,a.z*b);
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x+b.x,a.y+b.y,a.z+b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x-b.x,a.y-b.y,a.z-b.z);
    }
    internal readonly record struct Bounds(Vector3 center, Vector3 extents);
    internal readonly record struct Plane(Vector3 normal, float distance)
    {
        internal float GetDistanceToPoint(Vector3 point) => Vector3.Dot(normal, point) + distance;
    }
}
