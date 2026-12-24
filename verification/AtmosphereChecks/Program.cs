using System.Reflection;
using System.Runtime.CompilerServices;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Serialization;
using Mono.Cecil;

namespace MillersTide;

internal static class Program
{
    private static void Require(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException(name);
    }

    private static GlobalGasMixSaveData Reservoir() => GlobalGasMixSaveData.Create(new GlobalGasMix(new VolumeLitres(8000)));

    private static GasMixture Air(double oxygen = 10)
    {
        var gas = GasMixtureHelper.Create();
        var temp = new TemperatureKelvin(300);
        gas.Nitrogen.AddAtTemperature(temp, new(82.75));
        gas.Oxygen.AddAtTemperature(temp, new(oxygen));
        gas.Steam.AddAtTemperature(temp, new(2));
        gas.CarbonDioxide.AddAtTemperature(temp, new(3));
        gas.Pollutant.AddAtTemperature(temp, new(1));
        gas.HydrochloricAcid.AddAtTemperature(temp, new(.5));
        gas.Ozone.AddAtTemperature(temp, new(.75));
        gas.Water.AddAtTemperature(temp, new(7));
        return gas;
    }

    private static void CheckWinterAir()
    {
        // Confirm the installed game still feeds both the planetary cache and
        // direct intakes from the overload that the mod hooks.
        using var game = ModuleDefinition.ReadModule(typeof(GlobalGasMix).Assembly.Location);
        var create = typeof(GasMixtureHelper).GetMethod(nameof(GasMixtureHelper.Create),
            new[] { typeof(GlobalGasMix), typeof(AtmosphereHelper.MatterState) });
        var sample = typeof(GlobalGasMix).GetMethod(nameof(GlobalGasMix.ToInstancedGasMixture));
        static bool Calls(MethodDefinition method, MethodInfo target) =>
            method.Body.Instructions.Any(i => i.Operand is MethodReference m && m.MetadataToken.ToInt32() == target.MetadataToken);
        Require(create?.ReturnType == typeof(GasMixture) &&
            Calls(game.GetType(typeof(GlobalGasMix).FullName).Methods.Single(m => m.Name == sample.Name), create),
            "Native air sampling overload");
        var native = game.GetType(typeof(Assets.Scripts.PlanetaryAtmosphereSimulation).FullName);
        foreach (string path in new[] { "TickPlanetarySimulation", "CloneGlobalGasMix", "TakeGlobalGasMix",
            "RegenerateGlobalFromData", "CreateGlobalAtmosphere" })
            Require(Calls(native.Methods.Single(m => m.Name == path), sample), "Outdoor air source for " + path);

        var planet = PlanetaryAtmosphereSimulation.GetGlobalGasMix();
        planet.Set(new MoleQuantity(.59584), Chemistry.GasType.Steam);
        var source = Air();
        source.PollutedWater.AddAtTemperature(new TemperatureKelvin(300), new MoleQuantity(12));
        var expected = source;
        expected.Steam.Clear();
        GasMixture Sample(GlobalGasMix origin, AtmosphereHelper.MatterState phase = AtmosphereHelper.MatterState.Gas)
        {
            var copy = source;
            TideOutdoorAtmosphere.DryWinterAir(origin, phase, ref copy);
            return copy;
        }
        foreach (bool host in new[] { true, false })
        {
            GameManager.RunSimulation = host;
            foreach (int day in new[] { 44, 45, 46, 52, 59, 60, 105, 120 })
            {
                TideClimate.Update(true, day, 0, 1200);
                bool dry = day % 60 >= 45;
                var result = Sample(planet);
                Require(result.Equals(dry ? expected : source) && Math.Abs(result.Temperature.ToDouble() - 300) < 1e-6,
                    $"Winter composition and temperature on day {day}, host {host}");
            }
        }
        GameManager.RunSimulation = true;
        TideClimate.Reset();
        TideClimate.Update(true, 52, 0, 1200);
        Require(Sample(planet, AtmosphereHelper.MatterState.All).Equals(expected) &&
            Sample(planet, AtmosphereHelper.MatterState.Liquid).Equals(source) &&
            Sample(new GlobalGasMix(new VolumeLitres(8000))).Equals(source) &&
            planet.Get(Chemistry.GasType.Steam).ToDouble() == .59584, "Winter reload, other reservoirs, persisted steam");
        WorldSetting.Current.Id = "Mars";
        Require(Sample(planet).Equals(source), "Other worlds");
        WorldSetting.Current.Id = TidePlugin.WorldId;
        TideClimate.Update(false, 52, 0, 1200);
        Require(Sample(planet).Equals(source), "Seasons disabled");
        Console.WriteLine("PASS winter outdoor air, native intake paths, retained heat and liquid, thaw, rejoin, other maps and disabled seasons.");
    }

