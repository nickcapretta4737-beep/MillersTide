using MillersTide;
using UnityEngine;

internal static class StarlightChecks
{
    internal static void Run(TideOceanPattern pattern)
    {
        static void Check(bool valid, string reason)
        {
            if (!valid) throw new InvalidOperationException(reason);
        }

        var sea = new TideOceanNearMesh();
        var stars = new TideOceanNearMesh.Starlight();
        var surface = new Mesh();
        var mirror = new Mesh();
        var coast = new TideOceanCoast { Disconnected = true };
        var anchor = new Vector2Int(264, -56);
        var sample = new Vector2Int(anchor.x, anchor.y + 10);
        var eye = new Vector3(0, 4, 0);
        int version = 0;
        void Refresh(Vector2Int[] below = null, Vector2Int[] above = null, float phase = 0f)
        {
            sea.BuildIfNeeded(surface, null, anchor, ++version, below ?? [], above ?? []);
            coast.Revision++;
            sea.Animate(surface, null, pattern, coast, eye, new Vector2(phase, phase),
                1f, new TideOceanReflection(0), 1f, true);
        }
        bool Wet(out bool calm)
        {
            sea.SampleSurface(sample.x, sample.y, out float depth, out calm);
            return depth > 0f;
        }

        Check(!stars.Build(mirror, sea, eye, 0), "Uninitialized sea reflected the sky");
        Refresh();
        Check(Wet(out bool calm) && calm, "Still pool unavailable for raindrop rings");
        Check(!stars.Build(mirror, sea, new Vector3(0, -1, 0), 0) &&
            !stars.Build(mirror, sea, new Vector3(0, 46, 0), 0), "Submerged or elevated mirror");
        Check(stars.Build(mirror, sea, eye, 0), "No reflection in still pool");
        var previous = mirror.Vertices;
        var poolPoints = surface.Vertices;
        var poolColors = surface.Colors;
        sea.Animate(surface, null, pattern, coast, eye, new Vector2(.2f, .3f), 1f,
            new TideOceanReflection(1), 1.2f, false);
        Check(ReferenceEquals(poolPoints, surface.Vertices) && ReferenceEquals(poolColors, surface.Colors),
            "Unchanged pool uploaded after the water clock advanced");
        Check(stars.Build(mirror, sea, eye, 0) && ReferenceEquals(previous, mirror.Vertices),
            "Unchanged still reflection uploaded again");
        Check(stars.Build(mirror, sea, eye + new Vector3(0.1f, 0, 0.1f), 0.05f) &&
            ReferenceEquals(previous, mirror.Vertices), "Walking reprojected stars faster than the water");
        Check(stars.Build(mirror, sea, eye + new Vector3(3, 0, 1), 0.05f) &&
            !ReferenceEquals(previous, mirror.Vertices), "Camera jump retained old reflection");
        Check(stars.Build(mirror, sea, eye, 0), "Mirror lost after camera jump");
        sea.Animate(surface, null, pattern, coast, eye + Vector3.right, default, 1f,
            new TideOceanReflection(0), 1.4f, false);
        Check(ReferenceEquals(poolPoints, surface.Vertices) && !poolColors.SequenceEqual(surface.Colors),
            "Walking past a still pool should change opacity alone");
        int north = Array.IndexOf(mirror.Vertices, new Vector3(0, 0, 10));
        int east = Array.IndexOf(mirror.Vertices, new Vector3(10, 0, 0));
        Check(TideOceanNearMesh.ReflectionFade(14 * 14) == 1 &&
            TideOceanNearMesh.ReflectionFade(17 * 17) is > 0f and < 1f &&
            TideOceanNearMesh.ReflectionFade(21 * 21) == 0f, "Reflection fade limits");
        Check(!stars.Build(mirror, sea, new Vector3(0, 24, 0), 0) &&
            stars.Build(mirror, sea, new Vector3(0, 17, 0), 0), "Water reflection ignored camera height");
        Check(mirror.Triangles.All(i => (mirror.Vertices[i] - new Vector3(0, 17, 0)).sqrMagnitude < 24 * 24),
            "Reflection range is horizontal only");
        Check(stars.Build(mirror, sea, eye, 0), "Mirror lost on descent");
        float expectedV = 0.5f + MathF.Atan2(4, 10) / MathF.PI;
        Check(mirror.Colors[north].a > 0 && MathF.Abs(mirror.Uvs[north].x - 0.5f) < 1e-5f &&
            MathF.Abs(mirror.Uvs[east].x - 0.75f) < 1e-5f && MathF.Abs(mirror.Uvs[north].y - expectedV) < 1e-5f,
            "Reflection missed the matching sky direction");
        Check(stars.Build(mirror, sea, eye, 20) && MathF.Abs(mirror.Uvs[north].x - (0.5f - 20f / 360f)) < 1e-5f,
            "Dome yaw misaligned");
        Refresh([sample]);
        Check(!Wet(out _) && stars.Build(mirror, sea, eye, 0) && !mirror.Triangles.Contains(north),
            "Rain or stars crossed a room cutout");
        Refresh(above: [sample]);
        Check(!Wet(out _) && stars.Build(mirror, sea, eye, 0) && !mirror.Triangles.Contains(north),
            "Rain or stars appeared under a roof");
        coast.Depth = -0.5f;
        Refresh();
        Check(!Wet(out _) && !stars.Build(mirror, sea, eye, 0), "Rain or stars over dry land");

        coast.Depth = 3f;
        coast.Disconnected = false;
        Refresh();
        Check(Wet(out calm) && !calm && stars.Build(mirror, sea, eye, 0), "Open water incorrectly marked as a pool");
        Vector2 first = mirror.Uvs[north];
        Refresh(phase: 0.23f);
        var swells = surface.Vertices.ToHashSet();
        Check(stars.Build(mirror, sea, eye, 0) && mirror.Uvs[north] != first &&
            mirror.Vertices.All(swells.Contains), "Stars detached from moving swells");
        var highlights = surface.Colors;
        sea.Animate(surface, null, pattern, coast, new Vector3(0, 1, 0), new Vector2(0.23f, 0.23f),
            1f, new TideOceanReflection(1), 1f, true);
        var changed = Enumerable.Range(0, surface.vertexCount).Where(i => surface.Colors[i].r > highlights[i].r).ToArray();
        Check(changed.Length > 0 && changed.All(i =>
            (surface.Vertices[i] - new Vector3(0, 1, 0)).sqrMagnitude < 21 * 21), "Sun or moon reflected too far");
        for (int turn = -20; turn <= 20; turn += 2)
        {
            Vector3 pos = new(3.8f, 2.5f, -3.53f);
            Check(stars.Build(mirror, sea, pos, turn), "Missing moving reflection");
            Check(mirror.vertexCount < 1700 && mirror.Triangles.Length < 6000 &&
                mirror.Triangles.All(i => (mirror.Vertices[i] - pos).sqrMagnitude < 24 * 24), "Distant starlight work");
            Check(mirror.Triangles.Length <= surface.Triangles.Length / 2 &&
                mirror.Uvs.Length == mirror.vertexCount && mirror.Colors.Length == mirror.vertexCount, "Malformed mirror mesh");
            for (int j = 0; j < mirror.Triangles.Length; j += 3)
            {
                int a = mirror.Triangles[j], b = mirror.Triangles[j + 1], c = mirror.Triangles[j + 2];
                float u = mirror.Uvs[a].x, v = mirror.Uvs[b].x, w = mirror.Uvs[c].x;
                Check(MathF.Max(u, MathF.Max(v, w)) - MathF.Min(u, MathF.Min(v, w)) <= 0.5f,
                    "Panorama seam runs across a reflected triangle");
            }
        }
        if (Environment.GetEnvironmentVariable("TIDE_REFLECTION_BENCH") == "1")
            Benchmark(stars, mirror, sea);
        int uploads = 0;
        for (int frame = 0; frame < 120; frame++)
        {
            float seconds = frame / 120f;
            Vector3 walk = new(4f * seconds - 2f, 2.5f, 0f);
            sea.Animate(surface, null, pattern, coast, walk, new Vector2(seconds, 0.2f), 1f,
                new TideOceanReflection(0), 2f + seconds, false);
            previous = mirror.Vertices;
            Check(stars.Build(mirror, sea, walk, seconds), "No starlight during walk");
            if (!ReferenceEquals(previous, mirror.Vertices)) uploads++;
        }
        Check(uploads is >= 24 and <= 30, "Reflected star updates must follow water cadence at 120 FPS");
        coast.Disconnected = true;
        coast.Revision++;
        sea.Animate(surface, null, pattern, coast, eye, default, 1f, new TideOceanReflection(0), 4f, false);
        Check(surface.Vertices.All(point => point.y == 0f) && Wet(out calm) && calm,
            "Disconnecting the inlet should flatten the previous swell without moving the grid");
        Console.WriteLine($"PASS mirrored bearings, moving swells, panorama seams, still pools, rain masks, reflection range and {uploads} star updates per 120 walking frames");
    }

    private static void Benchmark(TideOceanNearMesh.Starlight stars, Mesh mirror, TideOceanNearMesh sea)
    {
        // The offline Mesh copies uploaded arrays. Report work submitted and elapsed CPU time separately.
        const int frames = 320;
        var batches = new double[5];
        long vertices = 0, triangles = 0;
        for (int batch = -1; batch < batches.Length; batch++)
        {
            vertices = triangles = 0;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < frames; i++)
            {
                float phase = i * (2f * MathF.PI / frames);
                var pos = new Vector3(3.9f * MathF.Sin(phase), 2.5f, 3.9f * MathF.Cos(phase));
                if (!stars.Build(mirror, sea, pos, i % 40 * 0.5f - 10f)) throw new InvalidOperationException("No reflected sky");
                vertices += mirror.vertexCount;
                triangles += mirror.Triangles.Length / 3;
            }
            if (batch >= 0) batches[batch] = timer.Elapsed.TotalMilliseconds / frames;
        }
        Array.Sort(batches);
        Console.WriteLine($"Open water reflection: {vertices / frames} vertices, {triangles / frames} triangles, median {batches[2]:F3} ms per frame including mesh stub copies");
    }
}
