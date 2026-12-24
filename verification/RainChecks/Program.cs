// dotnet run --project verification/RainChecks
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using MillersTide;
using UnityEngine;
using static MillersTide.TideVisuals;

static void Check(bool success, string description)
{
    if (!success) throw new Exception(description);
    Console.WriteLine("PASS " + description);
}

var camera = new Camera();
camera.transform.position = new Vector3(0f, Sea + 1.5f, 0f);
RoomController.World = new RoomController();
var water = new TideVisuals();
var rain = new TideRainVisuals();
var streaks = ParticleSystem.All.Single(p => p.Owner.Renderer.renderMode == ParticleSystemRenderMode.Stretch);
var rings = ParticleSystem.All.Single(p => p.Owner.Renderer.renderMode == ParticleSystemRenderMode.HorizontalBillboard);
var drops = streaks.Drops;
var hits = rings.Drops;
void Step(int frames, int fps = 60, float sun = 1f)
{
    for (int i = 0; i < frames; i++)
    {
        Time.frameCount++;
        Time.deltaTime = 1f / fps;
        Time.unscaledTime += Time.deltaTime;
        rain.Update(camera, 7, water, sun);
        rain.Update(camera, 7, water, sun);
    }
}

foreach (int rate in new[] { 30, 60, 120, 240 })
{
    rain.Hide();
    Physics.Probes.Clear();
    Step(rate * 4, rate);
    Check(Physics.Probes.Count is 399 or 400 && drops.Count == Physics.Probes.Count * 3 &&
        drops.All(d => MathF.Abs(d.position.y + d.velocity.y * d.startLifetime - Sea - 0.7f) < 0.001f),
        $"{rate} FPS, one probe per three drops, clipped to the surface even on repeated camera passes");

    // With the observer 1.5 m above the pool every trajectory can reach the surface.
    var expected = drops.Chunk(3).ToDictionary(g => (g[0].position.x, g[0].position.z),
        g => g.Min(d => d.Frame + rate * (d.position.y - Sea) / -d.velocity.y));
    var actual = hits.ToDictionary(h => (h.position.x, h.position.z), h => h.Frame);
    Check(expected.All(p => actual.TryGetValue(p.Key, out int frame)
            ? frame - p.Value is >= -0.002f and <= 1.002f
            : p.Value >= Time.frameCount - 0.002f) && actual.Keys.All(expected.ContainsKey),
        $"{rate} FPS, one ring at the first real impact in each calm column within one frame");
}

var fade = rings.colorOverLifetime.color.Keys.Alpha;
var growth = rings.sizeOverLifetime.size;
var pixels = rings.Owner.Renderer.sharedMaterial.mainTexture.Pixels;
int size = (int)Math.Sqrt(pixels.Length);
Check(pixels[size / 2 * size + size / 2].a == 0 && pixels.Take(size).All(p => p.a == 0) &&
    pixels.Any(p => p.a > 150), "Ripple texture has a clear center, a visible rim and transparent edges");
Check(rings.Owner.layer == 7 && rings.main.simulationSpace == ParticleSystemSimulationSpace.World &&
    hits.All(h => h.position.y > Sea && h.position.y < Sea + 0.025f && h.velocity == Vector3.zero &&
        h.startLifetime is > 0f and < 0.6f) && rings.sizeOverLifetime.enabled && growth.Minimum < growth.Maximum &&
    rings.colorOverLifetime.enabled && fade[0].alpha > 0f && fade[^1].alpha == 0f,
    "Rings stay on the water, grow and fade quickly");
Color daylight = hits[0].startColor;
rain.Hide();
Check(drops.Count == 0 && hits.Count == 0, "Submersion or rain ending clears both emitters");
Step(36, sun: 0f);
Check(hits.Count == 0, "No queued splashes left behind on surfacing");
Step(84, sun: 0f);
Check(hits.Count > 0 && hits.All(h => h.startColor.a < daylight.a && h.startColor.b < daylight.b),
    "Night impacts are dimmer");

camera.transform.position += new Vector3(70f, 0f, 0f);
Step(36);
Check(hits.Count == 0 && drops.All(d => d.position.x > 50f), "Teleport clears active and pending impacts");
water.Calm = false;
Step(120);
Check(hits.Count == 0 && drops.TakeLast(200).All(d => d.position.y + d.velocity.y * d.startLifetime >= Sea + 1.199f),
    "A swell overtaking the pending impacts blocks rings and stops new streaks above the raised water");
water.Calm = true;
rain.Hide();
Physics.Cover = _ => Sea + 2f;
Step(120);
Check(hits.Count == 0 && drops.All(d => d.position.y + d.velocity.y * d.startLifetime >= Sea + 2.699f),
    "Roofs above still water take priority");
rain.Hide();
Physics.Cover = _ => float.NegativeInfinity;
water.Wet = false;
Step(120);
Check(hits.Count == 0 && drops.Any(d => d.position.y + d.velocity.y * d.startLifetime < Sea),
    "Dry cutouts retain normal rain without phantom splashes");
rain.Hide();
water.Wet = true;
camera.transform.position = new Vector3(0f, Sea + 35f, 0f);
Step(120);
Check(drops.Count > 0 && hits.Count == 0, "Drops that expire before reaching the water produce no rings");

camera.transform.position = new Vector3(0f, Sea + 1.5f, 0f);
rain.Hide();
Physics.Probes.Clear();
Step(1, 1);
Check(Physics.Probes.Count == 6 && drops.Count == 18, "Slow frames stay capped at six probes");
Step(120);
for (int x = -170; x <= 170; x += 20)
for (int z = -170; z <= 170; z += 20)
    RoomController.World.RoomLookup[new Grid3(x, 490, z)] = new Room();
Physics.Probes.Clear();
Step(1, 4);
Check(hits.Count == 0 && drops.Count == 0 && Physics.Probes.Count == 0,
    "Newly sealed rooms clear both emitters and skip sky probes");
RoomController.World.RoomLookup.Clear();
Step(1, 4);
Step(22);
Check(hits.Count == 0 && drops.Count > 0, "Reopened sky restarts rainfall without stale impacts");
TideClimate.Update(true, 50, 0, 1200);
Step(480);
Check(drops.Count > 0 && drops.All(d => d.velocity.y >= -4.2f && d.velocity.y <= -3.2f)
    && hits.Count == 0, "Slow winter flakes respect cover without raindrop splashes");
TideClimate.Reset();
Step(160);
Check(drops.Count > 0 && drops.All(d => d.velocity.y <= -15f) && hits.Count > 0,
    "Thaw restores rain and water rings");
rain.Dispose();
Check(streaks.Owner.Destroyed && ParticleSystem.All.All(p => p.Owner.Renderer.sharedMaterial.Destroyed &&
    p.Owner.Renderer.sharedMaterial.mainTexture.Destroyed), "Disposal releases both materials and textures");
