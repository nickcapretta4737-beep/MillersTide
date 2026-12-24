// dotnet run --project verification/WeatherChecks
// Run the production Weather Station callbacks against simulated game and network services.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Motherboards;
using MillersTide;
using UnityEngine;
using Weather;

using var signal = new TideWaveSignal();
using var network = new TideWeatherFilterNetwork();
TidalKitChecks.Run();
var sensor = new WeatherStation { Position = new TestVector(0, 20), ReferenceId = 42 };
int wave = Animator.StringToHash("Wave");
int rain = Animator.StringToHash("Rain");
int gale = Animator.StringToHash("MillerTideDawnGale");
int cases = 0;

const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
var report = typeof(TideWaveSignal).GetMethod("ReportLocalWeather", flags)!;
var write = typeof(TideWeatherFilters).GetMethod("WriteFilter", flags)!;
var tooltip = typeof(TideWaveSignal).GetMethod("ShowLocalForecast", flags)!;

string Inspect()
{
    var text = new StringBuilder().AppendLine("Base device text");
    if (sensor.GridController.RoomController.InRoom) text.AppendLine(sensor.ToTooltip() + " must be outside");
    if (sensor.IsWeatherScheduled) text.AppendLine("Incoming weather");
    tooltip.Invoke(null, [sensor, text]);
    return text.ToString();
}

void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

void CheckProtection(SmallGrid device, bool protectedHere)
{
    var type = typeof(TideWeatherStationProtection);
    var allow = type.GetMethod("AllowChange", flags)!
        .CreateDelegate<Func<IndestructableDamageState, ChangeDamageType, float, DamageUpdateType, bool>>();
    var state = new IndestructableDamageState { Parent = device, Burn = 5, Brute = 10 };
    foreach (var kind in new[] { DamageUpdateType.Burn, DamageUpdateType.Brute })
    {
        float current = kind == DamageUpdateType.Burn ? state.Burn : state.Brute;
        Require(allow(state, ChangeDamageType.Increment, 1, kind) == !protectedHere, $"Adding {kind}");
        Require(allow(state, ChangeDamageType.Decrement, -1, kind) == !protectedHere, $"Negative repair {kind}");
        Require(allow(state, ChangeDamageType.Set, current + 1, kind) == !protectedHere, $"Setting {kind}");
        Require(allow(state, ChangeDamageType.Set, current - 1, kind), $"Partial repair {kind}");
        Require(allow(state, ChangeDamageType.Set, 0, kind), $"Clear {kind}");
        Require(allow(state, ChangeDamageType.Decrement, 1, kind), $"Repair {kind}");
    }
    var saved = new DamageUpdate(5, 10);
    object[] loadArgs = { state, saved };
    type.GetMethod("ClearSavedDamage", flags)!.Invoke(null, loadArgs);
    Require((DamageUpdate)loadArgs[1] == (protectedHere ? default : saved), "Damage during load");
    foreach (bool burnable in new[] { true, false })
    {
        object[] fireArgs = { device, burnable };
        type.GetMethod("PreventIgnition", flags)!.Invoke(null, fireArgs);
        Require((bool)fireArgs[1] == (burnable && !protectedHere), "Ignition eligibility");
    }
}

TideWeatherStationProtection.Register(new HarmonyLib.Harmony("test.stationprotection"));
CheckProtection(sensor, true);
CheckProtection(new WeatherStation { Powered = false, OnOff = false }, true);
CheckProtection(new WeatherStation { IsCursor = true }, false);
CheckProtection(new WeatherStation { PrefabName = "OtherModStation" }, false);
CheckProtection(new SmallGrid { PrefabName = "StructureTransformer" }, false);
WorldManager.CurrentWorldId = "Mars";
CheckProtection(sensor, false);
WorldManager.CurrentWorldId = TidePlugin.WorldId;
Console.WriteLine("PASS Weather Station damage, repairs, loading, fire and world boundaries.");

void Forecast(double passed, long pass = 0)
{
    signal.SetFrame(new TideSchedule.Frame(100, pass, passed, 1200));
}

void Native(string id = null, float seconds = 0, bool active = false)
{
    WeatherManager.CurrentWeatherEvent = id == null ? null : new WeatherEvent { Id = id };
    WeatherManager.IsWeatherEventRunning = sensor.IsWeatherActive = active;
    sensor.IsWeatherScheduled = id != null && !active;
    WeatherManager.NativeSeconds = seconds;
    TideDawnStorm.CurrentWeatherId = id;
}

double Read(LogicType pin)
{
    bool valid = sensor.Powered && !sensor.GridController.RoomController.InRoom;
    // Simulate the vanilla GetLogicValue result on entry to the postfix.
    double original = pin switch
    {
        LogicType.Mode => sensor.IsWeatherActive ? 2 : sensor.IsWeatherScheduled ? 1 : 0,
        LogicType.NextWeatherHash => valid ? WeatherManager.CurrentWeatherEvent?.IdHash ?? 0 : 0,
        LogicType.NextWeatherEventTime => valid ? (double)WeatherManager.GetSecondsWhenNextWeatherEventIsActive() : 0,
        _ => 999
    };
    object[] args = { sensor, pin, original };
    report.Invoke(null, args);
    return (double)args[2];
}

