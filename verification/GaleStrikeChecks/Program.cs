using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Pipes;
using MillersTide;
using UnityEngine;
using Weather;

var hits = new List<(Vector3 Point, bool Rod, long Player)>();
var pulses = TideLightningRodPower.Pulses;
var rng = typeof(TideGroundLightning).GetField("random", BindingFlags.Instance | BindingFlags.NonPublic)!;

TideGroundLightning Start(Random random, int towers = 0, bool gale = true)
{
    var scheduler = new TideGroundLightning((point, normal, seed, player) =>
        hits.Add((point, (seed & TideLightningNetwork.RodStrikeFlag) != 0, player)));
    rng.SetValue(scheduler, random);
    hits.Clear();
    pulses.Clear();
    TideLightningTargets.Ground = TideLightningIgnition.Calls = 0;
    TideLightningTargets.GroundTarget = null;
    TideLightningTargets.DevicePoint = TideLightningExposure.Contact = null;
    TideLightningExposure.Measured = false;
    TideLightningCharge.Calls = TideLightningKnockout.Calls = 0;
    TideWeatherFront.Current = default;
    TideLightningTargets.DrySurface = true;
    TideRainVisuals.Raining = !gale;
    TideDawnStorm.IsActive = gale;
    WeatherManager.WeatherStartTime = 0;
    GameManager.RunSimulation = true;
    GridController.World.RoomController.Sheltered = false;
    Human.AllHumans.Clear();
    Human.AllHumans.Add(new Human { ReferenceId = 1000 });
    Device.AllDevices.Rods.Clear();
    for (int i = 0; i < towers; i++)
        Device.AllDevices.Rods.Add(new Device
        {
            ReferenceId = i + 1, PrefabName = TideLightningRodBuildable.StructureName,
            CenterPosition = new(i % 5, 20, i / 5), PowerCableNetwork = new(100)
        });
    return scheduler;
}
static void Tick(TideGroundLightning scheduler, float now)
{
    Time.time = now;
    scheduler.Tick(null);
}
static void Check(bool value, string message)
{
    if (!value) throw new Exception(message);
    Console.WriteLine("PASS " + message);
}

var storm = Start(new FixedRoll(0), 1);
GameManager.RunSimulation = false;
Tick(storm, 0);
Tick(storm, 10);
Check(hits.Count == 0 && pulses.Count == 0 && TideLightningTargets.Ground == 0, "clients never resolve strikes");
GameManager.RunSimulation = true;
TideDawnStorm.IsActive = false;
Tick(storm, 11);
Tick(storm, 20);
Check(hits.Count == 0 && pulses.Count == 0, "no contact during clear weather or warning");

storm = Start(new FixedRoll(0.5));
Tick(storm, 0);
Tick(storm, 2.499f);
Check(hits.Count == 0, "first gale strike waits for its short initial delay");
Tick(storm, 2.5f);
Tick(storm, 8.499f);
Check(hits.Count == 1 && !hits[0].Rod && TideLightningIgnition.Calls == 1, "exposed ground gets one strike before the second interval");
Tick(storm, 8.5f);
Check(hits.Count == 2, "four to eight second gale cadence at the midpoint");
TideLightningTargets.GroundTarget = new Device { PrefabName = "StructureNaniteMiningHub" };
int beforeHub = TideLightningIgnition.Calls;
Tick(storm, 14.5f);
Check(hits.Count == 3 && TideLightningIgnition.Calls == beforeHub, "a Mining Hub strike shows the bolt without ignition");
TideLightningTargets.GroundTarget = new Device { PrefabName = "StructureVendingMachine" };
Tick(storm, 20.5f);
Check(hits.Count == 4 && TideLightningIgnition.Calls == beforeHub + 1, "stock vending machines keep their lightning rules");
foreach (var (profile, protectedBody) in new[]
{
    ("Steel26", true), ("Lit51", true), ("Unlit52", true), ("Steel01", true),
    ("Steel07", true), ("Lit28", true), ("Unlit70", true), ("Steel03", true),
    ("Iron26", false), ("Iron51", false), ("Iron01", false), ("Iron70", false),
    ("Steel29", false), ("Lit45", false), ("Unlit08", false), ("TintedGlass26", false)
})
{
    storm = Start(new FixedRoll(0.5));
    TideLightningTargets.GroundTarget = new Objects.Structures.Frame { PrefabName = "StructureAAF" + profile };
    Tick(storm, 0);
    Tick(storm, 2.5f);
    Check(hits.Count == 1 && !hits[0].Rod && TideLightningIgnition.Calls == (protectedBody ? 0 : 1),
        $"direct gale strike on AAF {profile} preserves bolt, ignition blocked={protectedBody}");
}
TideLightningTargets.GroundTarget = null;
foreach (double chance in new[] { 0.849999, 0.85 })
{
    storm = Start(new FixedRoll(chance));
    Tick(storm, 0);
    Tick(storm, 4);
    Check(hits.Count == (chance < 0.85 ? 1 : 0), $"gale contact threshold at {chance}");
}

