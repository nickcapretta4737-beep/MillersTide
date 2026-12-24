// dotnet run --project verification/WaterViewChecks
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using MillersTide;
using UnityEngine;
using static MillersTide.TideOceanPattern;

if (args.Contains("--bench"))
{
    OceanBench.Run();
    return;
}

static void Require(bool valid, string message)
{
    if (!valid) throw new InvalidOperationException(message);
}

static bool Near(float a, float b) => MathF.Abs(a - b) < 0.0001f;

for (long passId = 0; passId < 8; passId++)
{
    var pull = new TideSchedule.Frame(100d, passId, 20d, 1200d);
    var wake = new TideSchedule.Frame(140d, passId, 60d, 1200d);
    Require(TideLunar.Flow(Vector3.zero, pull).x * pull.Direction < 0 &&
        TideLunar.Flow(Vector3.zero, wake).x * wake.Direction > 0, "Withdrawal reverses into the wake");
    var edge = new Vector3(2200f * pull.Direction, 15f, 0f);
    var oldForecast = new TideSchedule.Frame(333d, passId, 114d, 1200d);
    var newForecast = new TideSchedule.Frame(333d, passId + 1, -1086d, 1200d);
    Require(Near(TideLunar.Flow(edge, oldForecast).x, TideLunar.Flow(edge, newForecast).x),
        "Far shore currents continue as the forecast rolls over");
}
for (int i = 0; i < 8; i++)
{
    var nightFrame = new TideSchedule.Frame(1100, i, 51d, 1200d);
    var after = new TideSchedule.Frame(1200, i + 1, -1049d, 1200d);
    Require(TideLunar.BloomNight(nightFrame) == (i is 4 or 7) &&
        TideLunar.BloomNight(after) == TideLunar.BloomNight(nightFrame), "Bloom calendar stable after passage");
    for (int n = 0; n < 800; n++)
    {
        var pos = new Vector3(n - 400, 15f, n * 4f);
        var frame = new TideSchedule.Frame(1000 + n, i, n * 0.3 - 100, 1200d);
        Vector3 flow = TideLunar.Flow(pos, frame);
        float field = TideLunar.Bloom(pos.x, pos.z, frame.WorldSeconds);
        Require(flow.y == 0 && flow.magnitude <= 1.621f && field >= 0 && field <= 1,
            "Currents remain swimmable and light stays bounded");
    }
}
// Compare the separable grid calculation to the individual spark field,
// including fractional coordinates at room edges and long-running saves.
float worstGlowError = 0f;
foreach (double t in new[] { 0d, 5360.42, 126000d, 1200000d, 30_000_000d })
for (int j = -36; j <= 36; j++)
{
    float z = 1958.125f + j * 1.25f;
    var row = new TideLunar.BloomRow(z, t);
    for (int i = -36; i <= 36; i++)
    {
        float x = -1588.5f + i * 1.25f;
        var column = new TideLunar.BloomColumn(x, t);
        worstGlowError = MathF.Max(worstGlowError, MathF.Abs(row.At(column) - TideLunar.Bloom(x, z, t)));
    }
}
Require(worstGlowError <= 1e-6f, "Plankton ribbons and sparks diverged");
Console.WriteLine($"PASS 26,645 bloom samples, peak intensity difference {worstGlowError:G3}");
TideSchedule.SetOceanFrame(new TideSchedule.Frame(1110d, 0, 30, 1200d));
Require(TideLunar.WaterLevelAt(Vector3.zero) == 14.5f && TideVents.Heat(new Vector3(-156, 16, -204)) == 0,
    "A vent cannot heat exposed air during withdrawal");
TideSchedule.SetOceanFrame(null);
Require(TideVents.Heat(new Vector3(-156, 16, -204)) > 0, "Plume returns with the water");
Console.WriteLine("PASS ebb, wake, currents, bloom calendar and vent immersion");

const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
const float alpha = 0.83f, size = 0.27f, speed = 0.43f;
const string haze = "CameraFilterPack/Atmosphere_Fog";
var camera = new Camera { depthTextureMode = DepthTextureMode.DepthNormals };
var stock = new CameraFilterPack_Light_Water { gameObject = camera.gameObject, Alpha = alpha, Size = size, Speed = speed };
CameraController.Instance.WaterVisionFX = stock;
var view = new TideUnderwaterView();