void Expect(string label, int mode, double seconds, int hash)
{
    var expected = ((double)mode, seconds, (double)hash);
    var actual = (Read(LogicType.Mode), Read(LogicType.NextWeatherEventTime), Read(LogicType.NextWeatherHash));
    Require(actual == expected, $"{label} expected mode, time and hash {expected}, got {actual}");
    cases++;
}

void Select(int filter)
{
    object[] args = { sensor, LogicType.Setting, (double)filter };
    Require(!(bool)write.Invoke(null, args)!, "Filter was not intercepted");
    Require(TideWeatherFilters.Read(sensor) == filter, "Filter did not persist");
    Require(Read(LogicType.Setting) == filter, "Setting should always read the configured filter");
}

// The previous crest must have cleared even the last edge on either heading.
foreach (long nextPass in new[] { 0L, 1L })
{
    double elapsed = TideSchedule.NightStartSeconds;
    signal.SetFrame(TideSchedule.AtSunsets(0, elapsed, 1200 - elapsed, nextPass));
    foreach (int x in new[] { -2300, 2300, 0 })
    {
        sensor.Position = new TestVector(x, 20);
        Expect("New world starts clear of the wake", 0, 0, 0);
        Require(Read(LogicType.Output) == 0 && Read(LogicType.Time) >= 1080,
            "New world should have at least 18 minutes before crest contact anywhere on the map");
    }
    Require(Read(LogicType.Time) == 1130, "Landing Shelf should begin with 18:50 on the station");
}

void CheckKingForecast()
{
    TideSchedule.SetMoonDate(new TideSchedule.Frame(0, 0, -1, 1200), 0, 9182);
    long king = TideSchedule.IsKingTide(20) ? 20 : 24;
    sensor.Position = new TestVector(0, TideSchedule.SeaLevel);
    Forecast(-1010, king);
    Require(Inspect().Contains("KING TIDE") && Read(LogicType.Pressure) == 540, "Advance King Tide advisory");
    Expect("Do not close a day early", 0, 0, 0);
    Forecast(20, king);
    Expect("Existing wave scripts get the usual lead", 1, 30, wave);
    Forecast(75, king);
    Expect("King Tide margin after the extended wake", 2, -25, wave);
    Forecast(79, king);
    Expect("King Tide cleared", 0, 0, 0);
    sensor.Position = new TestVector(TideSchedule.HalfReach, 20);
    Forecast(125 - 1200, king + 1);
    Expect("King Tide margin survives pass rollover", 2, -25, wave);
    Forecast(129 - 1200, king + 1);
    Expect("Previous King Tide cleared at far edge", 0, 0, 0);
    sensor.Position = new TestVector(0, 20);
    TideSchedule.SetOceanFrame(null);
}
CheckKingForecast();
Forecast(0);
Expect("Clear while the wave is still distant", 0, 0, 0);
Require(Read(LogicType.Time) == 50 && Read(LogicType.Output) == 1 && Read(LogicType.Setting) == 0,
    "Map horn and countdown are independent of the selector");
Forecast(19.99);
Expect("Before local warning", 0, 0, 0);
Forecast(20);
Expect("Thirty-second warning", 1, 30, wave);
Require(Read(LogicType.Setting) == 0, "Default selection changed during a warning");
Forecast(50);
Expect("Crest contact", 2, 0, wave);
Forecast(66.75);
Expect("Tail and safety margin", 2, -16.75, wave);
Require(Read(LogicType.Time) == 0, "Dedicated wave pin stays clamped at zero");
Forecast(66.85);
Expect("After wake", 0, 0, 0);
Require(Read(LogicType.Output) == 1, "Map crossing can continue after a local wake");
Forecast(112);
Require(Read(LogicType.Output) == 0, "Map horn stops at the end of the crossing");
signal.SetFrame(new TideSchedule.Frame(100, 0, 55, 1200), new TideSchedule.Frame(95, 0, 50, 1200));
Expect("Active wave during server lag", 2, -5, wave);
signal.SetFrame(new TideSchedule.Frame(100, 0, 70, 1200), new TideSchedule.Frame(94, 0, 64, 1200));
Expect("Pending local wake during server catch-up", 2, -20, wave);
Select(wave);
Expect("Filtered catch-up uses the same local wake", 2, -20, wave);
Select(0);
signal.SetFrame(new TideSchedule.Frame(100, 0, 70, 1200), new TideSchedule.Frame(99, 0, 69, 1200));
Expect("Gates can reopen after catch-up", 0, 0, 0);
Native("Rain", -5, true);
Require(TideWaveSignal.CanLandInRain(0), "Ordinary rain should allow landings after catch-up");
Require(!TideWaveSignal.CanLandInRain(float.NaN), "Missing pad coordinate allowed a landing");
signal.SetFrame(null);
Require(!TideWaveSignal.CanLandInRain(0), "Missing forecast allowed a rain exception");
Forecast(15);
Require(!TideWaveSignal.CanLandInRain(-460) && TideWaveSignal.CanLandInRain(460), "Landing warning must be local");
Forecast(15, 1);
Require(TideWaveSignal.CanLandInRain(-460) && !TideWaveSignal.CanLandInRain(460), "Reversed wave used the wrong pad");
foreach (double passed in new[] { 20d, 50d, 66.75d })
{
    Forecast(passed);
    Require(!TideWaveSignal.CanLandInRain(0), "Wave warning, crest or wake ignored");
}
signal.SetFrame(new TideSchedule.Frame(100, 0, 70, 1200), new TideSchedule.Frame(94, 0, 64, 1200));
Require(!TideWaveSignal.CanLandInRain(0), "A late server wake must still block the rain exception");
Forecast(66.85);
Require(TideWaveSignal.CanLandInRain(0), "Rain should allow landings again after local wake");
WeatherManager.CurrentWeatherEvent.StormEffect = new object();
Require(!TideWaveSignal.CanLandInRain(0), "Storm effect treated as normal rain");
Native(TideDawnStorm.EventId, -5, true);
Require(!TideWaveSignal.CanLandInRain(0), "Gale mistaken for ordinary rain");
Native();
Require(!TideWaveSignal.CanLandInRain(0), "Missing event treated as rain");
Console.WriteLine("PASS trader rain clearance, pad-local warnings in both directions, crest, wake, lag and dawn gale");
sensor.Position = new TestVector(-460, 20); // Ten seconds from center at 46 m/s
Forecast(15);
Expect("Approaching the nearer station", 1, 25, wave);
Forecast(15, 1);
Expect("Later arrival after reversal", 0, 0, 0);
Forecast(65, 1);
Expect("Local wake after reversal", 2, -5, wave);
Require(Read(LogicType.Horizontal) == 270, "Wave bearing must also reverse");
sensor.Position = new TestVector(0, 20);

