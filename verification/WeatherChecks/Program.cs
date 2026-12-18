// dotnet run --project verification/WeatherChecks
// Run the production Weather Station callbacks against simulated game and network services.
using System;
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
    Expect(id + " scheduled", 1, 72, hash);
    Forecast(0);
    Expect(id + " scheduled before wave warning", 1, 72, hash);
    Require(Read(LogicType.Time) == 50, "Time always reports the tide");
    Require(Read(LogicType.Setting) == 0, "Scheduled weather changed the default selector");
    Native(id, 4);
    Forecast(30);
    Expect(id + " starts sooner during local warning", 1, 20, wave);
    Select(hash);
    Expect(id + " incoming despite local warning", 1, 4, hash);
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
foreach (var (id, warning, duration, label) in new[]
{
    ("MillerTideSuperstorm", 90, 120, "Electrical superstorm"),
    ("MillerTideOceanFog", 45, 180, "Dense ocean fog")
})
{
    const int seed = -908;
    int hash = Animator.StringToHash(id);
    double onset = 0;
    for (int time = 0; time < TideWeatherFront.CycleSeconds; time++)
    {
        var front = TideWeatherFront.At(time, seed);
        if (front.Id == id && front.Seconds == 0d) { onset = time; break; }
    }
    Require(onset > 0d, $"No onset for {id}");
    void Sample(double elapsed, double passed = -100d)
    {
        TideWeatherFront.Current = TideWeatherFront.At(onset + elapsed, seed);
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

foreach (int weatherSeed in new[] { int.MinValue, -17, 0, 42, int.MaxValue })
{
    for (int cycle = 0; cycle < 12; cycle++)
    {
        int fogSeconds = 0, stormSeconds = 0, warningSeconds = 0;
        for (int second = 0; second < TideWeatherFront.CycleSeconds; second++)
        {
            double time = cycle * TideWeatherFront.CycleSeconds + second;
            var front = TideWeatherFront.At(time, weatherSeed);
            if (front.Electrical) stormSeconds++;
            if (front.FogActive) fogSeconds++;
            if (front.Seconds > 0d) warningSeconds++;
            if (front.Id != null)
                Require(TideWeatherFront.At(time, weatherSeed).Equals(front) && front.Start - time == front.Seconds,
                    "Rejoining changed the signed event clock");
        }
        Require(fogSeconds == 360 && stormSeconds == 120 && warningSeconds == 180, "Unexpected weather duty cycle");
    }
}
Console.WriteLine("PASS 60 seeded cycles of fog, superstorm, warning and deterministic rejoin clocks.");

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
    Require(ReadTemperature(WorldSetting.Current.Data.GlobalAtmosphereData) == expected, "Outdoor temperature");
    Require(ReadTemperature(new GlobalAtmosphereData()) == ambient, "Unrelated atmosphere was changed");
    Require(PlanetaryAtmosphereSimulation.AggregateTemperature.Value == expected, "Climate display");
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
    WorldManager.CurrentWorldId = "Mars";
    CheckTemperature(TideDawnStorm.EventId, true, 250, 250);
}
Console.WriteLine($"PASS {temperatureCases} host and client gale temperature checks.");
