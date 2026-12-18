using System;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Networking;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Pipes;
using MillersTide;
using Objects.Electrical;
using Objects.Pipes;

const double rate = TideTidalHydraulics.LitresPerSecond;
const double maxWatts = TideTidalHydraulics.MaximumWatts;
const double fourMetreWatts = 900d;
const double supply = 30d * rate + 80d;
AssertClose(rate, 10d, "Rated flow is 10 L/s.");
AssertClose(maxWatts, 900d, "Rated output is 900 W.");
using var runtime = new TideTidalTurbinePower();
var readings = new Dictionary<long, TideTurbineReading>();
var cable = new CableNetwork();
var feed = NetworkWithWater(250);
var upstream = NetworkWithWater(25);
var receiver = NetworkWithWater(15);
var turbine = new RadioscopicThermalGenerator
{
    PrefabName = TideTidalTurbineBuildable.StructureName, Position = new(24), PowerCableNetwork = cable
};
cable.PowerDeviceList.Add(turbine);
turbine.OpenEnds.Add(null);
turbine.OpenEnds.Add(new Port(feed));
turbine.OpenEnds.Add(new Port(receiver));
feed.DeviceList.Add(turbine);
receiver.DeviceList.Add(turbine);
upstream.DeviceList.Add(TankAt(upstream, 36, water: 500));
upstream.StructureList.Add(new Member(new FloorDrain { Position = new(37) }));
var passive = new PassiveLiquidDrain { Position = new(23), NetworkAtmosphere = receiver.Atmosphere };
receiver.DeviceList.Add(passive);
var valve = new Valve { Position = new(25) };
valve.ConnectedPipeNetworks.AddRange([upstream, feed]);
upstream.DeviceList.Add(valve);
feed.DeviceList.Add(valve);

// A completed but isolated turbine, followed by an attached cable while registration is pending.
turbine.PowerCableNetwork = null;
turbine.OpenEnds[1].PipeNetwork = null;
turbine.OpenEnds[2].PipeNetwork = null;
CheckOutlet(TurbineState.Unconnected, "All three missing connections are identified on an isolated turbine.");
turbine.PowerCableNetwork = cable;
turbine.OpenEnds[1].PipeNetwork = feed;
turbine.OpenEnds[2].PipeNetwork = receiver;
valve.OnOff = true;
cable.PowerDeviceList.Clear();
CheckOutlet(TurbineState.GridPending, "An unregistered turbine cannot spend water on a live cable.");
cable.PowerDeviceList.Add(turbine);
feed.IsAwaitingEvent = true;
CheckOutlet(TurbineState.Pipes, "A pending liquid network is not misreported as a missing pipe.");
feed.IsAwaitingEvent = false;
receiver.IsAwaitingEvent = true;
CheckOutlet(TurbineState.Pipes, "A pending downstream network cannot move water.");
receiver.IsAwaitingEvent = false;
passive.HasOpenGrid = false;
CheckOutlet(TurbineState.DrainBlocked, "A blocked passive drain cannot receive water.");
passive.HasOpenGrid = true;
passive.NetworkAtmosphere = feed.Atmosphere;
CheckOutlet(TurbineState.Receiver, "A stale passive drain registration cannot receive water.");
passive.NetworkAtmosphere = receiver.Atmosphere;

