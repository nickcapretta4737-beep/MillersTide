using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Util;
using MillersTide;
using Objects;
using TerrainSystem;
using UnityEngine;
using Weather;

int checks = 0;
void Check(bool ok, string reason)
{
    if (!ok) throw new InvalidOperationException(reason);
    checks++;
}
static bool Near(float a, float b) => MathF.Abs(a - b) < 0.001f;
static Vector3 Bearing(int degree) => new(MathF.Cos(degree * MathF.PI / 180), 0, MathF.Sin(degree * MathF.PI / 180));

var rotor = Grid3.Metres(1, 23, 1);
var west = rotor + Grid3.West;
var east = rotor + Grid3.East;
_ = new GridController();
var upright = new WindTurbineGenerator { ReferenceId = 1 };
upright.Mount(new(rotor.ToVector3()));
var large = new WindTurbineGenerator { ReferenceId = 2, Large = true };
large.Mount(null, new(rotor.ToVector3()));
var high = new WindTurbineGenerator { ReferenceId = 3, CenterPosition = new(1, 525, 1) };
OcclusionManager.AllThings.AddRange([upright, large, high]);
using var runtime = new TideWind();
TideWind.UpdateWind();
Check(upright.CalculateGenerationRate() == 0, "An unsampled rotor must wait for a dry path");
runtime.RefreshOutdoorAir();
float Spin(WindTurbineGenerator turbine) =>
    turbine.SetTurbineRotationSpeed(Math.Clamp(turbine.CalculateGenerationRate() / turbine.MAXPowerOutput, 0, 1));
float Surface()
{
    TideWind.UpdateWind();
    Check(TideWind.TryGetCoastalAir(out _, out var speed), "Compass has no valid wind");
    return speed;
}
void Expect(float strength, float sun, bool rain, float expected, float watts, float largeWatts)
{
    WindTurbineGenerator.WindStrength = strength;
    OrbitalSimulation.WorldSunVector = new(0, sun, 0);
    WeatherManager.CurrentWeatherEvent = rain ? new(WeatherManager.RainWeatherEvent) : null;
    float speed = Surface();
    float a = upright.CalculateGenerationRate(), b = large.CalculateGenerationRate();
    Check(Near(speed, expected) && Near(a, watts) && Near(b, largeWatts), $"Got {speed} m/s {a}/{b} W");
    Check(AtmosphericsController.LastQuery == rotor, "Pressure must come from the blades or head");
    Check(Near(Spin(upright), Spin(large)) && Near(Spin(upright), 1.2f * speed / (12 + speed)), "Spin tracks m/s");
    Console.WriteLine($"{speed:F1} m/s   {a:F1} W / {b:F1} W   rotation {Spin(upright):P1}");
}
Expect(0, 0, false, 6, 350, 875);
upright.BaseInRoom = true;
Check(upright.GetWorldAtmospherePressureClamped().Value == 0 && upright.CalculateGenerationRate() == 350,
    "An enclosed support cannot veto the exposed rotor pressure");
upright.BaseInRoom = false;
Expect(0, 0.3f, false, 7.2f, 380, 900);
Expect(0.6f, 0, false, 8.4f, 410, 925);
Expect(0, 0, true, 8.4f, 410, 925);
Expect(1, 0, false, 10, 450, 958.3333f);
Expect(1, 0.3f, false, 12, 500, 1000);
Expect(1, 0.3f, true, 16.8f, 700, 1400);
Check(high.CalculateGenerationRate() == 500, "Above the weather ceiling the regular breeze still blows");
TideWeatherFront warning = default, fog = default;
for (int second = 600; second < 1200; second++)
{
    var front = TideWeatherFront.At(second, 17, second - 600, 1200 - second, 1200);
    if (front.Id != TideWeatherFront.FogId) continue;
    if (front.FogActive) { fog = front; break; }
    warning = front;
}
Check(warning.Seconds > 0 && fog.FogActive, "Expected a daylight fog bank and its approach");
TideWeatherFront.Current = warning;
Check(Near(Surface(), 16.8f) && Near(large.CalculateGenerationRate(), 1400), "Fog warning keeps rain power");
TideWeatherFront.Current = fog;
Check(upright.CalculateGenerationRate() == 0 && large.CalculateGenerationRate() == 0 &&
    high.CalculateGenerationRate() == 0 && large.SetTurbineRotationSpeed(1f) == 0,
    "Fog cuts every sampled rotor immediately, including stale animator input and tall towers");