void Render(TideUnderwaterView current)
{
    var calls = Graphics.Calls;
    calls.Clear();
    var source = new RenderTexture();
    var destination = new RenderTexture();
    Require(current.enabled, "Missing camera pass");
    typeof(TideUnderwaterView).GetMethod("OnRenderImage", flags)!.Invoke(current, [source, destination]);
    // Foreground silhouettes must line up with the camera depth texture even mid-transition.
    Require(calls.Count == 1 && calls[0].Effect?.shader.name == haze &&
        calls[0].Source == source && calls[0].Destination == destination && RenderTexture.Active.Count == 0,
        "Underwater fog must use the original, undistorted camera image");
    Require(Near(calls[0].Effect["_DepthLevel"], current.Immersion), "Fog did not follow immersion");
}

void Step(float depth, int frames = 1, float sun = 1f, float waveDepth = 0f)
{
    for (int i = 0; i < frames; i++)
    {
        Time.unscaledTime += 1f / 60f;
        view.UpdateView(camera, depth, sun, waveDepth);
        float amount = view.Immersion;
        Require(amount is >= 0f and <= 1f, "Immersion outside [0, 1]");
        Require(!stock.enabled && stock.Alpha == alpha && stock.Size == size && stock.Speed == speed,
            "Stock effect applied twice or had its settings changed");
        Require(view.enabled == (amount > 0f), "Effects stayed on in air or disappeared under water");
    }
}

Step(0f);
for (int i = 0; i < 12; i++)
{
    // Simulate the game's flat waterline disagreeing with a passing swell.
    stock.enabled = true;
    Step(0.015f);
    Step(0f);
}
Require(view.Immersion == 0f && Material.Created.Count == 0 && camera.depthTextureMode == DepthTextureMode.DepthNormals,
    "Tiny ripples caused a flash or allocated fog");

Step(0.7f);
Require(view.Immersion is > 0f and < 1f, "Fast entry snapped to full immersion");
Render(view);
Step(0.7f, 29);
Render(view);
Require(Material.Created.Count == 1, "Unnecessary full-screen underwater materials");
Material fog = Graphics.Calls[^1].Effect;
Require(view.Immersion == 1f && fog["_Far"] * camera.farClipPlane > 15f &&
    fog["_Near"] * camera.farClipPlane > camera.nearClipPlane, "Shallow daylight visibility");
Require(camera.depthTextureMode == (DepthTextureMode.DepthNormals | DepthTextureMode.Depth),
    "Fog must preserve the other depth modes");
var shallow = fog.LastColor;
float visibility = fog["_Far"];
Step(7f, 30);
Require(fog.LastColor.b < shallow.b && fog["_Far"] < visibility, "Deep water should be darker and hazier");
Step(7f, sun: -1f);
Require(fog.LastColor.b < 0.1f, "Nighttime water lost its dark tint");
Console.WriteLine("PASS undistorted silhouettes, surface transition, full immersion, daylight visibility, deep and night fog");

stock.enabled = true;
Step(0f);
float previous = view.Immersion;
Require(previous is > 0f and < 1f, "Fast exit snapped to air");
Render(view);
view.UpdateView(camera, 0f, 1f);
Require(previous == view.Immersion, "Two render passes advanced a single frame twice");
for (int i = 1; i < 30; i++)
{
    Step(0f);
    Require(view.Immersion <= previous, "Immersion rebounded while surfacing");
    previous = view.Immersion;
}
Require(view.Immersion == 0f && camera.depthTextureMode == DepthTextureMode.DepthNormals,
    "Surfacing did not restore the dry camera");
float AfterTenthOfSecond(int fps)
{
    Step(0.7f, 30);
    float start = Time.unscaledTime;
    for (int i = 1; i <= fps / 10; i++)
    {
        Time.unscaledTime = start + (float)i / fps;
        view.UpdateView(camera, 0f, 1f);
    }
    float amount = view.Immersion;
    Step(0f, 30);
    return amount;
}
Require(Near(AfterTenthOfSecond(30), AfterTenthOfSecond(120)), "Exit speed depends on frame rate");
Console.WriteLine("PASS smooth exit, repeated render, 30 and 120 FPS, depth cleanup");

