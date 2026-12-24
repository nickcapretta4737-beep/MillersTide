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
    // Absolute line pressure, independent of the 95% liquid limit.
    internal static double ReliefKPa => 1000d;

    // Leave five percent free across the entire line. Very small networks
    // still need the game's minimum gas reserve and a rounding margin.
    internal static double LiquidLimit(double volume) =>
        Math.Min(volume * .95d, volume - Atmosphere.GetMinimumGasVolume(Mode.Network).ToDouble() - .01d);

    private readonly Harmony patches = new(TidePlugin.ModId + ".pipeoverflow");

    internal TidePipeOverflow()
    {
        var tick = AccessTools.DeclaredMethod(typeof(FloorDrain), nameof(FloorDrain.OnAtmosphericTick), Type.EmptyTypes)
            ?? throw new MissingMethodException(typeof(FloorDrain).FullName, nameof(FloorDrain.OnAtmosphericTick));
        var networks = AccessTools.DeclaredMethod(typeof(AtmosphericsManager), nameof(AtmosphericsManager.AtmosphericsNetworksTick), Type.EmptyTypes)
            ?? throw new MissingMethodException(typeof(AtmosphericsManager).FullName, nameof(AtmosphericsManager.AtmosphericsNetworksTick));
        try
        {
            patches.Patch(tick, prefix: new HarmonyMethod(typeof(TidePipeOverflow), nameof(BeforeIntake)));
            patches.Patch(networks, prefix: new HarmonyMethod(typeof(TidePipeOverflow), nameof(BeforeNetworks)));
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
        if (CanRelieve) Relieve(__instance);
        return false;
    }

    private static bool CanRelieve => GameManager.RunSimulation && GameManager.GameState == GameState.Running &&
        !WorldManager.IsGamePaused && WorldManager.CurrentWorldId == TidePlugin.WorldId && AtmosphereHelper.CanWriteAccess;

    // A pump can run later than its outlet in ThingAtmosphereTick. Check
    // again after all devices, before pressure-damage workers read the line.
    // Stay on the simulation thread so two networks can share one world cell.
    internal static void BeforeNetworks()
    {
        if (!CanRelieve) return;
        foreach (var thing in AtmosphericsManager.AtmosphericThings.Active())
            if (thing is FloorDrain drain && TideOverflowBuildable.IsEmitter(drain))
                Relieve(drain);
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
        if (liquid && TideSoil.Absorbs(world, grid))
            TideSoil.ClearWater(ref cell.GasMixture);
        bool gas = VentGas(pipe, cell);
        if (!liquid && !gas) return;
        pipe.UpdateCache();
        cell.UpdateCache();
        TideOverflowFeedback.Report(emitter, liquid, gas);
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

        // Reseat just below the limit, including when the turbine delivers
        // exactly to the threshold. Transfer limits the spill to real room
        // capacity, even if a large network needs to shed more than 20 L.
        double gap = Math.Min(1d, volume * .005d);
        return Math.Min(stored, stored - full + gap);
    }

    internal static bool Transfer(Atmosphere pipe, Atmosphere cell, double litres)
    {
        if (!(litres > 0d) || !double.IsFinite(litres) || !Ready(cell, Mode.World)) return false;
        litres = Math.Min(litres, ReleaseLitres(pipe));
        double drivingPressure = Math.Max(pipe.LiquidPressureOffset.ToDouble(), pipe.PressureGasses.ToDouble());
        if (!(litres > 0d && drivingPressure > cell.PressureGassesAndLiquids.ToDouble()))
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
        double pressure = pipe.PressureGasses.ToDouble();
        double backPressure = cell.PressureGassesAndLiquids.ToDouble();
        if (!double.IsFinite(pressure) || !double.IsFinite(backPressure) ||
            !(pressure > Math.Max(ReliefKPa, backPressure) + 1e-6d)) return false;

        var source = pipe.GasMixture;
        var target = cell.GasMixture;
        double available = source.GetTotalMolesGasses.ToDouble();
        double existing = target.GetTotalMolesGasses.ToDouble();
        var inside = pipe.GetGasVolume();
        var outside = cell.GetGasVolume();

        // Stop at 1 MPa, or earlier if the receiving space would equalize
        // with the line. Compression and mixture temperatures change during
        // discharge. Only gas travels, so liquid heat capacity stays put.
        var sample = source;
        var gas = sample.Remove(source.GetTotalMolesGasses, State.Gas);
        double heat = gas.TotalEnergy.ToDouble(), capacity = gas.HeatCapacity.ToDouble();
        double sourceHeat = source.TotalEnergy.ToDouble(), sourceCapacity = source.HeatCapacity.ToDouble();
        double targetHeat = target.TotalEnergy.ToDouble(), targetCapacity = target.HeatCapacity.ToDouble();
        double low = 0d, high = 1d;
        bool reachesLimit = false;
        for (int i = 0; i < 46; i++)
        {
            double fraction = (low + high) * .5d;
            double moved = available * fraction;
            var from = new TemperatureKelvin((sourceHeat - heat * fraction) / (sourceCapacity - capacity * fraction));
            var to = new TemperatureKelvin((targetHeat + heat * fraction) / (targetCapacity + capacity * fraction));
            double line = IdealGas.Pressure(new MoleQuantity(available - moved), from, inside).ToDouble();
            double outlet = IdealGas.Pressure(new MoleQuantity(existing + moved), to, outside).ToDouble();
            if (!double.IsFinite(line) || !double.IsFinite(outlet)) return false;
            if (line > Math.Max(ReliefKPa, outlet)) low = fraction;
            else
            {
                high = fraction;
                reachesLimit = line >= outlet;
            }
        }

        // Round towards the cap when reachable, otherwise stay on the
        // outward-flow side of pressure equilibrium.
        double moles = available * (reachesLimit ? high : low);
        if (!(moles > 0d && moles < available)) return false;
        target.Add(source.Remove(new MoleQuantity(moles), State.Gas), State.Gas);
        double remaining = IdealGas.Pressure(source.GetTotalMolesGasses, source.Temperature, inside).ToDouble();
        double finalOutlet = IdealGas.Pressure(target.GetTotalMolesGasses, target.Temperature, outside).ToDouble();
        // A tiny bleed into a large room loses precision when subtracting
        // the room's original contents. Both sides must still have changed.
        double removed = available - source.GetTotalMolesGasses.ToDouble();
        double added = target.GetTotalMolesGasses.ToDouble() - existing;
        if (!(remaining >= finalOutlet - 1e-8d && remaining < pressure && removed > 0d && added > 0d &&
            Math.Abs(removed - moles) <= moles * 1e-8d + available * 1e-14d &&
            Math.Abs(added - moles) <= moles * 1e-8d + existing * 1e-14d))
            return false;
        pipe.GasMixture = source;
        cell.GasMixture = target;
        cell.AtmosLifeState = AtmosLifeState.Active;
        return true;
    }

    public void Dispose() => patches.UnpatchSelf();
}