Check(Surface() == 0 && TideWind.TryGetCoastalAir(out var still, out _) && still.sqrMagnitude == 0 &&
    !TideWind.TryGetDownwind(out _), "Calm is a valid compass reading without a wind bearing");
WorldManager.CurrentWorldId = "Mars";
Check(large.CalculateGenerationRate() == 123 && large.SetTurbineRotationSpeed(.5f) == .5f,
    "Miller fog must not affect another map during a world change");
WorldManager.CurrentWorldId = TidePlugin.WorldId;
TideWeatherFront.Current = default;
Check(Near(Surface(), 16.8f) && Near(upright.CalculateGenerationRate(), 700), "Rain power resumes after fog");
static TideWeatherFront CalmAt(int t) =>
    TideWeatherFront.At(t, 17, t % 1200 - 600, 1200 - t % 1200, 1200);
int calmStart = Enumerable.Range(1800, 1800).First(t => CalmAt(t).CalmActive);
TideWeatherFront.Current = CalmAt(calmStart - 1);
Check(Near(upright.CalculateGenerationRate(), 700), "Calm warning preserves turbine output");
TideWeatherFront.Current = CalmAt(calmStart);
Check(Surface() == 0 && upright.CalculateGenerationRate() == 0 && large.CalculateGenerationRate() == 0 &&
    Spin(upright) == 0 && Spin(large) == 0, "Clear-air calm stops both rotors and output");
TideWeatherFront.Current = CalmAt(calmStart + TideWeatherFront.Current.CalmDuration);
Check(Near(Surface(), 16.8f) && Near(large.CalculateGenerationRate(), 1400), "Turbines recover after dead calm");
TideWeatherFront.Current = default;
float lastSmall = -1, lastLarge = -1;
for (int step = 0; step <= 600; step++)
{
    float speed = step / 10f;
    float a = TideWind.OutdoorPower(upright, speed, 25), b = TideWind.OutdoorPower(large, speed, 25);
    Check(a > lastSmall && b > lastLarge && a <= 1000 && b <= 20000, $"Curve at {speed}");
    lastSmall = a;
    lastLarge = b;
}
Check(lastSmall == 1000 && lastLarge == 20000 && TideWind.OutdoorPower(large, 75, 25) == 20000, "Storm caps");
TideDawnStorm.IsActive = true;
WeatherManager.CurrentWeatherEvent = new(TideWeatherFilters.Gale, new());
WindTurbineGenerator.WindStrength = 0;
Check(Surface() == 36 && upright.CalculateGenerationRate() == 800 && large.CalculateGenerationRate() == 16000,
    "Sustained gale uses the event clock even at the native noise minimum");
float peak = 0;
for (int tick = 0; tick < 2400; tick++)
{
    GameManager.RunSimulation = true;
    WeatherManager.Offset = TideWeatherFilterNetwork.Offset = -tick / 10d;
    float speed = Surface(), watts = upright.CalculateGenerationRate(), spin = Spin(large);
    peak = Math.Max(peak, speed);
    Check(Near(watts, 800 + (speed - 36) * (200f / 24)) && Near(spin, 1.2f * speed / (12 + speed)),
        "Host watts and rotation follow every gust");
    GameManager.RunSimulation = false;
    WeatherManager.Offset = 0;
    Check(Surface() == speed && upright.CalculateGenerationRate() == watts && Spin(large) == spin,
        "Joining clients follow the synchronized gale clock");
}
Check(peak > 59 && high.CalculateGenerationRate() == 380, "Gale range and ceiling");
var gust = HarmonyLib.Harmony.Callback<StormVector>(nameof(DynamicThing.GetStormWindVector));
TideWeatherFront.Current = fog;
var force = Vector3.right * 36;
gust(ref force);
Check(force.sqrMagnitude == 0 && Surface() == 0 && large.CalculateGenerationRate() == 0,
    "Fog suppresses native storm drag and the gale power floor on clients");
