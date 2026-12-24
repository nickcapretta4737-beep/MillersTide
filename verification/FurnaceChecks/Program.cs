// dotnet run --project verification/FurnaceChecks
// Uses the game's gas arithmetic and item hierarchy without starting Unity.
using System.Runtime.CompilerServices;
using System.Reflection;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Objects;
using SolidFuelGenerator = Assets.Scripts.Objects.Electrical.SolidFuelGenerator;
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
using (var game = Mono.Cecil.ModuleDefinition.ReadModule(typeof(Ore).Assembly.Location))
{
    var oreType = game.GetType(typeof(Ore).FullName);
    var smelt = oreType.Methods.Single(m => m.Name == nameof(Ore.Smelt));
    var calls = smelt.Body.Instructions.Where(i => i.OpCode.Code == Code.Call)
        .Select(i => (MethodReference)i.Operand)
        .Where(m => (m.DeclaringType.FullName == typeof(GasMixture).FullName && m.Name == "set_TotalEnergy")
            || m.DeclaringType.FullName == typeof(Assets.Scripts.AtmosphericEventInstance).FullName)
        .Select(m => m.Name);
    Check(smelt.Parameters[1].ParameterType.FullName == typeof(ReagentMixture).FullName &&
        calls.SequenceEqual(["set_TotalEnergy", "CloneGlobalAddGasMix", "set_TotalEnergy", "CreateAdd",
            "set_TotalEnergy", "CreateAdd"]), "three native release paths and the reagent argument");

    static bool Touches(MethodDefinition method, Code op, Type type) =>
        method.Body.Instructions.Any(i => i.OpCode.Code == op && i.Operand is FieldReference field &&
            field.Name == nameof(Ore.QuantitySmelted) && field.DeclaringType.FullName == type.FullName);
    var drop = game.GetType(typeof(Thing).FullName).Methods.Single(m => m.Name == nameof(Thing.DropReagent) &&
        m.Parameters.Count == 1 && m.Parameters[0].ParameterType.MetadataType == MetadataType.Boolean);
    Check(drop.Body.Instructions.Any(i => i.Operand is MethodReference { Name: nameof(Ore.CreateOreType) } m &&
        m.Parameters[1].ParameterType.FullName == "UnityEngine.Vector3"), "world reagent spill uses the position overload");
    Check(oreType.Methods.Where(m => m.Name == nameof(Ore.CreateOreType) &&
        m.Parameters[1].ParameterType.Name is "Connection" or "Slot").Count(m => Touches(m, Code.Stfld, typeof(Ore))) == 2,
        "native chute and slot outputs already mark processed ore");
    var save = oreType.Methods.Single(m => m.Name == "InitialiseSaveData");
    var load = oreType.Methods.Single(m => m.Name == nameof(Ore.DeserializeSave));
    Check(Touches(save, Code.Ldfld, typeof(Ore)) && Touches(save, Code.Stfld, typeof(OreSaveData)) &&
        Touches(load, Code.Ldfld, typeof(OreSaveData)) && Touches(load, Code.Stfld, typeof(Ore)),
        "native ore save and reload transfer the processed quantity");
    var gate = smelt.Body.Instructions.First(i => i.Operand is FieldReference { Name: nameof(Ore.QuantitySmelted) });
    Check(gate.Next.Next.Operand is MethodReference { Name: "get_Quantity" } &&
        gate.Next.Next.Next.OpCode.Code is Code.Blt or Code.Blt_S &&
        gate.Next.Next.Next.Operand is Instruction { Operand: MethodReference { Name: "Create" } } &&
        Touches(smelt, Code.Stfld, typeof(Ore)), "native smelt only creates gas when processed count is below quantity");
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
var charcoal = Empty<FuelOre>();
charcoal.PrefabName = "ItemCharcoal";
charcoal.EnergyPerSecond = 20000;
var coal = Empty<FuelOre>();
coal.PrefabName = "ItemCoalOre";
var charcoalGas = Mixture((Gas.Pollutant, 3), (Gas.CarbonDioxide, 3));
charcoalGas.TotalEnergy = heat;
foreach (var machine in new Thing[] { furnace, Empty<AdvancedFurnace>(), Empty<ArcFurnace>() })
{
    reagents.Parent = machine;
    var sample = charcoalGas;
    TideOreOffgas.FinishOffgas(ref sample, heat, charcoal, reagents);
    Check(Near(sample.Pollutant.Quantity.ToDouble(), 1.5) && Near(sample.CarbonDioxide.Quantity.ToDouble(), 1.5)
        && Near(sample.GetTotalMolesGasses.ToDouble(), 3) && Near(sample.TotalEnergy.ToDouble(), heat.ToDouble() / 2)
        && Near(sample.Temperature.ToDouble(), charcoalGas.Temperature.ToDouble()) &&
        charcoal.GetEnergyPerSecond() == 20000, $"charcoal halves gas at native temperature in {machine.GetType().Name}");
    var coalGas = Mixture((Gas.Pollutant, 3), (Gas.CarbonDioxide, 10));
    TideOreOffgas.FinishOffgas(ref coalGas, heat, coal, reagents);
    Check(Near(coalGas.Pollutant.Quantity.ToDouble(), 3) && Near(coalGas.CarbonDioxide.Quantity.ToDouble(), 10)
        && Near(coalGas.TotalEnergy.ToDouble(), heat.ToDouble()), $"coal unchanged in {machine.GetType().Name}");
}
var variableGas = Mixture((Gas.Water, 2), (Gas.Pollutant, 1), (Gas.CarbonDioxide, 5));
variableGas.TotalEnergy = heat;
var before = variableGas;
TideOreOffgas.FinishOffgas(ref variableGas, heat, charcoal, reagents);
Check(Near(variableGas.Pollutant.Quantity.ToDouble(), 0.5) && Near(variableGas.CarbonDioxide.Quantity.ToDouble(), 2.5)
    && Near(variableGas.Water.Quantity.ToDouble(), 2) && Near(variableGas.Water.Energy.ToDouble(), before.Water.Energy.ToDouble())
    && Near(variableGas.Temperature.ToDouble(), before.Temperature.ToDouble()), "charcoal preserves custom gas ratios and liquids");
Unchanged("charcoal in solid fuel generator", charcoal, Empty<SolidFuelGenerator>());
Unchanged("charcoal in industrial burner", charcoal, Empty<IndustrialBurner>());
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

// Avoid Unity callbacks in the Quantity setter. Model the installed native
// stack operations around the real patch methods, including their old counts.
var quantity = typeof(Stackable).GetField("quantity", BindingFlags.Instance | BindingFlags.NonPublic);
Ore Stack(int count, int spent = 0, Ore item = null)
{
    item ??= Empty<Ore>();
    quantity.SetValue(item, count);
    item.QuantitySmelted = spent;
    return item;
}

void Transfer(Ore target, Ore source, int moved)
{
    TideOreOffgas.BeforeMerge(target, source, out var state);
    quantity.SetValue(target, target.Quantity + moved);
    quantity.SetValue(source, source.Quantity - moved);
    target.QuantitySmelted += source.QuantitySmelted;
    TideOreOffgas.AfterMerge(target, state);
}

Ore Split(Ore source, int count)
{
    quantity.SetValue(source, source.Quantity - count);
    var split = Stack(count, Math.Max(0, source.QuantitySmelted - source.Quantity));
    TideOreOffgas.AfterSplit(source, split);
    return split;
}

foreach (var machine in new Thing[] { furnace, Empty<AdvancedFurnace>(), Empty<ArcFurnace>() })
{
    var returned = Stack(32, item: Empty<GrindableOre>());
    TideOreOffgas.MarkFurnaceDrop(machine, returned);
    Check(returned.QuantitySmelted == 32, $"{machine.GetType().Name} dropped ore cannot emit again");
    var part = Split(returned, 11);
    Check(returned.QuantitySmelted == 21 && part.QuantitySmelted == 11, "split conserves processed count");
    Transfer(part, Stack(5), 5);
    Transfer(part, returned, 4);
    Check(part.Quantity == 20 && part.QuantitySmelted == 15 && returned.QuantitySmelted == 17,
        "partial merge preserves exactly five fresh units");
    var saved = new OreSaveData { Quantity = part.Quantity, QuantitySmelted = part.QuantitySmelted };
    var reloaded = Stack(saved.Quantity, saved.QuantitySmelted);
    var cut = Split(reloaded, 8);
    Check(cut.QuantitySmelted == 3 && reloaded.QuantitySmelted == 12, "fresh units remain available after reload and split");
    Transfer(cut, returned, 17);
    Transfer(cut, reloaded, 12);
    Check(cut.Quantity == 37 && cut.QuantitySmelted == 32 && returned.QuantitySmelted == 0 &&
        reloaded.QuantitySmelted == 0, "recombining cannot duplicate spent flags");
}
var mixed = Stack(17, 14);
var fresh = Stack(9);
Transfer(fresh, mixed, 0);
Transfer(fresh, mixed, 2);
Check(fresh.QuantitySmelted == 0 && mixed.QuantitySmelted == 14, "zero transfer and fresh-only transfer preserve counts");
Transfer(fresh, mixed, 3);
Check(fresh.QuantitySmelted == 2 && mixed.QuantitySmelted == 12, "mixed source transfers only the spent remainder");
var stale = Stack(4, 20);
Transfer(stale, Stack(7), 7);
Check(stale.QuantitySmelted == 4, "legacy excess count cannot suppress newly added ore");
var oversized = Stack(60, 60);
var small = Stack(1, 1);
Transfer(oversized, small, -10);
Check(oversized.QuantitySmelted == 50 && small.QuantitySmelted == 11,
    "reducing a modded stack limit does not refresh spent ore on a reverse transfer");
foreach (var exempt in new Ore[] { Empty<Ice>(), Empty<PureIce>(), Empty<OrganicMaterial>(), Empty<FuelOre>(), Empty<Slag>() })
{
    TideOreOffgas.MarkFurnaceDrop(furnace, Stack(8, item: exempt));
    Check(exempt.QuantitySmelted == 0, $"{exempt.GetType().Name} spill unchanged");
}
var raw = Stack(8);
TideOreOffgas.MarkFurnaceDrop(Empty<IndustrialBurner>(), raw);
TideOreOffgas.MarkFurnaceDrop(null, raw);
Check(raw.QuantitySmelted == 0, "non-furnace fresh ore unchanged");
MillersTide.WorldManager.CurrentWorldId = "Mars";
Unchanged("other worlds", ore, furnace);
Unchanged("charcoal on other worlds", charcoal, furnace);
TideOreOffgas.MarkFurnaceDrop(furnace, raw);
Check(raw.QuantitySmelted == 0, "no marker outside Miller's Tide");
MillersTide.WorldManager.CurrentWorldId = TidePlugin.WorldId;
GameManager.RunSimulation = false;
Unchanged("multiplayer client", ore, furnace);
Unchanged("client charcoal", charcoal, furnace);
TideOreOffgas.MarkFurnaceDrop(furnace, raw);
Check(raw.QuantitySmelted == 0, "no client-side marker");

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
