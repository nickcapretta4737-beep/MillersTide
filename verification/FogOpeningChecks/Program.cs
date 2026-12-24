// dotnet run --project verification/FogOpeningChecks -c Release
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Structures;
using MillersTide;
using UnityEngine;
using static UnityEngine.Vector3;

var world = GridController.World;
var rooms = world.RoomController.Rooms;
var interior = new Room();
var camera = new Camera();
var tint = new Color(.12f, .37f, .59f);
const float density = .84f, start = 2.2f, end = 20f;
var fog = new TideFogOpenings();
Grid3 face = new(0, 250, 10);
Vector3 normal = right;
Vector3 eye = new(-3.4f, 25.7f, -1.2f);
int checks = 0;
void Require(bool pass, string name)
{
    if (!pass) throw new InvalidOperationException(name);
    checks++;
}

Grid3 Side(float sign) => new WorldGrid(face.ToVector3() + normal * sign).Value;
void Setup(params Structure[] parts)
{
    rooms.Clear();
    rooms[Side(-1)] = rooms[new WorldGrid(eye).Value] = interior;
    world.Parts.Clear();
    foreach (var part in parts)
    {
        part.BlockingGrids = [face];
        world.Parts.Add(part);
    }
    Time.unscaledTime += 2;
}

void Draw(string name, bool visible = true, float amount = density, float farDistance = end)
{
    camera.transform.position = eye;
    camera.transform.forward = (face.ToVector3() - eye).normalized;
    Time.unscaledTime += 1f / 60f;
    Graphics.Draws = 0;
    fog.Draw(camera, 7, tint, amount, start, farDistance);
    Require(Graphics.Draws == (visible ? 1 : 0), $"{name} expected {(visible ? 1 : 0)} draw(s), got {Graphics.Draws}");
    if (!visible) return;
    Mesh mesh = Graphics.Last;
    Require(Graphics.Camera == camera && Graphics.Layer == 7 && Graphics.Material.renderQueue == 2998 &&
        Graphics.Material.shader.name == "Sprites/Default", $"{name}: wrong view, layer, shader or draw order");
    Require(mesh.Vertices.Length == mesh.Colors.Length && mesh.Triangles.Length > 0 &&
        mesh.Triangles.Length % 3 == 0 && mesh.Triangles.All(i => i >= 0 && i < mesh.Vertices.Length),
        $"{name}: invalid mesh");
    Require(mesh.Colors.All(c => c.r == tint.r && c.g == tint.g && c.b == tint.b && c.a is >= 0 and <= 1),
        $"{name}: unexpected tint or alpha");

    // Each vertex, including those at the far edge of the fog bank, must
    // project back into the real two-meter opening along the eye ray.
    Vector3 center = face.ToVector3();
    bool Inside(Vector3 v)
    {
        float scale = Dot(center - eye, normal) / Dot(v - eye, normal);
        if (scale is not (> 0 and < 1)) return false;
        Vector3 p = eye + (v - eye) * scale - center;
        return MathF.Max(MathF.Abs(p.x), MathF.Max(MathF.Abs(p.y), MathF.Abs(p.z))) <= 1.0001f;
    }
    Require(mesh.Vertices.All(Inside), $"{name}: fog in room or outside projected opening");
}

// Intersect the triangles with a sight line, clipping at a simulated opaque
// surface. Distance is measured from the opening, negative inside the room.
float Opacity(Vector3 point, float distance = float.PositiveInfinity)
{
    Mesh mesh = Graphics.Last;
    Vector3 ray = (point - eye).normalized;
    float clip = (point - eye).magnitude + distance;
    float transmitted = 1f;
    int[] indices = mesh.Triangles;
    for (int i = 0; i < indices.Length; i += 3)
    {
        int a = indices[i], b = indices[i + 1], c = indices[i + 2];
        Vector3 ab = mesh.Vertices[b] - mesh.Vertices[a], ac = mesh.Vertices[c] - mesh.Vertices[a];
        Vector3 h = Cross(ray, ac);
        float det = Dot(ab, h);
        if (MathF.Abs(det) < 1e-7f) continue;
        Vector3 origin = eye - mesh.Vertices[a];
        float v = Dot(origin, h) / det;
        if (v < 0 || v > 1) continue;
        Vector3 q = Cross(origin, ab);
        float w = Dot(ray, q) / det;
        if (w < 0 || v + w > 1) continue;
        float depth = Dot(ac, q) / det;
        if (depth <= 0 || depth >= clip) continue;
        transmitted *= 1f - ((1f - v - w) * mesh.Colors[a].a + v * mesh.Colors[b].a + w * mesh.Colors[c].a);
    }
    return 1f - transmitted;
}

