namespace MillersTide;

internal enum TurbineState
{
    Waiting, Running, Unbuilt, OffWorld, Cable, Inlet, Outlet, Loop, Pipes, Valve, IntakeTooLow,
    SupplyDevice, Tank, Dry, Receiver, WrongDrain, Lift, Drop, Pressure, Full,
    PumpOff, PumpReversed, PumpOutput, DrainOff, Unconnected, GridPending, ValveReversed, DrainBlocked,
    CableFacing // Local placement hint, never accepted as a host sample.
}

// Derived from the actual transfer on the host. Never use a client reading to drive the simulation.
internal readonly record struct TideTurbineReading(TurbineState State, float Watts = 0, float Flow = 0)
{
    internal bool Valid => State > TurbineState.Waiting && State <= TurbineState.DrainBlocked &&
        (State == TurbineState.Running
            ? Watts > 0 && Watts <= TideTidalHydraulics.MaximumWatts && Flow > 0 && Flow <= TideTidalHydraulics.LitresPerSecond
            : Watts == 0 && Flow == 0);

    internal string Describe() => State switch
    {
        TurbineState.Running => $"Generating {Watts:0.0} W  •  {Flow:0.00} L/s",
        TurbineState.Unbuilt => "Finish construction or repair the turbine",
        TurbineState.OffWorld => "Requires surface gravity",
        TurbineState.Unconnected => "Connect front floor cable, blue supply and amber return",
        TurbineState.GridPending => "Waiting for grid connection. Check front cable",
        TurbineState.Cable => "Connect a cable to the front floor socket",
        TurbineState.CableFacing => "Turn the floor cable toward the front socket",
        TurbineState.Inlet => "Connect liquid pipe to the blue inlet",
        TurbineState.Outlet => "Connect liquid pipe to the amber outlet",
        TurbineState.Loop => "Separate the supply and return pipes",
        TurbineState.Pipes => "Waiting for liquid networks",
        TurbineState.Valve => "Use one open valve between the tank and blue inlet",
        TurbineState.ValveReversed => "Point the one-way valve toward the blue inlet",
        TurbineState.DrainBlocked => "Move the outlet drain to an open cell",
        TurbineState.IntakeTooLow => "Raise the water intake above sea level",
        TurbineState.SupplyDevice => "Remove the pump or extra device on the blue line",
        TurbineState.Tank => "Connect an elevated liquid tank",
        TurbineState.Dry => "No liquid water reaching the blue inlet",
        TurbineState.Receiver => "Connect a tank, drain or pump to the amber line",
        TurbineState.WrongDrain => "Replace the return inlet with a liquid drain",
        TurbineState.Lift => "Lower the amber line to turbine height",
        TurbineState.Drop => "Raise the supply at least 2 m above the return",
        TurbineState.Pressure => "Reduce outlet pressure or raise the tank",
        TurbineState.Full => "Return full. Check downstream flow",
        TurbineState.PumpOff => "Power the outlet pump and set a positive flow",
        TurbineState.PumpReversed => "Point the pump away from the turbine",
        TurbineState.PumpOutput => "Connect liquid pipe after the pump",
        TurbineState.DrainOff => "Switch on and power the Active Liquid Outlet",
        _ => "Ports connected. No live flow data from the host"
    };
}
