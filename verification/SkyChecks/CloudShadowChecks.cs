using MillersTide;
using UnityEngine;
using Deck = MillersTide.TideCloudShadows.Deck;

internal static class CloudShadowChecks
{
    internal static void Run(Action<bool, string> check)
    {
        CheckSeams(13, 17, check);
        CheckSeams(16, 8, check);
        CheckSeams(16, 17, check);
        var low = new Texture2D(128, 128, TextureFormat.RGBA32, true);
        var high = new Texture2D(192, 192, TextureFormat.RGBA32, true);
        var map = new TideCloudShadows.AlphaMap(low);
        var wisps = new TideCloudShadows.AlphaMap(high);
        check(wisps.Sample(-0.7f, 2.3f) == 1f && wisps.Sample(0.7f, 0.3f) == 0f, "Cirrus UV repeat");
        check(MathF.Abs(map.Sample(0.25f, 0.5f) - 0.5f) < 0.001f, "Soft edge filtering");
        var lowDeck = new Deck(new(0.20f, 0.5f), 200, 2800, 2000, 48, 0.83f, false);
        var highDeck = new Deck(new(0.1f, 0.3f), 450, 4100, 2000, 48, 0.56f, true);
        var east = new Vector3(1, 1, 0).normalized;
        var north = new Vector3(0, 1, 1);
        check(lowDeck.Coverage(map, 0, 0, 0, Vector3.up) == 0 &&
            lowDeck.Coverage(map, 0, 0, 0, east) > 0.82f, "Gargantua angle must affect coverage");
        check(lowDeck.Coverage(map, 0, 150, 0, east) == 0 &&
            lowDeck.Coverage(map, 150, 150, 0, east) > 0.82f, "Roof projection and points along a shared ray");
        check(highDeck.Coverage(wisps, 0, 0, 0, north.normalized) > 0.55f &&
            highDeck.Coverage(wisps, 0, 0, 0, east) == 0, "Rotated high deck");
        check(lowDeck.Coverage(map, 0, 0, 0, new Vector3(1, 0.05f, 0).normalized) == 0,
            "No shadow beyond the visible cloud mesh");

        var camera = new Camera { farClipPlane = 2500 };
        var sun = OrbitalSimulation.WorldSun = new Light { cookieSize = 17 };
        sun.transform.position = Vector3.up * 190f;
        var shadows = new TideCloudShadows(low, high);
        shadows.Apply(camera, Vector3.up, lowDeck, default);
        var mask = sun.cookie;
        check(mask && mask.wrapMode == TextureWrapMode.Clamp && mask.filterMode == FilterMode.Bilinear &&
            mask.LastPixels[0].a == 255 && mask.LastPixels[^1].a == 255, "Shadow mask borders");
        int middle = (mask.height / 2) * mask.width + mask.width / 2;
        check(mask.LastPixels[middle].a == 255 && mask.LastPixels[middle + 20].a < 100,
            "Lit and shadowed terrain in the same frame");
        new Camera().Finish();
        check(sun.cookie == mask, "Another camera detached the world shadow");
        camera.Finish();
        check(!sun.cookie && sun.cookieSize == 17 && sun.intensity == 1f, "Native lighting must be restored");
        for (int i = 0; i < 12; i++)
        {
            shadows.Apply(camera, Vector3.up, lowDeck, default);
            camera.Finish();
        }
        check(mask.Updates == 1, "Paused view regenerated shadows");
        sun.transform.position += new Vector3(200f, 0, 0);
        shadows.Apply(camera, Vector3.up, lowDeck, default);
        check(mask.Updates == 2 && mask.LastPixels[middle].a < 100, "Immediate correction after a light jump");
        camera.Finish();
        sun.cookie = high;
        shadows.Apply(camera, Vector3.up, lowDeck, highDeck);
        check(sun.cookie == high && sun.cookieSize == 17, "Existing light cookie overwritten");
        sun.cookie = null;
        shadows.Apply(camera, Vector3.up * -1f, lowDeck, highDeck);
        check(!sun.cookie, "Nighttime cloud shadow");
        sun.intensity = 0;
        shadows.Apply(camera, Vector3.up, lowDeck, highDeck);
        check(!sun.cookie, "Cloud shadow during a total eclipse");
        sun.intensity = 1;
        sun.transform.position = Vector3.up * 190f;
        Benchmark(shadows, camera, sun, mask, lowDeck, highDeck, check);
        TestMovingSun(shadows, camera, sun, mask, lowDeck, highDeck, check);
        shadows.Apply(camera, Vector3.up, lowDeck, highDeck);
        shadows.Dispose();
        check(!sun.cookie && sun.cookieSize == 17 && UnityEngine.Object.Destroyed.Contains(mask),
            "Interrupted render kept the cloud cookie");

        TideDawnStorm.IsActive = false;
        Assets.Scripts.WorldManager.Seed = 0;
        using var sky = new TideSkyClouds();
        // Lower deck's opaque test bank starts at x = 700 m and travels east.
        // The high cirrus over this point is clear for the entire walk.
        camera.transform.position = new Vector3(776f, 20f, 1400f);
        sun.transform.position = camera.transform.position + Vector3.up * 190f;
        Graphics.Calls.Clear();
        sky.Draw(camera, 0, Vector3.up, default, 0, 0);
        check(sun.cookie && Graphics.Calls.Count == 2, "Missing cloud shadows or extra draw calls");
        var activeMask = sun.cookie;
        check(activeMask.LastPixels[middle].a < 100, "Bank over the camera did not shade it");
        camera.Finish();
        for (int frame = 1; frame <= 32; frame++)
        {
            Time.time += 0.25f;
            Graphics.Calls.Clear();
            sky.Draw(camera, 0, Vector3.up, default, 0, 0);
            check(Graphics.Calls.Count == 2 && sun.cookie == activeMask, "Cloud movement recreated the mask");
            camera.Finish();
        }
        check(Graphics.Calls[1].Uvs[0].x < 0.24f && activeMask.LastPixels[middle].a == 255,
            "Clear sky behind the drifting bank stayed shaded");
        int beforeOrbit = activeMask.Updates;
        camera.transform.position = new Vector3(0, 1800f, 0);
        sky.Draw(camera, 0, Vector3.up, default, 0, 0);
        check(!sun.cookie && activeMask.Updates == beforeOrbit, "Orbit retained cloud shadows");
        camera.transform.position = new Vector3(0, 520f, 0);
        sky.Draw(camera, 0, Vector3.up, default, 0, 0);
        check(!sun.cookie, "Clouds below the viewer shadowed the upper sky");
        OrbitalSimulation.WorldSun = null;
    }