var window = new WallTransparent { CanLightPass = true };
Setup(window);
Draw("Window");
var single = Graphics.Last.Vertices.Length;
var positions = Graphics.Last.Vertices;
var colors = Graphics.Last.Colors;
var indices = Graphics.Last.Triangles;
Plane.Checks = 0;
Draw("Stationary view");
Require(Plane.Checks == 0, "Stationary fog considered offscreen faces again");
Require(positions == Graphics.Last.Vertices && colors == Graphics.Last.Colors && indices == Graphics.Last.Triangles,
    "Stationary view uploaded identical fog geometry");
// Deliberately avoid sampling the shared edge of adjacent triangles.
Vector3 rayPoint = face.ToVector3() + new Vector3(0, .123f, -.273f);
float near = Opacity(rayPoint, .1f), middle = Opacity(rayPoint, 10), far = Opacity(rayPoint);
Require(Opacity(rayPoint, -.4f) == 0 && Opacity(rayPoint, 0) == 0, "Interior prop or glass tinted");
Require(Opacity(rayPoint + up * 1.2f) == 0, "Fog escaped into the wall");
Require(near < middle && middle < far && MathF.Abs(far - density) < .001f,
    $"Expected depth-dependent opacity ending at {density}, got {near}, {middle}, {far}");
Draw("Drifting fog", farDistance: 14f);
Require(positions != Graphics.Last.Vertices && colors == Graphics.Last.Colors && indices == Graphics.Last.Triangles &&
    Opacity(rayPoint, 10f) > middle, "Drift should update only depth along the rays");
Draw("Returning fog");
positions = Graphics.Last.Vertices;
Draw("Thin fog", amount: .16f);
Require(positions == Graphics.Last.Vertices && colors != Graphics.Last.Colors && indices == Graphics.Last.Triangles,
    "A density change should update only the fog colors");
Require(MathF.Abs(Opacity(rayPoint) - .16f) < .001f, "Fading fog must respect the weather density");
Draw("Clear weather", false, 0);
tint = new Color(.66f, .76f, .79f);
Draw("Daylight tint");
tint = new Color(.042f, .085f, .13f);
Draw("Night tint");
var originalEye = eye;
Time.unscaledTime += 1f;
WorldGrid.Conversions = 0;
for (int i = 0; i < 20; i++)
{
    eye = originalEye + new Vector3(i * .005f, 0, 0);
    Draw("Moving eye with a drifting fog bank", farDistance: end + .02f * i);
}
Require(WorldGrid.Conversions == 2 && indices == Graphics.Last.Triangles, "Repeated fixed face conversion or mesh upload");
Console.WriteLine($"PASS 20 moving fog draws, {WorldGrid.Conversions} conversions to room cells");
eye = originalEye;
eye += new Vector3(.1f, 0, .1f);
Draw("Moving without changing tessellation");
Require(positions != Graphics.Last.Vertices && indices == Graphics.Last.Triangles,
    "Eye movement should reuse indices while updating sight lines");
eye = new(-.38f, 25.55f, 1.28f);
rooms[new WorldGrid(eye).Value] = interior;
Draw("Moving close to glass");
Require(Graphics.Last.Vertices.Length > single && MathF.Abs(Opacity(rayPoint) - density) < .001f,
    "Close view lost opening coverage");
Require(indices != Graphics.Last.Triangles, "Changing resolution left stale indices");
eye = new(-25f, 25.15f, -4.1f);
rooms[new WorldGrid(eye).Value] = interior;
Draw("Walking back across a hall");
Require(Graphics.Last.Vertices.Length < single && MathF.Abs(Opacity(rayPoint) - density) < .001f,
    "Distant opening lost fog density");
eye = new(-110f, 25f, 1f);
Draw("Out of range", false);
eye = originalEye;
Draw("Returning to the window after range culling");
var firstFace = face;
face = new Grid3(0, 250, 30);
Setup(window);
Draw("Second window with matching tessellation");
Require(MathF.Abs(Opacity(face.ToVector3() + new Vector3(0, .123f, -.273f)) - density) < .001f &&
    Opacity(rayPoint) == 0f, "A different pane reused the previous sight lines");
