// dotnet run --project verification/LiquidMotionChecks -c Release
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Structures;
using MillersTide;
using UnityEngine;

var surface = new TideLiquidSurface();
var world = new GridController();
int checks = 0;
void Check(bool passes, string name)
{
    if (!passes) throw new Exception(name);
    checks++;
}

bool Near(float a, float b) => MathF.Abs(a - b) < 0.0001f;
Matrix4x4 Wet(float x, float h, float z = 1f, float floor = 0f, float width = 2f, float depth = 2f) =>
    new() { m00 = width, m11 = h, m22 = depth, m33 = 1f, m03 = x, m13 = floor + 0.5f * h, m23 = z };
Matrix4x4[] Draw(int frame, params Matrix4x4[] cells) => surface.Prepare(world, cells, cells.Length, frame, 1f / 60f);

Draw(1, Wet(-3, 1.8f, floor: -1.9f), Wet(1, 0.1f));
var native = new[] { Wet(1, 1.8f), Wet(-3, 0.1f, floor: -1.9f) };
var result = Draw(2, native);
Check(result[0].m11 is > 0.1f and < 1.8f && result[1].m11 is > 0.1f and < 1.8f, "Moved instantly");
Check(Near(result[1].m13 - result[1].m11 / 2, -1.9f), "Floor moved");
Check(Near(result[0].m11 + result[1].m11, 1.9f), "Paired transfer changed height sum");
Check(native[0].m11 == 1.8f && native[1].m11 == 0.1f, "Wrote to the simulation buffer");
Draw(3, Wet(1, 1f));
Check(Draw(4, Wet(-3, 0.1f, floor: -1.9f))[0].m11 == 0.1f, "Carried a removed cell");
Check(Draw(6, Wet(-3, 1f, floor: -1.9f))[0].m11 == 1f, "Bridged missing batch");
Check(Draw(7, Wet(-3, 0.1f, floor: -2f))[0].m11 == 0.1f, "Ignored changed floor");
Check(Draw(8, Wet(-3, 2f, floor: -2f), Wet(-3, 1f))[0].m11 == 2f, "Gap below stacked water");
surface.Reset();
Check(Draw(9, Wet(-3, 0.2f))[0].m11 == 0.2f, "Kept a previous session");
world = new();
Check(Draw(10, Wet(-3, 0.3f))[0].m11 == 0.3f, "Kept a previous world");
Check(surface.Prepare(world, [Wet(-3, 1f)], 1, 11, 0.5f)[0].m11 == 1f, "Stale after long frame");
var duplicate = new[] { Wet(1, 1), Wet(1, 2) };
Check(ReferenceEquals(Draw(12, duplicate), duplicate), "Ambiguous identity");
Draw(13, Wet(1, 1));
Check(Draw(14, Wet(1, 2, width: 4))[0].m11 == 2, "Reshaped a non-cell batch");

foreach (int fps in new[] { 30, 60, 120 })
{
    Draw(100, Wet(1, 1.5f));
    for (int i = 1; i <= fps / 10; i++)
        result = surface.Prepare(world, [Wet(1, 0.5f)], 1, 100 + i, 1f / fps);
    Check(Near(result[0].m11, 0.5f + MathF.Exp(-4.2f)), $"Frame rate dependence at {fps}");
}

var door = new Door { GridController = world };
var xFace = new Grid3(20, 10, 10);
var a = new Grid3(10, 10, 10);
world.Faces[xFace] = [door];
world.Cells[a] = new();
world.Cells[a + Grid3.East] = new();
var east = new[] { Wet(0.95f, 0.8f, width: 1.9f), Wet(3.05f, 0.4f, width: 1.9f) };
result = Draw(200, east);
Check(Near(result[0].m00, 2) && Near(result[0].m03, 1) && Near(result[1].m00, 2) &&
    Near(result[1].m03, 3) && east[1].m00 == 1.9f, "Door seam or native source changed");