    private static void CheckSeams(int width, int height, Action<bool, string> check)
    {
        var texels = Enumerable.Range(0, width * height).Select(i => new Color32(0, 0, 0, (byte)(i * 37))).ToArray();
        var texture = new Texture2D(width * 2, height * 2, TextureFormat.RGBA32, true) { Mip = texels };
        var map = new TideCloudShadows.AlphaMap(texture);
        int Tap(int x, int y) => texels[((y % height + height) % height) * width + (x % width + width) % width].a;
        float[] axes = [-3.25f, -1.001f, -1f, -.99f, -.03f, 0f, .01f, .525f, .999f, 1f, 1.01f, 2.9f];
        foreach (float u in axes)
        foreach (float v in axes)
        {
            float x = u * width - .5f, y = v * height - .5f;
            int i = (int)MathF.Floor(x), j = (int)MathF.Floor(y);
            float bottom = Mathf.Lerp(Tap(i, j), Tap(i + 1, j), x - i);
            float top = Mathf.Lerp(Tap(i, j + 1), Tap(i + 1, j + 1), x - i);
            float expected = Mathf.Lerp(bottom, top, y - j) * (1f / 255f);
            check(map.Sample(u, v) == expected, "Cloud shadow changed at a texture seam");
        }
    }

    private static void Benchmark(TideCloudShadows shadows, Camera camera, Light light, Texture2D mask,
        Deck low, Deck high, Action<bool, string> check)
    {
        foreach (int fps in new[] { 30, 60, 120, 240 })
        {
            const int seconds = 10;
            int first = mask.Updates;
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int i = 0; i < fps * seconds; i++)
            {
                float t = i / (float)fps;
                Time.time = t;
                camera.transform.position = new Vector3(t * 4f, 0, 0);
                light.transform.position = camera.transform.position + Vector3.up * 190f;
                shadows.Apply(camera, Vector3.up, low, high);
                camera.Finish();
            }
            double ms = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            int updates = mask.Updates - first;
            check(updates >= 70 && updates <= 101, "Cloud updates scaled with frame rate");
            check(allocated == 0, "Shadow projection allocated during ordinary walking");
            Console.WriteLine($"Cloud shadows at {fps} FPS, {seconds}s walk: {updates} updates, {allocated} B, {ms / updates:F3} ms/update (offline CPU)");
        }
    }

    private static void TestMovingSun(TideCloudShadows shadows, Camera camera, Light light, Texture2D mask,
        Deck low, Deck high, Action<bool, string> check)
    {
        const int frames = 480;
        int initial = mask.Updates;
        ulong fingerprint = 14695981039346656037UL;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < frames; i++)
        {
            Time.time += .125f;
            camera.transform.position = new(i * .2f, 6f, i * .1f);
            light.transform.position = camera.transform.position + new Vector3(i % 29, 190f, 34f);
            Vector3 sun = new Vector3(.77f - i / 360f, .07f + i / 670f, .31f).normalized;
            shadows.Apply(camera, sun, low, high);
            foreach (Color32 p in mask.LastPixels)
                fingerprint = unchecked((fingerprint ^ p.a) * 1099511628211UL);
            camera.Finish();
        }
        double elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        check(mask.Updates == initial + frames && allocated == 0,
            $"Moving sun produced {mask.Updates - initial}/{frames} updates and allocated {allocated} bytes");
        check(fingerprint == 0x05925E183228282DUL, "Moving cloud shadow pixels differ from the original projection");
        Console.WriteLine($"Moving sun and camera, {frames} masks, {elapsed/frames:F3} ms/update, {fingerprint:X16}");
    }
}
