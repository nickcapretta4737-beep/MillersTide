// dotnet run --project verification/WindowWaterChecks -c Release
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Structures;
using MillersTide;
using UnityEngine;
using static UnityEngine.Vector3;

static void Require(bool pass, string message)
{
    if (!pass) throw new InvalidOperationException(message);
}

var world = GridController.World;
var rooms = world.RoomController.Sealed;
var liquids = AtmosphericsController.World.Surfaces;
var camera = new Camera();
var visuals = new TideVisuals();
var water = new TideWindowWater();
Grid3 face = new(0, 210, 10);
var pane = new WallTransparent { BlockingGrids = [face] };
world.Panes.Add(pane);
Vector3 eye = new(-2.5f, 21.7f, -2.2f);
Vector3 normal = right;
var farSide = new WorldGrid(face.ToVector3() + normal).Value;
var drySide = new WorldGrid(face.ToVector3() - normal).Value;
rooms.Add(drySide);

// Reproject each vertex along its line of sight onto the real 2 m opening.
Vector3[] Draw(bool wet = true, float sun = 1f)
{
    camera.transform.position = eye;
    Time.unscaledTime += 1f / 60f;
    Graphics.Draws = 0;
    water.Draw(camera, 7, visuals, sun);
    Require(Graphics.Draws == (wet ? 1 : 0), wet ? "Missing wet pane" : "Tint in air");
    if (!wet) return [];
    Mesh mesh = Graphics.Last;
    Require(Graphics.Camera == camera && Graphics.Layer == 7 && Graphics.Material.renderQueue == 2999 &&
            Graphics.Material.shader.name == "Sprites/Default", "Wrong camera, layer or glass ordering");
    Require(mesh.Vertices.Length == mesh.Colors.Length && mesh.Triangles.Length > 0 && mesh.Triangles.Length % 3 == 0 &&
            mesh.Triangles.All(i => i >= 0 && i < mesh.Vertices.Length) && mesh.Colors.All(c => c.a is >= 0f and <= 1f),
            "Bad mesh buffers");
    Vector3 center = face.ToVector3();
    return mesh.Vertices.Select(vertex =>
    {
        float scale = Dot(center - eye, normal) / Dot(vertex - eye, normal);
        Require(scale is > 0f and < 1f, "Murk crossed into the room");
        Vector3 p = eye + (vertex - eye) * scale;
        Vector3 d = p - center;
        Require(MathF.Max(MathF.Abs(d.x), MathF.Max(MathF.Abs(d.y), MathF.Abs(d.z))) <= 1.0001f,
            "Oblique view bled outside the opening");
        return p;
    }).ToArray();
}

// Use the actual triangle buffers and alpha blend for a ray inside the pane.
// Choose samples away from shared edges so no triangle is counted twice.
float Opacity(Vector3[] projection, Vector3 point, float distance = float.PositiveInfinity)
{
    float remaining = 1f;
    Mesh mesh = Graphics.Last;
    int[] indices = mesh.Triangles;
    float Area(Vector3 u, Vector3 v) => Dot(Cross(u, v), normal);
    for (int i = 0; i < indices.Length; i += 3)
    {
        int a = indices[i], b = indices[i + 1], c = indices[i + 2];
        Vector3 ab = projection[b] - projection[a], ac = projection[c] - projection[a], ap = point - projection[a];
        float area = Area(ab, ac);
        if (MathF.Abs(area) < 1e-6f) continue;
        float v = Area(ap, ac) / area, w = Area(ab, ap) / area, u = 1f - v - w;
        if (u < 0 || v < 0 || w < 0 || (mesh.Vertices[a] - projection[a]).magnitude > distance) continue;
        remaining *= 1f - (u * mesh.Colors[a].a + v * mesh.Colors[b].a + w * mesh.Colors[c].a);
    }
    return 1f - remaining;
}

Vector3 low = new(0, 20.31f, 0.73f), high = new(0, 21.56f, 0.73f);
Draw(false);
Require(visuals.SurfaceQueries == 0, "Dry high window still sampled the ocean");
liquids[drySide] = 22f;
Draw(false);
liquids.Clear();
rooms.Add(farSide);
liquids[farSide] = 20.45f;
var partial = Draw();
Require(MathF.Abs(partial.Max(p => p.y) - 20.45f) < 0.0001f && Opacity(partial, low) > 0.5f &&
        Opacity(partial, high) == 0f, "A partial flood failed to clip to the liquid surface");