door.IsOpen = false;
Check(Draw(201, east)[0].m00 == 1.9f, "Closed door");
door.IsOpen = true;
door.CanAirPass = false;
Check(Draw(202, east)[0].m00 == 1.9f, "Unpassable door");
door.CanAirPass = true;
world.Faces[xFace].Add(new Structure());
Check(Draw(203, east)[0].m00 == 1.9f, "Wall covering door");
world.Faces[xFace] = [door];
world.Buried = true;
Check(Draw(204, east)[0].m00 == 1.9f, "Buried door");
world.Buried = false;
world.Cells[a].Blocked = true;
Check(Draw(205, east)[0].m00 == 1.9f, "Blocked face");
world.Cells[a].Blocked = false;
world.Cells[a].InCrew = true;
Check(Draw(206, east)[0].m00 == 1.9f, "Crew module");
world.Cells[a].InCrew = false;
Check(Draw(207, east[0])[0].m00 == 1.9f, "Dry neighbor");
Check(Draw(208, east[0], Wet(3, 1f))[0].m00 == 1.9f, "Unmatched cutout");
world.Cells[a + Grid3.North] = new();
world.Faces[new(10, 10, 20)] = [door];
surface.Reset();
result = Draw(209, Wet(1, 1, 3.05f, depth: 1.9f), Wet(1, 0.2f, 0.95f, depth: 1.9f));
Check(Near(result[0].m23, 3) && Near(result[1].m23, 1) && Near(result[1].m22, 2), "North pair");

foreach (int sender in new[] { 0, 1 })
{
    surface.Reset();
    Draw(210, east[sender]);
    Check(Draw(211, east)[1 - sender].m11 == east[1 - sender].m11, "Standing water newly visible");
    Draw(213, Wet(east[sender].m03, 1.2f, width: 1.9f));
    result = Draw(214, east);
    var receiver = result[1 - sender];
    Check(receiver.m11 > 0 && receiver.m11 < east[1 - sender].m11, "Instant doorway arrival");
    Check(receiver.m00 is > 0 and < 2 && Near(receiver.m03 + (sender == 0 ? -1 : 1) * receiver.m00 / 2, 2f),
        "Detached open-door front");
    Check(Near(receiver.m13, receiver.m11 / 2), "Incoming water lifted from floor");
    Check(Near(receiver.m11 + result[sender].m11, 1.2f), "First transfer height sum");
    Check(Draw(215, east)[1 - sender].m11 > receiver.m11, "Incoming water stopped rising");
    door.IsOpen = false;
    Check(Draw(216, east)[1 - sender].m00 == 1.9f, "Front continued through closed door");
    door.IsOpen = true;
}

world.Faces.Clear();
var north = new[] { Wet(1, 1), Wet(1, 0.8f, 3) };
Vector4[] flows = [default, new(0, 0, 0.2f, 0)];
Draw(220, north[0]);
result = surface.Prepare(world, north, 2, 221, 1f / 60f, flows);
Check(result[1].m22 is > 0 and < 2 && Near(result[1].m23 - result[1].m22 / 2, 2f), "Wave-fed front");
Check(Draw(222, north)[1].m22 is > 0.2f and < 2, "No forward travel");
Check(Draw(223, north[0], north[1], Wet(1, 1, 5))[1].m22 == 2, "Gap in continuous flood");
Draw(225, north[0]);
flows[1] = new(0, 0, 0, 1);
Check(surface.Prepare(world, north, 2, 226, 1f / 60f, flows)[1].m22 == 2, "Backwards flow");
Draw(228, Wet(1, 1.2f));
world.Faces[new(10, 10, 20)] = [new Structure()];
Check(Draw(229, north)[1].m22 == 2, "Front through wall");
world.Faces.Clear();
Draw(231, Wet(1, 1.2f));
for (int frame = 232; frame < 245; frame++) result = Draw(frame, north);
Check(result[1].m22 == 2, "Front did not settle");
flows[1] = new(0, 0, 0.2f, 0);
long movingBaseline = GC.GetAllocatedBytesForCurrentThread();
for (int frame = 245; frame < 845; frame++)
    surface.Prepare(world, north, frame % 3 == 0 ? 1 : 2, frame, 1f / 60f, flows);
long movingBytes = GC.GetAllocatedBytesForCurrentThread() - movingBaseline;
Check(movingBytes == 0, $"{movingBytes} bytes allocated during repeated arrival");
world.Faces[xFace] = [door];

var sheets = new TideLiquidSurface.Spill[2];
Vector4[] eastFlow = [default, new(0, 0.25f, 0, 0)];
Vector3 eye = new(1, 1.6f, 1);
Draw(900, east);
Check(surface.CollectSpills(world, eastFlow, eye, sheets) == 1 && sheets[0].X == 1 &&
    Near(sheets[0].Drop, .4f) && Near(sheets[0].Lip.x, 2f) && sheets[0].Length < 2f &&
    sheets[0].Width < 1f, "Cascade location, fall or door clearance");