upstream.DeviceList.Remove(valve);
feed.DeviceList.Remove(valve);
var check = new OneWayValve { InputNetwork = upstream, OutputNetwork = feed };
feed.DeviceList.Add(check);
upstream.DeviceList.Add(check);
CheckOutlet(TurbineState.Running, "A one-way valve from a raised tank to blue allows generation.");
AssertClose(Litres(upstream), 25, "Only inlet water downstream of the one-way valve moved.");
check.InputNetwork = feed;
check.OutputNetwork = upstream;
CheckOutlet(TurbineState.ValveReversed, "A reversed one-way valve cannot produce head.");
check.InputNetwork = receiver;
check.OutputNetwork = feed;
CheckOutlet(TurbineState.Loop, "A one-way valve connected to the amber pipe is blocked.");
check.InputNetwork = feed;
CheckOutlet(TurbineState.Loop, "A one-way valve with both sides on blue is blocked.");
check.InputNetwork = null;
CheckOutlet(TurbineState.Valve, "An unconnected one-way valve cannot generate.");
check.InputNetwork = upstream;
check.IsStructureCompleted = false;
CheckOutlet(TurbineState.Valve, "An unfinished one-way valve cannot generate.");
check.IsStructureCompleted = true;
feed.DeviceList.Add(valve);
CheckOutlet(TurbineState.Valve, "Two simultaneous inlet gates cannot generate.");
feed.DeviceList.Remove(check);
upstream.DeviceList.Remove(check);
feed.DeviceList.Remove(valve);
var lever = new OneWayValveLever { InputNetwork = upstream, OutputNetwork = feed };
feed.DeviceList.Add(lever);
upstream.DeviceList.Add(lever);
CheckOutlet(TurbineState.Valve, "A closed one-way lever keeps water in the pipe below it.");
lever.OnOff = true;
CheckOutlet(TurbineState.Running, "The lever variant feeds blue only when open.");
lever.InputNetwork = feed;
lever.OutputNetwork = upstream;
CheckOutlet(TurbineState.ValveReversed, "A backward one-way lever cannot supply head.");
lever.InputNetwork = upstream;
lever.OutputNetwork = feed;
upstream.IsAwaitingEvent = true;
CheckOutlet(TurbineState.Valve, "A rebuilding upstream network is not a usable flow path.");
upstream.IsAwaitingEvent = false;
feed.Atmosphere.GasMixture = Water(0);
CheckOutlet(TurbineState.Dry, "The turbine cannot pull through a one-way valve into an empty blue line.");
AssertClose(Litres(upstream), 25, "An empty blue line leaves upstream water for the native valve to move.");
feed.DeviceList.Remove(lever);
upstream.DeviceList.Remove(lever);
upstream.DeviceList.Add(valve);
valve.OnOff = false;
// GameManager runs the atmospheric and electricity ticks at 500 ms intervals.
// Two frames above the turbine, water already in a 600 L inline store and a separate receiver.
feed.StructureList.Add(new Member(new StructureInLineTank { Position = new(28) }));
feed.Atmosphere.GasMixture = Water(600);
receiver.Atmosphere.GasMixture = Water(0);
passive.HasOpenGrid = false;
receiver.StructureList.Add(new Member(new InLineTank { Position = new(22) }));
GameManager.GameTickSpeedSeconds = 0.5f;
double offeredJoules = 0;
for (int tick = 0; tick < 120; tick++)
{
    Flow();
    ExpectReading(TurbineState.Running, 900, 10);
    Tick("PrepareElectricityTick");
    offeredJoules += Offered(cable) * GameManager.GameTickSpeedSeconds;
    Tick("FinishElectricityTick");
}
AssertClose(offeredJoules, 54000, "At native 500 ms ticks a 600 L reservoir offers 54 kJ over one minute.");
AssertClose(Litres(receiver), 600, "A separate lower tank can receive the full supply alongside a blocked drain.");
AssertClose(Litres(feed), 0, "The supply empties after one minute.");
Flow();
ExpectReading(TurbineState.Dry);
Tick("PrepareElectricityTick");
AssertClose(Offered(cable), 0, "A rounding remnant at the end of a full run reports dry and yields no offer.");
Tick("FinishElectricityTick");
feed.Atmosphere.GasMixture = Water(10);
receiver.Atmosphere.GasMixture = Water(0.90f * receiver.Atmosphere.Volume.ToDouble() - 1e-9);
CheckOutlet(TurbineState.Full, "Residual capacity below a microlitre does not restart the turbine.");
feed.Atmosphere.GasMixture = new GasMixture(1 / .018, 200, 9 / .020, 2700, 17);
receiver.Atmosphere.GasMixture = Water(0);
CheckOutlet(TurbineState.Running, "Clean and polluted water share one 10 L/s allowance.");
var seawater = receiver.Atmosphere.GasMixture;
AssertClose(seawater.WaterMoles * .018, .5, "A 5 L draw of seawater delivers half a litre of clean water.");
AssertClose(seawater.PollutedMoles * .020, 4.5, "A 5 L draw retains all 4.5 litres of pollution.");
AssertClose(seawater.ThermalJoules, 100, "Clean water carries its native heat.");
AssertClose(seawater.PollutedJoules, 1350, "Polluted water carries its native heat.");
CheckOutlet(TurbineState.Running, "The remaining seawater generates at the same rate.");
CheckOutlet(TurbineState.Dry, "Unrelated liquids cannot generate power.");
AssertClose(feed.Atmosphere.GasMixture.OtherLitres, 17, "Other liquids remain in the supply.");
AssertClose(receiver.Atmosphere.GasMixture.PollutedJoules, 2700, "No heat is lost when emptying the polluted supply.");
feed.Atmosphere.GasMixture = new GasMixture(0, 0, 5 / .020, 1200);
CheckOutlet(TurbineState.Running, "Polluted water alone can turn the wheel.");
AssertClose(receiver.Atmosphere.GasMixture.WaterMoles * .018, 1, "The wheel cannot purify polluted water.");
GameManager.GameTickSpeedSeconds = 1;
feed.DeviceList.Add(valve);
feed.StructureList.Clear();
receiver.StructureList.Clear();
passive.HasOpenGrid = true;
feed.Atmosphere.GasMixture = Water(250);
receiver.Atmosphere.GasMixture = Water(15);
TideTidalTurbinePower.Reset();
ExpectReading(TurbineState.Waiting);
Flow();
ExpectReading(TurbineState.Valve);
AssertClose(Litres(feed), 250, "Closed valve saves water even when the pipe below it is full.");
valve.OnOff = true;
Flow();
ExpectReading(TurbineState.Running, maxWatts, rate);
AssertClose(Litres(feed), 250 - rate, "Open valve enables full gravity flow.");
AssertClose(Litres(receiver), 15 + rate, "The native outlet receives exactly the inlet's water.");
AssertClose(feed.Atmosphere.GasMixture.ThermalJoules + receiver.Atmosphere.GasMixture.ThermalJoules, 2650,
    "Transfer conserves the water's thermal energy.");