WaveViewChecks.Run();
WaveSprayChecks.Run();
foreach (float sun in new[] { -1f, 0f, 1f })
{
    Step(5f, 30, sun);
    float normalDistance = fog["_Far"];
    Color normal = fog.LastColor;
    Step(5f, 1, sun, 5f);
    Require(fog["_Far"] < normalDistance && fog["_Far"] * camera.farClipPlane > 3f && view.Immersion == 1f,
        "Wave entry did not fade in for an already submerged swimmer");
    Step(5f, 29, sun, 5f);
    Render(view);
    float inWave = fog["_Far"];
    Require(inWave * camera.farClipPlane is > 1.8f and < 3f && fog["_Near"] * camera.farClipPlane < 0.2f &&
        fog.LastColor.r < normal.r && fog.LastColor.g < normal.g && fog.LastColor.b < normal.b,
        "Surge must be darker and much hazier than ordinary seawater");
    Step(5f, 1, sun);
    Require(fog["_Far"] > inWave && fog["_Far"] < normalDistance && view.Immersion == 1f,
        "Wave exit did not fade while still submerged");
    Step(5f, 30, sun);
    Require(Near(fog["_Far"], normalDistance) && Near(fog.LastColor.b, normal.b),
        "Lingering wave murk after the wave passed");
    Step(0f, 30, sun);
}
Step(30f, 30, 0f, 30f);
Step(0f);
Render(view);
Step(0f, 30);
Require(!view.enabled && view.Immersion == 0f, "Ejection left the camera submerged");
Console.WriteLine("PASS smooth murk in sun, sunset and darkness, submerged recovery and ejection into air");

camera.depthTextureMode |= DepthTextureMode.Depth;
Step(0.2f, 30);
Require(view.Immersion is > 0f and < 1f, "No partial immersion on a slow crossing");
CameraController.IsUnderWater = true;
view.Stop();
Require(stock.enabled && stock.Alpha == alpha && stock.Size == size && stock.Speed == speed && view.Immersion == 0f &&
    camera.depthTextureMode == (DepthTextureMode.DepthNormals | DepthTextureMode.Depth),
    "Camera switch lost stock effects or depth flags that belonged to another effect");
typeof(TideUnderwaterView).GetMethod("OnDestroy", flags)!.Invoke(view, null);
Require(Material.Created.All(m => m.Destroyed), "Camera disposal leaked a material");

var alternate = new Camera();
var otherView = new TideUnderwaterView();
otherView.UpdateView(alternate, 0.2f, 1f);
Require(otherView.enabled && stock.enabled && stock.Alpha == alpha && stock.Size == size,
    "Another camera inherited the player's refraction");
Render(otherView);
typeof(TideUnderwaterView).GetMethod("OnDestroy", flags)!.Invoke(otherView, null);
Console.WriteLine("PASS partial immersion, stock restoration, material cleanup and camera isolation");

CameraController.IsUnderWater = false;
foreach (bool missing in new[] { true, false })
{
    Shader.Missing = missing ? haze : null;
    Shader.Unsupported = missing ? null : haze;
    camera.depthTextureMode = DepthTextureMode.None;
    var fallback = new TideUnderwaterView();
    for (int i = 0; i < 30; i++)
    {
        Time.unscaledTime += 1f / 60f;
        fallback.UpdateView(camera, 0.2f, 1f);
    }
    Require(!stock.enabled && !fallback.enabled && camera.depthTextureMode == DepthTextureMode.None,
        "Missing fog must not restore full-screen distortion or request depth");
    typeof(TideUnderwaterView).GetMethod("OnDestroy", flags)!.Invoke(fallback, null);
    Require(!stock.enabled && Material.Created.All(m => m.Destroyed), "Fallback cleanup");
}
Shader.Missing = Shader.Unsupported = null;
Console.WriteLine("PASS missing and unsupported fog leave the original image intact");

foreach (float depth in new[] { -0.25f, 0.35f, 2f, 8f })
foreach (float height in new[] { 0f, 0.5f, 3f, 12f })
{
    float last = 0f;
    for (float x = 0; x <= 25; x += 0.5f)
    {
        float opacity = SurfaceOpacity(depth, x * x, height);
        Require(opacity is >= 0.5f and <= 1f && opacity >= last &&
            opacity == SurfaceOpacity(depth, x * x, -height), "Unstable opacity across the waterline");
        if (x >= 24f) Require(opacity == 1f, "Water must be solid before the distant mesh");
        last = opacity;
    }
}
float shallows = SurfaceOpacity(0.3f, 0f, 3f);
Require(shallows < SurfaceOpacity(8f, 0f, 3f) && shallows < SurfaceOpacity(0.3f, 9f, 0f) &&
    SurfaceOpacity(0.3f, 0f, 0f) < shallows, "Expected extra clarity close up and when looking down in shallow water");