Check(surface.CollectSpills(world, eastFlow, new(100, 1, 1), sheets) == 0, "Distant cascade");
Check(surface.CollectSpills(world, eastFlow, new(1, .1f, 1), sheets) == 0, "Underwater cascade");
Check(surface.CollectSpills(world, new Vector4[2], eye, sheets) == 0, "Cascade on still water");
var sillCell = world.Cells[a];
world.Cells.Remove(a);
world.Faces.Remove(xFace);
Check(surface.CollectSpills(world, eastFlow, eye, sheets) == 1, "Unoccupied open frame sill");
world.Buried = true;
Check(surface.CollectSpills(world, eastFlow, eye, sheets) == 0, "Voxel blocks an unoccupied sill");
world.Buried = false;
world.Cells[a] = sillCell;
world.Faces[xFace] = [door];
door.IsOpen = false;
Check(surface.CollectSpills(world, eastFlow, eye, sheets) == 0, "Cascade through closed door");
door.IsOpen = true;
Draw(902, east[0]);
var arriving = Draw(903, east[0] with { m11 = .5f, m13 = .25f }, east[1]);
Check(surface.CollectSpills(world, eastFlow, eye, sheets) == 1 && sheets[0].Length <= arriving[1].m00,
    "Cascade extends past the advancing wet edge");
Draw(905, Wet(1, .5f), Wet(3, .5f));
Check(surface.CollectSpills(world, eastFlow, eye, sheets) == 0, "Cascade after levels equalize");
var batch = Enumerable.Range(0, 1023).Select(i => Wet(2 * i + 1, 1)).ToArray();
east.CopyTo(batch, 0);
for (int f = 1; f <= 100; f++) Draw(f, batch);
world.Queries = 0;
long baseline = GC.GetAllocatedBytesForCurrentThread();
for (int f = 101; f <= 300; f++) Draw(f, batch);
long allocated = GC.GetAllocatedBytesForCurrentThread() - baseline;
Check(allocated == 0, $"{allocated} bytes allocated during steady rendering");
Check(world.Queries == 200, "Redundant face lookups");
// Reuse native buffers and change even the last flow without changing
// the settled matrices. The camera and live passages can move independently.
var still = new Vector4[batch.Length];
var last = batch.Length - 1;
var farEye = new Vector3(batch[last].m03, 2, 1);
var poolWithSteps = batch.ToArray();
poolWithSteps[last] = Wet(farEye.x, .5f);
Draw(400, poolWithSteps);
Check(surface.CollectSpills(world, still, farEye, sheets) == 0, "Still step flowed");
Draw(401, poolWithSteps);
still[last] = eastFlow[1];
Check(surface.CollectSpills(world, still, eye, sheets) == 0 &&
    surface.CollectSpills(world, still, farEye, sheets) == 1 &&
    Near(sheets[0].Strength, .25f), "Missed late flow or camera change");
world.Buried = true;
Check(surface.CollectSpills(world, still, farEye, sheets) == 0, "A new obstruction was ignored");
world.Buried = false;
Check(surface.CollectSpills(world, still, farEye, sheets) == 1, "Removed obstruction still blocks the spill");
still[last] = new(.25f, 0, 0, 0);
Check(surface.CollectSpills(world, still, farEye, sheets) == 0, "In-place reversal ignored");
still[last] = eastFlow[1];
Check(surface.CollectSpills(world, still[..last], farEye, sheets) == 0 &&
    surface.CollectSpills(world, still, farEye, sheets) == 1, "Flow length change ignored");
still[1] = eastFlow[1];
Check(surface.CollectSpills(world, still, eye, sheets.AsSpan(0, 1)) == 1 &&
    surface.CollectSpills(world, still, farEye, sheets) == 1, "A full output buffer cached only the first spill");
