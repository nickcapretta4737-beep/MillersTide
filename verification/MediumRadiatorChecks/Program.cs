// Uses the installed Stationeers atmosphere types. No Unity scene or player save is opened.
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using HarmonyLib;
using MillersTide;
using static MillersTide.TideMediumRadiator;
using static Assets.Scripts.Atmospherics.AtmosphereHelper.MatterState;
using Mode = Assets.Scripts.Atmospherics.AtmosphereHelper.AtmosphereMode;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
NetworkManager.NetworkRole = NetworkRole.Server;
MoleHelper.Initialize();

static void Check(bool ok, string test)
{
    if (!ok) throw new InvalidOperationException(test);
    Console.WriteLine("PASS " + test);
}

static bool Near(double x, double y) => Math.Abs(x - y) < Math.Max(1, Math.Abs(y)) * 1e-10;

static Atmosphere Box(double volume, double clean = 0, double dirty = 0, double steam = 0,
    double kelvin = 295, Mode mode = Mode.Network)
{
    var a = new Atmosphere { Mode = mode, Volume = new(volume), IsCachable = false };
    var temperature = new TemperatureKelvin(kelvin);
    a.GasMixture.Water.AddAtTemperature(temperature, new(clean));
    a.GasMixture.PollutedWater.AddAtTemperature(temperature, new(dirty));
    a.GasMixture.Steam.AddAtTemperature(temperature, new(steam));
    return a;
}

static double Water(Atmosphere a) => a.GasMixture.Water.Quantity.ToDouble() +
    a.GasMixture.PollutedWater.Quantity.ToDouble() + a.GasMixture.Steam.Quantity.ToDouble();

static void Phase(Atmosphere a)
{
    ref var mix = ref a.GasMixture;
    var headspace = a.Volume - mix.VolumeLiquids;
    var pressure = IdealGas.Pressure(mix.GetTotalMolesGasses, mix.Temperature, headspace);
    var products = mix.StateChange(All, pressure, headspace);
    mix.Add(products, All);
    mix.EqualiseInternalEnergy();
}

Check(IsLiquidModel("StructureMediumRadiatorLiquid") && IsLiquidModel("StructureMediumConvectionRadiatorLiquid") &&
    !IsLiquidModel("StructureMediumRadiator") && !IsLiquidModel("StructureMediumConvectionRadiator") &&
    !IsLiquidModel("StructureLiquidPipeRadiator") && !IsLiquidModel("StructureLargeExtendableRadiator"),
    "Only the two stand-alone medium liquid radiators are selected");

var main = Box(20, 500);
var radiator = Box(200, mode: Mode.Thing);
radiator.GasMixture.SetReadOnly(true);
AtmosphereHelper.Mix(main, radiator, All);
Check(Water(main) + Water(radiator) < 46, "Native mix loses water with a forced read-only chamber");
main = Box(20, 500);
Equalize(main, radiator);
Check(Water(main) == 500 && Water(radiator) == 0, "A read-only chamber cannot consume the pipe contents");
radiator.GasMixture = default;
Equalize(main, radiator);
Check(Water(main) == 500, "An uninitialized chamber cannot consume the pipe contents");
radiator = Box(200, mode: Mode.Thing);
Equalize(main, radiator);
Check(Near(Water(main), 500d / 11) && Near(Water(radiator), 5000d / 11),
    "Once ready, a 20 L loop and 200 L radiator split 500 mol in proportion to volume");
var text = Describe(radiator, main, main);
Console.WriteLine(text);
Check(text.Contains("500 mol") && text.Contains("8.182 L") && text.Contains("0.818 L"),
    "The tooltip counts the common pipe loop only once");

var pending = Box(0, 9);
double stored = Water(radiator);
Equalize(pending, radiator);
Check(Water(pending) == 9 && Water(radiator) == stored, "Zero volume during rebuild leaves both sides intact");
pending.Volume = new(100);
pending.BeingDestroyed = true;
Equalize(pending, radiator);
Check(Water(pending) == 9 && Water(radiator) == stored, "A retiring pipe cannot drain a radiator");
Equalize(Box(100, 2, mode: Mode.World), radiator);
Check(Water(radiator) == stored, "No exchange with a world cell");

main = Box(340, 50, 450, 3, 360);
main.GasMixture.Nitrogen.AddAtTemperature(new(300), new(60));
radiator = Box(200, 100, 100, 1, 295, Mode.Thing);
var output = Box(40, 17, 9, 4, 285);
Atmosphere[] all = [main, radiator, output];
var energy = all.Sum(a => a.GasMixture.TotalEnergy.ToDouble());
for (int i = 0; i < 2000; i++)
{
    Equalize(main, radiator);
    Equalize(output, radiator);
}
Check(Near(all.Sum(a => a.GasMixture.Water.Quantity.ToDouble()), 167) &&
    Near(all.Sum(a => a.GasMixture.PollutedWater.Quantity.ToDouble()), 559) &&
    Near(all.Sum(a => a.GasMixture.Steam.Quantity.ToDouble()), 8) &&
    Near(all.Sum(a => a.GasMixture.Nitrogen.Quantity.ToDouble()), 60) &&
    Near(all.Sum(a => a.GasMixture.TotalEnergy.ToDouble()), energy),
    "Two separate networks preserve clean water, polluted water, steam, nitrogen and heat over 4,000 transfers");