foreach (var (id, hash) in new[] { ("Rain", rain), (TideDawnStorm.EventId, gale) })
{
    Forecast(-100);
    Native(id, 72);
    WeatherManager.TimerReads = sensor.PositionReads = 0;
    Expect(id + " scheduled", 1, 72, hash);
    // Read simulates the game's own timer read for NextWeatherEventTime before the postfix.
    Require(WeatherManager.TimerReads == 2 && sensor.PositionReads == 3,
        "The three event pins should add one timer query and sample position once per pin");
    sensor.PositionReads = 0;
    Require(Read(LogicType.Time) == 150 && Read(LogicType.Horizontal) == 90 &&
        Read(LogicType.Pressure) > 0 && sensor.PositionReads == 3, "One position sample per wave pin");
    Forecast(0);
    Expect(id + " scheduled before wave warning", 1, 72, hash);
    Require(Read(LogicType.Time) == 50, "Time always reports the tide");
    Require(Read(LogicType.Setting) == 0, "Scheduled weather changed the default selector");
    Native(id, 4);
    Forecast(30);
    Expect(id + " starts sooner during local warning", 1, 20, wave);
    Select(hash);
    Expect(id + " incoming despite local warning", 1, 4, hash);
    sensor.GridController.RoomController.Queries = 0;
    Require(Inspect().Contains("incoming in 4 s") && sensor.GridController.RoomController.Queries == 1,
        "A filtered tooltip should check outdoor power just once");
    Require(Read(LogicType.Output) == 0 && Read(LogicType.Time) == -1, "Unrelated station reported wave details");
    Select(wave);
    Expect("Wave warning during scheduled weather", 1, 20, wave);
    string text = Inspect();
    Require(text.Contains("Base device text") && text.Contains("incoming in 20 s") &&
        !text.Contains("Incoming weather"), "Unrelated native notice leaked into filtered tooltip");
    Select(0);
    Native(id, -11, true);
    Expect(id + " active during warning", 1, 20, wave);
    Forecast(55);
    Expect(id + " active during wave", 2, -5, wave);
    Select(hash);
    Expect(id + " filter during wave", 2, -11, hash);
    Require(Inspect().Contains("active"), "Active signed timer incorrectly shown as unavailable");
    Select(hash == rain ? gale : rain);
    Expect("Other filter silent", 0, 0, 0);
    Select(wave);
    Expect("Wave filter during active weather", 2, -5, wave);
    Require(Inspect().Contains("active"), "Active wave tooltip");
    Select(0);
    Expect("Restore default station", 2, -5, wave);
    Forecast(80);
    Expect(id + " remains active after wake", 2, -11, hash);
    Select(wave);
    Expect("No next-day wave hash or timer in clear weather", 0, 0, 0);
    Select(0);
    Native();
    Expect(id + " ended", 0, 0, 0);
}

