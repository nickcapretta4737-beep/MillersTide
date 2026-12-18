using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Networking;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;
using Objects.Pipes;
using LiquidDrain = Objects.Electrical.LiquidDrain;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace MillersTide;

internal sealed class TideTidalTurbinePower : IDisposable
{
    private const Chemistry.GasType Water = Chemistry.GasType.Water;
    private const Chemistry.GasType PollutedWater = Chemistry.GasType.PollutedWater;
    private const double HighestOutletAboveTurbine = 0.51d;
    private const float MaximumReceiverFill = 0.90f;
    // A rounding remnant in the pipe must not show "Generating 0.0 W" or restart the rotor sound.
    private const double MinimumTransferLitres = 1e-6d;
    private const int MaximumNetworkMembers = 512;
    private static readonly object powerLock = new();
    private static readonly Dictionary<RadioscopicThermalGenerator, Generation> generators = new();
    private static readonly List<RadioscopicThermalGenerator> spentGenerators = new();
    private static readonly Dictionary<long, (TideTurbineReading Reading, long At)> readings = new();
    private static readonly List<long> expired = new();
    private readonly Harmony patches = new(TidePlugin.ModId + ".tidalturbine.power");

    private sealed class Generation
    {
        internal readonly CableNetwork Cable;
        internal double Joules;
        internal float Watts;

        internal Generation(CableNetwork cable) => Cable = cable;
    }

    private struct InletLimits
    {
        internal double MinSupplyHeight;
        internal bool HasTank;
        internal bool HasStoredWater;
        internal bool HasInlineTank;
        internal bool ClosedValve;
        internal Device Gate;
        internal PipeNetwork Upstream;
    }

    internal TideTidalTurbinePower()
    {
        var atmosphere = AccessTools.DeclaredMethod(typeof(Device), nameof(Device.OnAtmosphericTick), Type.EmptyTypes);
        var electricity = AccessTools.DeclaredMethod(typeof(ElectricityManager), nameof(ElectricityManager.ElectricityTick), Type.EmptyTypes);
        var output = AccessTools.DeclaredMethod(typeof(RadioscopicThermalGenerator),
            nameof(RadioscopicThermalGenerator.GetGeneratedPower), new[] { typeof(CableNetwork) });
        if (atmosphere == null || electricity == null || output == null)
            throw new MissingMethodException("Stationeers' tidal turbine simulation methods could not be found.");

        try
        {
            patches.Patch(atmosphere, postfix: new HarmonyMethod(typeof(TideTidalTurbinePower), nameof(AtmosphericTick)));
            patches.Patch(electricity, prefix: new HarmonyMethod(typeof(TideTidalTurbinePower), nameof(PrepareElectricityTick)),
                finalizer: new HarmonyMethod(typeof(TideTidalTurbinePower), nameof(FinishElectricityTick)));
            patches.Patch(output, prefix: new HarmonyMethod(typeof(TideTidalTurbinePower), nameof(GeneratedPower)));
        }
        catch
        {
            patches.UnpatchSelf();
            throw;
        }
    }

    private static bool IsTurbine(Device device) => device.PrefabName == TideTidalTurbineBuildable.StructureName;

    private static bool HostIsSimulating() => GameManager.RunSimulation && !NetworkManager.IsClient &&
        WorldManager.CurrentWorldId == TidePlugin.WorldId;

    private static bool IsBuilt(Device device) => device && !device.IsCursor && !device.IsBeingDestroyed &&
        !device.IsBroken && device.IsStructureCompleted;

    private static bool CableIsLive(CableNetwork cable) => cable != null && !cable.BeingDestroyed;

    private static bool RegisteredForPower(Device turbine, CableNetwork cable)
    {
        // Use the same list and lock that PowerTick.Initialise uses to collect providers.
        var devices = cable.PowerDeviceList;
        lock (devices) return devices.Contains(turbine);
    }

    internal static void CopyReadings(Dictionary<long, TideTurbineReading> result)
    {
        long cutoff = Stopwatch.GetTimestamp() - 4 * Stopwatch.Frequency;
        result.Clear();
        lock (powerLock)
        {
            foreach (var pair in readings)
                if (pair.Value.At >= cutoff)
                    result[pair.Key] = pair.Value.Reading;
                else
                    expired.Add(pair.Key);
            foreach (long id in expired) readings.Remove(id);
            expired.Clear();
        }
    }