TideWeatherFront.Current = default;
force = Vector3.right * 36;
gust(ref force);
Check(force.x >= 36 && Surface() >= 36, "Gale resumes without resetting its gust clock");
Console.WriteLine($"Four-minute host/client gale peak {peak:F2} m/s");
AtmosphericsController.Pressure = 5;
Check(Near(upright.CalculateGenerationRate(), 360), "Stock gale floor at low pressure");
AtmosphericsController.Pressure = 0.5f;
Check(large.CalculateGenerationRate() == 0 && Spin(large) == 0, "Vacuum overrides storm floor");
AtmosphericsController.Pressure = 12.5f;
GameManager.RunSimulation = true;
TideDawnStorm.IsActive = false;
WeatherManager.CurrentWeatherEvent = null;
OrbitalSimulation.WorldSunVector = default;
Check(Surface() == 6 && upright.CalculateGenerationRate() == 175, "Half-pressure and weather reset");
AtmosphericsController.Pressure = 100;
upright.IsBroken = true;
Check(upright.CalculateGenerationRate() == 0, "Broken");
upright.IsBroken = false;
upright.IsStructureCompleted = false;
Check(upright.CalculateGenerationRate() == 0, "Unfinished");
upright.IsStructureCompleted = true;
WorldManager.CurrentWorldId = "Mars";
Check(upright.CalculateGenerationRate() == 123 && upright.GetWorldAtmospherePressure().Value == 123 &&
    upright.SetTurbineRotationSpeed(0.2f) == 0.2f, "Other worlds keep native output, pressure and blades");
WorldManager.CurrentWorldId = TidePlugin.WorldId;

var bay = new GridController();
bay.Enclose([west, rotor, east]);
void Refresh(Vector3 wind)
{
    Time.unscaledTime += 0.25f;
    WindTurbineGenerator.WindDirection = -wind;
    runtime.RefreshOutdoorAir();
}
Refresh(Vector3.right);
Check(upright.CalculateGenerationRate() == 0, "Sealed bay");
bay.Open(west, west + Grid3.West, door: true);
Refresh(Vector3.right);
Check(upright.CalculateGenerationRate() == 0, "A single open door cannot drive a rotor");
bay.Open(east, east + Grid3.East, door: true);
float low = float.MaxValue, highWatts = 0, previous = 0;
for (int i = 0; i <= 360; i++)
{
    Refresh(Bearing(i));
    float watts = upright.CalculateGenerationRate();
    low = Math.Min(low, watts);
    highWatts = Math.Max(highWatts, watts);
    Check(watts > 0 && watts < 350 && Spin(upright) > 0 && (i == 0 || Math.Abs(watts - previous) < 6),
        $"Smooth narrow-bay output and spin at {i}°");
    previous = watts;
}
Check(Near(low / highWatts, 0.6f * 0.6f * 0.6f), "Transverse speed loss is cubed");
Console.WriteLine($"Single-door pairs over 360 degrees in 6 m/s wind: {low:F1}–{highWatts:F1} W");
AtmosphereHelper.Water[east + Grid3.East] = 23;
Refresh(Vector3.right);
Check(upright.CalculateGenerationRate() > 0 && upright.CalculateGenerationRate() < highWatts, "Partially flooded");
AtmosphereHelper.Water[east + Grid3.East] = 24;
Refresh(Vector3.forward);
Check(upright.CalculateGenerationRate() == 0 && upright.SetTurbineRotationSpeed(1) == 0, "Flooded outlet");
AtmosphereHelper.Water.Clear();
AtmosphereHelper.Water[rotor] = 24;
Refresh(Vector3.right);
Check(upright.CalculateGenerationRate() == 0, "Submerged rotor");
AtmosphereHelper.Water.Clear();

var elbow = new GridController();
elbow.Enclose([west, rotor, rotor + Grid3.North]);
elbow.Open(west, west + Grid3.West, true);
elbow.Open(rotor + Grid3.North, rotor + Grid3.North + Grid3.North, true);
Refresh(Vector3.forward);
Check(upright.CalculateGenerationRate() > 0, "Two separate exits around a corner");
var deadEnd = new GridController();
deadEnd.Enclose([rotor, east, east + Grid3.North, east + Grid3.South]);
deadEnd.Open(east + Grid3.North, east + Grid3.North + Grid3.North);
deadEnd.Open(east + Grid3.South, east + Grid3.South + Grid3.South);
Refresh(Vector3.forward);
Check(upright.CalculateGenerationRate() == 0, "A rotor in a dead end cannot use a single shared throat");