storm = Start(new FixedRoll(0), 20);
Human.AllHumans.Add(new Human { ReferenceId = 1001, CenterPosition = new(4, 20, 5) });
Tick(storm, 0);
Tick(storm, 4);
Check(pulses.Count == 1 && hits.Single() == (new Vector3(0, 26, 0), true, 0L) &&
    TideLightningTargets.Ground == 0 && TideLightningIgnition.Calls == 0,
    "even the lowest gale roll lands once on the nearest of twenty overlapping rods");
Tick(storm, 12);
var snapshot = storm.CaptureRodStrikes();
Check(snapshot != null && pulses.Count == 2, "the gale saves the two spent captures");
storm = Start(new FixedRoll(0.5), 20);
WeatherManager.WeatherStartTime = -12;
storm.RestoreRodStrikes(snapshot);
foreach (var rod in Device.AllDevices.Rods) rod.PowerCableNetwork = new(101);
Tick(storm, 0);
for (int i = 0; i < 6; i++) Tick(storm, 4 + 8 * i);
Check(pulses.Count == 3 && hits.Count == 6 && hits.All(h => h.Rod) && TideLightningIgnition.Calls == 0,
    "after reload and rewiring, all six bolts land on the mast but only three more power its grid");
TideDawnStorm.IsActive = false;
int ended = hits.Count;
Tick(storm, 45);
Check(hits.Count == ended && storm.CaptureRodStrikes() == null, "ending the gale cancels its pending strikes");
TideDawnStorm.IsActive = true;
WeatherManager.WeatherStartTime = 46;
Tick(storm, 46);
for (int i = 0; i < 6; i++) Tick(storm, 50 + 8 * i);
Check(pulses.Count == 8 && hits.Count == ended + 6, "a new gale grants five fresh pulses");

storm = Start(new FixedRoll(0.5), 2);
Human.AllHumans.Add(new Human { ReferenceId = 1001, CenterPosition = new(120, 20, 0) });
var secondRod = Device.AllDevices.Rods[1];
secondRod.CenterPosition = Human.AllHumans[1].CenterPosition;
secondRod.PowerCableNetwork = new(200);
Tick(storm, 0);
for (int i = 0; i < 10; i++) Tick(storm, 4 + 8 * i);
Check(pulses.Count == 10 && pulses.Count(rod => rod == secondRod) == 5 &&
    hits.Count == 20 && hits.All(h => h.Rod) && TideLightningIgnition.Calls == 0,
    "two independent grids each protect ten gale strikes and power five");

storm = Start(new FixedRoll(0.5), 1);
Device.AllDevices.Rods[0].PowerCableNetwork = null;
Tick(storm, 0);
for (int i = 0; i < 9; i++) Tick(storm, 4 + 8 * i);
Check(hits.Count == 9 && hits.All(h => h.Rod) && pulses.Count == 0 &&
    TideLightningIgnition.Calls == 0 && storm.CaptureRodStrikes() == null,
    "an exposed rod without a cable diverts every bolt without powering or saving any pulses");