Tick("PrepareElectricityTick");
AssertClose(Offered(cable), maxWatts, "Maximum head supplies no more than the rated power.");
AssertClose(Offered(cable), maxWatts, "Native repeated queries get the same offer.");
AssertClose(Offered(new CableNetwork()), 0, "Offer is restricted to the turbine's output cable.");
Tick("FinishElectricityTick");
Tick("PrepareElectricityTick");
AssertClose(Offered(cable), 0, "A previous transfer cannot supply a second solve.");
Tick("FinishElectricityTick");

NetworkManager.IsClient = true;
Flow();
AssertClose(Litres(feed), 250 - rate, "Clients do not mutate fluid.");
NetworkManager.IsClient = false;

turbine.Position = new(1650);
Flow();
ExpectReading(TurbineState.OffWorld);
AssertClose(Litres(feed), 250 - rate, "The turbine cannot use surface gravity in orbit.");
turbine.Position = new(24);

var lowTank = TankAt(upstream, 25, water: 500);
upstream.DeviceList.Add(lowTank);
Flow();
ExpectReading(TurbineState.Drop);
AssertClose(Litres(feed), 250 - rate, "A large low tank cannot borrow head from a higher tank.");
upstream.DeviceList.Remove(lowTank);

upstream.StructureList.Add(new Member(new FloorDrain { Position = new(15) }));
Flow();
ExpectReading(TurbineState.IntakeTooLow);
AssertClose(Litres(feed), 250 - rate, "A low ocean inlet cannot keep a high tank supplied for free.");
upstream.StructureList.RemoveAt(1);

upstream.DeviceList.Add(new Device { Position = new(36), PrefabName = "Liquid pump" });
Flow();
ExpectReading(TurbineState.SupplyDevice);
AssertClose(Litres(feed), 250 - rate, "A game pump on the source branch cannot establish a recirculation loop.");
upstream.DeviceList.RemoveAt(2);

turbine.OpenEnds[2].PipeNetwork = feed;
Flow();
ExpectReading(TurbineState.Loop);
AssertClose(Litres(feed), 250 - rate, "The same pipe network cannot be both inlet and outlet.");
turbine.OpenEnds[2].PipeNetwork = upstream;
Flow();
ExpectReading(TurbineState.Loop);
AssertClose(Litres(feed), 250 - rate, "An open valve cannot form a return path to the intake.");
turbine.OpenEnds[2].PipeNetwork = receiver;

