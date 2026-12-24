using Assets.Scripts.Atmospherics;
using MillersTide;
using static Assets.Scripts.Atmospherics.AtmosphereHelper.MatterState;
using static MillersTide.TidePuddleEvaporation;

// Use Stationeers' chemistry assembly for both the baseline and the modded phase calculation.
MoleHelper.Initialize();
IceChecks.Run(Check);
const double Capacity = 7738;
const double Puddle = 3.29;

static GasMixture Create(double dirty = Puddle, double clean = 0, double steam = 6, double kelvin = 307.55)
{
    var mix = GasMixtureHelper.Create();
    var temp = new TemperatureKelvin(kelvin);
    mix.Nitrogen.AddAtTemperature(temp, new MoleQuantity(269));
    mix.Steam.AddAtTemperature(temp, new MoleQuantity(steam));
    mix.PollutedWater.AddAtTemperature(temp, new MoleQuantity(dirty));
    mix.Water.AddAtTemperature(temp, new MoleQuantity(clean));
    return mix;
}

static double Litres(GasMixture mix) => mix.VolumeLiquids.ToDouble() * mix.InWorldLiquidVolumeMultiplier();
static double TotalWater(GasMixture mix) =>
    mix.PollutedWater.Quantity.ToDouble() + mix.Water.Quantity.ToDouble() + mix.Steam.Quantity.ToDouble();

static GasMixture Run(GasMixture mix, int steps, bool modified = true)
{
    for (int i = 0; i < steps; i++)
    {
        double litres = Litres(mix);
        var volume = new VolumeLitres(Capacity - litres);
        var pressure = IdealGas.Pressure(mix.GetTotalMolesGasses, mix.Temperature, volume);
        var products = modified && IsShallow(litres, Capacity)
            ? ChangeWater(ref mix, pressure, volume)
            : mix.StateChange(All, pressure, volume);
        mix.Add(products, All);
        mix.EqualiseInternalEnergy();
    }
    return mix;
}

static void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
    Console.WriteLine("PASS " + message);
}

Check(IsShallow(0, Capacity) && IsShallow(25, Capacity) && !IsShallow(25.01, Capacity) &&
    IsShallow(2, 400) && !IsShallow(2.01, 400) && !IsShallow(0, 0) && !IsShallow(double.NaN, Capacity),
    "World litre and displacement limits include dry neighbours");

Check(ShallowFromGasSpace(Capacity, Capacity, 1) == true &&
    ShallowFromGasSpace(Capacity, Capacity - 2.89, 1) == true &&
    ShallowFromGasSpace(Capacity, 500, 1) == false &&
    ShallowFromGasSpace(Capacity, Capacity - 25, 1) == null &&
    ShallowFromGasSpace(400, 398, 1) == null && ShallowFromGasSpace(400, 1, 1) == null &&
    ShallowFromGasSpace(Capacity, double.NaN, 1) == null &&
    ShallowFromGasSpace(double.PositiveInfinity, Capacity, 1) == null,
    "Reuse free volume in dry, shallow and deep cells, with exact reads at cutoffs and the gas clamp");
var rng = new Random(330);
int inferred = 0;
for (int i = 0; i < 100000; i++)
{
    double volume = 1 + rng.NextDouble() * 8000;
    double limit = Math.Min(25, volume * .005);
    double liquid = i % 3 == 0 ? limit + (rng.NextDouble() - .5) * 1e-9 :
        rng.NextDouble() * (i % 3 == 1 ? limit : volume);
    var shallow = ShallowFromGasSpace(volume, Math.Max(volume - liquid, 1), 1);
    if (!shallow.HasValue) continue;
    inferred++;
    if (shallow.Value != IsShallow(liquid, volume)) throw new Exception("Wrong puddle classification");
}
Check(inferred > 60000, $"Matched direct volume checks for {inferred} inferred cells in 100,000 trials");

var initial = Create();
var baseline = Run(initial, 300, false);
var dry = Run(initial, 300);
Console.WriteLine($"Starting at {Litres(initial):F2} L and 34.4 C, stock {Litres(baseline):F2} L, patched {Litres(dry):F4} L at {dry.Temperature.ToDouble()-273.15:F2} C.");
Check(Math.Abs(Litres(initial) - 2.89) < 0.005 && Litres(baseline) > Litres(initial) &&
    Math.Abs(baseline.PollutedWater.Quantity.ToDouble() - Puddle) < 1e-6, "Stock puddle reproduced");
Check(Litres(dry) < 0.0001 && dry.Steam.Quantity.ToDouble() > 9.2899 && Litres(Run(dry, 1000)) < 0.0001,
    "Polluted water evaporates and stays off a dry floor");
Check(Math.Abs(TotalWater(dry) - TotalWater(initial)) < 1e-6 &&
    Math.Abs(initial.TotalEnergy.ToDouble() - dry.TotalEnergy.ToDouble() - 8000 * (dry.Steam.Quantity.ToDouble() - 6)) < 0.01,
    "Water mass and latent heat conserved");
Check(Litres(Run(Create(0, Puddle), 300)) < 0.0001 &&
    Litres(Run(Create(Puddle / 2, Puddle / 2, 0), 300)) < 0.0001, "Clean condensate and mixed spills dry");
var humid = Create(steam: 80);
var condensed = Run(humid, 1);
Check(condensed.PollutedWater.Quantity.ToDouble() == Puddle && condensed.Water.Quantity.ToDouble() > 0 &&
    Math.Abs(TotalWater(condensed) - TotalWater(humid)) < 1e-6, "Saturated air permits condensation");
var cool = Create(kelvin: 275);
var deep = Create(dirty: 100);
Check(Run(cool, 1).Equals(Run(cool, 1, false)) && Run(deep, 1).Equals(Run(deep, 1, false)),
    "Cold cells and deep water follow stock chemistry");
var spill = Create();
spill.LiquidNitrogen.AddAtTemperature(new TemperatureKelvin(307.55), new MoleQuantity(1));
var normal = Run(spill, 1, false);
var changed = Run(spill, 1);
Check(normal.LiquidNitrogen.Quantity.ToDouble() < 1 &&
    normal.LiquidNitrogen.Quantity.ToDouble() == changed.LiquidNitrogen.Quantity.ToDouble() &&
    normal.Nitrogen.Quantity.ToDouble() == changed.Nitrogen.Quantity.ToDouble(),
    "Other fluids retain their native phase calculation");

namespace MillersTide
{
    internal static class TidePlugin { internal const string WorldId = "MillerTide"; }
}