storm = Start(new FixedRoll(0.5), 1);
Human.AllHumans[0].CenterPosition = new(-39, 20, 0);
Tick(storm, 0);
Tick(storm, 4);
Check(hits.Single().Rod && TideLightningTargets.Ground == 1 && pulses.Count == 1,
    "a player outside the shield sees an interception at its 25 m edge");
Human.AllHumans[0].CenterPosition = new(-39.01f, 20, 0);
Tick(storm, 12);
Check(hits.Count == 2 && !hits[^1].Rod && pulses.Count == 1 && TideLightningIgnition.Calls == 1,
    "ground strikes just outside the shield land normally");
TideDawnStorm.IsActive = false;
TideRainVisuals.Raining = true;
Tick(storm, 13);
Tick(storm, 18);
Check(hits.Count == 2 && storm.CaptureRodStrikes() == null, "direct gale to rain transition clears the gale timer and budget");

storm = Start(new FixedRoll(0.5), 1);
GridController.World.RoomController.Sheltered = true;
Tick(storm, 0);
Tick(storm, 4);
Check(pulses.Count == 0 && hits.Single().Rod == false, "a roofed rod cannot intercept");
storm = Start(new FixedRoll(0.5), 1);
TerrainSystem.VoxelTerrain.Overhead = new Vector3(0, 1900, 0);
Tick(storm, 0);
Tick(storm, 4);
Check(hits.Single().Rod && pulses.Count == 1, "orbital terrain does not disable a rod on an exposed roof");
TerrainSystem.VoxelTerrain.Overhead = new Vector3(0, 30, 0);
Tick(storm, 12);
Check(hits.Count == 2 && !hits[^1].Rod && pulses.Count == 1, "a local rock ceiling still blocks the tip");
TerrainSystem.VoxelTerrain.Overhead = null;
storm = Start(new FixedRoll(0.5));
Human.AllHumans[0].CenterPosition = new(0, 505, 0);
Tick(storm, 0);
Tick(storm, 4);
Check(hits.Count == 0, "observers above the storm ceiling do not trigger lightning");
for (int i = 1; i <= 14; i++) Human.AllHumans.Add(new Human { ReferenceId = 1000 + i, CenterPosition = new(150 * i, 20, 0) });
Tick(storm, 12);
Check(hits.Count == 8, "headless host limits work to eight separated areas per cycle");

foreach (double chance in new[] { .2999, .30 })
{
    storm = Start(new FixedRoll(chance), 20, gale: false);
    Human.AllHumans[0].CenterPosition = new(100, 20, 0);
    Tick(storm, 0);
    Tick(storm, 9);
    Check(hits.Single().Rod == (chance < .30) && pulses.Count == (chance < .30 ? 1 : 0),
        $"rain attraction threshold at {chance} with twenty rods and an observer outside coverage");
}

storm = Start(new FixedRoll(0.38), 1, gale: false);
Tick(storm, 0);
Tick(storm, 9);
Check(hits.Single().Rod && pulses.Count == 1 && TideLightningIgnition.Calls == 0,
    "a rain strike inside the radius is redirected even when the attraction roll fails");
storm = Start(new FixedRoll(0.25), 1, gale: false);
Tick(storm, 0);
Tick(storm, 4.999f);
Check(hits.Count == 0, "rain retains its original opening delay");
Tick(storm, 5);
Check(hits.Single().Rod && pulses.Count == 1, "ordinary rain can still power a rod");
for (int i = 1; i < 10; i++) Tick(storm, 5 + 16 * i);
Check(hits.Count == 10 && hits.All(h => h.Rod) && pulses.Count == 5 && TideLightningTargets.Ground == 0,
    "ordinary rain still selects the rod after the fifth powered strike");