sensor.Position = new TestVector(2300, 20);
Forecast(-1087.5, 1);
Expect("Tail crosses pass rollover", 2, -12.5, wave);
Forecast(-1083, 1);
Expect("Previous wake clears", 0, 0, 0);
sensor.Position = new TestVector(0, 20);
Forecast(30);
Native("Rain", 8);
sensor.Powered = false;
Expect("No power", 0, 0, 0);
Select(wave);
Expect("No unpowered wave alarm", 0, 0, 0);
Select(rain);
Expect("No unpowered rain alarm", 0, 0, 0);
Select(0);
sensor.Powered = true;
sensor.GridController.RoomController.InRoom = true;
Expect("Indoors", 0, 0, 0);
sensor.GridController.RoomController.InRoom = false;
sensor.OnOff = false;
Expect("Switched off", 0, 0, 0);
sensor.OnOff = true;
signal.SetFrame(null);
Expect("No tide clock while rain is scheduled", 1, 8, rain);
Native();
Expect("No tide clock or scheduled event", 0, 0, 0);
Require(Read(LogicType.Setting) == 0 && Read(LogicType.Time) == -1, "No false hash when offline");
Select(wave);
Expect("Wave-only station with unavailable tide clock", 0, 0, 0);
Require(Inspect().Contains("forecast unavailable"), "Missing clock tooltip");
Native("Rain", 8);
GameManager.GameState = Assets.Scripts.GridSystem.GameState.Paused;
Expect("Paused station keeps its wave filter", 0, 0, 0);
GameManager.GameState = Assets.Scripts.GridSystem.GameState.Running;
Select(0);
Forecast(30);
Native("Rain", 8);
WorldManager.CurrentWorldId = "Mars";
Expect("Other planets retain native readings", 1, 8, rain);
Require(Read(LogicType.Setting) == 999 && Read(LogicType.Time) == 999, "Custom pins leaked to Mars");
WorldManager.CurrentWorldId = TidePlugin.WorldId;
sensor.Position = new TestVector(0, 1200);
Expect("Orbit retains native readings", 1, 8, rain);
sensor.Position = new TestVector(0, 20);

Native();
static TideWeatherFront FrontAt(double time, int seed, int shift = 0, int period = 1200, bool galeDay = false)
{
    double phase = (time + shift) % period;
    var frame = TideSchedule.AtSunsets(time, phase, period - phase, 1);
    if (Math.Abs(frame.SecondsUntilSunset - (period - phase)) > 1e-8)
        throw new Exception("Wrong solar interval during the crest or wake");
    return TideWeatherFront.At(time, seed, phase - period / 2d, frame.SecondsUntilSunset, frame.SunsetInterval, galeDay);
}

foreach (var (id, warning, fixedDuration, label) in new[]
{
    ("MillerTideSuperstorm", 90, 120, "Electrical superstorm"),
    ("MillerTideOceanFog", 45, 180, "Dense ocean fog"),
    ("MillerTideDeadCalm", 60, 0, "Dead calm")
})
{
    const int seed = -908;
    int hash = Animator.StringToHash(id);
    double onset = 0;
    for (int time = 0; time < TideWeatherFront.CycleSeconds; time++)
    {
        var front = FrontAt(time, seed);
        if (front.Id == id && front.Seconds == 0d) { onset = time; break; }
    }
    Require(onset > 0d, $"No onset for {id}");
    int duration = fixedDuration == 0 ? FrontAt(onset, seed).CalmDuration : fixedDuration;
    void Sample(double elapsed, double passed = -100d)
    {
        TideWeatherFront.Current = FrontAt(onset + elapsed, seed);
        Require(TideWeatherFront.FogCalm == (id == TideWeatherFront.FogId && elapsed >= 0 && elapsed < duration),
            "Fog wind/solar state disagrees with the station at a warning or event boundary");
        Require(TideWeatherFront.WindStopped == (id != TideWeatherFront.SuperstormId && elapsed >= 0 && elapsed < duration),
            "Wind state disagrees with the published warning or event boundary");
        signal.SetFrame(new TideSchedule.Frame(onset + elapsed, 0, passed, 1200));
    }
    Sample(-warning - 0.01);
    Expect(id + " not yet announced", 0, 0, 0);
    Sample(-warning);
    Expect(id + " warning", 1, warning, hash);
    Select(hash);
    Require(Inspect().Contains(label), "Filter did not name " + id);
    Sample(0);
    Expect(id + " starts", 2, 0, hash);
    Sample(11.5, 50);
    Expect(id + " filter during crest", 2, -11.5, hash);
    Require(Read(LogicType.Output) == 0 && Read(LogicType.Time) == -1, "Filtered station leaked wave readings");
    Select(0);
    Expect("Local wave outranks " + id, 2, 0, wave);
    Sample(12.5);
    Native(TideDawnStorm.EventId, 6);
    Expect("Gale warning outranks " + id, 1, 6, gale);
    Select(hash);
    Expect(id + " during a gale warning", 2, -12.5, hash);
    Select(0);
    Native("Rain", -7, true);
    Require(TideWaveSignal.CanLandInRain(0) == (id == TideWeatherFront.CalmId), "Unexpected trader clearance for " + id);
    if (id == TideWeatherFront.SuperstormId)
        Expect("Superstorm outranks native rain", 2, -12.5, hash);
    else
        Expect("Native rain outranks visibility", 2, -7, rain);
    Native();
    Sample(duration - 0.25);
    Expect(id + " ending", 2, 0.25 - duration, hash);
    Sample(duration);
    Expect(id + " all clear", 0, 0, 0);
}
TideWeatherFront.Current = default;
Forecast(30);