receiver.StructureList.Add(new Member(new Pipe { Position = new(28) }));
Flow();
ExpectReading(TurbineState.Lift);
AssertClose(Litres(feed), 250 - rate, "The outlet cannot lift water uphill.");
receiver.StructureList.Clear();

receiver.Atmosphere.PressureGassesAndLiquids = new(400);
Flow();
ExpectReading(TurbineState.Pressure);
AssertClose(Litres(feed), 250 - rate, "Blocked by receiver pressure.");
receiver.Atmosphere.PressureGassesAndLiquids = new(0);

receiver.Atmosphere.GasMixture = Water(899.75);
Flow();
ExpectReading(TurbineState.Running, 22.5, .25);
// The native safe-fill constant is a float, so this may differ by hundredths of a millilitre.
AssertClose(Litres(feed), 249.75 - rate, "The last partial litre uses only the available outlet volume.");
Tick("PrepareElectricityTick");
AssertClose(Offered(cable), 22.5, "Electrical output scales with actual transported water.");
Tick("FinishElectricityTick");
Flow();
ExpectReading(TurbineState.Full);
AssertClose(Litres(feed), 249.75 - rate, "Full outlet stops the transfer.");

// A native pipe-mounted drain reads its own SmallCell's pipe. It need not
// appear as an end-connected device on the receiver network.
receiver.Atmosphere.GasMixture = Water(10);
receiver.DeviceList.Remove(passive);
var pipe = new Pipe { Position = new(23) };
receiver.StructureList.Add(new Member(pipe));
CheckOutlet(TurbineState.Receiver, "A bare return pipe is not a drain.");
pipe.SmallCell = new() { Pipe = pipe, Device = passive };
passive.HasOpenGrid = false;
CheckOutlet(TurbineState.DrainBlocked, "A pipe-mounted drain must discharge into an open cell.");
passive.HasOpenGrid = true;
CheckOutlet(TurbineState.Running, "A passive drain mounted directly on the outlet pipe accepts water.");
passive.NetworkAtmosphere = feed.Atmosphere;
CheckOutlet(TurbineState.Receiver, "A mounted drain on a different atmosphere cannot accept water.");
passive.NetworkAtmosphere = receiver.Atmosphere;
pipe.SmallCell.Pipe = new Pipe();
CheckOutlet(TurbineState.Receiver, "A stale mount on a different pipe cannot accept water.");
pipe.SmallCell.Pipe = pipe;
passive.IsStructureCompleted = false;
CheckOutlet(TurbineState.Receiver, "A disassembled passive drain is not an outlet.");
receiver.StructureList.Clear();

var active = new LiquidDrain { Position = new(23), ConnectedPipeNetwork = receiver, Powered = true, OnOff = true };
receiver.DeviceList.Add(active);
active.HasOpenGrid = false;
CheckOutlet(TurbineState.DrainBlocked, "A powered outlet blocked by a solid cannot receive water.");
active.HasOpenGrid = true;
CheckOutlet(TurbineState.Running, "A completed Active Liquid Outlet on the return accepts water.");
active.OnOff = false;
CheckOutlet(TurbineState.DrainOff, "A switched-off Active Liquid Outlet cannot accept water.");
active.OnOff = true;
active.Powered = false;
CheckOutlet(TurbineState.DrainOff, "An unpowered Active Liquid Outlet cannot accept water.");
active.Powered = true;
active.ConnectedPipeNetwork = feed;
CheckOutlet(TurbineState.Receiver, "An active outlet connected to another network cannot accept water.");
active.ConnectedPipeNetwork = receiver;
active.IsStructureCompleted = false;
CheckOutlet(TurbineState.Receiver, "A disassembled active outlet cannot accept water.");
active.IsStructureCompleted = true;
receiver.StructureList.Add(new Member(new FloorDrain { Position = new(23) }));
CheckOutlet(TurbineState.WrongDrain, "A Passive Liquid Inlet cannot feed the return even alongside an active outlet.");
receiver.StructureList.Clear();
receiver.DeviceList.Remove(active);

