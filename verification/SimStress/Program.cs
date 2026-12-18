// dotnet run --project verification/SimStress -c Release
// Exercise the real strike and laser queries with an in-memory grid. Scan
// counts are deterministic. Timings are illustrative, not a Unity FPS test.
using System.Diagnostics;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using MillersTide;
using Objects.Structures;
using TerrainSystem;
using UnityEngine;

var world = GridController.World;
var devices = Device.AllDevices;
var center = new Vector3(-767, 2360, -767);
var offsets = new[] { default(Vector3), Vector3.right, -Vector3.right, new Vector3(0,0,1), new Vector3(0,0,-1) };
foreach (var offset in offsets)
    VoxelTerrain.Heights[(center.x + offset.x, center.z + offset.z)] = center.y;

for (int i = 0; i < 50000; ++i)
{
    var device = new Device { ReferenceId = i + 1, PrefabName = "AreaPowerControl" };
    Structure part = i < 10000 ? device : new Frame { ReferenceId = i + 1 };
    if (i < 10000) devices.Add(device);
    part.CenterPosition = center + new Vector3(i % 250 * 2, i % 2 == 0 ? -2340 : 1, i / 250 * 2 + 100);
    world.Parts.Add(new WorldGrid(part.CenterPosition).Value, part);
}

bool Ground()
{
    Span<Vector3> samples = stackalloc Vector3[offsets.Length];
    for (int i = 0; i < offsets.Length; ++i) samples[i] = center + offsets[i];
    if (TideLunarImpacts.OpenSurfaces(samples) != 31) return false;
    for (int i = 0; i < offsets.Length; ++i)
        if (samples[i] != center + offsets[i]) return false;
    return true;
}

void Measure(string label, Func<bool> query, int expectedDeviceScans)
{
    const int strikes = TideLunarImpacts.Count;
    for (int i = 0; i < 12; ++i) if (!query()) throw new Exception(label);
    world.Scans = devices.Scans = 0;
    var watch = Stopwatch.StartNew();
    for (int i = 0; i < strikes; ++i)
        if (!query()) throw new Exception(label);
    watch.Stop();
    if (world.Scans != strikes || devices.Scans != expectedDeviceScans * strikes)
        throw new Exception("Unexpected number of whole-world scans for " + label);
    Console.WriteLine($"{label} per {strikes} strikes: {world.Scans} structure scans, {devices.Scans} device scans, {watch.Elapsed.TotalMilliseconds:F1} ms");
}

Measure("Unobstructed cobalt", Ground, 0);
for (int z = -2; z <= 2; z += 2)
for (int x = -2; x <= 2; x += 2)
{
    var p = center + new Vector3(x,1,z);
    world.Parts.Add(new WorldGrid(p).Value, new Frame { CenterPosition = p, ReferenceId = 60000+x+z*3 });
}
Measure("Nine exposed frames", () => !TideLunarImpacts.TryIntercept(center, out _), 1);

// Compare each batched result with the original order of independent
// checks, including pits, rotated/overhanging structures and powered lasers.
var random = new Random(87);
var samples = new Vector3[offsets.Length];
var targets = new Vector3[9];
for (int trial = 0; trial < 1000; ++trial)
{
    world.Parts.Clear();
    devices.Clear();
    for (int i = 0; i < 8; ++i)
    {
        Vector3 p = center + new Vector3(random.Next(-60,61), random.Next(-20,21), random.Next(-60,61)) * .1f;
        world.Parts[new WorldGrid(p).Value] = new Structure {
            CenterPosition = p, Rotation = new Quaternion(random.Next(2) == 0),
            Bounds = new Bounds(new Vector3(.2f, .5f, random.Next(1, 41) * .1f))
        };
        var device = new Device {
            ReferenceId = i + 1, PrefabName = TideLunarDefense.StructureName,
            Powered = random.Next(5) != 0, OnOff = random.Next(5) != 0
        };
        device.ThingTransform.position = center + new Vector3(random.Next(-30,31), random.Next(-30,31), random.Next(-30,31));
        devices.Add(device);
    }

    int expected = 0;
    for (int i = 0; i < offsets.Length; ++i)
    {
        Vector3 p = samples[i] = center + offsets[i];
        VoxelTerrain.Heights[(p.x, p.z)] = p.y + random.Next(-2, 3);
        if (TideLunarImpacts.OpenSurfaces(samples.AsSpan(i, 1)) == 1) expected |= 1 << i;
        samples[i] = p;
    }
    if ((expected & 1) == 0) expected = 0;
    if (TideLunarImpacts.OpenSurfaces(samples) != expected) throw new Exception($"Ore mask mismatch at {trial}");
    for (int i = 0; i < samples.Length; ++i)
        if ((expected & (1 << i)) != 0 && samples[i].y != VoxelTerrain.Heights[(samples[i].x, samples[i].z)])
            throw new Exception($"Changed terrain height at {trial}");

    bool intercepted = false;
    Vector3 muzzle = default;
    for (int i = 0; i < targets.Length; ++i)
    {
        targets[i] = center + new Vector3((i % 3 - 1) * 2f, random.Next(-10,21), (i / 3 - 1) * 2f);
        if (!intercepted) intercepted = TideLunarDefense.TryProtect(targets.AsSpan(i, 1), out muzzle);
    }
    devices.Reverse();
    if (TideLunarDefense.TryProtect(targets, out var chosen) != intercepted || chosen != muzzle)
        throw new Exception($"Laser selection mismatch at {trial}");
}
Console.WriteLine("PASS 1,000 mixed layouts, per-node terrain masks and ordered beam selection with reversed device lists");