var hangar = new GridController { LargeDoors = true };
var room = new HashSet<Grid3>();
for (int x = 11; x <= 31; x += 2)
for (int y = 23; y <= 27; y += 2)
for (int z = 7; z <= 11; z += 2)
    room.Add(Grid3.Metres(x, y, z));
hangar.Enclose(room);
var rotors = (from x in new[] { 15, 19, 23, 27 } from z in new[] { 7, 11 } select new Vector3(x, 25.994f, z)).ToArray();
var airflow = new TideWindCrossflow();
void CheckBank(bool open)
{
    float[] last = new float[rotors.Length];
    for (int angle = 0; angle <= 360; angle++)
    {
        airflow.BeginSample();
        for (int i = 0; i < rotors.Length; i++)
        {
            float speed = airflow.Measure(hangar, rotors[i], Bearing(angle), out bool covered);
            Check(covered && (open ? speed > 0.5f : speed == 0) && (angle == 0 || Math.Abs(speed - last[i]) < 0.015f),
                $"Hangar open={open}, {angle}°, rotor {i} at {speed}");
            last[i] = speed;
        }
    }
}
foreach (var cell in room.Where(c => c.X == 11)) hangar.Open(cell, cell + Grid3.West, true);
CheckBank(false);
foreach (var cell in room.Where(c => c.X == 31)) hangar.Open(cell, cell + Grid3.East, true);
CheckBank(true);
foreach (var cell in room.Where(c => c.X == 31)) AtmosphereHelper.Water[cell + Grid3.East] = 28;
CheckBank(false);
AtmosphereHelper.Water.Clear();

// Two shortest paths to offset doors initially coincide. A longer, separate route is also dry.
var offset = new GridController();
room.Clear();
for (int x = 1; x <= 9; x += 2)
for (int z = 1; z <= 9; z += 2)
    room.Add(Grid3.Metres(x, 23, z));
offset.Enclose(room);
offset.Open(Grid3.Metres(9, 23, 7), Grid3.Metres(11, 23, 7));
offset.Open(Grid3.Metres(7, 23, 9), Grid3.Metres(7, 23, 11));
Refresh(Vector3.right);
Check(upright.CalculateGenerationRate() > 0, "Separate routes to offset openings");

Check(Debug.Warnings.Count == 0 && OcclusionManager.AllThings.Scans == 1,
    "Normal rotor updates must reuse the seeded registry without errors");
_ = new GridController();
var distant = Grid3.Metres(41, 23, 1);
large.Mount(null, new(distant.ToVector3()));
Refresh(Vector3.right);
Check(upright.CalculateGenerationRate() == 350 && large.CalculateGenerationRate() == 875,
    "Both banks start in unobstructed air");
foreach (int distance in new[] { 1100, 2050, 3100 })
{
    VoxelTerrain.RoofY = 23 + distance;
    Refresh(Vector3.right);
    Check(upright.CalculateGenerationRate() == 350 && large.CalculateGenerationRate() == 875,
        "An orbital asteroid or lunar tile cannot shelter an outdoor turbine");
}
VoxelTerrain.RoofY = 23 + 6;
Refresh(Vector3.right);
Check(upright.CalculateGenerationRate() == 0 && large.CalculateGenerationRate() == 0,
    "Nearby solid rock overhead still blocks exposure in a fully covered area");
VoxelTerrain.RoofY = null;
AtmosphereHelper.ChangingCell = distant;
for (int i = 0; i < 2; i++)
{
    Refresh(Vector3.right);
    Check(large.CalculateGenerationRate() == 0 && Spin(large) == 0,
        "A failed sample cannot keep generating from a stale dry reading");
    Check(upright.CalculateGenerationRate() == 350 && high.CalculateGenerationRate() == 350,
        "A rebuilding atmosphere cell cannot interrupt independent turbines");
}
Check(Debug.Warnings.Count == 1 && Debug.Warnings[0].Contains("Atmosphere cell is being rebuilt"),
    "Report a repeated sampling failure once");
