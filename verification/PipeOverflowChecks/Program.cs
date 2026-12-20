// Run with the installed game assemblies, without opening a player save or Unity scene.
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects.Pipes;
using MillersTide;
using static MillersTide.TidePipeOverflow;
using Mode = Assets.Scripts.Atmospherics.AtmosphereHelper.AtmosphereMode;

NetworkManager.NetworkRole = NetworkRole.Server;
MoleHelper.Initialize();

static void Check(bool ok, string test)
{
    if (!ok) throw new InvalidOperationException(test);
    Console.WriteLine("PASS " + test);
}

static bool Near(double actual, double expected) =>
    Math.Abs(actual - expected) < Math.Max(1d, Math.Abs(expected)) * 1e-10d;

static Atmosphere Box(Mode mode, double capacity, double litres = 0d, double cleanFraction = 1d)
{
    var a = new Atmosphere { Mode = mode, Volume = new(capacity), IsCachable = false };
    double moles = litres / Mole.MolarVolume(Chemistry.GasType.Water).ToDouble();
    a.GasMixture.Water.AddAtTemperature(new(300), new(moles * cleanFraction));
    a.GasMixture.PollutedWater.AddAtTemperature(new(312), new(moles * (1d - cleanFraction)));
    return a;
}

static double Litres(Atmosphere a) => a.GasMixture.VolumeLiquids.ToDouble();
static double WorldLitres(Atmosphere a) => Litres(a) * a.GasMixture.InWorldLiquidVolumeMultiplier();
static bool Spill(Atmosphere pipe, Atmosphere cell) => Transfer(pipe, cell, ReleaseLitres(pipe));
static double Full(double volume) => LiquidLimit(volume);
static void Charge(Atmosphere a, double kPa, double temperature = 300)
{
    var t = new TemperatureKelvin(temperature);
    var quantity = IdealGas.Quantity(new PressurekPa(kPa), a.GetGasVolume(), t);
    a.GasMixture.Nitrogen.AddAtTemperature(t, quantity * .75);
    a.GasMixture.Oxygen.AddAtTemperature(t, quantity * .25);
}
static double Pressure(Atmosphere a) => a.PressureGasses.ToDouble();

var landing = Box(Mode.World, 8000, 7, .4d);
landing.GasMixture.Steam.AddAtTemperature(new(350), new(11));
landing.GasMixture.LiquidOxygen.AddAtTemperature(new(85), new(8));
var original = landing.GasMixture;
TideSoil.ClearWater(ref landing.GasMixture);
Check(landing.GasMixture.Water.Quantity.ToDouble() == 0 && landing.GasMixture.Water.Energy.ToDouble() == 0 &&
    landing.GasMixture.PollutedWater.Quantity.ToDouble() == 0 && landing.GasMixture.PollutedWater.Energy.ToDouble() == 0 &&
    landing.GasMixture.Steam.Equals(original.Steam) && landing.GasMixture.LiquidOxygen.Equals(original.LiquidOxygen),
    "Native absorption clears the two water species without changing steam or liquid oxygen");
landing.GasMixture.Water.AddAtTemperature(new(300), new(10));
landing.GasMixture.PollutedWater.AddAtTemperature(new(310), new(10));
Check(Near(landing.GasMixture.Water.Quantity.ToDouble(), 10) &&
    Near(landing.GasMixture.PollutedWater.Quantity.ToDouble(), 10),
    "Cleared native water slots can receive new liquid");

var pipe = Box(Mode.Network, 20, Full(20) - .001);
var cell = Box(Mode.World, 7738);
pipe.GasMixture.Nitrogen.AddAtTemperature(new(300), new(100));
Check(!Spill(pipe, cell) && Near(Litres(pipe), Full(20) - .001) && Litres(cell) == 0d,
    "Gas pressure cannot release liquid below its separate cutoff");
pipe = Box(Mode.Network, 20, Full(20));
Charge(cell, 131);
Check(Near(Full(20), 19) && Spill(pipe, cell) && Near(Litres(pipe), 18.9) && !Spill(pipe, cell),
    "At 19 L in a 20 L pipe, one valve spills to 18.9 L even at 131 kPa outside");
pipe = Box(Mode.Network, 1000, Full(1000));
Check(Near(ReleaseLitres(pipe), 1d), "Large networks release at most one litre below full");
pipe = Box(Mode.Network, 40, 70);
Check(Near(ReleaseLitres(pipe), 32.2d) && Spill(pipe, cell) && Near(Litres(pipe), 37.8d) && !Spill(pipe, cell),
    "A large overfill sheds the entire excess in one pass");

