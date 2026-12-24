using MillersTide;
using UnityEngine;

internal static class LeakEffectChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var mesh = new TideLeakGeometry();
        Vector3 face = new(13f, 21f, -6f);
        TideLeakSource Source(float damage, Vector3 normal) => new(122, face, normal, damage);
        void Start(float time, float gravity = 9.81f) => mesh.Begin(time, Vector3.right, Vector3.up, gravity);

        foreach ((float damage, int stage) in new (float, int)[] {
            (.5f, 0), (.64999f, 0), (.65f, 1), (.79999f, 1), (.8f, 2), (.94999f, 2), (.95f, 3), (.9999f, 3) })
        foreach (var axis in new[] { Vector3.right, Vector3.up, Vector3.forward })
        foreach (float sign in new[] { 1f, -1f })
        foreach (float gravity in new[] { 1f, 9.81f, 30f })
        {
            Start(96.7f, gravity);
            var source = Source(damage, axis * sign);
            mesh.Add(source, 1f);
            check(source.Stage == stage && mesh.Vertices > 0, "missing leak or wrong stage");
            Vector3 cell = face + source.Direction;
            for (int i = 0; i < mesh.Vertices; ++i)
            {
                var delta = mesh.Points[i] - cell;
                check(Math.Abs(delta.x) < 1f && Math.Abs(delta.y) < 1f && Math.Abs(delta.z) < 1f,
                    "jet or mist escaped the receiving cell");
            }
            check(mesh.Indices.Take(mesh.Vertices / 4 * 6).All(i => i >= 0 && i < mesh.Vertices), "bad leak index");
            check(mesh.Colors.Take(mesh.Vertices).Any(color => color.a > 45), "invisible leak");
        }
        Start(0f);
        mesh.Add(Source(.499f, Vector3.up), 1f);
        mesh.Add(Source(1f, Vector3.right), 1f);
        check(mesh.Vertices == 0, "repaired or fully broken panel still dripping");
        int drops = 0;
        for (int frame = 0; frame < 120; ++frame)
        {
            Start(frame / 60f);
            mesh.Add(Source(.51f, Vector3.right), 1f);
            if (mesh.Vertices > 4) ++drops;
        }
        check(drops > 20 && drops < 90, "drip did not alternate between growing and falling");
        foreach (var normal in new[] { Vector3.right, Vector3.up, Vector3.up * -1f })
        foreach (float rate in new[] { .01f, .5f, 1f, 2f, 5f, 10f })
        {
            var seep = TideLeakSource.Groundwater(face, normal, rate);
            check(seep.Stage == (rate < 1.5f ? 0 : 1), "wrong groundwater stage");
            float peak = 0f, low = 0f;
            for (int frame = 0; frame < 120; ++frame)
            {
                Start(frame / 60f, 12.75f);
                mesh.Add(seep, 1f);
                check(mesh.Vertices > 0 && mesh.Colors[0].a > 45, "invisible groundwater");
                for (int i = 0; i < mesh.Vertices; ++i)
                {
                    var p = mesh.Points[i] - face;
                    peak = Math.Max(peak, p.y);
                    low = Math.Min(low, p.y);
                    var delta = p - normal;
                    check(Math.Abs(delta.x) < 1f && Math.Abs(delta.y) < 1f && Math.Abs(delta.z) < 1f,
                        "groundwater escaped receiving cell");
                }
            }
            check(normal.y > 0 ? peak > .12f && peak < .4f : low < -.5f,
                "groundwater should well up through floors and drip down from walls or ceilings");
        }
        var jet = Source(.98f, Vector3.right);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < 90; ++frame)
        {
            Start(frame / 60f);
            for (int i = 0; i <= TideLeakGeometry.Capacity; ++i) mesh.Add(jet, 1f);
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        check(bytes == 0 && mesh.Vertices == mesh.Points.Length, "jet pool allocated or exceeded budget");

        double[] high = new double[4];
        for (int i = 0; i < 4; ++i)
        {
            float[] samples = TideLeakSamples.Create(i);
            check(samples.Length == (i == 0 ? TideLeakSamples.Rate / 5 : 2 * TideLeakSamples.Rate) &&
                samples.All(s => Math.Abs(s) < 1f) && samples.Max(Math.Abs) > .12f, "invalid or silent leak sound");
            if (i == 0) check(samples[^1] == 0f, "drip tail clipped");
            high[i] = samples.Skip(1).Select((s, n) => Math.Abs(s - samples[n])).Average();
        }
        check(high[2] > high[1] && high[2] > high[3], "spray lost its high-frequency hiss");
        Console.WriteLine("PASS four leak stages, six faces, groundwater drips and floor arcs, zero per-frame allocations and mono clips");
    }
}
