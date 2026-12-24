using System;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;

namespace MillersTide;

internal sealed class FuelElectrolysis : IDisposable
{
    private const double OutputLimitKpa = 6000d;
    private const double ProductMolesPerWaterMole = 1.5d;
    // DOE PEM system benchmark (55 kWh/kg H2) and liquid water splitting at 25 C.
    // Use physical molar mass here. The game's balance masses aren't SI values.
    private const double JoulesPerMolH2 = 55d * 3600000d * 0.00201588d;
    private const double WasteFraction = 1d - 285830d / JoulesPerMolH2;

    // Use the saved start on the host for both ends of the fuel loop.
    internal static bool RealisticRate => WorldSetting.Current?.StartConditionData?.Id is
        "MillerTideBrutalBrutal" or "MillerTideBrutalBrutalCommunity";

    internal static double RealHydrogenRate(double seconds) =>
        (double)ElectrolysisMachine.ActiveUsedPower * seconds / JoulesPerMolH2;

    private static readonly Func<ElectrolysisMachine, bool> IsOperable =
        (Func<ElectrolysisMachine, bool>)Delegate.CreateDelegate(typeof(Func<ElectrolysisMachine, bool>),
            AccessTools.DeclaredPropertyGetter(typeof(ElectrolysisMachine), "IsOperable")
            ?? throw new MissingMethodException("Stationeers' electrolyzer operating checks could not be found."));
    private readonly Harmony patches = new Harmony(TidePlugin.ModId + ".electrolysis");

    internal FuelElectrolysis()
    {
        var tick = AccessTools.DeclaredMethod(typeof(ElectrolysisMachine), nameof(ElectrolysisMachine.OnAtmosphericTick), Type.EmptyTypes)
            ?? throw new MissingMethodException("Stationeers' electrolyzer tick could not be found.");
        try
        {
            patches.Patch(tick, prefix: new HarmonyMethod(typeof(FuelElectrolysis), nameof(ConvertWater)));
        }
        catch
        {
            patches.UnpatchSelf();
            throw;
        }
    }

    private static bool ConvertWater(ElectrolysisMachine __instance)
    {
        if (!GameManager.RunSimulation || WorldManager.CurrentWorldId != TidePlugin.WorldId)
            return true;

        var machine = __instance;
        // Use the native gate for construction, chip faults, pipe connections and error state.
        if (!machine.OnOff || !machine.Powered || !IsOperable(machine) || machine.Mode == 0)
            return Idle(machine);

        var inlet = machine.InputNetwork?.Atmosphere;
        var outlet = machine.OutputNetwork?.Atmosphere;
        if (!Ready(inlet) || !Ready(outlet) || ReferenceEquals(inlet, outlet))
            return Idle(machine);

        double available = inlet.GasMixture.Water.Quantity.ToDouble();
        if (!(available > 0d) || !double.IsFinite(available)) return Idle(machine);
        double budget = WaterBudget(outlet);
        if (!(budget > 1e-10d) || !double.IsFinite(budget)) return Idle(machine);

        double seconds = GameManager.GameTickSpeedSeconds;
        double joules = ElectrolysisMachine.ActiveUsedPower * seconds;
        if (!(joules > 0d) || !double.IsFinite(joules)) return Idle(machine);
        double requested = RealisticRate
            ? RealHydrogenRate(seconds)
            : GameHydrogenRate(inlet.GasMixture.Temperature);
        if (!(requested > 0d) || !double.IsFinite(requested)) return Idle(machine);

        // Only pure liquid water reacts. Contaminants and dissolved gases stay in the feed.
        var quantity = new MoleQuantity(Math.Min(available, Math.Min(requested, budget)));
        var water = inlet.GasMixture.Remove(Chemistry.GasType.Water, quantity).Quantity;
        if (!(water > MoleQuantity.Zero)) return Idle(machine);
        machine.ProcessedMoles = water;
        var products = GasMixtureHelper.Create();
        products.Hydrogen.Add(water, MoleEnergy.Zero);
        products.Oxygen.Add(water * 0.5d, MoleEnergy.Zero);
        products.TotalEnergy = IdealGas.Energy(products.HeatCapacity, ElectrolysisMachine.OutputTemperature);
        outlet.Add(products);

        // A throttled tick must not charge a full conversion or dump a full tick of heat.
        double load = Math.Min(1d, water.ToDouble() / requested);
        machine.UsedPower = Math.Max(ElectrolysisMachine.IdleUsedPower, (float)(ElectrolysisMachine.ActiveUsedPower * load));
        if (machine.Activate == 0) OnServer.Interact(machine.InteractActivate, 1, false);
        ReleaseHeat(machine, joules * load * WasteFraction);
        return false;
    }

