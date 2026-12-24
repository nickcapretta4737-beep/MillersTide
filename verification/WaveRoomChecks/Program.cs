// dotnet run --project verification/WaveRoomChecks -c Release
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using MillersTide;
using UnityEngine;

static void Check(bool ok, string reason)
{
    if (!ok) throw new InvalidDataException(reason);
}

static Room Place(params Vector3[] centers)
{
    var room = new Room();
    foreach (Vector3 center in centers)
    {
        var cell = new WorldGrid(center);
        room.Grids.Add(cell);
        RoomController.World.RoomLookup.AddOrUpdate(cell.Value, room, (_, _) => room);
    }
    return room;
}

var cache = new TideRoomWaveBounds();
bool Dry(Vector3 p) => cache.Volumes.Any(box => box.Contains(p));
// Four compartments sharing walls and floors, with negative coordinates and reversed grid order.
foreach (int sign in new[] { -1, 1 })
{
    RoomController.World.RoomLookup.Clear();
    Room current = null;
    for (int x = 3; x >= 1; x -= 2)
    for (int y = 3; y >= 1; y -= 2)
        current = Place(new(x * sign, y, 3 * sign), new(x * sign, y, sign));
    var hull = cache.At(current, new(sign, 1, sign), 0f);
    Check(cache.Volumes.Count == 1, "Adjacent rectangular rooms did not merge.");
    for (int i = 0; i <= 8; i++)
    for (int j = 0; j <= 8; j++)
    for (int k = 0; k <= 8; k++)
    {
        var p = new Vector3(i * .5f * sign, j * .5f, k * .5f * sign);
        Check(hull.Contains(p) && Dry(p), $"Gap in joined rooms at {p}.");
    }
    Check(!Dry(new(4.2f * sign, 1, sign)), "Hull extended into the exterior.");
    cache.Reset();
    Check(cache.Volumes.Count == 0, "Reset kept stale clipping volumes.");
}
Console.WriteLine("PASS joined rooms in both directions, including vertical seams");

RoomController.World.RoomLookup.Clear();
// Vertical slice through an L-shaped room (6 x 6 m) and a 4 x 4 m room.
// The missing upper corner and a 2 m outdoor passage should still show water.
var observer = new Vector3(1, 1, 1);
Room main = Place(new(1, 5, 1), new(1, 3, 1), new(1, 1, 5), new(1, 1, 3), observer);
Room separate = Place(new(1, 1, 9), new(1, 1, 11), new(1, 3, 9), new(1, 3, 11));
Place(new Vector3(1, 1, 7)).IsDeletionCandidate = true;
Place(new Vector3(1, 1, 105));
var enclosing = cache.At(main, observer, 1f);
foreach (var cell in main.Grids.Concat(separate.Grids))
{
    var point = cell.Value.ToVector3();
    Check(enclosing.Contains(point) && Dry(point), $"Missed sealed cell {point}.");
}
Check(!Dry(new(1, 3, 3)) && !Dry(new(1, 1, 7)), "Courtyard or outdoor passage was clipped.");
Check(!Dry(new(1, 1, 105)), "Distant base included in nearby clip.");
Check(Dry(new(1, 2, 1)) && Dry(new(1, 1, 2)), "Gap at a joint of the L.");

var clip = new TideRoomClip();
var mesh = new Mesh();
Vector3[] vertices = [new(-8, -5, 0), new(8, -5, 0), new(-8, 5, 0), new(8, 5, 0)];
Vector2[] uv = [new(0, 0), new(1, 0), new(0, 1), new(1, 1)];
// Match TideVisuals.CreateWaveIndices, including the opposite winding.
int[] indices = [0, 2, 1, 1, 2, 3, 0, 1, 2, 1, 3, 2];
foreach (int direction in new[] { -1, 1 })
foreach (bool fallback in new[] { true, false })
{
    // The wave's local X follows world Z. Reversing the crest reverses both horizontal axes.
    Vector3 Local(Vector3 p) => new((6 - p.z) * direction, p.y - 3, (p.x - 1) * direction);
    Bounds Box(Bounds b) => new(Local(b.center), new Vector3(b.size.z, b.size.y, b.size.x));
    var boxes = cache.Volumes.Select(Box).ToArray();
    if (direction < 0) Array.Reverse(boxes);
    clip.Build(mesh, vertices, uv, indices, Box(enclosing), fallback, boxes);
    // Include 5 cm of padding around each exterior face. Count the joined corner once.
    float dryArea = 6.1f * 2.1f + 4f * 2.1f + 4.1f * 4.1f;
    CheckMesh(mesh, 160f - dryArea, fallback);
    for (int z = 1; z <= 11; z += 2)
    for (int y = 1; y <= 5; y += 2)
    {
        var point = new Vector3(1, y, z);
        Check(Visible(mesh, Local(point)) != Dry(point), $"Incorrect clipping at {point}.");
    }
    Check(!Visible(mesh, Local(new(1, 2, 1))), "Water line appeared on a shared face.");
}
Console.WriteLine("PASS L-shaped room, courtyard, separate room, exterior gap, two-sided faces, UVs and fallback colors");