Check(Describe(radiator, main, output).Contains("734 mol including 8 mol steam"),
    "The tooltip includes the separate outlet and steam");
for (int i = 0; i < 150; i++)
{
    Equalize(main, radiator);
    Equalize(output, radiator);
    foreach (var a in all) Phase(a);
}
Check(Near(all.Sum(Water), 734) && !Near(all.Sum(a => a.GasMixture.Steam.Quantity.ToDouble()), 8),
    "Native phase changes redistribute water without changing combined moles");

var mix = typeof(AtmosphereHelper).GetMethod(nameof(AtmosphereHelper.Mix));
var rewritten = PatchPort([new CodeInstruction(OpCodes.Call, mix)]).ToArray();
Check(rewritten.Length == 2 && rewritten[0].opcode == OpCodes.Ldarg_0 &&
    rewritten[1].opcode == OpCodes.Call && rewritten[1].operand.ToString().Contains("MixPort"),
    "The transpiler passes the radiator to the replacement call");
var port = ((MethodInfo)rewritten[1].operand)
    .CreateDelegate<Action<Atmosphere, Atmosphere, AtmosphereHelper.MatterState, Radiator>>();
var device = (MediumRadiator)RuntimeHelpers.GetUninitializedObject(typeof(MediumRadiator));
device.PrefabName = "StructureMediumRadiatorLiquid";
typeof(WorldSetting).GetProperty(nameof(WorldSetting.Current)).SetValue(null, new WorldSetting { Id = TidePlugin.WorldId });
main = Box(40, 500);
radiator = Box(200, mode: Mode.Thing);
NetworkManager.NetworkRole = NetworkRole.Client;
port(main, radiator, All, device);
Check(Water(main) == 500 && Water(radiator) == 0, "A joining client cannot change the water supply");
NetworkManager.NetworkRole = NetworkRole.Server;
port(main, radiator, All, device);
Check(Near(Water(main), 500d / 6) && Near(Water(main) + Water(radiator), 500),
    "The host uses the conservative split at a live radiator port");
WorldSetting.Current.Id = "Vulcan";
main = Box(40, 500);
radiator = Box(200, mode: Mode.Thing);
port(main, radiator, All, device);
var baseline = Box(40, 500);
var stock = Box(200, mode: Mode.Thing);
AtmosphereHelper.Mix(baseline, stock, All);
Check(Water(main) == Water(baseline) && Water(radiator) == Water(stock),
    "Other worlds retain the native result");
WorldSetting.Current.Id = TidePlugin.WorldId;
main = Box(40);
radiator = Box(200, mode: Mode.Thing);
Check(Describe(radiator, main, null).Contains("No water"), "A connected empty loop reports zero water");
main.GasMixture.LiquidNitrogen.AddAtTemperature(new(77), new(300));
baseline = Box(40);
baseline.GasMixture = main.GasMixture;
stock = Box(200, mode: Mode.Thing);
AtmosphereHelper.Mix(baseline, stock, All);
port(main, radiator, All, device);
Check(main.GasMixture.LiquidNitrogen.Quantity.ToDouble() == baseline.GasMixture.LiquidNitrogen.Quantity.ToDouble() &&
    radiator.GasMixture.LiquidNitrogen.Quantity.ToDouble() == stock.GasMixture.LiquidNitrogen.Quantity.ToDouble(),
    "Water-free coolant keeps the native mixing behavior");
using var game = Mono.Cecil.AssemblyDefinition.ReadAssembly(typeof(Radiator).Assembly.Location);
var type = game.MainModule.GetType(typeof(Radiator).FullName);
foreach (string method in new[] { "OnPreAtmosphere", "OnAtmosphericTick" })
{
    var body = type.Methods.Single(m => m.Name == method).Body.Instructions;
    Check(body.Count(i => i.Operand is Mono.Cecil.MethodReference call &&
        call.DeclaringType.FullName == typeof(AtmosphereHelper).FullName && call.Name == "Mix" &&
        call.Parameters.Count == 3 && i.Previous.OpCode == Mono.Cecil.Cil.OpCodes.Ldc_I4_2) == 1,
        method + " has the expected stock mixing call");
}

namespace MillersTide
{
    internal static class TidePlugin
    {
        internal const string WorldId = "MillerTide";
        internal const string ModId = "local.millerstide";
    }
}