rng.SetValue(storm, new FixedRoll(.38));
Human.AllHumans[0].CenterPosition = new(-39, 20, 0);
TideLightningTargets.GroundTarget = new Assets.Scripts.Objects.Structure { CenterPosition = new(-25.1f, 20, 0) };
TideLightningTargets.DrySurface = false;
Tick(storm, 170);
Check(hits.Count == 10, "a failed rain impact probe cannot create a phantom strike");
TideLightningTargets.DrySurface = true;
Tick(storm, 190);
Check(hits.Count == 11 && hits[^1].Rod && pulses.Count == 5 && TideLightningIgnition.Calls == 0,
    "a roof remains safe at the boundary after five powered rain strikes");
Human.AllHumans[0].CenterPosition = new(0, 20, 0);
TideLightningExposure.Contact = Human.AllHumans[0].CenterPosition;
Tick(storm, 210);
Check(hits.Count == 12 && hits[^1].Rod && hits[^1].Player == 0 && pulses.Count == 5 &&
    TideLightningCharge.Calls == 0 && TideLightningKnockout.Calls == 0,
    "a spent grid still diverts a direct player hit without charging or stunning the player");

int Simulate(bool gale)
{
    int total = 0;
    for (int seed = 0; seed < 100; seed++)
    {
        var cycle = Start(new Random(seed), gale: gale);
        for (int tick = 0; tick < 2400; tick++) Tick(cycle, tick / 10f);
        total += hits.Count;
    }
    return total;
}
int gales = Simulate(true), rains = Simulate(false);
Check(gales > rains * 5 && gales is >= 3000 and <= 3650, $"100 four-minute outdoor simulations gave {gales} gale and {rains} rain ground strikes");

int interceptions = 0, powered = 0;
for (int seed = 0; seed < 1000; seed++)
{
    storm = Start(new Random(seed), 20);
    for (int tick = 0; tick < 2400; tick++) Tick(storm, tick / 10f);
    if (pulses.Count != 5 || hits.Any(h => !h.Rod || h.Point.y != 26 || h.Player != 0) ||
        TideLightningIgnition.Calls != 0 || TideLightningTargets.Ground != 0)
        throw new Exception($"Gale {seed} missed a rod or delivered the wrong number of pulses.");
    interceptions += hits.Count;
    powered += pulses.Count;
}
Check(interceptions is >= 30000 and <= 36500 && powered == 5000,
    $"1,000 full gales with 20 rods on one grid gave {interceptions} interceptions and {powered} pulses");

const int worldSeed = 765;
var start = Enumerable.Range(44 * 60, 16 * 60).First(t => TideWeatherFront.At(t, worldSeed, double.NaN, double.NaN).Electrical);
void Advance(double time)
{
    TideWeatherFront.Current = TideWeatherFront.At(start + time, worldSeed, double.NaN, double.NaN);
    Tick(storm, (float)time);
}

Device StartElectrical(int towers)
{
    storm = Start(new Random(23), towers);
    TideDawnStorm.IsActive = false;
    var load = new Device { ReferenceId = 28, PrefabName = "StructureLight", PowerCableNetwork = new(201) };
    Device.AllDevices.Rods.Add(load);
    return load;
}