AtmosphereHelper.ChangingCell = null;
AtmosphereHelper.Water[distant] = 24;
Refresh(Vector3.right);
Check(large.CalculateGenerationRate() == 0, "A submerged rotor still stops after a failed sample");
AtmosphereHelper.Water.Clear();
Refresh(Vector3.right);
Check(large.CalculateGenerationRate() == 875, "A dry recovered cell produces power again on the next sample");

OcclusionManager.ClearAll();
Check(upright.CalculateGenerationRate() == 0, "Clearing native objects immediately invalidates old rotor samples");
OcclusionManager.AllThings.Add(large);
Refresh(Vector3.right);
Check(large.CalculateGenerationRate() == 875 && upright.CalculateGenerationRate() == 0 &&
    OcclusionManager.AllThings.Scans == 2, "A new native registry must seed once even when registration events were missed");
OcclusionManager.Register(upright);
OcclusionManager.Deregister(large);
Refresh(Vector3.right);
Check(large.CalculateGenerationRate() == 0 && upright.CalculateGenerationRate() == 350 &&
    OcclusionManager.AllThings.Scans == 2, "Registration and removal after a reset must avoid rescanning every object");

runtime.ResetSession();
Check(upright.CalculateGenerationRate() == 0 && upright.SetTurbineRotationSpeed(1) == 0,
    "Session reset clears turbine geometry and wind");
OcclusionManager.AllThings.Clear();
OcclusionManager.AllThings.Add(large);
TideWind.UpdateWind();
Refresh(Vector3.right);
Refresh(Vector3.right);
Check(large.CalculateGenerationRate() == 875 && upright.CalculateGenerationRate() == 0 &&
    OcclusionManager.AllThings.Scans == 3, "A new session also reseeds once without carrying over old turbines");
Check(Debug.Warnings.Count == 1, "Registry recovery must not emit further warnings");

// Replay the fixed-step callback for a typical six-island deposit. Half
// the stacks are already asleep and half are settling under gravity.
var breeze = HarmonyLib.Harmony.Callback<Action<DynamicThing>>(nameof(DynamicThing.PhysicsUpdate));
var harvest = new Item[6 * 9 * 4];
for (int i = 0; i < harvest.Length; i++)
{
    var stack = harvest[i] = new Item { CenterPosition = rotor.ToVector3(),
        PrefabName = (i % 3) switch { 0 => "ItemCropHay", 1 => "ItemPotato", _ => "ItemFern" } };
    stack.ActiveRigidbody.Sleeping = i % 2 == 0;
    if (!stack.ActiveRigidbody.Sleeping) stack.ActiveRigidbody.velocity = new(.04f, -.006f, .01f);
    breeze(stack);
}
// Warm the entire fixed-step loop, including the per-frame wind refresh.
// A single pass over the stacks never exercises the second frame's path.
static void ReplayHarvest(Action<DynamicThing> wind, Item[] stacks)
{
    for (int frame = 0; frame < 100; frame++)
    {
        GameManager.FixedUpdateFrame++;
        foreach (var stack in stacks) wind(stack);
    }
}
ReplayHarvest(breeze, harvest);
long before = GC.GetAllocatedBytesForCurrentThread();
ReplayHarvest(breeze, harvest);
long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
Check(allocated == 0, $"Resting drops allocated {allocated} bytes during wind checks");
Check(harvest.All(stack => stack.AirReads == 0 && stack.ActiveRigidbody.Forces == 0) &&
    harvest.Count(stack => stack.ActiveRigidbody.Sleeping) == harvest.Length / 2,
    "Resting or settling stacks must skip atmospheric queries and receive no force");
Console.WriteLine($"PASS {harvest.Length} stacks for 100 fixed steps, no wakeups, air queries or managed allocations");

