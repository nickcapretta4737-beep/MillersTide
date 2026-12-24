using UnityEngine;

namespace UnityEngine
{
    public struct FrameTiming
    {
        public double cpuMainThreadFrameTime, gpuFrameTime, cpuMainThreadPresentWaitTime;
        public ulong frameStartTimestamp;
    }
    public static class FrameTimingManager
    {
        internal static bool Available;
        internal static double Cpu, Gpu;
        static ulong sample;
        public static bool IsFeatureEnabled() => Available;
        public static void CaptureFrameTimings() => ++sample;
        public static uint GetLatestTimings(uint count, FrameTiming[] output)
        {
            output[0] = new FrameTiming { cpuMainThreadFrameTime = Cpu, gpuFrameTime = Gpu,
                frameStartTimestamp = sample };
            return 1;
        }
    }
}
namespace Unity.Profiling
{
    public enum ProfilerMarkerDataUnit { Count, TimeNanoseconds }
    [Flags] public enum ProfilerRecorderOptions { Default = 2, StartImmediately = 1 }
    public struct ProfilerRecorder
    {
        public ProfilerRecorder(string name, int count, ProfilerRecorderOptions options) { }
        public bool Valid => false;
        public bool IsRunning => false;
        public ProfilerMarkerDataUnit UnitType => ProfilerMarkerDataUnit.Count;
        public int Count => 0;
        public long LastValue => 0;
        public void Reset() { }
        public void Dispose() { }
    }
}
namespace ComputeShaders
{
    internal class DetailFake<T>
    {
        internal static int Level, Unpatched;
        internal bool Active => Level > 0;
        internal string Status => typeof(T).Name;
        internal void Tick(Camera camera,int level) => Level=level;
        internal void Reset() => Level=0;
        internal static void Unpatch() => ++Unpatched;
    }
    internal class StructureDetail : DetailFake<StructureDetail> { }
    internal class BatchDetail : DetailFake<BatchDetail> { }
    internal class SunDetail : DetailFake<SunDetail> { }
    internal class MachineDetail : DetailFake<MachineDetail> { internal static Func<Vector3,bool> HiddenDetail; }
    internal class VisibilityGrid
    {
        internal static bool Sampling;
        internal bool Active => false;
        internal string Status => "";
        internal bool Hidden(Vector3 origin) => false;
        internal void Tick(Camera camera,bool enabled) => Sampling=enabled;
        internal void Reset() => Sampling=false;
    }
}