pipe = Box(Mode.Network, 60, 60, .10);
cell = Box(Mode.World, 7738);
pipe.GasMixture.LiquidNitrogen.AddAtTemperature(new(88), new(5));
pipe.GasMixture.Steam.AddAtTemperature(new(340), new(15));
cell.GasMixture.Oxygen.AddAtTemperature(new(290), new(60));
var initial = pipe.GasMixture;
double fraction = ReleaseLitres(pipe) / Litres(pipe);
double totalEnergy = initial.TotalEnergy.ToDouble() + cell.GasMixture.TotalEnergy.ToDouble();
Check(Spill(pipe, cell) &&
    Near(cell.GasMixture.Water.Quantity.ToDouble(), fraction * initial.Water.Quantity.ToDouble()) &&
    Near(cell.GasMixture.PollutedWater.Quantity.ToDouble(), fraction * initial.PollutedWater.Quantity.ToDouble()) &&
    Near(cell.GasMixture.LiquidNitrogen.Quantity.ToDouble(), fraction * 5d) &&
    Near(cell.GasMixture.Water.Energy.ToDouble(), fraction * initial.Water.Energy.ToDouble()) &&
    Near(cell.GasMixture.PollutedWater.Energy.ToDouble(), fraction * initial.PollutedWater.Energy.ToDouble()) &&
    Near(pipe.GasMixture.TotalEnergy.ToDouble() + cell.GasMixture.TotalEnergy.ToDouble(), totalEnergy),
    "Different liquids keep their species, proportions and individual heat");
Check(Near(pipe.GasMixture.Steam.Quantity.ToDouble(), 15) && Near(cell.GasMixture.Oxygen.Quantity.ToDouble(), 60) &&
    pipe.GasMixture.Oxygen.Quantity.ToDouble() == 0 && cell.GasMixture.Steam.Quantity.ToDouble() == 0,
    "Liquid spill alone cannot exchange gas");

double headspace = Atmosphere.GetMinimumGasVolume(Mode.World).ToDouble();
foreach (bool mixed in new[] { false, true })
{
    pipe = Box(Mode.Network, 20, 20, .1);
    cell = Box(Mode.World, 100);
    if (mixed) cell.GasMixture.LiquidNitrogen.AddAtTemperature(new(88), new(2));
    double space = WorldLitres(cell) + 2d;
    cell.Volume = new(headspace + space);
    var before = Litres(pipe) + Litres(cell);
    Check(Spill(pipe, cell) && WorldLitres(cell) <= space &&
        Near(WorldLitres(cell), space - TideRoomWater.HeadspaceRoundingMargin) &&
        Near(Litres(pipe) + Litres(cell), before) && !Spill(pipe, cell),
        "One-way partial transfer fits the final mixture with a gas reserve in " +
        (mixed ? "a different liquid" : "a dry cell"));
}

pipe = Box(Mode.Network, 20, 20);
cell = Box(Mode.World, 7738, 1);
cell.Volume = new(headspace + WorldLitres(cell));
Check(!Spill(pipe, cell) && Near(Litres(pipe), 20d) && Near(Litres(cell), 1d),
    "A full world cell cannot absorb liquid or feed the network");
cell.Volume = new(7738);
cell.GasMixture.SetReadOnly(true);
Check(!Spill(pipe, cell) && Near(Litres(pipe), 20d), "A read-only destination cannot consume liquid");
cell.GasMixture.SetReadOnly(false);
pipe.GasMixture.SetReadOnly(true);
Check(!Spill(pipe, cell) && Near(Litres(cell), 1d), "A read-only source cannot duplicate liquid");
pipe.GasMixture.SetReadOnly(false);
cell.Mode = Mode.Thing;
Check(!Spill(pipe, cell), "A tank cannot substitute for an open world cell");
cell.Mode = Mode.World;
cell.BeingDestroyed = true;
Check(!Spill(pipe, cell), "Retiring world cells stay untouched");
cell.BeingDestroyed = false;
pipe.BeingDestroyed = true;
Check(!Spill(pipe, cell), "Retiring networks stay untouched");
pipe.BeingDestroyed = false;
pipe.Volume = new(0);
Check(!Spill(pipe, cell) && Near(Litres(pipe), 20d) && Near(Litres(cell), 1d),
    "Zero-capacity rebuilds leave both ends intact");