var moving = harvest[0];
var body = moving.ActiveRigidbody;
body.Sleeping = false;
body.velocity = new(0, -.08f, 0);
breeze(moving);
Check(body.Forces == 1 && Near(body.Applied.x, 4f), "Falling forage should still catch the breeze");
body.velocity = new(.6f, 0, 0);
breeze(moving);
Check(body.Forces == 2 && body.Applied.x > 0, "Moving forage resumes ordinary wind immediately");
body.velocity = default;
body.useGravity = false;
breeze(moving);
Check(body.Forces == 3, "An unsupported stack cannot be assumed to have settled");
body.useGravity = true;
moving.IsBeingDragged = true;
body.velocity = Vector3.right;
breeze(moving);
Check(body.Forces == 3, "Dragged items remain under player control");
moving.IsBeingDragged = false;
var tool = new Item { CenterPosition = rotor.ToVector3(), PrefabName = "ItemDrill" };
tool.ActiveRigidbody.Sleeping = true;
breeze(tool);
Check(tool.ActiveRigidbody.Sleeping && tool.AirReads == 0, "Coastal wind cannot wake a sleeping tool");
tool.ActiveRigidbody.Sleeping = false;
breeze(tool);
Check(tool.ActiveRigidbody.Forces == 1 && Near(tool.ActiveRigidbody.Applied.x, 4f),
    "A stationary active tool still receives ordinary wind");
var walker = new Human { CenterPosition = rotor.ToVector3() };
walker.ActiveRigidbody.Sleeping = true;
breeze(walker);
Check(walker.ActiveRigidbody.Forces == 1 && Near(walker.ActiveRigidbody.Applied.x, 2.5f),
    "The item sleep guard must never affect player wind");
TideWeatherFront.Current = fog;
breeze(walker);
GameManager.FixedUpdateFrame++;
breeze(tool);
Check(walker.ActiveRigidbody.Forces == 1 && tool.ActiveRigidbody.Forces == 1,
    "Fog blocks cached and fresh coastal pushes on players and active items");
TideWeatherFront.Current = default;
WeatherManager.CurrentWeatherEvent = new(TideWeatherFilters.Gale, new());
GameManager.FixedUpdateFrame++;
breeze(moving);
breeze(walker);
Check(body.Forces == 3 && walker.ActiveRigidbody.Forces == 1, "Native storm physics receives no extra breeze");
WeatherManager.CurrentWeatherEvent = null;

// Exercise the registered steering callback with a visible bank over two seconds.
var steer = HarmonyLib.Harmony.Callback<Func<Vector3, Transform, bool>>("SetTurbineDirection");
var heads = Enumerable.Range(0, 16).Select(i => new Transform(new(1 + i % 4 * 4, 23, 1 + i / 4 * 4))).ToArray();
TideWeatherFront.Current = fog;
Check(!steer(Vector3.right, heads[0]) && heads[0].RotationWrites == 0, "Calm stops visible head steering");
TideWeatherFront.Current = default;
Console.WriteLine("PASS daylight fog calm, warning, power recovery, rotor, compass, physics and weather overlap");
Quaternion.Lookups = Quaternion.Interpolations = 0;
for (int frame = 0; frame < 120; frame++)
    foreach (var head in heads)
        Check(!steer(Vector3.forward, head), "An aligned head should skip the native setter");
Check(Quaternion.Lookups == 1 && Quaternion.Interpolations == 0 && heads.All(h => h.RotationWrites == 0),
    "Steady wind must share a single target and leave settled turbine heads untouched");
Console.WriteLine($"PASS {heads.Length} settled heads over 120 frames: 1 target, no rotation writes");
var eastTarget = Quaternion.LookRotation(Vector3.right, Vector3.up);
int lookups = Quaternion.Lookups;
for (int frame = 0; frame < 120; frame++)
{
    GameManager.DeltaTime = frame % 2 == 0 ? 1f / 120f : 1f / 46f;
    foreach (var head in heads)
    {
        var expected = Quaternion.Lerp(head.rotation, eastTarget, GameManager.DeltaTime * .5f);
        Check(!steer(Vector3.right, head) && head.rotation.Equals(expected),
            "Turning heads must match Stationeers interpolation every frame");
    }
}
Check(Quaternion.Lookups == lookups + 1, "The whole bank should share a new heading immediately");
heads[0].rotation = eastTarget;
int writes = heads[0].RotationWrites;
steer(Vector3.right, heads[0]);
Check(heads[0].RotationWrites == writes, "A settled head must stop writing independently");
heads[0].rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up);
steer(Vector3.right, heads[0]);
Check(heads[0].RotationWrites == writes + 2, "A moved head must resume turning even on a constant bearing");
WorldManager.CurrentWorldId = "Mars";
Check(steer(Vector3.forward, heads[0]), "Other worlds keep native steering");
WorldManager.CurrentWorldId = TidePlugin.WorldId;