// Move the production crest and long trailing waterline through both rooms.
// Each surviving triangle must lie entirely beyond one face of every cut.
int samples = 0;
foreach (float height in new[] { 150f, 180f, 210f })
foreach (int direction in new[] { -1, 1 })
{
    const int columns = 3;
    int rows = TideWaveLook.RenderRows;
    var points = new Vector3[rows * columns];
    var texture = new Vector2[points.Length];
    var faces = new List<int>();
    for (int row = 0; row < rows; row++)
    for (int col = 0; col < columns; col++)
    {
        int i = row * columns + col;
        float lateral = (col - 1) * 25f;
        TideWaveLook.GetColumn(lateral).GetRenderPoint(row, height, new TideWaveLook.Shoulder(0f), out float y, out float z, out float v);
        points[i] = new(lateral, y, z);
        texture[i] = new(lateral / TideWaveLook.TextureRepeatMetres, v);
        if (row < rows - 1 && col < columns - 1)
            foreach (int index in indices) faces.Add(i + (index / 2) * columns + index % 2);
    }
    int[] surface = faces.ToArray();
    bool cutFront = false, cutWake = false;
    for (int front = -22; front <= 545; front++)
    {
        Bounds Local(Bounds b) => new(new((6 - b.center.z) * direction, b.center.y, (b.center.x - 1) * direction - front),
            new(b.size.z, b.size.y, b.size.x));
        var boxes = cache.Volumes.Select(Local).ToArray();
        clip.Build(mesh, points, texture, surface, Local(enclosing), false, boxes);
        Check(mesh.triangles.Length > 0, "The whole exterior wave disappeared.");
        if (mesh.vertices.Length > points.Length)
        {
            cutFront |= front < 20;
            cutWake |= front > 300;
        }
        for (int i = 0; i < mesh.triangles.Length; i += 3)
        {
            Vector3 a = mesh.vertices[mesh.triangles[i]], b = mesh.vertices[mesh.triangles[i+1]],
                c = mesh.vertices[mesh.triangles[i+2]];
            foreach (var box in boxes)
            {
                bool outside = false;
                for (int axis = 0; axis < 3; axis++)
                    outside |= Math.Max(a[axis], Math.Max(b[axis], c[axis])) <= box.min[axis] + 0.0001f ||
                        Math.Min(a[axis], Math.Min(b[axis], c[axis])) >= box.max[axis] - 0.0001f;
                if (!outside) throw new Exception($"Water inside room at {height} m, direction {direction}, front {front}.");
            }
        }
        samples++;
    }
    Check(cutFront && cutWake, "Moving test did not encounter both the crest and the wake.");
}
Console.WriteLine($"PASS {samples} moving crest and wake positions in both directions at all three tide heights");

foreach (var cell in separate.Grids)
    RoomController.World.RoomLookup.TryRemove(cell.Value, out _);
cache.At(main, observer, 1.21f);
Check(!Dry(new(1, 1, 9)) && Dry(observer), "Removed room survived cache refresh.");
Place(new Vector3(1, 1, 9));
cache.At(main, observer, .9f);
Check(Dry(new(1, 1, 9)), "Clock rewind reused a stale snapshot.");
// Reuse the clip instance for the original single-volume path.
clip.Build(mesh, vertices, uv, indices, new Bounds(Vector3.zero, new(2, 2, 2)), false);
CheckMesh(mesh, 156f, false);
Check(!Visible(mesh, Vector3.zero), "Single box left water in the room.");
Console.WriteLine("PASS removal after 210 ms, clock rewind and single-volume reuse");