face = firstFace;
Setup(window);
Draw("Returning to the first window");
var distant = new Grid3(0, 250, 70);
var distantRay = distant.ToVector3() + new Vector3(0, .11f, -.31f);
window.BlockingGrids = [face, distant];
rooms[new WorldGrid(distant.ToVector3() - normal).Value] = interior;
Time.unscaledTime += 2;
Graphics.Draws = 0;
fog.Draw(camera, 7, tint, density, start, end);
Require(Graphics.Draws == 1 && Graphics.Last.Vertices.Length == single + 4 * 12 &&
    MathF.Abs(Opacity(rayPoint) - density) < .001f && MathF.Abs(Opacity(distantRay) - density) < .001f,
    "Mixed tessellation should retain independent fog columns across two panes");
rooms.Remove(new WorldGrid(distant.ToVector3() - normal).Value);
Draw("Second pane no longer leads outdoors");
Require(Graphics.Last.Vertices.Length == single && Opacity(distantRay) == 0,
    "Closing a pane left stale geometry visible on the next frame");
rooms.Remove(Side(-1));
Draw("No interior-facing side", false);
rooms[Side(-1)] = interior;

Setup(window, new WallTransparent { CanLightPass = true });
Draw("Double glazing");
Require(Graphics.Last.Vertices.Length == single && MathF.Abs(Opacity(rayPoint) - density) < .001f,
    "Double glazing multiplied the fog");

var door = new Door { PrefabName = "StructureDoor", CanLightPass = true };
Setup(door);
Draw("Glass door");
door.CanLightPass = false;
Draw("Opaque closed door", false);
door.IsOpen = door.CanAirPass = true;
Draw("Opening a door");
door.IsOpen = door.CanAirPass = false;
Draw("Reclosing the door", false);

var shutter = new Door { PrefabName = "StructureWindowShutter" };
Setup(window, shutter);
Draw("Closed outer shutter", false);
Setup(shutter, window);
Draw("Closed inner shutter", false);
shutter.IsOpen = shutter.CanAirPass = true;
Draw("Open shutter over glass");
Require(Graphics.Last.Vertices.Length == single, "Open shutter doubled the fog");
shutter.IsOpen = shutter.CanAirPass = false;
Draw("Closing the shutter", false);

Setup(window, new Wall { CanLightPass = false });
Draw("Opaque wall behind glass", false);
Setup(new Structure { CanLightPass = true, PrefabName = "ModdedGlass" });
Draw("Transparent structure without a vanilla name");

Setup(window);
rooms[Side(1)] = new Room();
Draw("Adjacent sealed room", false);
rooms.Remove(Side(1));
world.Solid.Add(Side(1));
Draw("Solid frame beyond glass", false);
world.Solid.Clear();
GeometryUtility.InView = false;
Draw("Opening outside camera frustum", false);
GeometryUtility.InView = true;
window.IsBeingDestroyed = true;
Draw("Removed pane", false);
window.IsBeingDestroyed = false;
window.IsCursor = true;
Time.unscaledTime += 2;
Draw("Construction preview", false);
window.IsCursor = false;

foreach (var (opening, direction) in new (Grid3, Vector3)[]
    { (new(0, 250, 10), -right), (new(10, 250, 0), forward), (new(10, 250, 0), -forward),
      (new(10, 260, 10), up), (new(10, 260, 10), -up) })
{
    face = opening;
    normal = direction;
    eye = face.ToVector3() - direction * 2.5f + new Vector3(.17f, .35f, -.42f);
    Setup(window);
    Draw($"Reversed opening or skylight {face}");
    Require(MathF.Abs(Opacity(face.ToVector3() + new Vector3(.16f, -.19f, .27f)) - density) < .001f,
        "Reversed or horizontal view lost density");
}
fog.Dispose();
Require(!Graphics.Last && !Graphics.Material && Texture2D.whiteTexture, "Leaked mesh/material or destroyed shared texture");
Console.WriteLine($"Fog openings: {checks} checks passed. Near, midway and far opacity {near:P1}, {middle:P1}, {far:P1}.");