var overflow = new FloorDrain { Emitter = true, PipeNetwork = receiver, Position = new(23) };
receiver.StructureList.Add(new Member(overflow));
overflow.HasOpenGrid = false;
CheckOutlet(TurbineState.DrainBlocked, "A blocked pop-up cannot receive the return.");
overflow.HasOpenGrid = true;
var savedReturn = receiver.Atmosphere.GasMixture;
receiver.Atmosphere.GasMixture = Water(940);
CheckOutlet(TurbineState.Running, "A pop-up allows the line to fill above the usual 90% return limit.");
receiver.Atmosphere.GasMixture = Water(990);
Flow();
ExpectReading(TurbineState.Running, 890.1, 9.89);
AssertClose(Litres(receiver), TidePipeOverflow.LiquidLimit(receiver.Atmosphere.Volume.ToDouble()),
    "The return only fills to its pop-up threshold, including partial flow.");
Tick("PrepareElectricityTick");
Tick("FinishElectricityTick");
CheckOutlet(TurbineState.Full, "A full pop-up return must spill before the turbine can send more.");
receiver.Atmosphere.GasMixture = savedReturn;
receiver.StructureList.Clear();

// A pump may draw from the amber side. Its delivery line must be independent
// of the supply tank, including the segment on the other side of a valve.
var discharge = NetworkWithWater(0);
var pump = new VolumePump
{
    Position = new(23), InputNetwork = receiver, OutputNetwork = discharge, OnOff = true, Powered = true
};
receiver.DeviceList.Add(pump);
CheckOutlet(TurbineState.Running, "A running volume pump can take suction from the amber return.");
var analyzer = new PipeAnalysizer { Position = new(25) };
var measuredPipe = new Pipe { Position = analyzer.Position };
measuredPipe.SmallCell = analyzer.SmallCell = new() { Pipe = measuredPipe, Device = analyzer };
feed.StructureList.Add(new Member(measuredPipe));
feed.DeviceList.Add(analyzer);
CheckOutlet(TurbineState.Running, "A pipe analyzer on the blue line allows generation.");
feed.DeviceList.Remove(analyzer);
feed.StructureList.Clear();
AssertClose(Litres(discharge), 0, "The turbine leaves pumping to the native pump.");
pump.OutputNetwork = null;
CheckOutlet(TurbineState.PumpOutput, "A disconnected pump discharge cannot accept water.");
pump.OutputNetwork = receiver;
CheckOutlet(TurbineState.Loop, "A pump with both ports on amber cannot accept water.");
pump.OutputNetwork = upstream;
CheckOutlet(TurbineState.Loop, "A pump returning to the tank above a valve cannot generate power.");
pump.OutputNetwork = feed;
CheckOutlet(TurbineState.Loop, "A pump returning to the blue feed cannot generate power.");
pump.OutputNetwork = discharge;
discharge.NetworkContentType = Pipe.ContentType.Gas;
CheckOutlet(TurbineState.PumpOutput, "The pump needs a liquid discharge network.");
discharge.NetworkContentType = Pipe.ContentType.Liquid;
pump.Powered = false;
CheckOutlet(TurbineState.PumpOff, "An unpowered pump is not an outlet.");
pump.Powered = true;
pump.OnOff = false;
CheckOutlet(TurbineState.PumpOff, "A switched-off pump is not an outlet.");
pump.OnOff = true;
pump.OutputSetting = 0;
CheckOutlet(TurbineState.PumpOff, "A zero-flow pump is not an outlet.");
pump.OutputSetting = 1;
pump.Error = 1;
CheckOutlet(TurbineState.PumpOff, "A faulted pump is not an outlet.");
pump.Error = 0;
pump.IsStructureCompleted = false;
CheckOutlet(TurbineState.Receiver, "An unfinished pump is not an outlet.");
pump.IsStructureCompleted = true;
pump.InputNetwork = discharge;
pump.OutputNetwork = receiver;
CheckOutlet(TurbineState.PumpReversed, "A pump pushing into the turbine cannot generate power.");
receiver.DeviceList.Remove(pump);
var turbo = new TurboVolumePump
{
    Position = new(23), InputNetwork = discharge, OutputNetwork = receiver, Powered = true,
    OnOff = true, PumpDirection = VolumePumpFlowDirection.Left
};
receiver.DeviceList.Add(turbo);
CheckOutlet(TurbineState.Running, "A reversed turbo pump can draw from amber through its nominal output port.");
turbo.PumpDirection = VolumePumpFlowDirection.Right;
CheckOutlet(TurbineState.PumpReversed, "Switching the turbo pump to push into amber stops generation.");
receiver.DeviceList.Remove(turbo);