pipe = Box(Mode.Network, 20, Full(20) - .1d, .1);
cell = Box(Mode.World, 7738);
var feed = Box(Mode.Network, 20, .1, .1);
totalEnergy = pipe.GasMixture.TotalEnergy.ToDouble() + 1000d * feed.GasMixture.TotalEnergy.ToDouble();
for (int tick = 0; tick < 1000; tick++)
{
    pipe.GasMixture.Add(feed.GasMixture);
    double stale = ReleaseLitres(pipe);
    if (!Transfer(pipe, cell, stale) || Transfer(pipe, cell, stale))
        throw new InvalidOperationException($"Unexpected release count on tick {tick}");
}
Check(Near(Litres(pipe), Full(20) - .1d) && Near(Litres(cell), 100d) &&
    Near(cell.GasMixture.Water.Quantity.ToDouble(), feed.GasMixture.Water.Quantity.ToDouble() * 1000d) &&
    Near(cell.GasMixture.PollutedWater.Quantity.ToDouble(), feed.GasMixture.PollutedWater.Quantity.ToDouble() * 1000d) &&
    Near(pipe.GasMixture.TotalEnergy.ToDouble() + cell.GasMixture.TotalEnergy.ToDouble(), totalEnergy),
    "1,000 refills with two competing emitters conserve clean and polluted water, heat and the retained volume");

double creak = Chemistry.Limits.MAXPressureLiquidPipe.ToDouble() * Thing.StressedRatio;
Check(ReliefKPa == 1000d && ReliefKPa < creak,
    "Gas relief uses 1 MPa of absolute gas pressure");
foreach (double volume in new[] { 20d, 40d, 200d, 1000d })
{
    // The native liquid pressure only counts once the reserve has been used.
    // A very short line also has to reach the nonlinear pressure threshold.
    double reserve = Atmosphere.GetMinimumGasVolume(Mode.Network).ToDouble();
    double threshold = Math.Max(volume - reserve, volume * creak / (creak + 10d));
    var quiet = Box(Mode.Network, volume, threshold - .0001d);
    var noisy = Box(Mode.Network, volume, threshold + .0001d);
    var start = Box(Mode.Network, volume, Full(volume));
    Check(quiet.PressureGassesAndLiquids.ToDouble() < creak && noisy.PressureGassesAndLiquids.ToDouble() > creak &&
        Full(volume) < threshold && Near(Full(volume), volume * .95d) &&
        ReleaseLitres(start) > 0d && ReleaseLitres(Box(Mode.Network, volume, Full(volume) - .0001d)) == 0d,
        $"{volume} L line opens at {Full(volume):F2} L before the native vacuum creak at {threshold:F5} L");
}
pipe = Box(Mode.Network, 20);
cell = Box(Mode.World, 7738);
Charge(pipe, ReliefKPa);
Charge(cell, 100);
Check(!VentGas(pipe, cell) && Near(Pressure(pipe), ReliefKPa), "At exactly 1 MPa the valve stays closed");
Charge(pipe, 1);
Check(VentGas(pipe, cell) && Near(Pressure(pipe), ReliefKPa) && Pressure(cell) > 100d && !VentGas(pipe, cell),
    "A 1001 kPa line vents to 1000 kPa absolute in a 100 kPa room without chattering");
foreach (double outside in new[] { 0d, 98d, 450d, 975d })
{
    pipe = Box(Mode.Network, 20, 18.8d);
    cell = Box(Mode.World, 7738);
    if (outside > 0d) Charge(cell, outside);
    Charge(pipe, 3450d);
    Check(VentGas(pipe, cell) && Near(Pressure(pipe), 1000d) && Near(Litres(pipe), 18.8d) &&
        Pressure(cell) > outside && !VentGas(pipe, cell),
        $"A 94% full liquid pipe vents only gas to 1 MPa against {outside} kPa");
}
Charge(pipe, .0001d);
Check(VentGas(pipe, cell) && Near(Pressure(pipe), 1000d) && !VentGas(pipe, cell),
    "A tiny pressure increase in a nearly full line vents without a second pulse");
pipe = Box(Mode.Network, 400);
cell = Box(Mode.World, 100);
Charge(pipe, 1700d);
Charge(cell, 1200d);
Check(VentGas(pipe, cell) && Near(Pressure(pipe), 1600d) && Near(Pressure(cell), 1600d) &&
    !VentGas(pipe, cell), "A pressurized room stops a passive release at equilibrium above 1 MPa");