    private static void AtmosphericTick(Device __instance)
    {
        if (__instance is not RadioscopicThermalGenerator turbine || !IsTurbine(turbine) || !HostIsSimulating() ||
            !turbine || turbine.IsCursor || turbine.IsBeingDestroyed)
            return;

        CableNetwork cable = turbine.PowerCableNetwork;
        double seconds = GameManager.GameTickSpeedSeconds;
        Atmosphere inlet = null, outlet = null;
        double joulesPerLitre = 0;
        bool overflow = false;
        TurbineState state = !IsBuilt(turbine) ? TurbineState.Unbuilt :
            turbine.GridController != GridController.World || turbine.Position.y >= PlanetaryAtmosphereSimulation.SpaceHeight
                ? TurbineState.OffWorld :
            !CableIsLive(cable) ? (GetLiquidPort(turbine, TideTidalTurbineBuildable.Inlet) == null &&
                GetLiquidPort(turbine, TideTidalTurbineBuildable.Outlet) == null ? TurbineState.Unconnected : TurbineState.Cable) :
            ResolveHead(turbine, out inlet, out outlet, out joulesPerLitre, out overflow);
        if (state == TurbineState.Running && !RegisteredForPower(turbine, cable))
            state = TurbineState.GridPending;
        double litres = 0;
        if (state == TurbineState.Running)
        {
            litres = MoveWater(inlet, outlet, seconds, overflow);
            if (!(litres > 0))
                state = WaterLitres(inlet.GasMixture) > 0 ? TurbineState.Full : TurbineState.Dry;
        }
        double generatedJoules = litres * joulesPerLitre;

        lock (powerLock)
        {
            if (turbine.ReferenceId > 0)
            {
                var reading = state == TurbineState.Running
                    ? new TideTurbineReading(state, (float)Math.Min(TideTidalHydraulics.MaximumWatts, generatedJoules / seconds),
                        (float)Math.Min(TideTidalHydraulics.LitresPerSecond, litres / seconds))
                    : new TideTurbineReading(state);
                readings[turbine.ReferenceId] = (reading, Stopwatch.GetTimestamp());
            }
            if (state != TurbineState.Running)
            {
                generators.Remove(turbine);
                return;
            }
            if (!generators.TryGetValue(turbine, out Generation generation) || generation.Cable != cable)
            {
                generation = new Generation(cable);
                generators[turbine] = generation;
            }
            // Bound the handoff between the native atmosphere and electricity ticks. A stopped grid cannot bank power.
            double maximumCredit = 2d * seconds * TideTidalHydraulics.MaximumWatts;
            generation.Joules = Math.Min(maximumCredit, generation.Joules + generatedJoules);
        }
    }

    private static TurbineState ResolveHead(RadioscopicThermalGenerator turbine, out Atmosphere inlet,
        out Atmosphere outlet, out double joulesPerLitre, out bool overflow)
    {
        inlet = null;
        outlet = null;
        joulesPerLitre = 0d;
        overflow = false;
        PipeNetwork inletPipe = GetLiquidPort(turbine, TideTidalTurbineBuildable.Inlet);
        PipeNetwork outletPipe = GetLiquidPort(turbine, TideTidalTurbineBuildable.Outlet);
        if (inletPipe == null) return TurbineState.Inlet;
        if (outletPipe == null) return TurbineState.Outlet;
        if (inletPipe == outletPipe) return TurbineState.Loop;
        if (!CanUseNetwork(inletPipe) || !CanUseNetwork(outletPipe)) return TurbineState.Pipes;

        inlet = inletPipe.Atmosphere;
        outlet = outletPipe.Atmosphere;
        if (!ValidPipeAtmosphere(inlet) || !ValidPipeAtmosphere(outlet) || ReferenceEquals(inlet, outlet))
            return TurbineState.Pipes;

        var source = new InletLimits { MinSupplyHeight = double.PositiveInfinity };
        var state = InspectInlet(turbine, inletPipe, ref source, allowGate: true);
        if (state != TurbineState.Running) return state;
        if (source.Upstream == outletPipe) return TurbineState.Loop;
        if (source.Upstream != null)
        {
            state = InspectInlet(turbine, source.Upstream, ref source, allowGate: false);
            if (state != TurbineState.Running) return state;
        }
        if (!source.HasTank) return source.ClosedValve ? TurbineState.Valve : TurbineState.Tank;
        if ((!source.HasStoredWater && !source.HasInlineTank) || !(WaterLitres(inlet.GasMixture) > 0))
            return TurbineState.Dry;

        state = InspectOutlet(turbine, outletPipe, inletPipe, source.Upstream, out double highestOutlet,
            out double receiverPressure, out overflow);
        if (state != TurbineState.Running) return state;
        double drop = source.MinSupplyHeight - highestOutlet;
        if (drop < TideTidalHydraulics.MinimumDropMetres) return TurbineState.Drop;

        double receiverKpa = Math.Max(receiverPressure, outlet.PressureGassesAndLiquids.ToDouble());
        double inletKpa = inlet.PressureGassesAndLiquids.ToDouble();
        joulesPerLitre = TideTidalHydraulics.JoulesPerLitre(drop, inletKpa, receiverKpa);
        return joulesPerLitre > 0d ? TurbineState.Running : TurbineState.Pressure;
    }