var calmLengths = new HashSet<int>();
foreach (int weatherSeed in new[] { int.MinValue, -17, 0, 42, int.MaxValue })
{
    for (int cycle = 0; cycle < 12; cycle++)
    {
        int fogSeconds = 0, stormSeconds = 0, warningSeconds = 0, calmSeconds = 0, expectedCalm = 0;
        for (int second = 0; second < TideWeatherFront.CycleSeconds; second++)
        {
            double time = cycle * TideWeatherFront.CycleSeconds + second;
            var front = FrontAt(time, weatherSeed);
            if (front.Electrical) stormSeconds++;
            if (front.FogActive) fogSeconds++;
            if (front.CalmActive)
            {
                calmSeconds++;
                if (front.Seconds == 0) expectedCalm = front.CalmDuration;
                Require(front.FogDensity(0) == 0 && front.Advisory().Contains("DEAD CALM"), "Clear-air calm mixed with fog");
            }
            if (front.Seconds > 0d) warningSeconds++;
            if (front.Id != null)
                Require(FrontAt(time, weatherSeed).Equals(front) && front.Start - time == front.Seconds,
                    "Rejoining changed the signed event clock");
        }
        Require(fogSeconds == 360 && stormSeconds == 120 && warningSeconds == 240, "Unexpected weather duty cycle");
        Require(calmSeconds is >= 120 and <= 300 && expectedCalm == calmSeconds, "Dead calm length or countdown");
        calmLengths.Add(calmSeconds);
    }
}
Require(calmLengths.Count > 20, "Calm lengths have too little variation");
Console.WriteLine("PASS 60 seeded cycles of fog, dead calm, superstorm, warning and deterministic rejoin clocks.");
foreach (int period in new[] { 300, 600, 1200, 1800, 2400, 4800 })
foreach (bool galeDay in new[] { false, true })
for (int shift = 0; shift < period; shift += Math.Max(1, period / 53))
{
    int warnings = 0, fog = 0, storms = 0, onsets = 0, calmWarnings = 0, calms = 0, expected = 0;
    for (int t = 0; t < TideWeatherFront.CycleSeconds; ++t)
    {
        var f = FrontAt(t, -532, shift, period, galeDay);
        if (f.Electrical) storms++;
        if (f.Id == TideWeatherFront.CalmId)
        {
            int sinceSunset = (t + shift) % period;
            Require(t >= 32 * 60 && sinceSunset >= 70 && sinceSunset < period - 100,
                "Calm overlaps a wave or the initial setup time");
            Require(!galeDay || sinceSunset < period / 2 - 120 || sinceSunset >= period / 2 + 245,
                "Calm overlaps a gale");
            if (f.CalmActive) calms++; else calmWarnings++;
            expected = f.CalmDuration;
        }
        if (f.Id != TideWeatherFront.FogId) continue;
        int phase = (t + shift) % period;
        Require(phase >= period / 2 + (galeDay ? 245 : 0), "Fog or warning at night or during the dawn gale");
        if (f.FogActive) fog++; else warnings++;
        if (f.Seconds == 0) onsets++;
    }
    Require(calms == expected && (expected == 0 ? calmWarnings == 0 : calmWarnings == 60 && expected is >= 120 and <= 300),
        "Calm or warning truncated by short days or a gale");
    Require(storms == 120 && onsets <= 2 && warnings == onsets * 45 && fog == onsets * 180,
        $"Partial or extra weather front at period={period}, shift={shift}, gale={galeDay}");
    if (period == 1200) Require(onsets == 2, "Normal days must keep both fog banks regardless of start phase");
}
Require(TideWeatherFront.At(800, 0, double.NaN, 400).Id == null, "Missing sunrise should inhibit fog");
Console.WriteLine("PASS daylight-only fog and full warnings across varied day lengths, starts and gale days.");

// Exercise the actual host and client relay including serialization. Simulate
// different game clocks, then change the event's phase before the regular sync.
var peer = new Client { connectionId = 77, state = ClientState.Ready };
NetworkBase.Clients.Add(peer);
void DeliverClock(float serverSeconds, bool running)
{
    GameManager.RunSimulation = true;
    Native("Rain", serverSeconds, running);
    typeof(TideWeatherFilterNetwork).GetField("nextPoll", BindingFlags.NonPublic | BindingFlags.Instance)!
        .SetValue(network, 0L);
    network.Tick();
    GameManager.RunSimulation = false;
    Native("Rain", 0, running);
    bool delivered = false;
    foreach (var bytes in peer.Messages)
    {
        var packet = new TideWeatherFilterMessage();
        using var reader = new RocketBinaryReader(new MemoryStream(bytes));
        packet.Deserialize(reader);
        if (packet.StationId != 0) continue;
        Require(packet.Hash == rain && packet.Remaining == serverSeconds, "Host must transmit signed rain timing");
        packet.Process(NetworkManager.HostId);
        delivered = true;
    }
    Require(delivered, "Missing clock on join or phase transition");
    peer.Messages.Clear();
    network.Tick();
}
GameManager.GameTime = 150f;
DeliverClock(31, false);
GameManager.GameTime += 4;
Expect("Client prioritizes local warning", 1, 20, wave);
Require(Read(LogicType.Setting) == 0 && Read(LogicType.Output) == 1, "Client sees a neutral selector and horn");
Forecast(52);
Expect("Client sees passing crest", 2, -2, wave);
Forecast(80);
Expect("Client returns to replicated rain clock", 1, 27, rain);
DeliverClock(-8, true);
Expect("Client sees signed timer during rain", 2, -8, rain);
GameManager.GameTime += 2;
Expect("Client advances active timer", 2, -10, rain);
peer = new Client { connectionId = 78, state = ClientState.Ready };
NetworkBase.Clients.Add(peer);
DeliverClock(-10, true);
Expect("Late join during active weather", 2, -10, rain);
TideWeatherFilters.ApplyRemote(sensor.ReferenceId, rain);
Expect("Filtered active timer on late join", 2, -10, rain);
Console.WriteLine($"PASS {cases} Weather Station forecasts, selector, tooltip and horn checks.");
StationRoundTrip.Run(signal, network);

