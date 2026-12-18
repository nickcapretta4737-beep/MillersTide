// dotnet run --project verification/OceanStress -c Release
// The stub mesh copies each upload. Timings include those copies and exclude rendering.
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using MillersTide;
using UnityEngine;

static void Check(bool ok) { if (!ok) throw new InvalidDataException(); }

static void Measure(string scenario, int passes, Action<int> action)
{
    for (int i = 0; i < 15; i++) action(i);
    var start = Stopwatch.GetTimestamp();
    for (int i = 0; i < passes; i++) action(i);
    Console.WriteLine($"{scenario} {Stopwatch.GetElapsedTime(start).TotalMilliseconds / passes:F3} ms/pass");
}

var world = RoomController.World;
var room = new Room();
for (int x = -39; x <= 39; x += 2)
for (int z = -39; z <= 39; z += 2)
for (int y = 15; y <= 21; y += 2)
{
    var cell = new WorldGrid(new Vector3(x,y,z));
    room.Grids.Add(cell);
    world.RoomLookup.TryAdd(cell.Value, room);
}
var bounds = new TideRoomWaveBounds();
var cells = new TideOceanRoomCells();
var eye = new Vector3(1,17,1);
var hull = bounds.At(room, eye, 0);
int revision = cells.Refresh(world, 18, 0, .5f);
Check(bounds.Volumes.Count == 1 && cells.Cells.Count == 1600 && cells.CellsAbove.Count == 1600);
Measure("6400-cell dry-room hull", 150, i => Check(bounds.At(room,eye,i+1).Equals(hull)));
Measure("6400-cell ocean cuts", 150, i => Check(cells.Refresh(world,18,i+1,.5f) == revision));
// Move a room cut while keeping the cell count unchanged.
var hole = new WorldGrid(new Vector3(5,17,5));
var extra = new WorldGrid(new Vector3(41,17,5));
room.Grids[room.Grids.IndexOf(hole)] = extra;
world.RoomLookup.TryRemove(hole.Value, out _);
world.RoomLookup.TryAdd(extra.Value, room);
var extended = bounds.At(room, eye, 200);
Check(!bounds.Volumes.Any(box => box.Contains(hole.Value.ToVector3())) &&
    bounds.Volumes.Any(box => box.Contains(extra.Value.ToVector3())));
Check(cells.Refresh(world,18,200,.5f) > revision &&
    cells.Cells.Contains(new Vector2Int(41,5)) && !cells.Cells.Contains(new Vector2Int(5,5)));
// Move the opening a second time, now keeping the exterior bounds unchanged too.
var secondHole = new WorldGrid(new Vector3(7,17,3));
room.Grids[room.Grids.IndexOf(secondHole)] = hole;
world.RoomLookup.TryRemove(secondHole.Value, out _);
world.RoomLookup.TryAdd(hole.Value, room);
Check(bounds.At(room, eye, 201).Equals(extended));
Check(!bounds.Volumes.Any(box => box.Contains(secondHole.Value.ToVector3())) &&
    bounds.Volumes.Any(box => box.Contains(hole.Value.ToVector3())));
cells.Refresh(world,18,201,.5f);
Check(cells.Cells.Contains(new Vector2Int(5,5)) && !cells.Cells.Contains(new Vector2Int(7,3)));
Console.WriteLine("PASS same-size room edits");

const int columns = 11;
int rows = TideWaveLook.RenderRows;
var points = new Vector3[columns * rows];
var texture = new Vector2[points.Length];
var faces = new List<int>();
for (int row = 0; row < rows; row++)
for (int col = 0; col < columns; col++)
{
    int i = row * columns + col, j = i + columns;
    float lateral = (col - 5) * 16;
    TideWaveLook.GetColumn(lateral).GetRenderPoint(row, 180f, new TideWaveLook.Shoulder(0f), out float y, out float z, out float v);
    points[i] = new(lateral, y, z);
    texture[i] = new(lateral / TideWaveLook.TextureRepeatMetres, v);
    if (row + 1 < rows && col + 1 < columns)
        faces.AddRange([i,j,i+1,i+1,j,j+1,i,i+1,j,i+1,j+1,j]);
}
int[] indices = faces.ToArray();
var mesh = new Mesh();
var clip = new TideRoomClip();
using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
foreach (int side in new[]{1,4,12,20})
{
    var boxes = new Bounds[side * side];
    void Draw(int i)
    {
        float front = (i % 60 - 30) * 1.2f;
        var hull = new Bounds(new(0,6,-front), new(8*side,12,8*side));
        for (int x = 0; x < side; x++)
        for (int z = 0; z < side; z++)
            boxes[x * side + z] = new Bounds(new(8*x - 4*(side-1),6,8*z-4*(side-1)-front), new(6.1f,12,6.1f));
        if (side == 1) boxes[0] = hull;
        clip.Build(mesh, points, texture, indices, hull, false, boxes);
    }
    Measure($"Clipping {boxes.Length} rooms", 120, Draw);
    for (int i = 0; i < 60; i++)
    {
        Draw(i);
        Check(mesh.triangles.Length > 0 && mesh.triangles.All(v => (uint)v < mesh.vertices.Length));
        Check(mesh.uv.Length == mesh.vertices.Length);
        sha.AppendData(MemoryMarshal.AsBytes(mesh.vertices.AsSpan()));
        sha.AppendData(MemoryMarshal.AsBytes(mesh.uv.AsSpan()));
        sha.AppendData(MemoryMarshal.AsBytes(mesh.triangles.AsSpan()));
    }
}
Console.WriteLine($"PASS 240 clipped meshes, positions/UVs/indices SHA256 {Convert.ToHexString(sha.GetHashAndReset())}");

namespace UnityEngine { public readonly record struct Vector2Int(int x, int y); }
