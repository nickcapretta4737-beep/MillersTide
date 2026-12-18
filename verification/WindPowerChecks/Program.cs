using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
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

var rotor = new Grid3(1, 23, 1);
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
    room.Add(new(x, y, z));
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
    room.Add(new(x, 23, z));
offset.Enclose(room);
offset.Open(new(9, 23, 7), new(11, 23, 7));
offset.Open(new(7, 23, 9), new(7, 23, 11));
Refresh(Vector3.right);
Check(upright.CalculateGenerationRate() > 0, "Separate routes to offset openings");

Check(Debug.Warnings.Count == 0 && OcclusionManager.AllThings.Scans == 1,
    "Normal rotor updates must reuse the seeded registry without errors");
_ = new GridController();
var distant = new Grid3(41, 23, 1);
large.Mount(null, new(distant.ToVector3()));
Refresh(Vector3.right);
Check(upright.CalculateGenerationRate() == 350 && large.CalculateGenerationRate() == 875,
    "Both banks start in unobstructed air");
foreach (float distance in new[] { 1100f, 2050f, 3100f })
{
    VoxelTerrain.RoofDistance = distance;
    Refresh(Vector3.right);
    Check(upright.CalculateGenerationRate() == 350 && large.CalculateGenerationRate() == 875,
        "An orbital asteroid or lunar tile cannot shelter an outdoor turbine");
}
VoxelTerrain.RoofDistance = 6;
Refresh(Vector3.right);
Check(upright.CalculateGenerationRate() == 0 && large.CalculateGenerationRate() == 0,
    "Nearby solid rock overhead still blocks exposure in a fully covered area");
VoxelTerrain.RoofDistance = null;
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
Console.WriteLine($"PASS {checks} wind checks");