Console.WriteLine("PASS depth, angle, distance and two-sided opacity");

var surface = new TideOceanNearMesh();
var mesh = new Mesh();
var anchor = new Vector2Int(48, -24);
Require(surface.SurfaceHeightAt(default) == 0f, "Uninitialized surface");
surface.BuildIfNeeded(mesh, null, anchor, 0, [], []);
var pattern = new TideOceanPattern(out _);
var coast = new TideOceanCoast();
void Draw(float reflection) => surface.Animate(mesh, null, pattern, coast, new Vector3(0, 1, 0),
    new Vector2(0.13f, 0.34f), 1f, new TideOceanReflection(reflection), 1f, true);
Draw(0f);
var plain = mesh.Colors;
Draw(1f);
Require(plain.Zip(mesh.Colors).Any(p => p.First.r < p.Second.r && p.First.a < 1f) &&
    plain.Zip(mesh.Colors).All(p => p.First.a == p.Second.a), "Reflection must brighten water without adding opacity");

// Probe a weighted point on each triangle exactly as uploaded, including reverse winding.
int center = Array.FindIndex(mesh.Vertices, p => p.x == 0f && p.z == 0f);
int quad = Enumerable.Range(0, mesh.Triangles.Length / 12).Single(q => mesh.Triangles[12 * q] == center);
for (int i = quad * 12; i < quad * 12 + 12; i += 3)
{
    Vector3 Vertex(int j) => mesh.Vertices[mesh.Triangles[i + j]];
    float Mix(Func<Vector3, float> get) => 0.2f * get(Vertex(0)) + 0.3f * get(Vertex(1)) + 0.5f * get(Vertex(2));
    var eye = new Vector3(anchor.x + Mix(p => p.x), 18f, anchor.y + Mix(p => p.z));
    float expected = Mix(p => p.y);
    Require(MathF.Abs(expected) > 0.001f && Near(surface.SurfaceHeightAt(eye), expected), "Eye missed a rendered triangle");
}
Require(surface.SurfaceHeightAt(new Vector3(anchor.x + 50, 18, anchor.y)) == 0f, "Sampled beyond mesh");
surface.BuildIfNeeded(mesh, null, anchor, 1, [anchor], []);
Require(surface.SurfaceHeightAt(new Vector3(anchor.x, 18, anchor.y)) == 0f, "Sealed room retained a swell");
Console.WriteLine("PASS reflected vertex alpha, rendered waterline on both triangles and windings, room and mesh limits");
RoomEdgeChecks.Run(pattern);
StarlightChecks.Run(pattern);

float Night(float sun, float height = 0f) => TideBioluminescence.Night(new Vector3(0, sun, 1).normalized, height);
Require(Night(1f) == 0f && Night(0f) == 0f && Night(-0.22f) is > 0f and < 1f && Night(-1f) == 1f &&
    Night(-1f, 25f) == 0f && TideBioluminescence.Night(default, 0f) == 0f, "Unexpected plankton lighting");
var bloom = TideBioluminescence.CreatePixels();
Require(bloom[0].a == 0 && bloom.Any(p => p.a == 255) && bloom.All(p => p.b > p.g && p.g > p.r),
    "Plankton should have a bright blue core with transparent corners");
var eyePose = new Transform { position = new Vector3(0, 17, -2) };
var glow = new TideBioluminescence();
var motes = new Mesh();
var foam = new Mesh();
var crests = new Mesh();
int revision = 0;
void Prepare(Vector2Int[] below = null, Vector2Int[] above = null)
{
    surface.BuildIfNeeded(mesh, foam, default, ++revision, below ?? [], above ?? []);
    coast.Revision++;
    surface.Animate(mesh, foam, pattern, coast, default, default, 1, new TideOceanReflection(0), 1, true, crests, 1);
}
bool Plankton(float now, float light = 1f) => glow.Draw(motes, eyePose, surface, 18f, light, now);
Prepare();
var diver = new Human { ReferenceId = 1 };
Human.AllHumans.Add(diver);
void Swim(float x, float y = 16.7f) =>
    diver.MasterCollider.bounds = new Bounds(new Vector3(x, y, 0f), new Vector3(0.6f, 1.8f, 0.6f));
Swim(0f);
Require(!Plankton(0f) && !Plankton(0.1f), "The still swimmer gave off light");
Swim(0.2f);
Require(!Plankton(0.2f) && Plankton(0.26f) && motes.vertexCount == 8 &&
    motes.Vertices.All(v => v.y < 18f) && motes.Colors.All(c => c.a is > 0f and <= 1f), "Submerged stroke missing");