// In clear air each rotor checks two faces in each horizontal direction.
// The old path took eight water and eight density readings per unique face.
var windFarm = new GridController();
var faces = new HashSet<Grid3>();
var cells = new HashSet<Grid3>();
foreach (var head in heads)
{
    Grid3 start = new WorldGrid(head.position).Value;
    cells.Add(start);
    foreach (var step in new[] { Grid3.East, Grid3.West, Grid3.North, Grid3.South })
    {
        var first = start + step;
        var second = first + step;
        faces.Add(start.Middle(first));
        faces.Add(first.Middle(second));
        cells.Add(first);
        cells.Add(second);
    }
}
void SampleField()
{
    airflow.BeginSample();
    foreach (var head in heads)
        Check(airflow.Measure(windFarm, head.position, Vector3.right, out var covered) == 1f && !covered,
            "An open turbine bank keeps full dry airflow");
}
SampleField();
VoxelTerrain.DensityQueries = AtmosphereHelper.WaterQueries = 0;
windFarm.FaceQueries = 0;
before = GC.GetAllocatedBytesForCurrentThread();
SampleField();
Check(GC.GetAllocatedBytesForCurrentThread() == before, "A warmed turbine bank must sample without managed allocations");
int oldProbes = faces.Count * 8;
Check(AtmosphereHelper.WaterQueries == cells.Count * 2 + heads.Length && VoxelTerrain.DensityQueries < oldProbes,
    "Share terrain corners and liquid layers across faces while checking each rotor's exact height");
Check(windFarm.FaceQueries == cells.Count, "Only vertical sky checks need an additional native voxel check");
Console.WriteLine($"PASS {heads.Length} rotors, {faces.Count} faces: water {oldProbes + heads.Length} to {AtmosphereHelper.WaterQueries}, " +
    $"terrain {oldProbes} to {VoxelTerrain.DensityQueries} probes, no allocations");

// A moving shoreline bisects the same two-metre cell. Its left half stays
// dry, and a new rock takes out just one of the two remaining apertures.
var shore = new GridController();
var shallow = Grid3.Metres(1, 17, 1);
shore.Enclose([shallow]);
shore.Open(shallow, shallow + Grid3.North);
shore.Open(shallow, shallow + Grid3.South);
TideSchedule.Drawdown = true;
float ShoreFlow()
{
    airflow.BeginSample();
    return airflow.Measure(shore, new Vector3(.5f, 17, 1), Vector3.forward, out _);
}
Check(Near(ShoreFlow(), .95f * MathF.Sqrt(.5f)), "Drawdown must retain the different water levels across one cell");
VoxelTerrain.Solid.Add(new(0, 16, 1));
Check(Near(ShoreFlow(), .95f * .5f), "Terrain changes must invalidate shared corner probes on the next sample");
VoxelTerrain.Solid.Clear();
TideSchedule.Drawdown = false;
Check(ShoreFlow() == 0f, "A returning tide stops the submerged rotor on the next sample");

// The 96 m upward ray must include the final voxel and stop there, even
// across the origin, at leaf boundaries, or at the top of the octree.
foreach (int y in new[] { -99, -2, 0, 23, 64, 4070 })
for (int height = -1; height <= 99; height++)
{
    VoxelTerrain.RoofY = y + height;
    VoxelTerrain.HighestRead = int.MinValue;
    bool hit = TideWindCrossflow.TerrainOverhead(new(-42, y, 42));
    Check(hit == (height is >= 0 and <= 96 && y + height < 4096) &&
        VoxelTerrain.HighestRead <= y + 96, $"Incorrect vertical roof check at {y} + {height}");
}
VoxelTerrain.RoofY = null;
VoxelTerrain.ColumnReads = 0;
Check(!TideWindCrossflow.TerrainOverhead(new(1, 23, 1)) && VoxelTerrain.ColumnReads == 2,
    "Empty terrain leaves should be skipped in one step each");

