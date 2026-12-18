// dotnet run --project verification/OceanScannerChecks
// Invoke the actual postfix with the game's atmosphere and network-role logic.
// No Harmony detours, Unity session or save needed.
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Networking;
using MillersTide;
using CursorManager = MillersTide.CursorManager;
using Gas = Assets.Scripts.Atmospherics.Chemistry.GasType;
using Mode = Assets.Scripts.Atmospherics.AtmosphereHelper.AtmosphereMode;

static void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
    Console.WriteLine("PASS " + name);
}

static bool Near(double a, double b) => Math.Abs(a - b) < 1e-6;
static void Cache<T>(Atmosphere a, string field, T value) =>
    typeof(Atmosphere).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(a, value);
static Mole Portion(Gas gas, double moles, double kelvin)
{
    var n = new MoleQuantity(moles);
    return new Mole(gas, n, IdealGas.Energy(new TemperatureKelvin(kelvin), Mole.SpecificHeat(gas), n));
}
static Atmosphere Pool(Gas second, double kelvin)
{
    var cell = new Atmosphere { Mode = Mode.World, Volume = new VolumeLitres(8000d) };
    cell.GasMixture.Add(Portion(Gas.Water, 10d, kelvin));
    cell.GasMixture.Add(Portion(second, 90d, kelvin));
    cell.GasMixture.Add(Portion(Gas.Nitrogen, 1d, kelvin));
    Cache(cell, "_totalVolumeLiquidsCached", cell.GasMixture.VolumeLiquids * cell.LiquidWorldVolumeScale);
    Cache(cell, "_temperatureCachedClient", new TemperatureKelvin(kelvin));
    return cell;
}

var read = typeof(TideOceanScanner).GetMethod("ReadWater", BindingFlags.NonPublic | BindingFlags.Static)
    .CreateDelegate<ReadWater>();
var device = new AtmosAnalyser();
Atmosphere Scan(Atmosphere input, AtmosAnalyser scanner = null)
{
    read(scanner ?? device, ref input);
    return input;
}

GameManager.MainThreadId = Environment.CurrentManagedThreadId;
NetworkManager.NetworkRole = NetworkRole.Server;
MoleHelper.Initialize();
foreach (double kelvin in new[] { 283.15d, 423.15d })
{
    PlanetaryAtmosphereSimulation.AggregateTemperature = new(kelvin);
    var sea = TideSeawater.Create(100d / TideSeawater.MolarVolume);
    Check(Near(sea.Water.Quantity.ToDouble() * Mole.MolarVolume(Gas.Water).ToDouble(), 10d) &&
        Near(sea.PollutedWater.Quantity.ToDouble() * Mole.MolarVolume(Gas.PollutedWater).ToDouble(), 90d) &&
        Near(sea.VolumeLiquids.ToDouble(), 100d) && Near(sea.Temperature.ToDouble(), kelvin),
        $"100 tank litres at {kelvin} K contain 10 L clean and 90 L polluted water");
    var fill = TideSeawater.Create(7840d / (TideSeawater.MolarVolume * TideSeawater.WorldScale));
    Check(Near(fill.VolumeLiquids.ToDouble() * fill.InWorldLiquidVolumeMultiplier(), 7840d) &&
        Near(fill.Temperature.ToDouble(), kelvin), $"native world scaling fills 7,840 L at {kelvin} K");
}
var source = new Atmosphere
{
    Mode = Mode.World, IsCachable = true, Volume = new VolumeLitres(8000d),
    GasMixture = new GasMixture(Portion(Gas.Nitrogen, 320d, 294d))
};
Cache(source, "_pressureGassesAndLiquidsCached", new PressurekPa(104.3d));
Check(Scan(source) == source, "dry room keeps the original air");
TideWaterMotion.Immersed = true;
PlanetaryAtmosphereSimulation.AggregateTemperature = new(423.15d);
var sample = Scan(source);
Check(sample != source && sample.Mode == Mode.Global && !sample.WillSave, "scanner gets its own unsaved sample");
double water = sample.GasMixture.Water.Quantity.ToDouble();
Check(water > 0 && Near(sample.GasMixture.GetTotalMolesGassesAndLiquids.ToDouble(), water)
    && Near(sample.TotalMoles.ToDouble(), water) && Near(sample.LiquidVolumeRatio, 1d)
    && Near(sample.TotalVolumeLiquids.ToDouble(), 8000d), "water accounts for all of the sample and cached totals");