    internal static double GameHydrogenRate(TemperatureKelvin feedTemperature)
    {
        // Preserve the stock gas throughput, including its inlet temperature response.
        // The game balances combustion around three steam for two hydrogen. Use that
        // only for the speed calculation, never as the electrolysis recipe.
        var reaction = Combustion.GetResult(Chemistry.GasType.Hydrogen, Chemistry.GasType.Oxygen);
        double hydrogen = reaction.FuelMoleCount.ToDouble();
        double oxygen = reaction.OxidiserMoleCount.ToDouble();
        double steam = reaction.Outputs[0].Quantity.ToDouble();
        double gasHeat = Mole.SpecificHeat(Chemistry.GasType.Hydrogen).ToDouble() * hydrogen +
                         Mole.SpecificHeat(Chemistry.GasType.Oxygen).ToDouble() * oxygen;
        double energy = (gasHeat * ElectrolysisMachine.OutputTemperature.ToDouble() +
                         Mole.Enthalpy(Chemistry.GasType.Hydrogen) * hydrogen +
                         Mole.LatentHeatOfVaporization(Chemistry.GasType.Steam) * steam) / steam;
        energy -= IdealGas.EnergyPerMole(feedTemperature, Mole.SpecificHeat(Chemistry.GasType.Water)).ToDouble();
        if (!(energy > 0d)) return 0d;
        return (ElectrolysisMachine.ElectricEfficiency * ElectrolysisMachine.ActiveUsedPower / (float)energy)
               * hydrogen / steam;
    }

    private static void ReleaseHeat(ElectrolysisMachine machine, double joules)
    {
        var world = machine.GridController;
        var controller = world?.AtmosphericsController;
        var grid = machine.WorldGrid;
        if (controller == null || !world.CanContainAtmos(grid, allowCrewModules: false)) return;

        // A sealed room has its own writable atmosphere. Only open terrain needs
        // a local clone, and a shared planetary sample must never receive heat.
        var cell = controller.GetAtmosphereLocal(grid, allowCrewModules: false);
        if (cell == null)
        {
            if (controller.SampleGlobalAtmosphere(grid)?.IsAboveArmstrong() != true) return;
            cell = controller.CloneGlobalAtmosphere(grid, allowCrewModules: false);
        }
        FuelRoomHeat.Warm(cell, joules);
    }

    private static bool Ready(Atmosphere a) =>
        a != null && !a.BeingDestroyed && !a.IsAwaitingEvent && a.GasMixture.IsValid;

    private static bool Idle(ElectrolysisMachine machine)
    {
        machine.UsedPower = ElectrolysisMachine.IdleUsedPower;
        machine.ProcessedMoles = MoleQuantity.Zero;
        if (machine.Activate == 1) OnServer.Interact(machine.InteractActivate, 0, false);
        return false;
    }

    private static double WaterBudget(Atmosphere output)
    {
        var temperature = new TemperatureKelvin(Math.Max(ElectrolysisMachine.OutputTemperature.ToDouble(),
            output.GasMixture.Temperature.ToDouble()));
        double pressurePerMole = IdealGas.PressurePerMole(temperature, output.GetGasVolume()).ToDouble();
        if (!double.IsFinite(pressurePerMole) || pressurePerMole <= 0d)
            return 0d;

        double remaining = OutputLimitKpa / pressurePerMole - output.GasMixture.GetTotalMolesGasses.ToDouble();
        return Math.Max(0d, remaining / ProductMolesPerWaterMole);
    }

    public void Dispose() => patches.UnpatchSelf();
}
