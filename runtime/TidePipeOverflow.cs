using System;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;
using Mode = Assets.Scripts.Atmospherics.AtmosphereHelper.AtmosphereMode;
using State = Assets.Scripts.Atmospherics.AtmosphereHelper.MatterState;

namespace MillersTide;

internal sealed class TidePipeOverflow : IDisposable
{
    // Pipe.Stressed uses the pipe rating times Thing.StressedRatio. Leave
    // one percentage point of the rating before that sound starts.
    internal static double ReliefKPa => Chemistry.Limits.MAXPressureLiquidPipe.ToDouble() * (Thing.StressedRatio - .01d);

    // Stationeers applies LiquidPressureOffset only after liquid cuts into
    // the minimum gas reserve. Open 10 mL before that boundary.
    internal static double LiquidLimit(double volume) =>
        volume - Atmosphere.GetMinimumGasVolume(Mode.Network).ToDouble() - .01d;

    private readonly Harmony patches = new(TidePlugin.ModId + ".pipeoverflow");

    internal TidePipeOverflow()
    {
        var tick = AccessTools.DeclaredMethod(typeof(FloorDrain), nameof(FloorDrain.OnAtmosphericTick), Type.EmptyTypes)
            ?? throw new MissingMethodException(typeof(FloorDrain).FullName, nameof(FloorDrain.OnAtmosphericTick));
        try
        {
            patches.Patch(tick, prefix: new HarmonyMethod(typeof(TidePipeOverflow), nameof(BeforeIntake)));
        }
        catch
        {
            patches.UnpatchSelf();
            throw;
        }
    }

    // The emitter inherits FloorDrain's registration and pipe connections. Always
    // skip its intake, including the neighbour sweep, ocean supply and gas mixing.
    internal static bool BeforeIntake(FloorDrain __instance)
    {
        if (!TideOverflowBuildable.IsEmitter(__instance)) return true;
        if (GameManager.RunSimulation && GameManager.GameState == GameState.Running && !WorldManager.IsGamePaused &&
            WorldManager.CurrentWorldId == TidePlugin.WorldId && AtmosphereHelper.CanWriteAccess)
            Relieve(__instance);
        return false;
    }

    private static void Relieve(FloorDrain emitter)
    {
        if (emitter.IsCursor || emitter.IsBeingDestroyed || emitter.IsBroken || !emitter.IsStructureCompleted)
            return;
        var network = emitter.PipeNetwork;
        if (network == null || network.BeingDestroyed || network.IsAwaitingEvent ||
            network.NetworkContentType != Pipe.ContentType.Liquid) return;
        var pipe = network.Atmosphere;
        if (!Ready(pipe, Mode.Network)) return;
        double litres = ReleaseLitres(pipe);
        if (!(litres > 0d || pipe.PressureGasses.ToDouble() > ReliefKPa)) return;

        // Use the same cell as the native drain. Only create local air when
        // there is actually something to discharge and the outlet is open.
        var world = GridController.World;
        var controller = AtmosphericsController.World;
        var grid = emitter.WorldGrid;
        if (world == null || controller == null || !emitter.HasOpenGrid ||
            AtmosphericEventInstance.IsGridAwaiting(grid) || Cell.IsInCrewModule(grid, out _)) return;
        var cell = controller.CloneGlobalAtmosphere(grid, allowCrewModules: false);
        if (cell == null || cell.ParentGridController != world || !cell.WorldGrid.Equals(grid)) return;

        // Spilling liquid gives the pipe more headspace. Only vent gas if it
        // still exceeds the set point after that change.
        bool liquid = Transfer(pipe, cell, litres);
        bool gas = VentGas(pipe, cell);
        if (liquid || gas) TideOverflowFeedback.Report(emitter, liquid, gas);
    }

    private static bool Ready(Atmosphere a, Mode mode) => a != null && !a.BeingDestroyed && !a.IsAwaitingEvent &&
        a.Mode == mode && a.GasMixture.IsValid && a.Volume.ToDouble() > 0d && double.IsFinite(a.Volume.ToDouble());

    internal static double ReleaseLitres(Atmosphere pipe)
    {
        if (!Ready(pipe, Mode.Network)) return 0d;
        double volume = pipe.Volume.ToDouble();
        double stored = pipe.GasMixture.VolumeLiquids.ToDouble();
        double full = LiquidLimit(volume);
        if (!(full > 0d && stored >= full - 1e-6d) || !double.IsFinite(stored)) return 0d;

        // Leave a small gap so a second outlet can't fire on the same full
        // pipe. Further pulses require new inflow or a remaining overfill.
        double gap = Math.Min(1d, volume * .005d);
        return Math.Min(Chemistry.LiquidPipeVolume.ToDouble(), Math.Min(stored, stored - full + gap));
    }