pipe = Box(Mode.Network, 20, 18.9d, .35d);
cell = Box(Mode.World, 7738);
Charge(cell, 101d);
Charge(pipe, 1000d);
bool stable = true;
for (int i = 0; i < 1000; i++)
{
    Charge(pipe, 25d, 280d + i % 80);
    double energy = pipe.GasMixture.TotalEnergy.ToDouble() + cell.GasMixture.TotalEnergy.ToDouble();
    double gas = pipe.GasMixture.GetTotalMolesGasses.ToDouble() + cell.GasMixture.GetTotalMolesGasses.ToDouble();
    stable &= VentGas(pipe, cell) && Near(Pressure(pipe), 1000d) && !VentGas(pipe, cell) &&
        Near(energy, pipe.GasMixture.TotalEnergy.ToDouble() + cell.GasMixture.TotalEnergy.ToDouble()) &&
        Near(gas, pipe.GasMixture.GetTotalMolesGasses.ToDouble() + cell.GasMixture.GetTotalMolesGasses.ToDouble());
}
Check(stable && Near(Litres(pipe), 18.9d) && Litres(cell) == 0d,
    "1,000 gas surges return to 1 MPa without gas, heat or liquid loss, even with a second outlet");
pipe = Box(Mode.Network, 20, Full(20));
cell = Box(Mode.World, 7738);
Charge(cell, 7000);
Charge(pipe, 6000);
Check(!Spill(pipe, cell) && !VentGas(pipe, cell) && Near(Pressure(cell), 7000) && Near(Pressure(pipe), 6000),
    "Higher pressure at the outlet cannot force gas or liquid through either way");
pipe = Box(Mode.Network, 200, 100);
cell = Box(Mode.World, 30);
Charge(pipe, 16000);
cell.GasMixture.Steam.AddAtTemperature(new(420), new(2));
double beforeGas = pipe.GasMixture.GetTotalMolesGasses.ToDouble();
totalEnergy = pipe.GasMixture.TotalEnergy.ToDouble() + cell.GasMixture.TotalEnergy.ToDouble();
Check(VentGas(pipe, cell) && Near(Pressure(pipe), Pressure(cell)) && Pressure(pipe) > ReliefKPa &&
    !VentGas(pipe, cell) &&
    Near(3d * cell.GasMixture.Oxygen.Quantity.ToDouble(), cell.GasMixture.Nitrogen.Quantity.ToDouble()) &&
    Near(3d * pipe.GasMixture.Oxygen.Quantity.ToDouble(), pipe.GasMixture.Nitrogen.Quantity.ToDouble()) &&
    Near(cell.GasMixture.Steam.Quantity.ToDouble(), 2d) && Near(Litres(pipe), 100d) && Litres(cell) == 0d &&
    Near(cell.GasMixture.GetTotalMolesGasses.ToDouble() + pipe.GasMixture.GetTotalMolesGasses.ToDouble(), 2d + beforeGas) &&
    Near(cell.GasMixture.TotalEnergy.ToDouble() + pipe.GasMixture.TotalEnergy.ToDouble(), totalEnergy),
    "Gas discharge into a hot, confined cell preserves the gas mix and heat without moving liquid or drawing steam back");
pipe = Box(Mode.Network, 20);
cell = Box(Mode.World, 7738);
Charge(pipe, 6000);
cell.GasMixture.SetReadOnly(true);
Check(!VentGas(pipe, cell) && Near(Pressure(pipe), 6000), "A read-only cell cannot delete vented gas");
cell.GasMixture.SetReadOnly(false);
pipe.GasMixture.SetReadOnly(true);
Check(!VentGas(pipe, cell) && Pressure(cell) == 0d, "A read-only pipe cannot duplicate gas");

// Supply only the fields touched by the real tick. The player, graphics and
// scene constructors are intentionally absent in this standalone process.
static T Uninitialized<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
var emitter = Uninitialized<TestDrain>();
emitter.PrefabName = "StructureFloorDrain";
Check(BeforeIntake(emitter), "Stock floor drains still execute their intake");
emitter.PrefabName = "StructureMillerTidePipeOverflow";
emitter.BuildStates = [default];
var network = Uninitialized<PipeNetwork>();
emitter.StructureNetwork = network;
network.NetworkContentType = Pipe.ContentType.Liquid;
pipe = Box(Mode.Network, 20, 20);
network.AssignAtmosphere(pipe);
cell = Box(Mode.World, 7738);
GridController.World = Uninitialized<GridController>();
GridController.World.GridCells = new();
AtmosphericsController.World = Uninitialized<AtmosphericsController>();
cell.ParentGridController = GridController.World;
const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static;
var cells = (ConcurrentDictionary<WorldGrid, Atmosphere>)typeof(AtmosphericsManager)
    .GetField("AllWorldAtmospheresLookUp", Hidden).GetValue(null);
