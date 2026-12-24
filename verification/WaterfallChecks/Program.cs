// dotnet run --project verification/WaterfallChecks -c Release
using MillersTide;
using UnityEngine;

int count = 0;
void Check(bool ok, string detail)
{
    if (!ok) throw new Exception(detail);
    count++;
}

var mesh = new TideWaterfallGeometry();
void Start(float seconds = 0f) => mesh.Begin(seconds, Vector3.right, Vector3.up, 1f, 9.81f);
bool Near(Vector3 a, Vector3 b) => (a - b).sqrMagnitude < 0.00001f;
var lip = new Vector3(-9, 12, 13);
TideSpillStream Fall(Vector3 direction, float strength = 1f, bool hit = true, float drop = 8f, float reach = 3f) =>
    new(lip, direction, .5f, drop, reach, 1.6f, strength, hit);

void Validate()
{
    Check(mesh.Vertices > 0 && mesh.Vertices < 65535 && mesh.Triangles > 0, "Mesh size");
    Check(mesh.Indices.Take(mesh.Triangles * 3).All(i => i >= 0 && i < mesh.Vertices), "Invalid triangle");
    Check(mesh.Points.Take(mesh.Vertices).All(p => float.IsFinite(p.sqrMagnitude)), "Nonfinite position");
    Check(mesh.UV.Take(mesh.Vertices).All(v => v.x > 0 && v.x < 1 && float.IsFinite(v.y)), "Bad atlas coordinates");
}

foreach (var axis in new[] { Vector3.right, Vector3.forward, Vector3.right * -1, Vector3.forward * -1 })
{
    var fall = Fall(axis);
    Start();
    mesh.Add(fall, 5);
    Validate();
    // Near mesh has 25 rows of 11 vertices on both surfaces for this 8 m fall.
    const int stride = 22, top = 16, rear = 5, middle = 12 * stride, last = 24 * stride;
    Check(Near(mesh.Points[top], lip), "Sheet detached from lip");
    Check(Near(mesh.Points[rear], lip - Vector3.up * .5f), "Wrong initial depth");
    Check(MathF.Abs(mesh.Points[middle + top].y - 10f) < .0001f, "Arc is not ballistic");
    Check((mesh.Points[middle + top] - mesh.Points[middle + rear]).sqrMagnitude > .001f, "No side thickness");
    Check(Near(mesh.Points[last + top], lip + axis * 3 - Vector3.up * 8), "Sheet ends above or past target");
    var before = mesh.Points[middle + top];
    var uv = mesh.UV[middle + top];
    int impactVertices = mesh.Vertices;
    Start(.17f);
    mesh.Add(fall, 5);
    // 1.57 repeats/s at 3x speed. Allow for the moving ripple at both samples.
    Check(Mathf.Repeat(uv.y - mesh.UV[middle + top].y, 1f) is > .74f and < .86f &&
        !Near(mesh.Points[middle + top], before), "Sheet did not follow the accelerated discharge");
    Start(7235.25f);
    mesh.Add(fall, 5);
    Check(MathF.Abs(mesh.UV[middle].y - mesh.UV[middle + 11].y) < .09f, "Texture aliasing along side");
    Start();
    mesh.Add(Fall(axis, hit: false), 5);
    Check(mesh.Vertices < impactVertices && mesh.Colors[last + top].a == 0, "Suspended splash");
    Start();
    mesh.Add(fall, 40);
    Check(mesh.Vertices < impactVertices / 2, "No distant simplification");
}

Start();
mesh.Add(Fall(default, reach: 0), 3);
Validate();
Check(Near((mesh.Points[5] + mesh.Points[16]) * .5f, lip), "Vertical column off center");
Start();
mesh.Add(Fall(Vector3.up), 3);
mesh.Add(Fall(Vector3.right, strength: 0), 3);
mesh.Add(Fall(Vector3.right, drop: float.NaN), 3);
mesh.Add(Fall(Vector3.right), 65);
Check(mesh.Vertices == 0 && mesh.Triangles == 0, "Invalid or distant flow rendered");

var high = Fall(Vector3.forward);
void Fill(float time)
{
    Start(time);
    for (int i = 0; i < TideWaterfallGeometry.MaxFalls + 8; i++) mesh.Add(high, 0);
}
Fill(.7f);
Validate();
int[] maximumIndices = mesh.Indices.Take(mesh.Triangles * 3).ToArray();
Check(mesh.IndicesChanged, "New waterfalls did not populate the index buffer");
long mark = GC.GetAllocatedBytesForCurrentThread();
int indexChanges = 0;
for (int i = 0; i < 80; i++)
{
    Fill(i * .01f);
    if (mesh.IndicesChanged) indexChanges++;
}
long bytes = GC.GetAllocatedBytesForCurrentThread() - mark;
Check(bytes == 0, $"Geometry allocated {bytes} bytes in 80 full batches");
Check(indexChanges == 0 && maximumIndices.AsSpan().SequenceEqual(mesh.Indices.AsSpan(0, mesh.Triangles * 3)),
    "Moving a waterfall rewrote its unchanged index layout");
