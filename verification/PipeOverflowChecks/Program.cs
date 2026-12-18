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

var pipe = Box(Mode.Network, 20, Full(20) - .001);
var cell = Box(Mode.World, 7738);
pipe.GasMixture.Nitrogen.AddAtTemperature(new(300), new(100));
Check(!Spill(pipe, cell) && Near(Litres(pipe), Full(20) - .001) && Litres(cell) == 0d,
    "Gas pressure cannot release liquid below its separate cutoff");
pipe = Box(Mode.Network, 20, Full(20));
Check(Spill(pipe, cell) && Near(Litres(pipe), Full(20) - .1) && !Spill(pipe, cell),
    "Filling to the minimum gas reserve opens once, leaving the second emitter closed");
pipe = Box(Mode.Network, 1000, Full(1000));
Check(Near(ReleaseLitres(pipe), 1d), "Large networks release at most one litre below full");
pipe = Box(Mode.Network, 40, 70);
Check(Near(ReleaseLitres(pipe), 20d) && Spill(pipe, cell) && Near(Litres(pipe), 50d) &&
    Spill(pipe, cell) && Near(Litres(pipe), Full(40) - .2d) && !Spill(pipe, cell),
    "Excess pumped liquid discharges at up to one standard liquid pipe per tick");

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
Check(Math.Abs(creak - 4863.6d) < .001 && Math.Abs(ReliefKPa - 4802.805d) < .001,
    "Gas relief starts one percentage point below the installed game's liquid pipe creak rating");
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
        Full(volume) < threshold && Near(Full(volume), volume - reserve - .01d) &&
        ReleaseLitres(start) > 0d && ReleaseLitres(Box(Mode.Network, volume, Full(volume) - .0001d)) == 0d,
        $"{volume} L line opens at {Full(volume):F2} L before the native vacuum creak at {threshold:F5} L");
}
pipe = Box(Mode.Network, 20);
cell = Box(Mode.World, 7738);
Charge(pipe, ReliefKPa + 100);
Charge(cell, 100);
Check(!VentGas(pipe, cell) && Near(Pressure(pipe), ReliefKPa + 100), "At the exact differential the valve stays closed");
Charge(pipe, 1);
Check(VentGas(pipe, cell) && Near(Pressure(pipe) - Pressure(cell), ReliefKPa) && !VentGas(pipe, cell),
    "The valve vents before the creak and closes at the set point");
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
Check(VentGas(pipe, cell) && Near(Pressure(pipe) - Pressure(cell), ReliefKPa) &&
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
var emitter = Uninitialized<FloorDrain>();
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
    !TideOverflowFeedback.Liquid && Near(Pressure(pipe) - Pressure(cell), ReliefKPa),
    "Gas-only release triggers only gas feedback");
pipe = Box(Mode.Network, 20, 20);
Charge(pipe, 15000);
network.AssignAtmosphere(pipe);
Check(!BeforeIntake(emitter) && TideOverflowFeedback.Pulses == 3 && TideOverflowFeedback.Gas &&
    TideOverflowFeedback.Liquid && Near(Pressure(pipe) - Pressure(cell), ReliefKPa),
    "A mixed overfill spills liquid and vents remaining excessive gas pressure in one tick");
pipe = Box(Mode.Network, 20, 20);
Charge(pipe, 5500);
network.AssignAtmosphere(pipe);
Check(!BeforeIntake(emitter) && TideOverflowFeedback.Pulses == 4 && !TideOverflowFeedback.Gas &&
    TideOverflowFeedback.Liquid && Pressure(pipe) < ReliefKPa,
    "A spill that fully relieves gas compression keeps all the gas in the pipe");

namespace MillersTide
{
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