    private static void Main()
    {
        MoleHelper.Initialize();
        CheckWinterAir();
        // The world constructor invokes a Unity animation API. Supply only the saved data used here.
        var world = (XmlSaveLoad.WorldData)RuntimeHelpers.GetUninitializedObject(typeof(XmlSaveLoad.WorldData));
        var gas = Reservoir();
        gas.Nitrogen = new(82.75);
        gas.Oxygen = new(10);
        gas.Steam = new(2);
        gas.HydrochloricAcid = new(.5);
        gas.Ozone = new(.75);
        gas.CarbonDioxide = new(3);
        gas.Pollutant = new(1);
        var planet = world.PlanetaryAtmosphere = new()
        {
            GlobalGasMix = gas, LiquidClouds = Reservoir(), IceClouds = Reservoir(), IceCaps = Reservoir()
        };
        GlobalGasMixSaveData[] reservoirs = [gas, planet.LiquidClouds, planet.IceClouds, planet.IceCaps];
        foreach (var phase in reservoirs)
        {
            phase.LiquidHydrochloricAcid = new(4);
            phase.Water = new(20);
            phase.LiquidOxygen = new(7);
        }
        planet.LiquidClouds.Steam = new(15);
        planet.IceClouds.HydrochloricAcid = new(6);
        var rows = world.Atmospheres = Enumerable.Range(0, 14).Select(_ => new AtmosphereSaveData()).ToList();
        rows[1].NetworkReferenceId = 7;
        rows[2].ThingReferenceId = 8;
        rows[3].MothershipReferenceId = 9;
        var current = TideAtmosphereRevision.Current;
        Require(TideLoadedAtmosphere.Upgrade(world, new(TideAtmosphereRevision.ReducedAcid, current)) &&
            gas.Oxygen.Value == 2 && gas.Steam.Value == .2 && gas.Nitrogen.Value == 92.55 &&
            gas.HydrochloricAcid.Value == .5 && gas.Ozone.Value == .75 && gas.CarbonDioxide.Value == 3 &&
            gas.Pollutant.Value == 1 && planet.LiquidClouds.Steam.Value == 15 && planet.IceClouds.HydrochloricAcid.Value == 6 &&
            reservoirs.All(phase => phase.LiquidHydrochloricAcid.Value == 4 && phase.Water.Value == 20 && phase.LiquidOxygen.Value == 7),
            "Saved density, other gases, liquids, rain and ice");

        var load = typeof(TideOutdoorAtmosphere).GetMethod("RefreshLoadedCell", BindingFlags.Static | BindingFlags.NonPublic)
            .CreateDelegate<Action<Atmosphere, AtmosphereSaveData>>();
        var exterior = new Atmosphere { GasMixture = Air() };
        load(exterior, rows[0]);
        Require(exterior.Updates == 1 && exterior.GasMixture.Oxygen.Quantity.ToDouble() == 2 &&
            exterior.GasMixture.Steam.Quantity.ToDouble() == .2 && exterior.GasMixture.Water.Quantity.ToDouble() == 7 &&
            Math.Abs(exterior.GasMixture.Temperature.ToDouble() - 300) < 1e-6, "Ambient cell, temperature and water");
        void Protected(int index, Atmosphere cell, double oxygen = 10)
        {
            cell.GasMixture = Air(oxygen);
            load(cell, rows[index]);
            Require(cell.Updates == 0 && cell.GasMixture.Oxygen.Quantity.ToDouble() == oxygen, $"Protected cell {index}");
        }
        Protected(0, new()); // Duplicate load
        Protected(1, new()); // Pipe
        Protected(2, new()); // Suit or tank
        Protected(3, new()); // Ship
        Protected(4, new() { Room = new() });
        Protected(5, new() { WorldGrid = WorldGrid.Enclosed });
        Protected(6, new() { WorldGrid = WorldGrid.Crew });
        Protected(7, new() { WorldGrid = WorldGrid.Space });
        Protected(8, new() { WorldGrid = WorldGrid.Blocked });
        Protected(9, new(), 21);
        Protected(10, new() { BeingDestroyed = true });
        Protected(11, new() { ParentGridController = new() });
        GameManager.RunSimulation = false;
        Protected(12, new());
        GameManager.RunSimulation = true;
        WorldSetting.Current.Id = "Mars";
        Protected(13, new());

        gas.Oxygen = new(3);
        Require(TideLoadedAtmosphere.Upgrade(world, new(current, current)) && gas.Oxygen.Value == 3 &&
            gas.HydrochloricAcid.Value == .5, "Post-conversion edits");
        Require(TideLoadedAtmosphere.Upgrade(world, new(TideAtmosphereRevision.OxygenAndSteam, current)) &&
            gas.HydrochloricAcid.Value == .25 && planet.IceClouds.HydrochloricAcid.Value == 3 &&
            reservoirs.All(phase => phase.LiquidHydrochloricAcid.Value == 2 && phase.Water.Value == 20),
            "Earlier acid reduction applies once across reservoirs");
        Console.WriteLine("PASS native atmosphere conversion, weather reserves, protected rooms, equipment and local gas mixtures.");
    }
}