int maximum = mesh.Vertices;
Start();
Check(mesh.Vertices == 0 && mesh.Triangles == 0, "Ghosts after clearing streams");

// Compare reused subranges to a brand new mesh. Reordering streams can
// leave both totals unchanged while invalidating every following offset.
void Layout(bool changed, params (TideSpillStream stream, float distance)[] falls)
{
    var fresh = new TideWaterfallGeometry();
    fresh.Begin(.41f, Vector3.right, Vector3.up, 1f, 9.81f);
    Start(.41f);
    foreach (var (stream, distance) in falls)
    {
        mesh.Add(stream, distance);
        fresh.Add(stream, distance);
    }
    Check(mesh.IndicesChanged == changed, "Unexpected index upload decision");
    Check(mesh.Vertices == fresh.Vertices && mesh.Triangles == fresh.Triangles &&
        mesh.Indices.AsSpan(0, mesh.Triangles * 3).SequenceEqual(fresh.Indices.AsSpan(0, fresh.Triangles * 3)),
        "Cached sheet, edge or spray triangles address the wrong stream");
}
var shortDrop = Fall(Vector3.right, drop: 1.5f);
var suspended = Fall(Vector3.forward, hit: false);
Layout(true, (high, 3), (shortDrop, 5), (high, 37));
Layout(false, (Fall(Vector3.right), 5), (shortDrop, 8), (high, 25));
Layout(true, (shortDrop, 5), (high, 3), (high, 37));
Layout(true, (shortDrop, 5), (suspended, 3), (high, 37));
Layout(true, (shortDrop, 5), (suspended, 3));
Layout(false, (shortDrop, 5), (suspended, 3));
Layout(true, (shortDrop, 5), (suspended, 22));
Layout(true, (shortDrop, 5), (suspended, 22), (high, 29));
Layout(true);
Layout(true, (shortDrop, 5), (suspended, 22), (high, 29));

var tracking = new TideWaterfallTracking();
var low = new TideSpillStream(lip - Vector3.up, high.Direction, .12f, 6f, 1.2f, .7f, .3f, true);
var side = Fall(Vector3.right);
foreach (int fps in new[] { 30, 60, 120 })
{
    tracking.Clear();
    tracking.Update([high, side], 0, 1f / fps);
    for (int frame = 1; frame <= fps / 5; frame++)
        tracking.Update([side, low], frame, 1f / fps);
    Check(tracking.Count == 2 && tracking[0].Lip == side.Lip, "Outlet reassigned by list order");
    Check(MathF.Abs(tracking[1].Lip.y - (low.Lip.y + MathF.Exp(-2.8f))) < .0001f, "Lip smoothing rate");
    Check(MathF.Abs(tracking[1].Lip.y - tracking[1].Distance - 5f) < .0001f && tracking[1].Reach == low.Reach,
        "Contact point drifted");
}
tracking.Update([], 25, .01f);
Check(tracking.Count == 0, "Stopped stream still tracked");
tracking.Update([high], 26, .01f);
Check(tracking[0].Lip == high.Lip, "Stopped stream replayed");
tracking.Update([low], 29, .01f);
Check(tracking[0].Lip == low.Lip, "Stale history over a frame gap");
tracking.Update([high, high], 30, .01f);
Check(tracking[0].Lip.y < high.Lip.y && tracking[1].Lip == high.Lip, "Reused one prior sample twice");
var crowded = Enumerable.Repeat(high, TideWaterfallGeometry.MaxFalls + 3).ToArray();
tracking.Update(crowded, 31, .01f);
mark = GC.GetAllocatedBytesForCurrentThread();
for (int frame = 32; frame < 240; frame++) tracking.Update(crowded, frame, .01f);
bytes = GC.GetAllocatedBytesForCurrentThread() - mark;
Check(bytes == 0 && tracking.Count == TideWaterfallGeometry.MaxFalls, "Unbounded or allocating tracking");

var atlas = TideWaterfallAtlas.Create();
int size = TideWaterfallAtlas.Size;
Check(atlas.Length == size * size, "Atlas dimensions");
var water = atlas.Take(size * 3 / 4);
Check(water.Max(p => p.a) - water.Min(p => p.a) > 75, "No texture contrast");
Check(Enumerable.Range(0, 3 * size / 4).Average(i => Math.Abs(atlas[i].a - atlas[i + size * (size - 1)].a)) < 10f,
    "Vertical texture seam");
Console.WriteLine($"Waterfall passed {count} checks. {maximum} vertices at maximum detail and zero per-frame geometry allocations.");
LeakEffectChecks.Run(Check);