cells[emitter.WorldGrid] = cell;
var state = typeof(GameManager).GetField("_gameState", Hidden);
state.SetValue(null, GameState.Running);
typeof(WorldSetting).GetProperty(nameof(WorldSetting.Current)).SetValue(null, new WorldSetting { Id = "Vulcan" });
Check(!BeforeIntake(emitter) && Litres(cell) == 0, "The emitter stays inert on another world");
WorldSetting.Current.Id = TidePlugin.WorldId;
NetworkManager.NetworkRole = NetworkRole.Client;
Check(!BeforeIntake(emitter) && Litres(cell) == 0, "A multiplayer client cannot transfer liquid");
NetworkManager.NetworkRole = NetworkRole.Server;
state.SetValue(null, GameState.Paused);
Check(!BeforeIntake(emitter) && Litres(cell) == 0, "The emitter waits while paused");
state.SetValue(null, GameState.Running);
pipe.IsAwaitingEvent = true;
Check(!BeforeIntake(emitter) && Litres(cell) == 0, "Network edits suspend discharge");
pipe.IsAwaitingEvent = false;
network.NetworkContentType = Pipe.ContentType.Gas;
Check(!BeforeIntake(emitter) && Litres(cell) == 0, "Only liquid pipe networks can discharge");
network.NetworkContentType = Pipe.ContentType.Liquid;
cell.IsAwaitingEvent = true;
Check(!BeforeIntake(emitter) && Litres(cell) == 0, "A pending world-cell edit prevents discharge");
cell.IsAwaitingEvent = false;
emitter.IsCursor = true;
Check(!BeforeIntake(emitter) && Litres(cell) == 0, "An unplaced preview cannot drain the network");
emitter.IsCursor = false;
GameManager.MainThreadId = Environment.CurrentManagedThreadId;
Check(!BeforeIntake(emitter) && Litres(cell) == 0, "The rendering thread cannot write to the atmosphere");
GameManager.MainThreadId = 0;
Check(!BeforeIntake(emitter) && Near(Litres(cell), 20d - Full(20) + .1d) && !BeforeIntake(emitter) &&
    Near(Litres(pipe), Full(20) - .1d) && TideOverflowFeedback.Pulses == 1 &&
    TideOverflowFeedback.Liquid && !TideOverflowFeedback.Gas,
    "Only a successful server spill triggers feedback, and the emitter never takes water back");
pipe = Box(Mode.Network, 20);
Charge(pipe, 5500);
network.AssignAtmosphere(pipe);
Check(!BeforeIntake(emitter) && TideOverflowFeedback.Pulses == 2 && TideOverflowFeedback.Gas &&
    !TideOverflowFeedback.Liquid && Near(Pressure(pipe), ReliefKPa),
    "Gas-only release triggers only gas feedback");
pipe = Box(Mode.Network, 20, 19);
Charge(pipe, 6000);
network.AssignAtmosphere(pipe);
Check(!BeforeIntake(emitter) && TideOverflowFeedback.Pulses == 3 && TideOverflowFeedback.Gas &&
    TideOverflowFeedback.Liquid && Near(Pressure(pipe), ReliefKPa),
    "A mixed overfill spills liquid and vents remaining excessive gas pressure in one tick");
pipe = Box(Mode.Network, 20, 20);
Charge(pipe, 5500);
network.AssignAtmosphere(pipe);
Check(!BeforeIntake(emitter) && TideOverflowFeedback.Pulses == 4 && !TideOverflowFeedback.Gas &&
    TideOverflowFeedback.Liquid && Pressure(pipe) < ReliefKPa,
    "A spill that fully relieves gas compression keeps all the gas in the pipe");