RoomController.World.RoomLookup.Clear();
cache.Reset();
Room fragmented = Place(Enumerable.Range(0, 256).Select(i => new Vector3((i % 16) * 4 + 1, 1, (i / 16) * 4 + 1)).ToArray());
var tail = fragmented.Grids[^1].Value.ToVector3();
cache.At(fragmented, observer, 5f);
Bounds.Probes = 0;
for (int i = 1; i <= 20; i++) cache.At(fragmented, tail, 5f + i / 120f);
Check(cache.Volumes.Count == 256 && Bounds.Probes == 256, "Revisited identical boxes after moving cells");
Console.WriteLine($"PASS 20 frames after reaching the last of 256 volumes, {Bounds.Probes} bounds probes");
var changed = new Vector3(63, 1, 63);
cache.At(fragmented, changed, 5.18f);
Check(Dry(changed), "Moving outside cached geometry missed the new cell");

RoomController.World.RoomLookup.Clear();
cache.Reset();
Room west = Place(new(1, 1, 1), new(1, 1, -1));
Room east = Place(new(3, 1, 1), new(5, 1, 1));
cache.At(west, new(1.99f, 1, 1), 7f);
Check(cache.Volumes.Count(box => box.Contains(new(2, 1, 1))) == 2, "Expected overlapping padded dry seams");
RoomController.World.RoomLookup.TryRemove(west.Grids[1].Value, out _);
west.Grids[1] = new WorldGrid(new Vector3(1, 1, 3));
RoomController.World.RoomLookup[west.Grids[1].Value] = west;
cache.At(east, new(2.01f, 1, 1), 7.01f);
Check(!Dry(new(1, 1, -1)) && Dry(new(1, 1, 3)) && Dry(new(2, 1, 1)), "Crossing dry seam retained previous room edit");
east.IsDeletionCandidate = true;
cache.At(west, new(1.99f, 1, 1), 7.02f);
Check(!Dry(new(3, 1, 1)) && Dry(new(1, 1, 1)), "Crossing back missed an opened compartment");
Console.WriteLine("PASS crossing overlapping room seams with a moved cell and a breached adjacent room in 20 ms");

static float Cross(Vector3 a, Vector3 b, Vector3 c) =>
    (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);

static bool Visible(Mesh mesh, Vector3 point)
{
    for (int i = 0; i < mesh.triangles.Length; i += 3)
    {
        var a = mesh.vertices[mesh.triangles[i]];
        var b = mesh.vertices[mesh.triangles[i + 1]];
        var c = mesh.vertices[mesh.triangles[i + 2]];
        if (Cross(a, b, c) > 0 && Cross(a, b, point) >= -1e-6f &&
            Cross(b, c, point) >= -1e-6f && Cross(c, a, point) >= -1e-6f) return true;
    }
    return false;
}

static void CheckMesh(Mesh mesh, float expectedArea, bool fallback)
{
    Check(mesh.uv.Length == mesh.vertices.Length, "Missing texture coordinates.");
    Check(mesh.colors32.Length == (fallback ? mesh.vertices.Length : 0) &&
          mesh.colors32.All(c => c == new Color32(255, 255, 255, 255)), "Wrong fallback colors.");
    double front = 0, back = 0;
    for (int i = 0; i < mesh.triangles.Length; i += 3)
    {
        var a = mesh.vertices[mesh.triangles[i]];
        var b = mesh.vertices[mesh.triangles[i + 1]];
        var c = mesh.vertices[mesh.triangles[i + 2]];
        double area = .5 * Cross(a, b, c);
        if (area > 0) front += area;
        else back -= area;
    }
    Check(Math.Abs(front - expectedArea) < .001 && Math.Abs(back - expectedArea) < .001,
        $"Expected {expectedArea} m² on each side, got {front} and {back}.");
    foreach (int i in mesh.triangles)
    {
        var p = mesh.vertices[i];
        var coord = mesh.uv[i];
        Check(p.z == 0 && Math.Abs(coord.x - (p.x + 8) / 16) < 1e-5f &&
              Math.Abs(coord.y - (p.y + 5) / 10) < 1e-5f, "UV seam after splitting a quad.");
    }
}
