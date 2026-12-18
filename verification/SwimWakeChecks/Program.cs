// dotnet run --project verification/SwimWakeChecks -c Release
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Structures;
using MillersTide;
using UnityEngine;

int count = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    count++;
}

foreach (bool native in new[] { true, false })
foreach (int fps in new[] { 30, 60, 144 })
{
    var motion = new TideSwimWakeMotion();
    TideWakeKind Tick(float x, float y, float water = 1.6f) =>
        motion.Advance(new(x, y - .7f, 1), y - 1.6f, y, water, native, 1f / fps, out _, out _);
    Check(Tick(0, 1.4f) == TideWakeKind.None && Tick(0, 1.605f) == TideWakeKind.Surface, "Missed head emergence");
    for (int i = 0; i < fps; i++)
        Check(Tick(0, 1.6f + (i % 2 == 0 ? .002f : -.002f)) == TideWakeKind.None, "Waterline chatter");
    Check(Tick(0, 1.68f) == TideWakeKind.None && Tick(0, 1.56f) == TideWakeKind.Dive, "Dive");
    Check(Tick(0, 1.56f, 1.5f) == TideWakeKind.Surface, "Surface moved under camera");
    int trails = 0;
    for (int i = 0; i <= 2 * fps; ++i)
        if (Tick(1.8f * i / fps, 1.56f, 1.5f) == TideWakeKind.Trail) trails++;
    Check(trails is >= 10 and <= 13, "Frame-rate dependent stroke spacing");
    Check(Tick(300, 1.1f) == TideWakeKind.None, "Teleport splash");
    for (int i = 0; i < fps; i++) Check(Tick(300 + i * .1f, 1.1f) == TideWakeKind.None, "Deep wake");
    Check(Tick(1, 3.5f) == TideWakeKind.None && Tick(1, 3.1f) == TideWakeKind.Entry, "Feet first entry");
    Check(motion.Advance(new(1, 1, 1), 0, 1, 1.6f, !native, .02f, out _, out _) == TideWakeKind.None,
        "Crossing sources invented a splash");
}

// The stride must survive alternating ocean/native samples and brief door
// seams, without inventing head crossings or footsteps while standing still.
foreach (int fps in new[] { 24, 60, 144 })
foreach (float speed in new[] { .18f, 1.6f, 3.8f })
{
    var motion = new TideSwimWakeMotion();
    float dt = 1f / fps;
    int steps = 0;
    float last = 0f, maxGap = 0f;
    for (int i = 0; i < fps * 5; ++i)
    {
        if (i % 5 == 2) { motion.MissSurface(dt); continue; }
        float t = i * dt;
        TideWakeKind kind = motion.Advance(new(t * speed, .91f, 1f), 0, 1.62f,
            i % 2 == 0 ? .04f : .055f, i % 2 == 0, dt, out var dir, out float strength);
        if (kind == TideWakeKind.None) continue;
        Check(kind == TideWakeKind.Step && dir.x > .99f && strength is > .33f and <= 1f,
            "Weak or incorrect wading impulse");
        if (steps == 0 && speed > 1f) Check(t < .14f, "First footfall lagged");
        maxGap = Math.Max(maxGap, t - last);
        last = t;
        steps++;
    }
    Check(steps >= 10 && maxGap < .51f, $"Visible gaps in {speed} m/s walk at {fps} fps");
    motion.MissSurface(.12f);
    for (int i = 0; i < fps * 2; i++)
        Check(motion.Advance(new(1f + .012f * MathF.Sin(i), .91f, 1f), 0, 1.62f,
            .07f, true, dt, out _, out _) == TideWakeKind.None, "Stale track or idle footstep");
}

var liquid = new TideLiquidSurface();
var world = new GridController();
var sea = new TideVisuals { Level = 1f, Slope = .08f };
var a = new Grid3(10, 10, 10);
var b = a + Grid3.East;
Matrix4x4 Wet(float x, float h, float floor = 0) => new(x, floor, 1f, h);
Matrix4x4[] Draw(int frame, params Matrix4x4[] cells) =>
    liquid.Prepare(world, cells, cells.Length, frame, .016f);
Draw(1, Wet(1, .2f));
var smoothed = Draw(2, Wet(1, 1f))[0];
Check(liquid.WakeHeight(world, 2, a, 1, 1, out float y) && Math.Abs(y - smoothed.m11) < .001f && y < 1,
    "Sampled raw liquid height instead of eased visible surface");
Check(!liquid.WakeHeight(world, 3, a, 1, 1, out _) && !liquid.WakeHeight(new(), 2, a, 1, 1, out _),
    "Stale batch or world");
Draw(3, Wet(1, 2), Wet(1, .32f, 2));
Check(!liquid.WakeHeight(world, 3, a, 1, 1, out _) &&
    liquid.WakeHeight(world, 3, a + Grid3.Up, 1, 1, out y) && Math.Abs(y - 2.32f) < .001f, "Stacked liquid");
