using MillersTide;
using UnityEngine;
using Util.Commands;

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
var command = CommandLine.CommandsMap["tideperf"];
FrameTimingManager.Available = true;
Time.unscaledDeltaTime = .01f;
Require(command.Execute([]).Contains("40 FPS") && command.Execute([]).Contains("already"), "Repeat request");
sampler.Tick(true);
Require(TidePerformance.Stamp() != 0, "Missing CPU probe");
sampler.Tick(false);
Require(TidePerformance.Stamp() == 0, "Paused probe");
for (int i = 0; i < 1010; i++)
{
    sampler.Tick(true);
    TidePerformance.Mark(TidePerformance.Part.Sky, TidePerformance.Stamp());
}
Require(Debug.Reports.Count == 2 && Debug.Reports[1].Contains("100 FPS") &&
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
command.Execute([]);
sampler.Tick(true);
sampler.Leave();
Require(TidePerformance.Stamp() == 0 && CommandLine.CommandsMap.Count == 0, "World exit");
CommandLine.CommandsMap.Add("tideperf", command);
var other = new TidePerformance();
other.Tick(true);
other.Leave();
Require(CommandLine.CommandsMap["tideperf"] == command, "Overwrote third-party command");
Console.WriteLine("PASS warmup, 40 and 100 FPS, optional GPU timing, pause, manual sample, unload and command ownership");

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

namespace MillersTide
{
    internal static class TidePlugin
    {
        internal const string Version = "test";
        internal static bool IsWorldSession() => true;
    }
}
namespace Assets.Scripts { }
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
        internal static float Dot(Vector3 a, Vector3 b) => a.x*b.x + a.y*b.y + a.z*b.z;
        public static Vector3 operator *(Vector3 a, float b) => new(a.x*b,a.y*b,a.z*b);
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x+b.x,a.y+b.y,a.z+b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x-b.x,a.y-b.y,a.z-b.z);
    }
    internal readonly record struct Plane(Vector3 normal, float distance)
    {
        internal float GetDistanceToPoint(Vector3 point) => Vector3.Dot(normal, point) + distance;
    }
}