Check(Near(sample.Temperature.ToDouble(), 423.15d) && Near(sample.PressureGassesAndLiquids.ToDouble(), 104.3d),
    "host sees current daytime temperature and the source pressure");
Check(Near(source.GasMixture.Nitrogen.Quantity.ToDouble(), 320d) && source.GasMixture.Water.Quantity.ToDouble() == 0d,
    "the underlying world atmosphere is untouched");

NetworkManager.NetworkRole = NetworkRole.Client;
PlanetaryAtmosphereSimulation.AggregateTemperature = new(283.15d);
source.Mode = Mode.Global;
source.Volume = new VolumeLitres(6400d);
Cache(source, "_pressureGassesAndLiquidsCached", new PressurekPa(92.1d));
Check(Scan(source) == sample && Near(sample.Temperature.ToDouble(), 283.15d)
    && Near(sample.PressureGassesAndLiquids.ToDouble(), 92.1d) && Near(sample.LiquidVolumeRatio, 1d)
    && Near(sample.TotalMoles.ToDouble(), water * .8d), "client reuses the sample and refreshes temperature, pressure and volume");
Check(Scan(source, new AtmosAnalyser()) != sample, "another scanner has an independent sample");
var diver = device.RootParentHuman;
var original = diver.CenterPosition;
foreach (var vent in TideVents.Sites)
{
    diver.CenterPosition = vent;
    var hot = Scan(source).Temperature.ToDouble();
    var captured = GasMixtureHelper.Create();
    TideSeawater.Add(ref captured, 100d / TideSeawater.MolarVolume, TideVentTemperature.At(vent));
    Check(Near(hot, 393.15d) && Near(captured.Temperature.ToDouble(), hot) &&
        Near(captured.VolumeLiquids.ToDouble(), 100d), "vent sample agrees with collected seawater");
}
diver.CenterPosition.x += 5f;
Check(Near(Scan(source).Temperature.ToDouble(), 283.15d), "vent heat ends at the edge of the plume");
diver.CenterPosition = original;
Check(Scan(source, new AtmosAnalyser { RootParentHuman = new() }) == source &&
    Scan(source, new AtmosAnalyser { RootParentHuman = null }) == source, "remote and unattended tablets stay unchanged");

TidePlugin.Active = false;
Check(Scan(source) == source, "other worlds keep their readings");
TidePlugin.Active = true;
CursorManager.CursorThing = new ThermalTarget();
Check(Scan(source) == source, "thermal target keeps its own atmosphere");
CursorManager.CursorThing = null;
foreach (var mode in new[] { Mode.Network, Mode.Thing })
{
    source.Mode = mode;
    Check(Scan(source) == source, $"targeted {mode} reading stays unchanged");
}
source.Mode = Mode.World;
var empty = new Atmosphere { Mode = Mode.World, Volume = new(0d) };
Check(Scan(null) == null && Scan(empty) == empty,
    "missing and zero-volume readings are left alone");
Cache(source, "_beingDestroyed", true);
Check(Scan(source) == source, "a cell being destroyed is not sampled");
Cache(source, "_beingDestroyed", false);
TideWaterMotion.Liquid = Pool(Gas.LiquidOxygen, 90d);
Check(Scan(source) == source, "a room with a non-water liquid mix keeps its actual reading");
TideWaterMotion.Liquid = Pool(Gas.Water, 300d);
Check(Scan(source) == sample && Near(sample.Temperature.ToDouble(), 300d),
    "flooded room follows its local water temperature on a client");
TideWaterMotion.Liquid = Pool(Gas.PollutedWater, 316d);
Check(Scan(source) == sample && Near(sample.Temperature.ToDouble(), 316d) &&
    sample.GasMixture.GetTotalMolesGasses.ToDouble() == 0d &&
    sample.GasMixture.PollutedWater.Quantity.ToDouble() == 0d &&
    Near(TideWaterMotion.Liquid.GasMixture.PollutedWater.Quantity.ToDouble(), 90d),
    "flooded seawater reads water at the pool temperature, without trapped room air");
TideWaterMotion.Liquid = null;
TideWaterMotion.Immersed = false;
Check(Scan(source) == source, "leaving the ocean restores the original air immediately");

delegate void ReadWater(AtmosAnalyser scanner, ref Atmosphere result);