    private static PipeNetwork GetLiquidPort(Device device, int index)
    {
        if (device.OpenEnds == null || device.OpenEnds.Count <= index)
            return null;

        return device.OpenEnds[index]?.GetINetworkedPipe(true)?.PipeNetwork;
    }

    private static bool CanUseNetwork(PipeNetwork network) => network != null && !network.IsAwaitingEvent &&
        network.NetworkContentType == Pipe.ContentType.Liquid &&
        network.StructureList.Count + network.DeviceList.Count <= MaximumNetworkMembers;

    private static TurbineState InspectInlet(Device turbine, PipeNetwork network, ref InletLimits source, bool allowGate)
    {
        if (!CanUseNetwork(network))
            return TurbineState.Pipes;

        // The native map pools the water in a pipe segment. Count the lowest point that can actually feed it.
        foreach (var member in network.StructureList)
        {
            var thing = member?.GetAsThing;
            if (thing is FloorDrain intake && !TideOverflowBuildable.IsEmitter(intake))
            {
                double height = intake.Position.y;
                if (height <= TideSchedule.SeaLevel)
                    return TurbineState.IntakeTooLow;
                source.MinSupplyHeight = Math.Min(source.MinSupplyHeight, height);
            }
            else if (thing is Pipe pipe && IsInlineTank(pipe))
            {
                source.MinSupplyHeight = Math.Min(source.MinSupplyHeight, pipe.Position.y);
                source.HasTank = source.HasInlineTank = true;
            }
        }

        foreach (Device device in network.DeviceList)
        {
            if (!device || device == turbine || device == source.Gate || device is PipeAnalysizer)
                continue;

            if (device is Tank tank && IsWaterTank(tank, network))
            {
                source.MinSupplyHeight = Math.Min(source.MinSupplyHeight, tank.Position.y);
                source.HasTank = true;
                source.HasStoredWater |= WaterLitres(tank.InternalAtmosphere.GasMixture) > 0d;
            }
            else if (device is OneWayValve or OneWayValveLever)
            {
                // Both native one-way valves share DeviceInputOutput. Only the lever variant has an on/off state.
                if (device is OneWayValveLever && !device.OnOff)
                {
                    source.ClosedValve = true;
                    continue;
                }
                var check = (DeviceInputOutput)device;
                // Read head from its supply. Never move water through the valve ourselves.
                if (!allowGate || source.Gate != null || !IsBuilt(check) || check.Error == 1 ||
                    !check.IsInputValid || !check.IsOutputValid)
                    return TurbineState.Valve;
                if (check.OutputNetwork != network) return TurbineState.ValveReversed;
                if (check.InputNetwork == network) return TurbineState.Loop;
                if (!CanUseNetwork(check.InputNetwork)) return TurbineState.Valve;
                source.Gate = check;
                source.Upstream = check.InputNetwork;
            }
            else if (device is Valve valve)
            {
                if (!valve.OnOff || valve.Error == 1 || (valve.HasPowerState && !valve.Powered))
                {
                    source.ClosedValve = true;
                    continue;
                }

                if (!allowGate || source.Gate != null || !IsBuilt(valve) || valve.ConnectedPipeNetworks.Count != 2)
                    return TurbineState.Valve;

                var connected = valve.ConnectedPipeNetworks;
                PipeNetwork upstream = connected[0] == network ? connected[1] : connected[1] == network ? connected[0] : null;
                if (upstream == network || !CanUseNetwork(upstream))
                    return TurbineState.Valve;

                source.Gate = valve;
                source.Upstream = upstream;
            }
            else if (IsTurbine(device) && GetLiquidPort(device, TideTidalTurbineBuildable.Inlet) == network)
                continue;
            else
            {
                // Do not let pumps or other devices create an uphill return through native flat-pressure pipes.
                return TurbineState.SupplyDevice;
            }
        }
        return TurbineState.Running;
    }