// Build an outdoor bank with no overlapping rotor cells. Four terrain
// surveys per second must not translate to four full-bank frame spikes.
_ = new GridController();
OcclusionManager.ClearAll();
runtime.ResetSession();
var bank = Enumerable.Range(0, 64).Select(n => new WindTurbineGenerator {
    ReferenceId = 200 + n, CenterPosition = new(16 * n + 1, 23, 1) }).ToArray();
foreach (var turbine in bank) OcclusionManager.Register(turbine);
TideWind.UpdateWind();
float bankStart = Time.unscaledTime;
void Slice(int tick)
{
    Time.unscaledTime = bankStart + tick / 32f;
    runtime.RefreshOutdoorAir();
}
for (int tick = 0; tick < 8; tick++)
{
    Slice(tick);
    Check(bank.Count(t => t.CalculateGenerationRate() > 0) == (tick + 1) * 8,
        "The first airflow sample must be distributed over eight slices");
}
foreach (var turbine in bank) AtmosphereHelper.Water[new WorldGrid(turbine.CenterPosition).Value] = 24;
Slice(9);
Check(bank.Count(t => t.CalculateGenerationRate() == 0) == 16, "A skipped frame must catch up two groups");
Slice(15);
Check(bank.All(t => t.CalculateGenerationRate() == 0), "Flooding must reach every turbine within a quarter second");
AtmosphereHelper.Water.Clear();
Slice(23);
Check(bank.All(t => t.CalculateGenerationRate() > 0), "A full elapsed cycle refreshes every group");
OcclusionManager.Deregister(bank[40]);
Slice(24);
Check(bank[40].CalculateGenerationRate() == 0, "Removal must discard the old reading before its next group");
for (int tick = 25; tick < 40; tick++) Slice(tick);
Thing.IdReads = 0;
before = GC.GetAllocatedBytesForCurrentThread();
for (int tick = 40; tick < 72; tick++) Slice(tick);
Check(GC.GetAllocatedBytesForCurrentThread() == before, "Steady bank scheduling should not allocate each slice");
Console.WriteLine($"63 rotors over 32 steady slices: {Thing.IdReads} rotor ID reads");
Check(Thing.IdReads == 63 * 4, "Each rotor should be read exactly once per full survey");
foreach (var turbine in bank) AtmosphereHelper.Water[new WorldGrid(turbine.CenterPosition).Value] = 24;
Slice(100);
Check(bank.All(t => t.CalculateGenerationRate() == 0), "A long frame cannot leave stale groups indefinitely");
AtmosphereHelper.Water.Clear();
Slice(125);
Check(bank.Count(t => t.CalculateGenerationRate() > 0) == 63, "All live groups recover at low update rates");
Console.WriteLine("PASS 64 turbines, 8 per 31.25 ms slice, 250 ms refresh cycle, no steady scheduling allocations");
Console.WriteLine($"PASS {checks} wind checks");
// Register one machine per farm in round robin order, as if eight bases grew
// in parallel. The scheduling order must not determine the output or tick.
runtime.ResetSession();
OcclusionManager.ClearAll();
var scattered = new GridController();
for (int i=0; i<12; i++)
for (int site=0; site<8; site++)
    OcclusionManager.Register(new WindTurbineGenerator {
        ReferenceId = 501 + i*8 + site,
        CenterPosition = new(site*128+1+2*(i%4),23,1+2*(i/4)) });
TideWind.UpdateWind();
VoxelTerrain.DensityQueries = 0;
for (int i = 0; i < 8; i++)
{
    Time.unscaledTime += 1f/32;
    runtime.RefreshOutdoorAir();
    Check(runtime.Surveyed == 12, "Unbalanced wind survey");
}
Check(OcclusionManager.AllThings.Active().OfType<WindTurbineGenerator>().All(t=>t.CalculateGenerationRate() > 0),
    "Dropped an interleaved rotor");
Console.WriteLine($"96 interleaved turbines in eight farms: {VoxelTerrain.DensityQueries} terrain reads, {scattered.FaceQueries} sky checks");
Check(VoxelTerrain.DensityQueries <= 2112 && scattered.FaceQueries <= 320, "Nearby wind surveys were split across distant farms");
WindSyncChecks.Run(runtime, fog);
CrossflowBench.Run();

delegate void StormVector(ref Vector3 force);
