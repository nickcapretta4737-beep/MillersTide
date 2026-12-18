// dotnet run --project verification/FurnaceChecks
// Uses the game's gas arithmetic and item hierarchy without starting Unity.
using System.Runtime.CompilerServices;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Pipes;
using MillersTide;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Reagents;
using Gas = Assets.Scripts.Atmospherics.Chemistry.GasType;

static T Empty<T>() where T : class => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

static void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
    Console.WriteLine("PASS " + name);
}

static bool Near(double x, double y) => Math.Abs(x - y) < 1e-8;

// Inspect the installed method without running a Unity patch or touching a save.
using (var game = ModuleDefinition.ReadModule(typeof(Ore).Assembly.Location))
{
    var smelt = game.GetType(typeof(Ore).FullName).Methods.Single(m => m.Name == nameof(Ore.Smelt));
    var calls = smelt.Body.Instructions.Where(i => i.OpCode.Code == Code.Call)
        .Select(i => (MethodReference)i.Operand)
        .Where(m => (m.DeclaringType.FullName == typeof(GasMixture).FullName && m.Name == "set_TotalEnergy")
            || m.DeclaringType.FullName == typeof(Assets.Scripts.AtmosphericEventInstance).FullName)
        .Select(m => m.Name);
    Check(smelt.Parameters[1].ParameterType.FullName == typeof(ReagentMixture).FullName &&
        calls.SequenceEqual(["set_TotalEnergy", "CloneGlobalAddGasMix", "set_TotalEnergy", "CreateAdd",
            "set_TotalEnergy", "CreateAdd"]), "three native release paths and the reagent argument");
}

static GasMixture Mixture(params (Gas Gas, double Moles)[] contents)
{
    var mix = GasMixtureHelper.Create();
    foreach (var (gas, moles) in contents)
        mix.Add(new Mole(gas, new MoleQuantity(moles), MoleEnergy.Zero));
    return mix;
}

var furnace = Empty<Furnace>();
var ore = Empty<Ore>();
var reagents = Empty<ReagentMixture>();
var heat = new MoleEnergy(19234.5);
var iron = Mixture((Gas.CarbonDioxide, 0.5), (Gas.Pollutant, 2));

void Convert(string name, Ore input, Assets.Scripts.Objects.Thing machine, GasMixture mix, double expected)
{
    reagents.Parent = machine;
    TideOreOffgas.FinishOffgas(ref mix, heat, input, reagents);
    Check(Near(mix.Pollutant.Quantity.ToDouble(), expected) &&
        Near(mix.GetTotalMolesGasses.ToDouble(), expected) && Near(mix.TotalEnergy.ToDouble(), heat.ToDouble()) &&
        ReferenceEquals(reagents.Parent, machine), name);
}

Convert("iron in furnace", ore, furnace, iron, 2.5);
Convert("gold in advanced furnace", ore, Empty<AdvancedFurnace>(),
    Mixture((Gas.Oxygen, 0.2), (Gas.Nitrogen, 0.5), (Gas.CarbonDioxide, 0.2), (Gas.Pollutant, 2)), 2.9);
Convert("cobalt in arc furnace", Empty<GrindableOre>(), Empty<ArcFurnace>(),
    Mixture((Gas.Nitrogen, 3), (Gas.Methane, 1)), 4);
Convert("uranium already emits pure pollutant", ore, furnace, Mixture((Gas.Pollutant, 35)), 35);

var wet = Mixture((Gas.Water, 4), (Gas.NitrousOxide, 0.4), (Gas.Steam, 0.7));
wet.TotalEnergy = heat;
double waterHeat = wet.Water.Energy.ToDouble();
TideOreOffgas.FinishOffgas(ref wet, heat, ore, reagents);
Check(Near(wet.Pollutant.Quantity.ToDouble(), 1.1) && Near(wet.Water.Quantity.ToDouble(), 4) &&
    Near(wet.Water.Energy.ToDouble(), waterHeat) && Near(wet.TotalEnergy.ToDouble(), heat.ToDouble()),
    "liquid quantity and energy are unchanged");

void Unchanged(string name, Ore input, Assets.Scripts.Objects.Thing machine)
{
    reagents.Parent = machine;
    var sample = iron;
    TideOreOffgas.FinishOffgas(ref sample, heat, input, reagents);
    Check(Near(sample.CarbonDioxide.Quantity.ToDouble(), 0.5) && Near(sample.Pollutant.Quantity.ToDouble(), 2)
        && Near(sample.TotalEnergy.ToDouble(), heat.ToDouble()), name);
}

Unchanged("ice", Empty<Ice>(), furnace);
Unchanged("pure ice", Empty<PureIce>(), furnace);
Unchanged("solid fuel", Empty<FuelOre>(), furnace);
// ItemBiomass is OrganicMaterial. Its native SpawnContents uses Volatiles
// (Methane in the game API) and Pollutant, unlike the iron sample above.
foreach (var machine in new Assets.Scripts.Objects.Thing[] { furnace, Empty<AdvancedFurnace>(), Empty<ArcFurnace>() })
{
    reagents.Parent = machine;
    var biomass = Mixture((Gas.Methane, 8), (Gas.Pollutant, 4));
    TideOreOffgas.FinishOffgas(ref biomass, heat, Empty<OrganicMaterial>(), reagents);
    Check(Near(biomass.Methane.Quantity.ToDouble(), 8) && Near(biomass.Pollutant.Quantity.ToDouble(), 4)
        && Near(biomass.GetTotalMolesGasses.ToDouble(), 12) && Near(biomass.TotalEnergy.ToDouble(), heat.ToDouble()),
        $"biomass keeps 8 mol Volatiles and 4 mol Pollutant in {machine.GetType().Name}");
}
Unchanged("reagent mix", Empty<Slag>(), furnace);
Unchanged("industrial burner", ore, Empty<IndustrialBurner>());
Unchanged("centrifuge", ore, null);
MillersTide.WorldManager.CurrentWorldId = "Mars";
Unchanged("other worlds", ore, furnace);
MillersTide.WorldManager.CurrentWorldId = TidePlugin.WorldId;
GameManager.RunSimulation = false;
Unchanged("multiplayer client", ore, furnace);

namespace MillersTide
{
    internal static class TidePlugin
    {
        public const string ModId = "local.millerstide";
        public const string WorldId = "MillerTide";
    }

    internal static class GameManager { public static bool RunSimulation = true; }
    internal static class WorldManager { public static string CurrentWorldId = TidePlugin.WorldId; }
}