// Reproduce a full tank two frames above the turbine and an active pump
// downstream. Simulate the pump and the broken discharge pipe independently.
feed.DeviceList.Remove(valve);
Flow();
ExpectReading(TurbineState.Tank);
feed.DeviceList.Add(TankAt(feed, 28, water: 500));
feed.Atmosphere.GasMixture = Water(0);
Flow();
ExpectReading(TurbineState.Dry);
feed.Atmosphere.GasMixture = Water(supply);
receiver.Atmosphere.Volume = new(20);
receiver.Atmosphere.GasMixture = Water(0);
pump.InputNetwork = receiver;
pump.OutputNetwork = discharge;
receiver.DeviceList.Add(pump);
double spilled = 0, delivered = 0;
pump.OutputSetting = (float)rate;
for (int second = 0; second < 30; second++)
{
    Flow();
    ExpectReading(TurbineState.Running, fourMetreWatts, rate);
    Tick("PrepareElectricityTick");
    delivered += Offered(cable);
    Tick("FinishElectricityTick");
    if (Litres(discharge) != 0 || Math.Abs(Litres(receiver) - rate) > .001)
        throw new InvalidOperationException("Water must first arrive in amber, never across the pump.");
    discharge.Atmosphere.Add(receiver.Atmosphere.Remove(new MoleQuantity(rate / .018), Chemistry.GasType.Water));
    spilled += Litres(discharge);
    discharge.Atmosphere.GasMixture = Water(0);
}
AssertClose(spilled, 30 * rate, $"The pump releases {spilled:F1} L through the broken discharge in 30 seconds.");
AssertClose(Litres(feed), supply - 30 * rate, "Water leaving the inlet matches the amount discharged.");
AssertClose(delivered, 30 * fourMetreWatts, $"A 4 m drop supplies {delivered / 30:F2} W through the 30-second run.");
for (int second = 0; second < 21; second++)
{
    Flow();
    Tick("PrepareElectricityTick");
    if (second >= Math.Ceiling(18d / rate) && Offered(cable) > .001f)
        throw new InvalidOperationException("A full pump line continued generating.");
    if (second >= Math.Ceiling(18d / rate)) ExpectReading(TurbineState.Full);
    Tick("FinishElectricityTick");
}
AssertClose(Litres(receiver), 18, "A pump that removes nothing stalls at the 90 percent pipe limit.");
AssertClose(Litres(feed), supply - 30 * rate - 18, "The turbine stops drawing from the tank when amber fills.");
AssertClose(Litres(discharge), 0, "No water appears beyond the idle pump.");

// A pump clearing just 1 L per half-second limits sustained flow to 2 L/s.
// Start with an already full return to exclude water used to prime the pipe.
GameManager.GameTickSpeedSeconds = 0.5f;
pump.OutputSetting = 1f;
double initial = Litres(feed);
double energy = 0;
for (int step = 0; step < 20; ++step)
{
    receiver.Atmosphere.Remove(new MoleQuantity(1d / .018), Chemistry.GasType.Water);
    Flow();
    ExpectReading(TurbineState.Running, 180, 2);
    Tick("PrepareElectricityTick");
    energy += Offered(cable) * GameManager.GameTickSpeedSeconds;
    Tick("FinishElectricityTick");
}
AssertClose(initial - Litres(feed), 20, "A slow pump only allows 20 L to pass in 10 seconds.");
AssertClose(energy / 10d, 180, "At 2 L/s and 4 m the turbine supplies 180 W.");
GameManager.GameTickSpeedSeconds = 1f;
pump.OutputSetting = (float)rate;

