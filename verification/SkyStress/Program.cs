using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using MillersTide;
using UnityEngine;

// The SkyChecks mesh stub snapshots each CPU upload. Count snapshots, not draw calls.
// Timing covers managed simulation only, not Unity rendering or GPU driver time.
const int frames = 7200;
var camera = new Camera { farClipPlane = 2500f, orthographic = false };
TideAsteroidView.IsReady = true;
Assets.Scripts.CameraController.IsUnderWater = false;
TideDawnStorm.IsActive = false;
OrbitalSimulation.System = new OrbitalSimulation(-1);
OrbitalSimulation.WorldSun = null; // Isolate the horizon from cloud-shadow projection.
var native = new MeshRenderer();
SkyBoxController.Instance.Starfields.Add(new StarfieldSkybox { Renderer = native });
using var fingerprint = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
using (var sky = new TideSkyClouds())
{
    foreach (string mode in new[] { "walking", "turning", "twilight", "weather" })
    {
        Vector3[] previousPositions = null;
        Color32[] previousColors = null;
        int vertices = 0, colors = 0;
        Mesh.UvUploads = 0;
        var clock = Stopwatch.StartNew();
        for (int i = 0; i < frames; ++i)
        {
            // Sun and player keep moving even if the view direction stays fixed.
            Time.time += 1f / 60f;
            float a = i * MathF.Tau / 72000f;
            Vector3 sun = mode == "twilight" ? new(MathF.Cos(a - .24f), MathF.Sin(a - .24f), 0) :
                new(MathF.Sin(a), -MathF.Cos(a), 0);
            camera.transform.position = new(i * .05f, 24f, -i * .02f);
            camera.transform.forward = mode == "turning" ? new(MathF.Cos(12f * a), 0, MathF.Sin(12f * a)) :
                new(1f, 0, 0);
            TideRainVisuals.IsWet = mode == "weather" && (i / 1440) % 2 == 1;
            QualitySettings.activeColorSpace = mode == "weather" && i >= 3600 ? ColorSpace.Gamma : ColorSpace.Linear;
            Graphics.Calls.Clear();
            sky.Draw(camera, 0, sun, default, 0f, 0f);
            camera.Finish();
            if (native.forceRenderingOff) throw new Exception("Leaked native star suppression");
            var draw = Graphics.Calls.Find(d => d.Queue == 2951) ?? throw new Exception("Missing horizon");
            if (draw.Transform.Position != camera.transform.position) throw new Exception("Stale horizon origin");
            if (draw.Points != previousPositions) vertices++;
            if (draw.Colors != previousColors) colors++;
            previousPositions = draw.Points;
            previousColors = draw.Colors;
            if (i % 31 == 0)
            {
                fingerprint.AppendData(MemoryMarshal.AsBytes(draw.Points.AsSpan()));
                fingerprint.AppendData(MemoryMarshal.AsBytes(draw.Colors.AsSpan()));
            }
        }
        Console.WriteLine($"{mode}: {frames} frames, {vertices} position uploads, {colors} color uploads, {Mesh.UvUploads} cloud UV uploads, {clock.Elapsed.TotalMilliseconds:F1} ms");
        if (Mesh.UvUploads == 0 || Mesh.UvUploads >= frames)
            throw new Exception("Clouds should drift without a full UV upload every frame");
        if (vertices != (mode == "turning" ? frames : 1))
            throw new Exception("Positions should track rotation only");
        if (mode is "walking" or "turning" && colors != 1)
            throw new Exception("Unchanged night haze was uploaded again");
        if (mode == "twilight" && (colors < frames * 0.9 || colors >= frames))
            throw new Exception("Expected twilight to upload only changed tints");
        if (mode == "weather" && (colors <= 1 || colors >= frames / 10))
            throw new Exception("Expected both changing and settled cloud cover");
    }
}
if (UnityEngine.Object.Destroyed.Count != 17 || UnityEngine.Object.Destroyed.Distinct().Count() != 17)
    throw new Exception("Sky resource lifetime mismatch");

// Recreate the world, alternating completed frames and unloading mid-render.
// The lifetime check includes the native light cookie and camera callbacks.
var light = OrbitalSimulation.WorldSun = new Light { cookieSize = 12f };
var callbacks = typeof(Camera).GetField("onPostRender",
    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
for (int load = 0; load < 8; load++)
{
    UnityEngine.Object.Destroyed.Clear();
    Graphics.Calls.Clear();
    using (var sky = new TideSkyClouds())
    {
        sky.Draw(camera, 0, new Vector3(0, -1, 0), default, 0, 0);
        if (!native.forceRenderingOff) throw new Exception("Native stars should be hidden");
        if ((load & 1) == 0) camera.Finish();
        sky.Draw(camera, 0, Vector3.up, default, 0, 0);
        if (!light.cookie) throw new Exception("Missing shadow mask");
        if ((load & 1) == 0) camera.Finish();
    }
    if (native.forceRenderingOff || light.cookie || light.cookieSize != 12f || callbacks.GetValue(null) != null ||
        UnityEngine.Object.Destroyed.Count != 18 || UnityEngine.Object.Destroyed.Distinct().Count() != 18)
        throw new Exception($"Sky resource or callback leak after reload {load}");
}
Console.WriteLine("PASS 8 world reloads including interrupted frames");

using (var rim = new TideCloudRim(new Texture2D(1024, 1024, TextureFormat.RGBA32, true)))
{
    var clock = Stopwatch.StartNew();
    const int sweeps = 160;
    for (int i = 0; i < sweeps; i++)
    {
        float angle = i * MathF.PI / 6f;
        rim.Update(new Vector2(MathF.Cos(angle), MathF.Sin(angle)));
        if (i < 12) fingerprint.AppendData(MemoryMarshal.AsBytes(rim.Texture.LastPixels.AsSpan()));
    }
    if (rim.Texture.Updates != sweeps) throw new Exception("Skipped a changed backlight direction");
    Console.WriteLine($"Rim: {sweeps} updates of 512x512, {clock.Elapsed.TotalMilliseconds:F1} ms");
}
string digest = Convert.ToHexString(fingerprint.GetHashAndReset());
Console.WriteLine($"Sampled output SHA256 {digest}");
if (args is [string baseline] && digest != baseline) throw new Exception("Sampled render inputs changed");
Console.WriteLine("PASS horizon, weather, cloud rim and sky resource stress checks");