    private static TurbineState InspectOutlet(Device turbine, PipeNetwork network, PipeNetwork inlet, PipeNetwork upstream,
        out double highest, out double receiverPressure, out bool overflow)
    {
        double turbineHeight = turbine.Position.y;
        highest = turbineHeight;
        receiverPressure = 0d;
        overflow = false;
        bool hasReceiver = false;
        var blocked = TurbineState.Receiver;
        foreach (var member in network.StructureList)
        {
            var thing = member?.GetAsThing;
            if (thing is FloorDrain drainPipe)
            {
                if (!TideOverflowBuildable.IsEmitter(drainPipe)) return TurbineState.WrongDrain;
                // The ordinary return cut-off is below the pop-up's opening
                // level. Leave it in force unless a usable overflow is fitted.
                if (drainPipe.IsStructureCompleted && !drainPipe.IsBroken && !drainPipe.IsBeingDestroyed &&
                    !drainPipe.IsCursor && drainPipe.HasOpenGrid && drainPipe.PipeNetwork == network)
                {
                    hasReceiver = true;
                    overflow = true;
                }
                else blocked = TurbineState.DrainBlocked;
            }
            if (thing is not Pipe pipe)
                continue;

            highest = Math.Max(highest, pipe.Position.y);
            hasReceiver |= IsInlineTank(pipe);
            // A passive drain can be mounted on a pipe without appearing in DeviceList.
            var cell = pipe.SmallCell;
            if (cell?.Device is PassiveLiquidDrain drain && cell.Pipe == pipe && IsBuilt(drain) &&
                drain.NetworkAtmosphere == network.Atmosphere)
            {
                if (drain.HasOpenGrid) hasReceiver = true;
                else blocked = TurbineState.DrainBlocked;
            }
        }

        foreach (Device device in network.DeviceList)
        {
            if (!device || device == turbine)
                continue;

            highest = Math.Max(highest, device.Position.y);
            if (device is Tank tank && IsWaterTank(tank, network))
            {
                receiverPressure = Math.Max(receiverPressure, tank.InternalAtmosphere.PressureGassesAndLiquids.ToDouble());
                hasReceiver = true;
            }
            else if (device is PassiveLiquidDrain passive && IsBuilt(passive) &&
                passive.NetworkAtmosphere == network.Atmosphere)
            {
                if (passive.HasOpenGrid) hasReceiver = true;
                else blocked = TurbineState.DrainBlocked;
            }
            else if (device is LiquidDrain active && IsBuilt(active) && active.ConnectedPipeNetwork == network)
            {
                if (!active.HasOpenGrid) blocked = TurbineState.DrainBlocked;
                else if (active.OnOff && active.Powered && active.Error != 1) hasReceiver = true;
                else blocked = TurbineState.DrainOff;
            }
            else if (device is VolumePump pump && IsBuilt(pump))
            {
                // The pump owns the downstream network and its native power cost.
                // Only fill the suction pipe. Never push liquid past the pump ourselves.
                bool reverse = pump.PumpDirection == VolumePumpFlowDirection.Left;
                var suction = reverse ? pump.OutputNetwork : pump.InputNetwork;
                var delivery = reverse ? pump.InputNetwork : pump.OutputNetwork;
                if (suction != network) blocked = TurbineState.PumpReversed;
                else if (delivery == null) blocked = TurbineState.PumpOutput;
                else if (delivery == network || delivery == inlet || delivery == upstream) return TurbineState.Loop;
                else if (!pump.OnOff || !pump.Powered || pump.Error == 1 || !(pump.OutputSetting > 0f))
                    blocked = TurbineState.PumpOff;
                else if (delivery.NetworkContentType != Pipe.ContentType.Liquid || !ValidPipeAtmosphere(delivery.Atmosphere))
                    blocked = TurbineState.PumpOutput;
                else hasReceiver = true;
            }
        }

        if (!hasReceiver) return blocked;
        return highest <= turbineHeight + HighestOutletAboveTurbine ? TurbineState.Running : TurbineState.Lift;
    }