Draw(5, Wet(1, 1.4f));
Draw(6, Wet(1, 1), Wet(3, .4f));
Check(!liquid.WakeHeight(world, 6, b, 3, 1, out _) && liquid.WakeHeight(world, 6, b, 2.01f, 1, out _),
    "Wake ahead of advancing edge");
Draw(8, Wet(1, 1), Wet(3, 1));
var edges = new Dictionary<Grid3, bool>();
TideSwimWakeSurface Patch(bool ocean = false) => new(world, sea, ocean ? null : liquid, 8, a, 1, edges);
var door = new Door { GridController = world, CanAirPass = true };
world.Barriers[new(20, 10, 10)] = [door];
Check(!Patch().Sample(2.1f, 1, out _) && !Patch(true).Sample(2.1f, 1, out _), "Closed door");
Vector3 atDoor = new(1.95f, 1, 1);
Check(Patch().Footfall(atDoor, Vector3.right, true) == atDoor, "Boot splash crossed a shut door");
door.IsOpen = true;
edges.Clear();
var patch = Patch();
world.Calls = 0;
for (int i = 0; i < 120; ++i) Check(Patch().Sample(2.1f, 1, out _), "Open door");
Check(world.Calls == 1 && !patch.Sample(2.1f, 2.1f, out _), "Repeated face probes or corner cutting");
var left = Patch().Footfall(atDoor, Vector3.right, true);
var right = Patch().Footfall(atDoor, Vector3.right, false);
Check(left.x > 2f && left.z > 1f && right.z < 1f, "Boot contact did not alternate through open door");
world.RoomController.Rooms.Add(b);
Check(!Patch(true).Sample(2.1f, 1, out _), "Sea wake leaked into room");
world.RoomController.Rooms.Clear();
world.Barriers.Clear();

var batch = new TideSwimWakeGeometry();
Vector3 source = new(1, 1.08f, 1);
void Begin(float light = 1) => batch.Begin(source, Vector3.right, Vector3.up, light, 9.81f);
void Add(float age = .12f) => batch.Add(Patch(true), source, Vector3.forward, TideWakeKind.Surface, 1, age, age, 5);
Begin();
Add();
int vertices = batch.Vertices;
Check(vertices > 111 && batch.IndexCount > 432 && batch.Points.Take(vertices).Any(p => p.y > 1.22f),
    "No rising spray and raised ridge");
Check(batch.Points.Skip(111).Take(vertices - 111).Any(p => p.z > 1.3f && Math.Abs(p.x - 1) < .24f &&
    p.y > source.y), "First person emergence has no spray in front of the eye");
Check(Math.Abs(batch.Points[0].y - (sea.Level + sea.Slope * batch.Points[0].x)) < .01f, "Detached sloping ring");
var first = batch.Points[0];
byte sun = batch.Colors[0].r;
Begin();
batch.Add(Patch(true), source, Vector3.forward, TideWakeKind.Step, .84f, .12f, .16f, 9);
Check(batch.Vertices is > 111 and <= 143 && batch.Points.Skip(111).Take(batch.Vertices - 111)
    .Any(p => p.z > source.z + .55f && p.y > source.y), "Missing forward boot spray");
Begin(0);
Add(.51f);
Check(batch.Colors[0].r < sun && (batch.Points[0] - source).sqrMagnitude > (first - source).sqrMagnitude,
    "No night tint or ring expansion");
sea.DryAt = 1f;
Begin();
Add(.72f);
Check(batch.IndexCount > 0 && batch.Points.Take(batch.Vertices).All(p => p.x < 1f), "Dry bank");
sea.DryAt = 100;
void Fill()
{
    Begin();
    for (int i = 0; i < TideSwimWakeGeometry.Limit + 3; ++i) Add();
}
Fill();
Check(batch.Vertices == vertices * TideSwimWakeGeometry.Limit && batch.Vertices < 65535, "Unbounded wake batch");
Check(batch.Indices.Take(batch.IndexCount).All(i => i >= 0 && i < batch.Vertices), "Invalid triangle");
long baseline = GC.GetAllocatedBytesForCurrentThread();
for (int i = 0; i < 120; ++i) Fill();
long bytes = GC.GetAllocatedBytesForCurrentThread() - baseline;
Check(bytes == 0, $"Steady geometry allocated {bytes} bytes");
Begin();
Add(1);
Check(batch.IndexCount == 0 && batch.Vertices == 0, "Uncleared wake");
var atlas = TideSwimWakeGeometry.CreateAtlas();
Check(atlas.Max(p => p.a) > 245 && atlas.Take(TideSwimWakeGeometry.Resolution).All(p => p.a == 0) &&
    atlas.TakeLast(TideSwimWakeGeometry.Resolution).All(p => p.a == 0), "Atlas edge bleed");
Console.WriteLine($"Swimmer wake passed {count} checks, no allocations in 120 full geometry batches.");
