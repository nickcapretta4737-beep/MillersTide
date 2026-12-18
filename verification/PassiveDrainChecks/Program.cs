// dotnet run --project verification/PassiveDrainChecks -c Release
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Pipes;
using MillersTide;
using static MillersTide.TidePassiveDrain;
using Mode = Assets.Scripts.Atmospherics.AtmosphereHelper.AtmosphereMode;

NetworkManager.NetworkRole = NetworkRole.Server;
MoleHelper.Initialize();
var gameState = typeof(GameManager).GetField("_gameState", BindingFlags.NonPublic | BindingFlags.Static);
gameState.SetValue(null, GameState.Running);
typeof(WorldSetting).GetProperty(nameof(WorldSetting.Current)).SetValue(null, new WorldSetting { Id = TidePlugin.WorldId });

static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
    Console.WriteLine("PASS " + message);
}

static bool Near(double a, double b, double tolerance = 1e-8) =>
    Math.Abs(a - b) < Math.Max(1d, Math.Abs(b)) * tolerance;

static Atmosphere Make(Mode mode, double pressure, double litres = 0d, double temp = 300d, double capacity = 20d)
{
    var result = new Atmosphere { Mode = mode, Volume = new(capacity), IsCachable = false };
    var kelvin = new TemperatureKelvin(temp);
    var water = new MoleQuantity(litres / TideSeawater.MolarVolume);
    result.GasMixture.Water.AddAtTemperature(kelvin, water * .7d);
    result.GasMixture.PollutedWater.AddAtTemperature(kelvin, water * .3d);
    var moles = IdealGas.Quantity(new PressurekPa(pressure), result.GetGasVolume(), kelvin);
    result.GasMixture.Nitrogen.AddAtTemperature(kelvin, moles);
    return result;
}

static double Litres(Atmosphere a) => a.GasMixture.VolumeLiquids.ToDouble();
static double Pressure(Atmosphere a) => a.PressureGassesAndLiquids.ToDouble();
static double Energy(Atmosphere a) => a.GasMixture.TotalEnergy.ToDouble();
static void Intake(Atmosphere source, Atmosphere pipe) => CollectLiquid(source, pipe, new VolumeLitres(1e6), .99f);
static double Ocean(Atmosphere source, Atmosphere pipe, double temp = 300) =>
    CollectOcean(source, pipe, 200, new TemperatureKelvin(temp));

var room = Make(Mode.World, 100, 0, 300, 7738);
var pipe = Make(Mode.Network, 100);
var originalGas = pipe.GasMixture.GetTotalMolesGasses.ToDouble();
double collected = Ocean(room, pipe);
Check(Near(collected, 20d / 6, 1e-6) && Near(Litres(pipe), collected) && Near(Pressure(pipe), 120, 1e-6)
    && Near(pipe.GasMixture.GetTotalMolesGasses.ToDouble(), originalGas),
    "Ocean intake partially fills trapped air to the head limit without losing gas");
Check(Near(pipe.GasMixture.Water.Quantity.ToDouble(), .1d * collected / TideSeawater.MolarVolume),
    "Generated water keeps the ocean blend");
for (int i = 0; i < 100; ++i) Ocean(room, pipe);
Check(Near(Litres(pipe), collected, 1e-6) && Pressure(pipe) <= 120.00001,
    "Repeated intake attempts at the pressure limit do not keep compressing trapped air");
pipe = Make(Mode.Network, 0);
Check(Near(Ocean(room, pipe), 19.8) && Ocean(room, pipe) == 0 && Litres(pipe) <= 19.80001,
    "Repeated passive intakes leave one percent free on an evacuated line");
pipe = Make(Mode.Network, 140);
Check(Ocean(room, pipe) == 0 && Litres(pipe) == 0 && AllowGasMix(room, pipe),
    "Backpressure stops the feed while ordinary room equalization can release gas");

var pool = Make(Mode.World, 100, 30, 395, 7738);
pipe = Make(Mode.Network, 100);
double energyBefore = Energy(pool) + Energy(pipe);
double measured = CollectLiquid(pool, pipe, new VolumeLitres(1e6), .99f);
Check(Near(measured, Litres(pipe) * pool.LiquidWorldVolumeScale),
    "Only the actual pressure-limited collection counts toward inlet flow in world litres");
Check(Litres(pipe) > 0 && Litres(pipe) < collected && Near(Pressure(pipe), 120, 1e-6) &&
    Near(Litres(pool) + Litres(pipe), 30) && Near(Energy(pool) + Energy(pipe), energyBefore) &&
    Near(pipe.GasMixture.PollutedWater.Quantity.ToDouble(), .3d * Litres(pipe) / TideSeawater.MolarVolume),
    "A hot real pool is throttled using mixed temperature and conserves both species and energy");
