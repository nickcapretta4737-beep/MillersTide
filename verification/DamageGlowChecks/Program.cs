using Assets.Scripts;
using Assets.Scripts.Objects;
using MillersTide;
using UnityEngine;

static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidDataException(message);
}

var pool = GridController.AllStructuresPool;
var camera = new Camera();
var glow = new TideDamageGlow();
var part = new Structure
{
    RegisteredPosition = new Vector3(3, 0, 0),
    ThingTransformRotation = new Quaternion(0, 1, 0, 0),
    Bounds = new Bounds(new Vector3(1, 0, 0), new Vector3(2, 1, 0))
};
pool.AddRange([
    part,
    new() { IsCursor = true }, new() { IsBeingDestroyed = true }, new() { IsInstantiated = false },
    new() { ReferenceId = 0 }, new() { Indestructable = true }, new() { GridController = new() },
    new() { DamageState = null }, new() { DamageState = new() { Total = 0 } },
    new() { DamageState = new() { Total = 100 } }, new() { DamageState = new() { Indestructable = true } },
    new() { RegisteredPosition = new Vector3(12.01f, 0, 0) }, new() { ThingTransform = false }, null
]);

WorldManager.CurrentWorldId = "Moon";
glow.Tick(camera);
WorldManager.CurrentWorldId = TidePlugin.WorldId;
GameManager.IsBatchMode = true; glow.Tick(camera); GameManager.IsBatchMode = false;
Application.isBatchMode = true; glow.Tick(camera); Application.isBatchMode = false;
glow.Tick(new Camera { orthographic = true });
glow.Tick(new Camera { cullingMask = 0 });
Check(pool.Scans == 0 && Graphics.Draws == 0, "Wrong world, server or preview camera queried structures");

glow.Tick(camera);
var mesh = Graphics.Last;
var material = Graphics.Material;
Check(Graphics.Camera == camera && Graphics.Draws == 2 && mesh.vertices.Length == 16, "Expected only one damaged structure");
Check(mesh.indices[MeshTopology.Lines].Length == 24 && mesh.indices[MeshTopology.Lines].All(i => i is >= 0 and < 8) &&
    mesh.indices[MeshTopology.Triangles].Length == 36 && mesh.indices[MeshTopology.Triangles].All(i => i is >= 8 and < 16),
    "Expected twelve edges and twelve triangles");
Check(mesh.colors.Select((c, i) => c.r == 255 && c.g == 235 && c.b == 22 && c.a == (i < 8 ? 255 : 56)).All(v => v) &&
    material.Values["_ZTest"] == (int)CompareFunction.Always && material.Values["_ZWrite"] == 0,
    "Yellow repair marker or depth settings changed");
Check((mesh.vertices[0] - new Vector3(3.045f, -.545f, .08f)).sqrMagnitude < 1e-8f &&
    mesh.vertices.Take(8).SequenceEqual(mesh.vertices.Skip(8)), "Rotated bounds, padding or fill changed");
for (int i = 1; i <= 120; i++)
{
    Time.unscaledTime = i / 120f;
    glow.Tick(camera);
}
Check(pool.Scans == 3 && mesh.uploads == 1, "Static markers caused redundant scans or uploads");

int draws = Graphics.Draws;
part.DamageState.Total = 0;
Time.unscaledTime += .5f;
glow.Tick(camera);
Check(Graphics.Draws == draws, "Repaired structure remained highlighted");
part.DamageState.Total = 50;
Time.unscaledTime += .5f;
glow.Tick(camera);
Check(Graphics.Draws == draws + 2, "Returning damage missed");
pool.Clear();
Time.unscaledTime += .5f;
glow.Tick(camera);
Check(Graphics.Draws == draws + 2, "Dismantled structure remained highlighted");
Console.WriteLine("PASS damaged placements, preview exclusions, rotated yellow markers, refresh, repair and removal");

for (int i = 60; i > 0; --i) pool.Add(new() { RegisteredPosition = new Vector3(i * .2f, 0, 0) });
Time.unscaledTime += .5f;
glow.Tick(camera);
Check(mesh.vertices.Length == 48 * 16 && mesh.vertices.Max(v => v.x) < 9.7f, "Nearest marker limit");
draws = Graphics.Draws;
camera.position = new Vector3(0, 20, 0);
Time.unscaledTime += .5f;
glow.Tick(camera);
Check(draws == Graphics.Draws, "Out-of-range markers");
glow.Dispose();
Check(mesh.destroyed && material.destroyed, "Leaked rendering resources");
Shader.ColorShader = false;
camera.position = default;
glow.Tick(camera);
Check(Graphics.Draws == draws + 2 && Graphics.Material.ShaderName == "Sprites/Default", "Re-entry or shader fallback");
glow.Dispose();
Console.WriteLine("PASS camera and world scope, nearest 48, resource cleanup and fallback shader");