    internal static bool Transfer(Atmosphere pipe, Atmosphere cell, double litres)
    {
        if (!(litres > 0d) || !double.IsFinite(litres) || !Ready(cell, Mode.World)) return false;
        litres = Math.Min(litres, ReleaseLitres(pipe));
        if (!(litres > 0d && pipe.LiquidPressureOffset.ToDouble() > cell.PressureGassesAndLiquids.ToDouble()))
            return false;

        // World cells expand liquids according to the combined mole fractions.
        // Dividing the free space by the old cell's scale can overfill a dry
        // cell or a pool of a different fluid.
        var source = pipe.GasMixture;
        var target = cell.GasMixture;
        double capacity = cell.Volume.ToDouble() - Atmosphere.GetMinimumGasVolume(cell.Mode).ToDouble();
        if (!double.IsFinite(capacity)) return false;
        double available = source.GetTotalMolesLiquids.ToDouble();
        double existing = target.GetTotalMolesLiquids.ToDouble();
        double molarVolume = source.VolumeLiquids.ToDouble() / available;
        double room = TideRoomWater.WaterMolesToFill(capacity - TideRoomWater.HeadspaceRoundingMargin,
            target.VolumeLiquids.ToDouble(), existing, target.InWorldLiquidVolumeMultiplier(),
            molarVolume, source.InWorldLiquidVolumeMultiplier());
        double moles = Math.Min(room, litres / molarVolume);
        if (!(moles > 0d && moles <= available) || !double.IsFinite(moles)) return false;

        // Remove and add on value copies first. A read-only or retiring mixture
        // must never accept just one side of the transfer.
        var spill = source.Remove(new MoleQuantity(moles), State.Liquid);
        target.Add(spill, State.Liquid);
        double filled = target.VolumeLiquids.ToDouble() * target.InWorldLiquidVolumeMultiplier();
        if (!(filled <= capacity &&
            Math.Abs(available - source.GetTotalMolesLiquids.ToDouble() - moles) <= moles * 1e-8d &&
            Math.Abs(target.GetTotalMolesLiquids.ToDouble() - existing - moles) <= moles * 1e-8d))
            return false;

        pipe.GasMixture = source;
        cell.GasMixture = target;
        cell.AtmosLifeState = AtmosLifeState.Active;
        return true;
    }

    internal static bool VentGas(Atmosphere pipe, Atmosphere cell)
    {
        if (!Ready(pipe, Mode.Network) || !Ready(cell, Mode.World)) return false;
        double delta = pipe.PressureGasses.ToDouble() - cell.PressureGassesAndLiquids.ToDouble();
        double limit = ReliefKPa;
        if (!(limit > 0d && delta > limit + 1e-6d) || !double.IsFinite(delta)) return false;

        var source = pipe.GasMixture;
        var target = cell.GasMixture;
        double available = source.GetTotalMolesGasses.ToDouble();
        double existing = target.GetTotalMolesGasses.ToDouble();
        var inside = pipe.GetGasVolume();
        var outside = cell.GetGasVolume();

        // Solve for the fraction that leaves the desired differential. Include
        // gas compression in the receiving cell and the heat of both mixtures.
        // Only the gas fraction travels, so the liquid heat capacity stays put.
        var sample = source;
        var gas = sample.Remove(source.GetTotalMolesGasses, State.Gas);
        double heat = gas.TotalEnergy.ToDouble(), capacity = gas.HeatCapacity.ToDouble();
        double sourceHeat = source.TotalEnergy.ToDouble(), sourceCapacity = source.HeatCapacity.ToDouble();
        double targetHeat = target.TotalEnergy.ToDouble(), targetCapacity = target.HeatCapacity.ToDouble();
        double low = 0d, high = 1d;
        for (int i = 0; i < 42; i++)
        {
            double fraction = (low + high) * .5d;
            double moved = available * fraction;
            var from = new TemperatureKelvin((sourceHeat - heat * fraction) / (sourceCapacity - capacity * fraction));
            var to = new TemperatureKelvin((targetHeat + heat * fraction) / (targetCapacity + capacity * fraction));
            double difference = IdealGas.Pressure(new MoleQuantity(available - moved), from, inside).ToDouble() -
                IdealGas.Pressure(new MoleQuantity(existing + moved), to, outside).ToDouble();
            if (!double.IsFinite(difference)) return false;
            if (difference > limit) low = fraction;
            else high = fraction;
        }

        double moles = available * high;
        if (!(moles > 0d && moles < available)) return false;
        target.Add(source.Remove(new MoleQuantity(moles), State.Gas), State.Gas);
        double remaining = IdealGas.Pressure(source.GetTotalMolesGasses, source.Temperature, inside).ToDouble() -
            IdealGas.Pressure(target.GetTotalMolesGasses, target.Temperature, outside).ToDouble();
        if (!(remaining > 0d && remaining < delta &&
            Math.Abs(available - source.GetTotalMolesGasses.ToDouble() - moles) <= moles * 1e-8d &&
            Math.Abs(target.GetTotalMolesGasses.ToDouble() - existing - moles) <= moles * 1e-8d))
            return false;
        pipe.GasMixture = source;
        cell.GasMixture = target;
        cell.AtmosLifeState = AtmosLifeState.Active;
        return true;
    }

    public void Dispose() => patches.UnpatchSelf();
}