turbine.IsStructureCompleted = false;
Flow();
ExpectReading(TurbineState.Unbuilt);
turbine.IsStructureCompleted = true;
turbine.PowerCableNetwork = null;
Flow();
ExpectReading(TurbineState.Cable);
turbine.PowerCableNetwork = cable;
turbine.OpenEnds[1].PipeNetwork = null;
Flow();
ExpectReading(TurbineState.Inlet);
turbine.OpenEnds[1].PipeNetwork = feed;
turbine.OpenEnds[2].PipeNetwork = null;
Flow();
ExpectReading(TurbineState.Outlet);
turbine.OpenEnds[2].PipeNetwork = receiver;
receiver.Atmosphere.BeingDestroyed = true;
Flow();
ExpectReading(TurbineState.Pipes);
receiver.Atmosphere.BeingDestroyed = false;
receiver.Atmosphere.GasMixture = Water(0);
Flow();
ExpectReading(TurbineState.Running, fourMetreWatts, rate);
TideTidalTurbinePower.Reset();
ExpectReading(TurbineState.Waiting);
Tick("PrepareElectricityTick");
AssertClose(Offered(cable), 0, "A world reset clears turbine readings and unused power.");
Tick("FinishElectricityTick");
NetworkManager.IsClient = true;
Flow();
ExpectReading(TurbineState.Waiting);
NetworkManager.IsClient = false;
Console.WriteLine("PASS Stopped reasons and waiting for host.");

// Two units share a 6 L supply. The 500 ms tick leaves just 1 L for the second unit.
GameManager.GameTickSpeedSeconds = 0.5f;
feed.Atmosphere.GasMixture = Water(6);
receiver.Atmosphere.GasMixture = Water(0);
receiver.DeviceList.Remove(pump);
receiver.StructureList.Add(new Member(new InLineTank { Position = new(22) }));
var secondUnit = new RadioscopicThermalGenerator
{
    PrefabName = turbine.PrefabName, ReferenceId = turbine.ReferenceId + 1,
    Position = turbine.Position, PowerCableNetwork = cable
};
secondUnit.OpenEnds.AddRange([null, new Port(feed), new Port(receiver)]);
feed.DeviceList.Add(secondUnit);
receiver.DeviceList.Add(secondUnit);
cable.PowerDeviceList.Add(secondUnit);
Flow();
Tick("AtmosphericTick", secondUnit);
TideTidalTurbinePower.CopyReadings(readings);
if (readings.Count != 2) throw new InvalidOperationException("Expected a separate reading per turbine.");
AssertClose(readings[turbine.ReferenceId].Flow, 10, "First turbine reports its own full flow.");
AssertClose(readings[secondUnit.ReferenceId].Flow, 2, "Second turbine reports its own remaining flow.");
AssertClose(Litres(receiver), 6, "Two turbines cannot duplicate the last water in a shared supply.");
Tick("PrepareElectricityTick");
AssertClose(Offered(cable), 900, "First turbine offers full power for its 5 L.");
AssertClose(Offered(cable, secondUnit), 180, "Second turbine offers power for its own 1 L.");
Tick("FinishElectricityTick");
AssertClose(Offered(cable, secondUnit), 0, "No offered watts persist after the native solve.");
TideTidalTurbinePower.Reset();

feed.Atmosphere.GasMixture = Water(10);
receiver.Atmosphere.GasMixture = Water(0);
GameManager.RunSimulation = false;
Flow();
ExpectReading(TurbineState.Waiting);
GameManager.RunSimulation = true;
WorldManager.CurrentWorldId = "another";
Flow();
ExpectReading(TurbineState.Waiting);
WorldManager.CurrentWorldId = TidePlugin.WorldId;
AssertClose(Litres(feed), 10, "Paused or unrelated worlds cannot transfer water.");
Flow();
ExpectReading(TurbineState.Running, maxWatts, rate);
var replacement = new CableNetwork();
replacement.PowerDeviceList.Add(turbine);
turbine.PowerCableNetwork = replacement;
Tick("PrepareElectricityTick");
AssertClose(Offered(cable), 0, "Disconnecting after transfer cancels the original grid offer.");
AssertClose(Offered(replacement), 0, "A replacement cable cannot claim earlier energy.");
Tick("FinishElectricityTick");
turbine.PowerCableNetwork = cable;
CheckOutlet(TurbineState.Running, "Reconnecting the original cable resumes normal generation.");
TideTidalTurbinePower.Reset();