Require(Plankton(0.26f) && motes.vertexCount == 8 && Physics.Queries == 1, "Repeated camera pass spawned another stroke");
GridController.World.RoomController.Sealed = true;
Require(!Plankton(0.31f), "Newly sealed room retained a glow");
GridController.World.RoomController.Sealed = false;
Swim(0.4f);
Plankton(0.42f);
Require(Plankton(0.5f) && !Plankton(0.51f, 0f) && !Plankton(0.54f), "Daylight left residual plankton");
Swim(5f);
Require(!Plankton(0.64f) && !Plankton(0.7f), "Teleport produced a wake");
Swim(5.2f);
Plankton(0.76f);
Require(Plankton(0.83f), "Missing wake");
for (int i = 1; i <= 14; i++) Plankton(0.83f + i * 0.1f);
Require(!Plankton(2.3f), "Wake remained after motion ended");
Human.AllHumans.Clear();
Console.WriteLine("PASS plankton lighting, underwater strokes, camera repeats, room closure, daylight, teleport and wake decay");

Collider Equipment(Thing owner, float y) => new()
{
    Owner = owner,
    bounds = new Bounds(new Vector3(0, y, 0), Vector3.one * 0.42f)
};
bool SeeEquipment()
{
    glow.Clear();
    Plankton(0f);
    return Plankton(0.07f);
}
Physics.Equipment = [Equipment(new Device(), 19f), Equipment(new Device { IsStructureCompleted = false }, 17f),
    Equipment(new DynamicThing { ParentSlot = new object() }, 17f), Equipment(diver, 17f)];
Require(!SeeEquipment(), "Dry, unfinished or carried gear produced plankton");
Physics.Equipment = [Equipment(new Device(), 16f)];
Require(SeeEquipment() && motes.Vertices.All(v => v.y < 17f), "Deep equipment lit the surface");
Physics.Equipment = [Equipment(new DynamicThing(), 17f)];
Require(SeeEquipment(), "Loose underwater gear failed to disturb plankton");
Cell.Cabin = true;
Require(!SeeEquipment(), "A crew module admitted plankton");
Cell.Cabin = false;
Prepare([default]);
Require(!SeeEquipment(), "Room cutout emitted plankton");
Prepare(above: [default]);
Require(!SeeEquipment(), "Room above the waterline emitted plankton");
coast.Depth = -1f;
Prepare();
Require(!SeeEquipment(), "Dry ground emitted plankton");
coast.Depth = 3f;
coast.Disconnected = true;
Prepare();
Require(!SeeEquipment(), "Landlocked pool emitted plankton");
coast.Disconnected = false;
Prepare();
Physics.Equipment = Enumerable.Repeat(Equipment(new Device(), 17f), 100).ToArray();
Require(SeeEquipment() && motes.vertexCount <= 8 * 4, "Equipment budget exceeded");
Physics.Equipment = [];
Console.WriteLine("PASS equipment depth, carried items, crew modules, room cutouts, disconnected water, land and sampling cap");

coast.Beach = true;
Prepare();
var nightColors = crests.Colors;
surface.Animate(mesh, foam, pattern, coast, default, default, 1, new TideOceanReflection(0), 1, true, crests, 0);
Require(surface.BreakersVisible && nightColors.Zip(crests.Colors).Any(pair => pair.First.r < pair.Second.r) &&
    nightColors.Zip(crests.Colors).All(pair => pair.First.a == pair.Second.a), "Missing glow or changed breaker opacity");
var seed = new Random(100);
Require(Enumerable.Range(0, 256).Any(_ => surface.Breakers.TrySampleLip(seed, out Vector3 point) && point.x > 1f),
    "No breaking lips for plankton");
glow.Clear();
bool sawCrestFlecks = false;
for (int i = 0; i < 120; i++)
{
    if (!Plankton(i * 0.05f)) continue;
    sawCrestFlecks = true;
    Require(motes.Vertices.All(v => v.x > 0f) && motes.vertexCount <= 160 * 4 &&
        motes.Triangles.Length == motes.vertexCount / 4 * 6, "Dry beach glow or invalid mesh size");
}
Require(sawCrestFlecks, "No flashes at breaking waves");
Console.WriteLine("PASS breaker color, preserved foam opacity, visible wet lips and bounded mesh");
OceanFogChecks.Run();
