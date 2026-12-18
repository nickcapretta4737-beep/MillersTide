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
    TideLightningTargets.Near = TideLightningTargets.Ground = TideLightningIgnition.Calls = 0;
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
Check(hits.Count == 0 && pulses.Count == 0 && TideLightningTargets.Near == 0, "clients never resolve strikes");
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
foreach (double chance in new[] { 0.849999, 0.85 })
{
    storm = Start(new FixedRoll(chance));
    Tick(storm, 0);
    Tick(storm, 4);
    Check(hits.Count == (chance < 0.85 ? 1 : 0), $"gale contact threshold at {chance}");
}

storm = Start(new FixedRoll(0.499999), 20);
Human.AllHumans.Add(new Human { ReferenceId = 1001, CenterPosition = new(4, 20, 5) });
Tick(storm, 0);
Tick(storm, 4);
Check(TideLightningTargets.Near == 1 && hits.Count == 1 && !hits[0].Rod && hits[0].Player == 0 &&
    hits[0].Point.y == 20 && TideLightningIgnition.Calls == 1 && pulses.Count == 0 && storm.CaptureRodStrikes() == null,
    "below 50% bypasses twenty overlapping rods once, strikes nearby, spends no power or budget");
TideLightningTargets.DrySurface = false;
Tick(storm, 12);
Check(hits.Count == 1 && pulses.Count == 0 && TideLightningIgnition.Calls == 1, "failed surface probes do not produce a phantom capture");

storm = Start(new FixedRoll(0.5), 20);
Tick(storm, 0);
Tick(storm, 4);
Check(pulses.Count == 1 && hits.Single().Rod && hits.Single().Point.y == 26 && TideLightningTargets.Near == 0,
    "exactly 50% intercepts at the exposed tip");
Tick(storm, 12);
var snapshot = storm.CaptureRodStrikes();
Check(snapshot != null && pulses.Count == 2, "the gale saves the two spent captures");
storm = Start(new FixedRoll(0.5), 20);
WeatherManager.WeatherStartTime = -12;
storm.RestoreRodStrikes(snapshot);
foreach (var rod in Device.AllDevices.Rods) rod.PowerCableNetwork = new(101);
Tick(storm, 0);
Tick(storm, 4);
Tick(storm, 12);
Check(pulses.Count == 1 && hits.Count(h => h.Rod) == 1, "reload and rewiring preserve the three-capture limit across twenty rods");
rng.SetValue(storm, new FixedRoll(0.25));
Tick(storm, 20);
Check(pulses.Count == 1 && TideLightningTargets.Near == 1 && !hits[^1].Rod, "a full grid still gets bypass strikes");
TideDawnStorm.IsActive = false;
int ended = hits.Count;
Tick(storm, 30);
Check(hits.Count == ended && storm.CaptureRodStrikes() == null, "ending the gale cancels its pending strikes");
TideDawnStorm.IsActive = true;
WeatherManager.WeatherStartTime = 31;
rng.SetValue(storm, new FixedRoll(0.5));
Tick(storm, 31);
Tick(storm, 35);
Check(pulses.Count == 2, "a new gale has fresh capture capacity");

storm = Start(new FixedRoll(0.5), 1);
Human.AllHumans[0].CenterPosition = new(-39, 20, 0);
Tick(storm, 0);
Tick(storm, 4);
Check(hits.Single().Rod && TideLightningTargets.Ground == 1 && pulses.Count == 1,
    "a player outside the shield sees an interception at its 25 m edge");
Human.AllHumans[0].CenterPosition = new(-39.01f, 20, 0);
Tick(storm, 12);
Check(hits.Count == 2 && !hits[^1].Rod && pulses.Count == 1 && TideLightningTargets.Near == 0,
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
storm = Start(new FixedRoll(0.5));
Human.AllHumans[0].CenterPosition = new(0, 505, 0);
Tick(storm, 0);
Tick(storm, 4);
Check(hits.Count == 0, "observers above the storm ceiling do not trigger lightning");
for (int i = 1; i <= 14; i++) Human.AllHumans.Add(new Human { ReferenceId = 1000 + i, CenterPosition = new(150 * i, 20, 0) });
Tick(storm, 12);
Check(hits.Count == 8, "headless host limits work to eight separated areas per cycle");

storm = Start(new FixedRoll(0.38), 1, gale: false);
Tick(storm, 0);
Tick(storm, 9);
Check(hits.Count == 0 && TideLightningTargets.Near == 0 && pulses.Count == 0, "ordinary rain retains full protection");
storm = Start(new FixedRoll(0.25), 1, gale: false);
Tick(storm, 0);
Tick(storm, 4.999f);
Check(hits.Count == 0, "rain retains its original opening delay");
Tick(storm, 5);
Check(hits.Single().Rod && pulses.Count == 1, "ordinary rain can still power a rod");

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

int misses = 0, catches = 0;
for (int seed = 0; seed < 1000; seed++)
{
    storm = Start(new Random(seed), 20);
    for (int tick = 0; tick < 2400; tick++) Tick(storm, tick / 10f);
    if (pulses.Count > 3 || hits.Count(h => h.Rod) != pulses.Count)
        throw new Exception("More than three captures or mismatched rod effects.");
    misses += TideLightningTargets.Near;
    catches += pulses.Count;
}
Check(misses is >= 16000 and <= 18000 && catches <= 3000,
    $"1,000 full gales with 20 rods on one grid gave {misses} bypass strikes and {catches} captures");

const int worldSeed = 765;
var start = Enumerable.Range(44 * 60, 16 * 60).First(t => TideWeatherFront.At(t, worldSeed).Electrical);
void Advance(double time)
{
    TideWeatherFront.Current = TideWeatherFront.At(start + time, worldSeed);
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
Check(pulses.Count == 0 && light.OnOff && hits.Count == 27 && hits.All(h => h.Rod && h.Player == 0),
    "spent mast shields every remaining strike without more power or player stuns");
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
    public override double NextDouble() => roll;
    public override int Next() => 123;
    public override int Next(int maxValue) => 0;
}