AssertClose(TideTidalHydraulics.JoulesPerLitre(2, 0, 0) * rate, 152.541, "One frame keeps its original 152.54 W output.");
double belowFull = TideTidalHydraulics.JoulesPerLitre(3.99, 0, 0) * rate;
if (!(belowFull > 0 && belowFull < maxWatts))
    throw new InvalidOperationException("A 3.99 m drop must remain below full power.");
foreach (double drop in new[] { 4d, 4.01d, 6d, 12d, 20d })
    AssertClose(TideTidalHydraulics.JoulesPerLitre(drop, 0, 0) * rate, 900, $"A clear {drop} m drop supplies 900 W at 10 L/s.");
double restricted = TideTidalHydraulics.JoulesPerLitre(4, 0, 10) * rate;
if (!(restricted > 0 && restricted < maxWatts))
    throw new InvalidOperationException("Backpressure should still reduce output at a two-frame drop.");
AssertClose(TideTidalHydraulics.JoulesPerLitre(400, 200, 0), 90, "Extreme height and inlet pressure do not raise the cap.");
AssertClose(TideTidalHydraulics.JoulesPerLitre(6, 0, 100), 0, "Backpressure dissipates available head.");

Tank TankAt(PipeNetwork network, float y, double water) => new()
{
    Position = new(y), ConnectedPipeNetwork = network,
    InternalAtmosphere = new Atmosphere { Mode = AtmosphereHelper.AtmosphereMode.Thing, GasMixture = Water(water) }
};
static PipeNetwork NetworkWithWater(double litres)
{
    var network = new PipeNetwork();
    network.Atmosphere.GasMixture = Water(litres);
    return network;
}
static GasMixture Water(double litres) => new(litres / 0.018, litres * 10d);
static double Litres(PipeNetwork network) => network.Atmosphere.TotalVolumeLiquids.Value;
void Flow() => Tick("AtmosphericTick", turbine);
void ExpectReading(TurbineState expected, double watts = 0, double flow = 0)
{
    TideTidalTurbinePower.CopyReadings(readings);
    if (expected == TurbineState.Waiting)
    {
        if (readings.Count != 0) throw new InvalidOperationException("Stale reading while awaiting the host.");
        return;
    }
    if (!readings.TryGetValue(turbine.ReferenceId, out var reading) || readings.Count != 1 ||
        reading.State != expected || !reading.Valid || string.IsNullOrWhiteSpace(reading.Describe()) ||
        Math.Abs(reading.Watts - watts) > .005 || Math.Abs(reading.Flow - flow) > .001)
        throw new InvalidOperationException($"Expected {expected}, {watts} W, {flow} L/s. Received {reading}.");
}
void CheckOutlet(TurbineState state, string description)
{
    bool runs = state == TurbineState.Running;
    double beforeIn = Litres(feed), beforeOut = Litres(receiver);
    Flow();
    ExpectReading(state, runs ? maxWatts : 0, runs ? rate : 0);
    Tick("PrepareElectricityTick");
    double litres = runs ? rate * GameManager.GameTickSpeedSeconds : 0d;
    if (Math.Abs(beforeIn - Litres(feed) - litres) > .001 || Math.Abs(Litres(receiver) - beforeOut - litres) > .001)
        throw new InvalidOperationException(description + " Unexpected water transfer.");
    AssertClose(Offered(cable), runs ? maxWatts : 0, description);
    Tick("FinishElectricityTick");
}
float Offered(CableNetwork network, RadioscopicThermalGenerator unit = null)
{
    object[] args = [unit ?? turbine, network, 0f];
    Tick("GeneratedPower", args);
    return (float)args[2];
}
static void Tick(string method, params object[] args) => typeof(TideTidalTurbinePower)
    .GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, args);
static void AssertClose(double actual, double expected, string description)
{
    if (!double.IsFinite(actual) || Math.Abs(actual - expected) > 0.005d)
        throw new InvalidOperationException($"{description} Expected {expected}, got {actual}.");
    Console.WriteLine("PASS " + description);
}
