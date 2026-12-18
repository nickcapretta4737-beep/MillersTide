using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using MillersTide;
using UnityEngine;

// dotnet run -c Release --project verification/WaterViewChecks -- --bench
internal static class OceanBench
{
    internal static void Run()
    {
        var pattern = new TideOceanPattern(out _);
        foreach (bool beach in new[] { false, true })
        {
            var sea = new TideOceanNearMesh();
            var mesh = new Mesh();
            var foam = new Mesh();
            var coast = new TideOceanCoast { Beach = beach };
            sea.BuildIfNeeded(mesh, foam, default, 1, [new(5, 3), new(-1, 3)], [new(7, 3)]);
            void Draw(int i)
            {
                var eye = new Vector3(3.8f * MathF.Sin(i * .1f), 1.64f, 3.7f * MathF.Cos(i * .14f));
                var phase = new Vector2((i % 333) * .003f, (i % 177) * .005f);
                sea.Animate(mesh, foam, pattern, coast, eye, phase, .95f, new TideOceanReflection(.8f), i / 30f, true);
            }

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for (int i = 0; i < 512; i += 7)
            {
                Draw(i);
                hash.AppendData(MemoryMarshal.AsBytes(mesh.Vertices.AsSpan()));
                hash.AppendData(MemoryMarshal.AsBytes(mesh.Colors.AsSpan()));
                hash.AppendData(MemoryMarshal.AsBytes(foam.Vertices.AsSpan()));
                hash.AppendData(MemoryMarshal.AsBytes(foam.Colors.AsSpan()));
                hash.AppendData(MemoryMarshal.AsBytes(foam.Uvs.AsSpan()));
            }
            mesh.SkipUpload = foam.SkipUpload = true;
            var samples = new double[9];
            for (int i = 0; i < 1200; i++) Draw(i);
            long start = GC.GetAllocatedBytesForCurrentThread();
            const int frames = 512;
            for (int n = 0; n < samples.Length; n++)
            {
                long t = Stopwatch.GetTimestamp();
                for (int i = 0; i < frames; i++) Draw(i);
                samples[n] = Stopwatch.GetElapsedTime(t).TotalMicroseconds / frames;
            }
            long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            Array.Sort(samples);
            Console.WriteLine($"{(beach ? "shore" : "ocean")} {samples[4]:F2} us/update, {bytes} B total, {Convert.ToHexString(hash.GetHashAndReset())}");
        }
    }
}