still[1] = default;
Check(surface.CollectSpills(world, still, farEye, sheets) == 1, "The far spill disappeared");
(poolWithSteps[last], poolWithSteps[last - 1]) = (poolWithSteps[last - 1], poolWithSteps[last]);
Draw(402, poolWithSteps);
Check(surface.CollectSpills(world, still, farEye, sheets) == 0, "Reordered matrices kept the old donor");
still[last] = default;
Draw(410, batch);
Check(surface.CollectSpills(world, still, eye, sheets) == 0, "Static water inherited motion");
long spillBaseline = GC.GetAllocatedBytesForCurrentThread();
for (int f = 411; f <= 610; f++)
{
    Draw(f, batch);
    still[1] = f % 4 < 2 ? eastFlow[1] : default;
    Check(surface.CollectSpills(world, still, eye, sheets) == (f % 4 < 2 ? 1 : 0), "In-place flow update missed");
}
long spillBytes = GC.GetAllocatedBytesForCurrentThread() - spillBaseline;
Check(spillBytes == 0, $"{spillBytes} bytes allocated during repeated spill checks");
// A tank can keep the same footprint while every height changes. Compare
// the rendered batches including a closed door, a reorder, and a new cell.
void ChangingBatch(bool shuffle, int frames)
{
    surface.Reset();
    var pool = batch.ToArray();
    var timer = System.Diagnostics.Stopwatch.StartNew();
    uint fingerprint = 2166136261;
    for (int i = 0; i < frames; ++i)
    {
        pool[1] = pool[1] with { m11 = .7f + (i % 47) * .02f, m13 = .35f + (i % 47) * .01f };
        if (i % 29 == 1 && shuffle) (pool[1], pool[16]) = (pool[16], pool[1]);
        if (i % 41 == 0 && shuffle) pool[32] = Wet(i % 82 == 0 ? -17 : 65, .6f);
        var frame = Draw(i, pool);
        for (int j = 0; j < 48; ++j)
        {
            fingerprint = (fingerprint ^ BitConverter.SingleToUInt32Bits(frame[j].m11)) * 16777619;
            fingerprint = (fingerprint ^ BitConverter.SingleToUInt32Bits(frame[j].m03)) * 16777619;
        }
    }
    timer.Stop();
    if (frames == 128)
        Check(fingerprint == (shuffle ? 0x05A69B15u : 0x9BCBBD11u), "Liquid positions diverged from the original batch renderer");
    Console.WriteLine($"1,023 moving cells, reorder={shuffle}, {frames} batches, {timer.Elapsed.TotalMilliseconds / frames:F4} ms/batch, {fingerprint:X8}");
}
ChangingBatch(false, 128);
ChangingBatch(true, 128);
if (args.Contains("--profile"))
{
    ChangingBatch(false, 2000);
    ChangingBatch(true, 2000);
    surface.Reset();
    for (int run = 0; run < 4; run++)
    {
        int first = 301 + run * 3000;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int f = first; f < first + 3000; f++) Draw(f, batch);
        Console.WriteLine($"1,023 settled cells including a door, 3000 batches: {watch.Elapsed.TotalMilliseconds:F2} ms");
    }
    for (int run = 0; run < 4; run++)
    {
        still[1] = run % 2 == 0 ? default : eastFlow[1];
        int sum = 0;
        const int samples = 30000;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int f = 0; f < samples; f++) sum += surface.CollectSpills(world, still, eye, sheets);
        watch.Stop();
        Check(sum == (run % 2) * samples, "Spill profile changed results");
        Console.WriteLine($"1,023 settled cells, {run % 2} cascade(s), {samples} spill scans: {watch.Elapsed.TotalMilliseconds:F2} ms");
    }
}
surface.Reset();
Draw(1, batch);
Check(Near(Draw(2, batch)[0].m00, 2f), "Resting open doorway was not merged");
door.IsOpen = false;
Check(Near(Draw(3, batch)[0].m00, 1.9f), "Door closure missed at static water levels");
door.IsOpen = true;
Check(Near(Draw(4, batch)[0].m00, 2f), "Door opening missed at static water levels");
world.Buried = true;
Check(Near(Draw(5, batch)[0].m00, 1.9f), "Buried seam remained open");
world.Buried = false;
Draw(6, batch);
(batch[2], batch[3]) = (batch[3], batch[2]);
Check(Draw(7, batch)[2].m03 == batch[2].m03, "Reordered native buffer reused stale cell");
batch[2] = Wet(batch[2].m03, .5f);
float settling = Draw(8, batch)[2].m11;
Check(settling > .5f && Draw(9, batch)[2].m11 < settling, "In-place changes must continue interpolating");
Check(Draw(11, batch)[2].m11 == .5f, "Missing frame did not reset interpolation");
Check(Near(surface.Prepare(new GridController(), batch, batch.Length, 12, 1f / 60)[0].m00, 1.9f),
    "Old world's door crossed a session boundary");
SurgeChecks.Run(Check);
Console.WriteLine($"Liquid motion passed {checks} checks. No allocations in 200 simulated full batches.");