liquids[farSide] = 22f;
var flooded = Draw();
float calm = Opacity(flooded, high);
Require(calm is > 0.5f and < 0.95f && Opacity(flooded, high, 0.5f) < calm, "Missing calm depth gradient");
liquids.Clear();
Draw(false);
visuals.Wave = p => p.x > 0f ? 8f : 0f;
Draw(false);
rooms.Remove(farSide);
var wave = Draw();
float surge = Opacity(wave, high);
Require(surge > 0.97f && surge > calm && Opacity(wave, high, 0.5f) < surge, "Wave too clear or near props hidden");
Require(Graphics.Last.Colors.All(c => c.b > 0.95f), "Surge failed to use the underwater wave tint");
Draw(sun: -1f);
Require(Graphics.Last.Colors.All(c => c.r < 0.05f), "Night did not reach the shared fog palette");
Console.WriteLine($"PASS interior flooding, drain, oblique projection and depth. Distant calm {calm:P1}, surge {surge:P1}");

world.Panes.Add(new WallTransparent { BlockingGrids = [face] });
Time.unscaledTime += 1f;
Require(Draw().Length == wave.Length, "Double padded glass multiplied the murk");
world.Panes.RemoveAt(1);
pane.IsBroken = true;
Draw(false);
pane.IsBroken = false;
pane.IsBeingDestroyed = true;
Draw(false);
pane.IsBeingDestroyed = false;
pane.CanAirPass = true;
Draw(false);
pane.CanAirPass = false;
pane.IsCursor = true;
Time.unscaledTime += 1f;
Draw(false);
pane.IsCursor = false;
Time.unscaledTime += 1f;
world.Solid.Add(farSide);
Draw(false);
world.Solid.Clear();
eye = new(3f, 21f, 1f);
normal = -right;
visuals.Wave = p => p.x < 0f ? 8f : 0f;
Draw(false);
rooms.Clear();
Draw();
eye = new(28f, 21f, 1f);
var distant = Draw();
Require(distant.Length < wave.Length && Opacity(distant, high) > 0.97f, "Far-pane sampling lost coverage");
eye = new(60f, 21f, 1f);
Draw(false);
Console.WriteLine("PASS shared face, broken pane, solid frame, reversed view, reduced distant sampling and range culling");

face = new(10, 190, 0);
pane.BlockingGrids = [face];
eye = new(1f, 19f, -3f);
normal = forward;
visuals.Wave = null;
visuals.Swell = 0.36f;
Time.unscaledTime += 1f;
var coast = Draw();
Require(MathF.Abs(coast.Max(p => p.y) - 18.36f) < 0.0001f, "Swell height missed glass");
visuals.Wave = p => MathF.Max(0, 19.3f - p.y);
var breaking = Draw();
Require(Opacity(breaking, new(0.62f, 18.09f, 0)) > calm && Opacity(breaking, new(0.62f, 18.74f, 0)) > 0.5f &&
        Opacity(breaking, new(0.62f, 19.94f, 0)) == 0, "Wave failed to cover the waterline or tinted air");
visuals.Wave = null;
visuals.Swell = 0f;
Draw(false);
face = new(10, 220, 10);
pane.BlockingGrids = [face];
eye = new(1f, 24f, 1f);
normal = -up;
Time.unscaledTime += 1f;
liquids[new Grid3(10, 210, 10)] = 21.98f;
Draw(false);
liquids[new Grid3(10, 210, 10)] = 22f;
Draw();
eye = new(1f, 20f, 1f);
normal = up;
Draw(false);
liquids[new Grid3(10, 230, 10)] = 22.02f;
Draw();
world.Panes[0] = new WallTransparent { BlockingGrids = [face], PrefabName = "StructureFloorGrating" };
Time.unscaledTime += 1f;
Draw(false);
var shutter = new Door { BlockingGrids = [face], PrefabName = "StructureWindowShutter" };
world.Panes[0] = shutter;
Time.unscaledTime += 1f;
Draw();
shutter.CanAirPass = true;
Draw(false);
// A high glass wall stays dry without ocean sampling. A new liquid cell
// against a single pane must show up before the next nearby-structure scan.
world.Panes.Clear();
rooms.Clear();
liquids.Clear();
visuals.SurfaceQueries = 0;
eye = new(-4f, 30f, 0f);
normal = right;
for (int y = 0; y < 10; y++)
for (int z = 0; z < 10; z++)
    world.Panes.Add(new WallTransparent { BlockingGrids = [new Grid3(0, 210 + 20 * y, -90 + 20 * z)] });
Time.unscaledTime += 1f;
for (int i = 0; i < 12; i++) Draw(false);
Require(visuals.SurfaceQueries == 0, "Dry glass wall sampled offshore heights");
face = world.Panes[55].BlockingGrids[0];
liquids[new WorldGrid(face).Value] = 31.6f;
Require(Draw().Length > 0, "Flood against a high pane missed the first frame");
liquids.Clear();
Draw(false);
Console.WriteLine("PASS 100 dry windows skip ocean probes for 12 frames, immediate reflood and drainage");
water.Dispose();
Require(!Graphics.Last && !Graphics.Material && Texture2D.whiteTexture, "Leaked resources or destroyed shared texture");
Console.WriteLine("PASS swell, wave across waterline, horizontal windows, grating exclusion, shutters, cleanup");