// An observer stands outside. A wide roof can straddle the circle in
// either direction. Height above the mast does not affect protection.
var rim = new Vector3(15, 53, 20);
var beyond = new Vector3(15.1f, 53, 20);
foreach (var (center, point, covered) in new[] { (rim, beyond, true), (beyond, rim, true), (beyond, beyond, false) })
{
    int power = covered ? 1 : 0, damage = covered ? 0 : 1;
    foreach (string weather in new[] { "rain", "gale", "electrical" })
    {
        storm = Start(new FixedRoll(.38), 1, gale: weather == "gale");
        var observer = Human.AllHumans[0];
        observer.Forward = new(0, 0, -1);
        observer.CenterPosition = point - observer.Forward * 14;
        TideLightningTargets.GroundTarget = new Assets.Scripts.Objects.Structure { CenterPosition = center };
        if (weather == "electrical")
        {
            TideRainVisuals.Raining = false;
            Advance(0);
            Advance(2);
        }
        else
        {
            Tick(storm, 0);
            Tick(storm, 9);
        }
        Check(TideLightningTargets.Ground == 1 && hits.Single().Rod == covered &&
            hits[0].Point == (covered ? new Vector3(0, 26, 0) : point) &&
            pulses.Count == power && TideLightningIgnition.Calls == damage,
            $"{weather} checks both roof center x={center.x} and impact x={point.x} at z=20");
    }

    // Fail the independent 30% attraction roll, pass the 42% local check
    // and force a direct hit when the exposure measurement is made.
    storm = Start(new FixedRoll(.38), 1, gale: false);
    Human.AllHumans[0].CenterPosition = center;
    TideLightningExposure.Contact = point;
    Tick(storm, 0);
    Tick(storm, 9);
    Check(TideLightningTargets.Ground == 0 && hits.Single().Rod == covered &&
        hits[0].Player == (covered ? 0L : 1000L) && pulses.Count == power &&
        TideLightningCharge.Calls == damage && TideLightningKnockout.Calls == damage,
        $"rain checks player center x={center.x} and contact x={point.x} before charging or stunning the player");

    var load = StartElectrical(1);
    Human.AllHumans[0].CenterPosition = new(35, 53, 20);
    load.CenterPosition = center;
    TideLightningTargets.DevicePoint = point;
    Advance(0);
    Advance(10);
    Check(load.OnOff == covered && hits.Single().Rod == covered &&
        TideLightningIgnition.Calls == damage && pulses.Count == power,
        $"surge checks load center x={center.x} and contact x={point.x} before switching off the load");
}

var light = StartElectrical(0);
var station = new Assets.Scripts.Objects.WeatherStation { ReferenceId = 29, PowerCableNetwork = new(201) };
Device.AllDevices.Rods.Add(station);
Advance(-1);
Advance(0);
Advance(1.99);
Check(hits.Count == 0, "electrical warning and opening delay are harmless");
Advance(2);
Advance(2);
Advance(6);
Advance(9.99);
Check(hits.Count == 2 && light.OnOff, "shared world clock avoids duplicate discharges and early power trips");
Advance(10);
Check(hits.Count == 3 && !light.OnOff && station.OnOff && hits[^1].Point == light.CenterPosition,
    "first surge trips a single powered load while protecting a Weather Station");
light.OnOff = true;
GridController.World.RoomController.Sheltered = true;
Advance(22);
Check(light.OnOff && hits.Count == 4, "a roof protects equipment and late frames never replay a burst");
GridController.World.RoomController.Sheltered = false;
light.Powered = false;
Advance(34);
Check(light.OnOff && station.OnOff, "an unpowered load and a weather station never trip");

light = StartElectrical(1);
Advance(0);
for (int t = 2; t <= 10; t += 4) Advance(t);
var spent = storm.CaptureRodStrikes();
Check(spent != null && pulses.Count == 3 && light.OnOff, "the rod diverts electrical surges and charges its grid");
light = StartElectrical(1);
storm.RestoreRodStrikes(spent);
Advance(10.5);
Check(hits.Count == 0, "a mid-superstorm reload skips the preceding discharge");
for (int t = 14; t < 120; t += 4) Advance(t);
Check(pulses.Count == 2 && light.OnOff && hits.Count == 27 && hits.All(h => h.Rod && h.Player == 0) &&
    TideLightningIgnition.Calls == 0,
    "after three saved strikes the mast shields all 27 remaining discharges and powers only two");
Advance(120);
Check(storm.CaptureRodStrikes() == null && hits.Count == 27, "electrical storm ends on time");

light = StartElectrical(0);
GameManager.RunSimulation = false;
Advance(0);
Advance(10);
Check(hits.Count == 0 && light.OnOff, "clients do not trip devices");
TideWeatherFront.Current = default;

internal sealed class FixedRoll(double roll) : Random
{
    public override double NextDouble() => TideLightningExposure.Measured ? 0d : roll;
    public override int Next() => 123;
    public override int Next(int maxValue) => 0;
}
