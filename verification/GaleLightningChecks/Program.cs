using MillersTide;
using UnityEngine;

static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}

float peak = 0, slowest = float.PositiveInfinity;
var discharges = new List<int>();
foreach (int fps in new[] { 20, 60, 144 })
{
    var events = new List<int>();
    double previous = -10;
    for (int tick = 0; tick < 240 * fps; tick++)
    {
        TideGaleWind.Update(tick / (double)fps);
        float wind = TideGaleWind.Speed;
        peak = Math.Max(peak, wind);
        slowest = Math.Min(slowest, wind);
        Check(wind >= 36f && wind <= 60f, "Wind left the intended range");
        TideGaleWind.LatestArc(TideGaleWind.Elapsed, 143, out int index, out int seed, out float age);
        if (index < events.Count || age >= TideGaleLightning.Duration) continue;
        Check(index == events.Count, "Skipped discharge");
        double start = TideGaleWind.Elapsed - age;
        if (index > 0)
            Check(start - previous >= 4.49 && start - previous <= 9.01, "Overlapping or missing arc");
        previous = start;
        events.Add(seed);
    }
    Check(events.Count is 35 or 36, "Wrong arc count over four minutes");
    if (fps == 20) discharges.AddRange(events);
    else Check(events.SequenceEqual(discharges), "Different render rates changed the storm");
}
Check(peak > 59f && slowest < 37f, "Storm must build and ease");
TideGaleWind.Reset();
Check(TideGaleWind.Elapsed == 0 && TideGaleWind.Speed == TideGaleWind.Sustained, "Reset gale");
Console.WriteLine($"PASS 240 seconds at 20/60/144 fps, {slowest:F1}–{peak:F1} m/s, {discharges.Count} discharges.");

var camera = new Camera();
var origin = new Vector3(0f, 240f * MathF.Tan(23f * MathF.PI / 180f), 240f);
var sky = new TideGaleLightning();
sky.Show(camera, 0, origin, 1, 0.1f);
Mesh mesh = Graphics.Last;
Check(mesh.uv.Length == mesh.vertices.Length && mesh.colors.Length == mesh.vertices.Length, "Buffer length");
Check(mesh.triangles.Length / 3 < 1000 && mesh.triangles.All(i => i >= 0 && i < mesh.vertices.Length), "Topology");
var geometry = mesh.vertices.ToArray();
camera.transform.position = new Vector3(-8f, 10f, 2f);
sky.Show(camera, 0, origin, 1, 0.4f);
Check(mesh.rebuilds == 1 && geometry.SequenceEqual(mesh.vertices), "Camera motion changed the path");
camera.transform.position = default;
const int halo = 32;
const int last = halo + 128 * 2;
float maxReach = 0;
for (int i = 0; i < 256; i++)
{
    int seed = unchecked(i * 76117337);
    sky.Show(camera, 0, origin, seed, 0.025f);
    Check(mesh.colors[halo].a > 180 && mesh.colors[last].a == 0, "Leader begins at one end");
    Check(Math.Abs(mesh.vertices[last].x - mesh.vertices[halo].x) > 1.7f * origin.magnitude, "Width");
    foreach (Vector3 v in mesh.vertices)
    {
        Vector3 p = v + origin;
        Check(p.y > 0 && p.z > 0 && float.IsFinite(p.sqrMagnitude), "Bolt crossed the horizon");
        maxReach = Math.Max(maxReach, p.magnitude / origin.magnitude);
    }
    sky.Show(camera, 0, origin, seed, 0.7f);
    Check(mesh.colors[halo].a < 75 && mesh.colors[last].a == 0, "Fading leader");
    Check(mesh.colors.Skip(halo).Max(c => c.a) > 180, "Visible leader");
    sky.Show(camera, 0, origin, seed, 1.38f);
    Check(mesh.colors[last].a > 35, "Return stroke reaches far end");
    sky.Show(camera, 0, origin, seed, 2.59f);
    Check(mesh.colors.All(c => c.a < 3), "Channels and glow must disappear smoothly");
    Check(TideGaleLightning.EvaluateSkyFlash(-1, seed) == 0 &&
        TideGaleLightning.EvaluateSkyFlash(TideGaleLightning.Duration, seed) == 0, "Flash lifetime");
}
sky.Show(camera, 0, origin, 1, 0.3f);
Check(mesh == Graphics.Last && geometry.SequenceEqual(mesh.vertices), "Single reusable mesh, stable seed");
sky.Show(camera, 0, origin, 1, 1.1f, electrical: true);
Check(mesh.colors.Take(halo).Any(c => c.r > c.g && c.a > 0) &&
    mesh.colors.Skip(halo).Any(c => c.g > c.r && c.a > 0), "Superstorm halo and split channels");
int before = Graphics.Draws;
sky.Show(camera, 0, origin, 1, TideGaleLightning.Duration);
sky.Show(camera, -1, origin, 1, 0f);
camera.orthographic = true;
sky.Show(camera, 0, origin, 1, 0f);
Check(before == Graphics.Draws, "Culled submissions");
sky.Dispose();
Check(mesh.destroyed, "Released mesh");
Console.WriteLine($"PASS 256 strikes, {mesh.vertices.Length} vertices, {mesh.triangles.Length / 3} triangles, " +
    $"max reach {maxReach:F2} times anchor distance, one anchored mesh");