// The native device order may put the pump after the outlet. Replay a
// high-flow tick with the real game registry, pressure and mixture math.
pipe = Box(Mode.Network, 1000, 940, .6);
network.AssignAtmosphere(pipe);
cell = Box(Mode.World, 7738);
cell.ParentGridController = GridController.World;
cells[emitter.WorldGrid] = cell;
Charge(cell, 101);
emitter.Pool = new(AtmosphericsManager.AtmosphericThings);
Check(AtmosphericsManager.AtmosphericThings.Add(emitter), "Outlet joins the native atmospheric pool");
Check(!BeforeIntake(emitter) && Near(Litres(cell), 0), "No spill at 94 percent before the pump runs");
pipe.GasMixture.Add(Box(Mode.Network, 100, 60, .5).GasMixture);
Check(pipe.PressureGassesAndLiquids.ToDouble() > Chemistry.Limits.MAXPressureLiquidPipe.ToDouble(),
    "Late pump delivery exceeds the native pressure limit before the final check");
NetworkManager.NetworkRole = NetworkRole.Client;
BeforeNetworks();
Check(Near(Litres(pipe), 1000), "Client network processing never vents");
NetworkManager.NetworkRole = NetworkRole.Server;
BeforeNetworks();
BeforeNetworks();
Check(Near(Litres(pipe), 949) && Near(Litres(cell), 51) && TideOverflowFeedback.Pulses == 5 &&
    pipe.PressureGassesAndLiquids.ToDouble() < creak, "Late 60 L pump fill relieved before pressure damage, with no second discharge");
pipe.GasMixture.Add(Box(Mode.Network, 100, 51).GasMixture);
cell.Volume = new(headspace + WorldLitres(cell));
BeforeNetworks();
Check(Near(Litres(pipe), 1000) && Near(Litres(cell), 51), "A flooded outlet never deletes excess liquid to prevent damage");
cell.Volume = new(7738);
var blockedLine = pipe;
pipe = Box(Mode.Network, 200, 120);
network.AssignAtmosphere(pipe);
Charge(pipe, 1180d);
BeforeNetworks();
Check(Near(Pressure(pipe), 1000d) && Near(Litres(pipe), 120d),
    "A late gas charge is vented before pressure damage, even below 95% liquid fill");
AtmosphericsManager.AtmosphericThings.Remove(emitter);
Charge(pipe, 180d);
BeforeNetworks();
Check(Near(Pressure(pipe), 1180d) && Near(Litres(pipe), 120d), "Removing the outlet restores ordinary pipe behavior");
network.AssignAtmosphere(blockedLine);
BeforeNetworks();
Check(Near(Litres(blockedLine), 1000), "A removed outlet also leaves a liquid overfill alone");

namespace MillersTide
{
    // No scene constructors are run, so skip Unity's unrelated structure,
    // lighting and occlusion pool references when registering this fixture.
    internal sealed class TestDrain : FloorDrain
    {
        internal Assets.Scripts.Util.DensePoolReference<Assets.Scripts.Objects.Thing> Pool;
        public override bool OnAddToPool(object pool, int slot) => Pool.AddToPool(pool, slot);
        public override void OnRemoveFromPool(object pool) => Pool.OnRemovedFrom(pool);
    }

    // The native Thing type initializes shaders in its static constructor.
    // Read its actual stress constant without starting the Unity renderer.
    internal static class Thing
    {
        internal static readonly float StressedRatio = ReadStressRatio();
        private static float ReadStressRatio()
        {
            using var game = Mono.Cecil.AssemblyDefinition.ReadAssembly(typeof(FloorDrain).Assembly.Location);
            var type = game.MainModule.GetType(typeof(Assets.Scripts.Objects.Thing).FullName);
            var init = type.Methods.Single(method => method.Name == ".cctor");
            var store = init.Body.Instructions.Single(op => op.OpCode == Mono.Cecil.Cil.OpCodes.Stsfld &&
                op.Operand is Mono.Cecil.FieldReference field && field.Name == nameof(StressedRatio));
            return (float)store.Previous.Operand;
        }
    }

    internal static class TidePlugin
    {
        internal const string WorldId = "MillerTide";
        internal const string ModId = "local.millerstide";
    }

    internal static class TideOverflowBuildable
    {
        internal static bool IsEmitter(FloorDrain drain) => drain.PrefabName == "StructureMillerTidePipeOverflow";
    }

    internal static class TideOverflowFeedback
    {
        internal static int Pulses;
        internal static bool Liquid, Gas;
        internal static void Report(FloorDrain drain, bool liquid, bool gas)
        {
            Pulses++;
            Liquid = liquid;
            Gas = gas;
        }
    }
}