using var climate = new TideGaleTemperature();
var gasTemp = typeof(TideGaleTemperature).GetMethod("CoolOutsideAir", flags)!;
var cacheTemp = typeof(TideGaleTemperature).GetMethod("UpdateClimateCache", flags)!;
int temperatureCases = 0;
void CheckTemperature(string eventId, bool running, double ambient, double expected)
{
    Native(eventId, running ? -5 : 30, running);
    double ReadTemperature(GlobalAtmosphereData data)
    {
        object[] values = { data, new TemperatureKelvin(ambient) };
        gasTemp.Invoke(null, values);
        return ((TemperatureKelvin)values[1]).Value;
    }
    // Simulate the independent native temperature cache, including its retained
    // weather field on the first clear tick immediately after a storm.
    PlanetaryAtmosphereSimulation.AggregateTemperature = new TemperatureKelvin(ambient);
    if (running) PlanetaryAtmosphereSimulation.WeatherOffset = TemperatureKelvin.Zero;
    cacheTemp.Invoke(null, null);
    Require(Math.Abs(ReadTemperature(WorldSetting.Current.Data.GlobalAtmosphereData) - expected) < 1e-6, "Outdoor temperature");
    Require(ReadTemperature(new GlobalAtmosphereData()) == ambient, "Unrelated atmosphere was changed");
    Require(Math.Abs(PlanetaryAtmosphereSimulation.AggregateTemperature.Value - expected) < 1e-6, "Climate display");
    Require(Math.Abs(PlanetaryAtmosphereSimulation.WeatherOffset.Value - (expected - ambient)) < 1e-6, "Gale offset");
    temperatureCases++;
}
foreach (bool host in new[] { true, false })
{
    GameManager.RunSimulation = host;
    WorldManager.CurrentWorldId = TidePlugin.WorldId;
    CheckTemperature(TideDawnStorm.EventId, false, 337.15, 337.15);
    CheckTemperature(TideDawnStorm.EventId, true, 353.15, 283.15);
    CheckTemperature(TideDawnStorm.EventId, true, 423.15, 283.15);
    CheckTemperature(TideDawnStorm.EventId, true, 431.75, 283.15);
    CheckTemperature(null, false, 429.15, 429.15);
    CheckTemperature("Rain", true, 385.15, 385.15);
    TideClimate.Update(true, 50, 0, 1200);
    CheckTemperature(null, false, 423.15, 265.15);
    CheckTemperature(null, false, 423.15, 265.15);
    CheckTemperature("Rain", true, 283.15, 238.15);
    CheckTemperature(TideDawnStorm.EventId, true, 423.15, 238.15);
    WorldManager.CurrentWorldId = "Mars";
    CheckTemperature(TideDawnStorm.EventId, true, 250, 250);
    TideClimate.Reset();
}
Console.WriteLine($"PASS {temperatureCases} host and client gale temperature checks.");

WorldManager.CurrentWorldId = TidePlugin.WorldId;
// Legacy bases can use only the standard station's wave hash to operate doors.
// There is deliberately no dedicated station or kit registered for these reads.
sensor = new WeatherStation { Position = new TestVector(0, 20), ReferenceId = 82 };
foreach (bool host in new[] { true, false })
foreach (int filter in new[] { 0, wave })
foreach (long pass in new[] { 0L, 1L })
{
    GameManager.RunSimulation = host;
    if (host) Select(filter);
    else TideWeatherFilters.ApplyRemote(sensor.ReferenceId, filter);
    Native("Rain", -2, true);
    Forecast(20, pass);
    Expect("Regular station during rain", 1, 30, wave);
    Require(Read(LogicType.Time) == 30 && Read(LogicType.Setting) == filter, "Lost standard countdown or filter");
    Native(TideDawnStorm.EventId, -1, true);
    Forecast(35, pass);
    Expect("Gale cannot replace a wave warning", 1, 15, wave);
    signal.SuspendClock();
    signal.SuspendClock();
    Expect("Clock retry must not reopen gates", 2, -1, wave);
    Require(Read(LogicType.Time) == -1, "A frozen countdown was reported as valid");
    Forecast(50, pass);
    Expect("Regular station at impact", 2, 0, wave);
    Native("Rain", -1, true);
    Forecast(66.75, pass);
    Expect("Regular station through the wake", 2, -16.75, wave);
    signal.SuspendClock();
    Expect("Clock loss in the wake", 2, -1, wave);
    Require(!TideWaveSignal.CanLandInRain(0), "Paused tide allowed a rain landing");
    Native();
    Forecast(67, pass);
    Expect("Regular station after confirmed clear", 0, 0, 0);
    signal.SuspendClock();
    Expect("No invented warning for a clear station", 0, 0, 0);
    Forecast(50, pass);
    signal.SuspendClock();
    signal.SetFrame(null);
    Expect("No alarm leaking to another session", 0, 0, 0);
}
Console.WriteLine("PASS standard station without tidal kit, both headings, default/Wave filters, host/client, storm changes and clock retries");