    private static bool IsInlineTank(Pipe pipe) => pipe is StructureInLineTank or InLineTank;

    private static bool IsWaterTank(Tank tank, PipeNetwork network) => IsBuilt(tank) &&
        tank.ContentType == Pipe.ContentType.Liquid && tank.ConnectedPipeNetwork == network &&
        tank.InternalAtmosphere is { BeingDestroyed: false };

    private static bool ValidPipeAtmosphere(Atmosphere atmosphere) => atmosphere != null && !atmosphere.BeingDestroyed &&
        atmosphere.Mode == AtmosphereHelper.AtmosphereMode.Network;

    private static double WaterLitres(GasMixture mix)
    {
        double litres = LiquidLitres(mix, Water) + LiquidLitres(mix, PollutedWater);
        return litres >= MinimumTransferLitres ? litres : 0d;
    }

    private static double LiquidLitres(GasMixture mix, Chemistry.GasType type) =>
        mix.GetMoleValue(type).Quantity.ToDouble() * Mole.MolarVolume(type).ToDouble();

    private static double MoveWater(Atmosphere inlet, Atmosphere outlet, double seconds, bool overflow)
    {
        double outletVolume = outlet.Volume.ToDouble();
        double outletLimit = overflow ? TidePipeOverflow.LiquidLimit(outletVolume) :
            Math.Min(MaximumReceiverFill * outletVolume, outletVolume - Atmosphere.GetMinimumGasVolume(outlet.Mode).ToDouble());
        double available = WaterLitres(inlet.GasMixture);
        double litres = TideTidalHydraulics.TransferLitres(seconds, available,
            outletLimit - outlet.TotalVolumeLiquids.ToDouble());
        if (!(litres >= MinimumTransferLitres))
            return 0d;

        // Draw the same fraction of both water species. Native removal carries the
        // original heat and composition through the wheel, leaving other fluids alone.
        double fraction = litres / available;
        return Transfer(Water) + Transfer(PollutedWater);

        double Transfer(Chemistry.GasType type)
        {
            double moles = inlet.GasMixture.GetMoleValue(type).Quantity.ToDouble() * fraction;
            if (!(moles > 0d)) return 0d;
            GasMixture liquid = inlet.Remove(new MoleQuantity(moles), type);
            outlet.Add(liquid);
            return LiquidLitres(liquid, type);
        }
    }

    private static void PrepareElectricityTick()
    {
        lock (powerLock)
        {
            if (!HostIsSimulating())
            {
                generators.Clear();
                return;
            }

            double seconds = GameManager.GameTickSpeedSeconds;
            foreach (var entry in generators)
            {
                Generation generation = entry.Value;
                if (!IsBuilt(entry.Key) || !CableIsLive(generation.Cable) || entry.Key.PowerCableNetwork != generation.Cable)
                    generation.Joules = 0d;
                // The native power solver can query the offer more than once. Reserve each joule only once.
                generation.Watts = TideTidalHydraulics.ReserveWatts(ref generation.Joules, seconds);
            }
        }
    }

    private static bool GeneratedPower(RadioscopicThermalGenerator __instance, CableNetwork __0, ref float __result)
    {
        if (!IsTurbine(__instance))
            return true;

        __result = 0f;
        lock (powerLock)
        {
            if (generators.TryGetValue(__instance, out Generation generation) && generation.Cable == __0 &&
                IsBuilt(__instance) && CableIsLive(__0) && __instance.PowerCableNetwork == __0)
                __result = generation.Watts;
        }
        return false;
    }

    private static void FinishElectricityTick()
    {
        lock (powerLock)
        {
            foreach (var entry in generators)
            {
                entry.Value.Watts = 0f;
                if (!(entry.Value.Joules > 0d))
                    spentGenerators.Add(entry.Key);
            }
            foreach (RadioscopicThermalGenerator turbine in spentGenerators)
                generators.Remove(turbine);
            spentGenerators.Clear();
        }
    }

    internal static void Reset()
    {
        lock (powerLock)
        {
            generators.Clear();
            readings.Clear();
        }
    }

    public void Dispose()
    {
        patches.UnpatchSelf();
        Reset();
    }
}