var hotPipe = Make(Mode.Network, 100);
double hotCollected = Ocean(room, hotPipe, 395);
Check(hotCollected > 0 && hotCollected < collected && Near(Pressure(hotPipe), 120, 1e-6),
    "Hot spring supply also reserves thermal headroom");
pipe = Make(Mode.Network, 4800);
double poolBefore = Litres(pool);
measured = CollectLiquid(pool, pipe, new VolumeLitres(1e6), .99f);
Check(measured == 0 && Litres(pipe) == 0 && Near(Litres(pool), poolBefore) && Near(Pressure(pipe), 4800),
    "An already pressured pipe takes nothing and retains existing pressure");

var dense = Make(Mode.World, 7500, 10, 300, 7738);
pipe = Make(Mode.Network, 100);
Check(!AllowGasMix(dense, pipe), "Dense room gas cannot drive a liquid line into pressure stress");
Intake(dense, pipe);
Check(Pressure(pipe) <= Chemistry.Limits.MAXPressureLiquidPipe.ToDouble() * .500001,
    "Extreme ambient pressure cannot override the absolute cap");
var cold = Make(Mode.World, 100, 0, 220, 7738);
var hot = Make(Mode.Network, 10, 10, 550);
Check(!AllowGasMix(cold, hot), "Incoming cold gas warming against hot liquid cannot overpressurize the line");
pipe = Make(Mode.Network, 0);
pool = Make(Mode.World, 100, 12, 300, 7738);
measured = CollectLiquid(pool, pipe, new VolumeLitres(2 * pool.LiquidWorldVolumeScale), .99f);
Check(Near(Litres(pipe), 2) && Near(Litres(pool), 10) && Near(measured, 2 * pool.LiquidWorldVolumeScale),
    "Native world-litre transfer budget is preserved");

NetworkManager.NetworkRole = NetworkRole.Client;
Intake(pool, pipe);
Check(Near(Litres(pipe), 2) && Ocean(room, pipe) == 0 && !AllowGasMix(room, pipe), "No client transfer");
NetworkManager.NetworkRole = NetworkRole.Server;
pipe.IsAwaitingEvent = true;
Intake(pool, pipe);
Check(Near(Litres(pipe), 2) && Ocean(room, pipe) == 0, "Pending network edits block transfers");
pipe.IsAwaitingEvent = false;
gameState.SetValue(null, GameState.Paused);
Intake(pool, pipe);
Check(Near(Litres(pipe), 2) && Ocean(room, pipe) == 0, "No transfers while paused");
gameState.SetValue(null, GameState.Running);
WorldSetting.Current.Id = "Mars";
var vanilla = Make(Mode.Network, 4800);
var vanillaPool = Make(Mode.World, 100, 8, 300, 7738);
pipe = Make(Mode.Network, 4800);
pool = Make(Mode.World, 100, 8, 300, 7738);
Intake(pool, pipe);
AtmosphereHelper.DrainLiquids(vanillaPool, vanilla, new VolumeLitres(1e6), .99f);
Check(Near(Litres(pipe), Litres(vanilla)) && Litres(pipe) > 0d && Near(Pressure(pipe), Pressure(vanilla))
    && AllowGasMix(dense, pipe) && Ocean(room, pipe) == 0, "Other worlds use native transfers and gas equalization");

using var game = Mono.Cecil.AssemblyDefinition.ReadAssembly(typeof(FloorDrain).Assembly.Location);
static int Calls(Mono.Cecil.AssemblyDefinition game, Type type, string method, string callee) =>
    game.MainModule.GetType(type.FullName).Methods.Single(m => m.Name == method).Body.Instructions.Count(i =>
        i.Operand is Mono.Cecil.MethodReference call && call.DeclaringType.FullName == typeof(AtmosphereHelper).FullName
        && call.Name == callee);
Check(Calls(game, typeof(FloorDrain), "DrainFromNextShell", "DrainLiquids") == 1 &&
    Calls(game, typeof(FloorDrain), "OnAtmosphericTick", "Mix") == 1 &&
    Calls(game, typeof(LiquidVacuum), "OnAtmosphericTick", "DrainLiquids") == 2,
    "The installed inlet, gas and vacuum call sites remain distinct");

namespace MillersTide
{
    internal static class TidePlugin { internal const string WorldId = "MillerTide"; }
}