sensor = new WeatherStation { PrefabName = TideTidalStation.StructureName, Position = new TestVector(0, 20), ReferenceId = 83 };
CheckProtection(sensor, true);
var canRead = typeof(TideWaveSignal).GetMethod("AllowWaveSignalsRead", flags)!;
var canWrite = typeof(TideWeatherFilters).GetMethod("AllowFilterWrite", flags)!;
foreach (var pin in new[] { LogicType.Mode, LogicType.Time, LogicType.Power, LogicType.On, LogicType.Error,
    LogicType.Setting, LogicType.Output, LogicType.NextWeatherEventTime, LogicType.NextWeatherHash })
{
    object[] argsRead = { sensor, pin, false };
    canRead.Invoke(null, argsRead);
    Require((bool)argsRead[2], "Missing tidal pin " + pin);
}
object[] argsWrite = { sensor, LogicType.Setting, true };
canWrite.Invoke(null, argsWrite);
Require(!(bool)argsWrite[2], "Tidal filter advertised as writable");
void Fault(string problem)
{
    Expect(problem, 2, -1, wave);
    Require(Read(LogicType.Error) == 1 && Read(LogicType.Time) == -1 && Read(LogicType.Output) == 1 &&
        Inspect().Contains("unavailable"), "Unsafe tidal fallback for " + problem);
}
foreach (bool host in new[] { true, false })
{
    GameManager.RunSimulation = host;
    CheckKingForecast();
    TideWeatherFilters.ApplyRemote(sensor.ReferenceId, rain);
    Require(!(bool)write.Invoke(null, [sensor, LogicType.Setting, (double)rain])! &&
        Read(LogicType.Setting) == wave, "Tidal filter changed");
    foreach (bool indoors in new[] { true, false })
    foreach (string weather in new[] { "Rain", TideDawnStorm.EventId, "MillerTideSuperstorm", "MillerTideOceanFog", "MillerTideDeadCalm" })
    {
        sensor.GridController.RoomController.InRoom = indoors;
        Native(weather, 2);
        Forecast(19.75);
        Expect("Dedicated clear", 0, 0, 0);
        Require(Read(LogicType.Time) == 30.25 && Read(LogicType.Output) == 0 && Read(LogicType.Error) == 0,
            "Distant wave or unrelated storm raised local alarm");
        var tip = Inspect();
        Require(!tip.Contains("outside") && !tip.Contains("Incoming weather") && tip.Contains("31 s") &&
            tip.Contains("Base device text"), "Misleading station tooltip: " + tip);
        Forecast(20);
        Expect("Dedicated lead", 1, 30, wave);
        Require(Read(LogicType.Output) == 1 && Read(LogicType.Time) == 30, "Lead signal");
        Native(weather, -1, true);
        Forecast(50);
        Expect("Dedicated crest", 2, 0, wave);
        Forecast(66.75);
        Expect("Dedicated wake", 2, -16.75, wave);
        Require(Read(LogicType.Time) == 0 && Read(LogicType.Output) == 1, "Wake protection");
        Forecast(66.85);
        Expect("Dedicated clear after wake", 0, 0, 0);
        Require(Read(LogicType.Time) > 30 && Read(LogicType.Output) == 0, "Reopen after local tail");
    }
    sensor.Position = new TestVector(460, 20);
    Forecast(15, 1);
    Expect("Reverse local pass", 1, 25, wave);
    sensor.Position = new TestVector(0, 20);
    Forecast(0);
    sensor.Powered = false; Fault("Power cut"); sensor.Powered = true;
    sensor.OnOff = false; Fault("Switched off"); sensor.OnOff = true;
    sensor.Error = 1; Fault("Device fault"); sensor.Error = 0;
    sensor.IsStructureCompleted = false; Fault("Incomplete"); sensor.IsStructureCompleted = true;
    sensor.IsBeingDestroyed = true; Fault("Demolition"); sensor.IsBeingDestroyed = false;
    sensor.Position = new TestVector(0, 1200); Fault("Orbit"); sensor.Position = new TestVector(0, 20);
    Forecast(10);
    signal.SuspendClock(); Fault("Clock interrupted");
    signal.SetFrame(null); Fault("Clock missing");
    signal.SetFrame(new TideSchedule.Frame(double.NaN, 0, 70, 1200)); Fault("Corrupt clock");
    signal.SetFrame(new TideSchedule.Frame(100, 0, 70, 1200), new TideSchedule.Frame(94, 0, 64, 1200));
    Fault("Server still applying wake");
    Forecast(71);
    Require(Read(LogicType.Error) == 0 && Read(LogicType.Time) > 30, "Clock recovery");
}
WorldManager.CurrentWorldId = "Mars";
CheckProtection(sensor, false);
Require(Read(LogicType.Time) == 999 && Read(LogicType.Setting) == 999, "Dedicated station leaked to another map");
Console.WriteLine("PASS Tidal Weather Station host/client, sealed and outdoor rooms, overlaps, pin access, damage, timing and faults.");

int shower = Animator.StringToHash("MillerTideAsteroidShower");
int solar = Animator.StringToHash("MillerTideSolarStorm");
const int lunarSeed = TideLunarImpacts.ShowerSeed;
void PublishMoon(double elapsed, double day = 1200)
{
    WorldManager.Seed = lunarSeed;
    signal.SetFrame(new TideSchedule.Frame(elapsed, 0, 50, day));
    // The IC thread must use the seed that came with this clock sample.
    WorldManager.Seed = lunarSeed + 1;
}

foreach (bool host in new[] { true, false })
foreach (float y in new[] { 3384f, 2360f })
{
    WorldManager.CurrentWorldId = TidePlugin.WorldId;
    GameManager.RunSimulation = host;
    var moon = new TestVector(-768, y, -768);
    sensor = new WeatherStation { Position = moon, ReferenceId = 84 };
    Native("Rain", 12);
    signal.SetFrame(null);
    Expect("Lunar station before synchronization", 0, 0, 0);
    Require(Inspect().Contains("unavailable"), "Missing lunar clock reported clear");
    const double strike = 8d * 1200;
    PublishMoon(strike - 30.01);
    Expect("No lunar reading from surface rain", 0, 0, 0);
    Require(!Inspect().Contains("Incoming weather"), "Surface forecast on the Moon");
    PublishMoon(strike - 30);
    sensor.PositionReads = 0;
    Expect("Lunar shower warning", 1, 30, shower);
    Require(sensor.PositionReads == 3 && Inspect().Contains("asteroid shower in 30 s"), "Lunar sampling or tooltip");
    Require(Read(LogicType.Output) == 0 && Read(LogicType.Time) == -1 && Read(LogicType.Setting) == 0,
        "Surface wave pins leaked to the Moon");
    sensor.Powered = false; Expect("Unpowered lunar station", 0, 0, 0); sensor.Powered = true;
    sensor.OnOff = false; Expect("Lunar station off", 0, 0, 0); sensor.OnOff = true;
    sensor.Error = 1; Expect("Lunar station fault", 0, 0, 0); sensor.Error = 0;
    sensor.GridController.RoomController.InRoom = true;
    Expect("Enclosed lunar station", 0, 0, 0);
    Require(Inspect().Contains("must be outside"), "Indoor lunar warning lost");
    sensor.GridController.RoomController.InRoom = false;
    PublishMoon(strike);
    Expect("First asteroid", 2, 0, shower);
    PublishMoon(strike + 86.875);
    Expect("Last impact afterglow", 2, -86.875, shower);
    signal.SuspendClock();
    Expect("Interrupted known shower", 2, -1, shower);
    PublishMoon(strike + 87.5);
    Expect("Shower cleared", 0, 0, 0);
    double storm = TideSpaceWeather.Start(1, lunarSeed) * 1200d;
    PublishMoon(storm - 30);
    Expect("Solar warning", 1, 30, solar);
    PublishMoon(storm);
    Expect("Solar onset", 2, 0, solar);
    PublishMoon(storm + 89.75);
    Expect("Solar event", 2, -89.75, solar);
    Require(Inspect().Contains("Solar storm active"), "Missing solar tooltip");
    PublishMoon(storm + 90);
    Expect("Solar recovery", 0, 0, 0);
    PublishMoon(8d * 120 - 25, 120);
    Require(TideSpaceWeather.Age(8d * 120 - 25, 120, lunarSeed) is > 0 and < 90, "Solar overlap fixture");
    Expect("Shower warning outranks an active solar event", 1, 25, shower);
    sensor.Position = new TestVector(0, 20);
    Expect("Island remains on local wave", 2, 0, wave);
    sensor.Position = new TestVector(-768, y, 1500);
    Expect("Open space at Moon height uses native weather", 1, 12, rain);
    sensor.Position = moon;
    sensor.PrefabName = TideTidalStation.StructureName;
    Fault("Dedicated station on Moon remains unavailable");
    sensor.PrefabName = "StructureWeatherStation";
    WorldManager.CurrentWorldId = "Mars";
    Expect("No Moon readings on another map", 1, 12, rain);
}
Console.WriteLine("PASS lunar station host/client, both layouts, signed alarms, storm priority, faults and map isolation.");
