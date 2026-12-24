// dotnet run --project verification/ElectrolysisChecks
using Assets.Scripts.Atmospherics;
using NativeElectrolyzer = Assets.Scripts.Objects.Pipes.ElectrolysisMachine;
using HarmonyLib;

namespace MillersTide;

internal static class Program
{
    private const double ElectricalJoules = 399144.24;
    private const double HeatFraction = 1 - 285830 / ElectricalJoules;

    private static void Check(bool ok, string test)
    {
        if (!ok) throw new InvalidOperationException(test);
    }

    private static void Near(double actual, double expected, string test, double tolerance = 1e-8) =>
        Check(Math.Abs(actual - expected) <= tolerance, $"{test}: expected {expected:R}, got {actual:R}");

    private static ElectrolysisMachine Machine(double water = 8, double kelvin = 293.15)
    {
        var m = new ElectrolysisMachine();
        m.Input.GasMixture.Water.AddAtTemperature(new(kelvin), new(water));
        m.Input.GasMixture.PollutedWater.AddAtTemperature(new(kelvin), new(2));
        m.Input.GasMixture.Steam.AddAtTemperature(new(kelvin), new(1));
        m.Air.Room.GasMixture.Nitrogen.AddTwentyDegreeC(new(100));
        return m;
    }

    // Stock uses 40 × 3600 J per tick to convert three water into 2 H2 + O2.
    // Preserve its gas throughput with the corrected water cost.
    private static double StockHydrogen(double kelvin)
    {
        double perWater = ((2 * 20.4 + 21.1) * 293.15 + 2 * 306000 + 3 * 8000) / 3 - 72 * kelvin;
        return (144000f / (float)perWater) * (2d / 3d);
    }

    private static void Run(ElectrolysisMachine m, double water, double fraction = 1, bool heat = true)
    {
        var input = m.Input.GasMixture;
        var output = m.Output.GasMixture;
        double before = m.Air.Room?.GasMixture.TotalEnergy.ToDouble() ?? 0;
        Check(!Harmony.Tick(m), "Miller host must suppress the original conversion");
        Near(m.UsedPower, Math.Max(50, 3600 * fraction), "active watts", .001);
        Check(m.Activate == 1, "activation");
        Near(m.ProcessedMoles.ToDouble(), water, "metered water");
        Near(input.Water.Quantity.ToDouble() - m.Input.GasMixture.Water.Quantity.ToDouble(), water, "consumption");
        Near(m.Input.GasMixture.PollutedWater.Quantity.ToDouble(), 2, "polluted water left alone");
        Near(m.Input.GasMixture.Steam.Quantity.ToDouble(), 1, "steam left alone");
        var gas = m.Output.GasMixture;
        Near(gas.Hydrogen.Quantity.ToDouble() - output.Hydrogen.Quantity.ToDouble(), water, "shared outlet H2");
        Near(gas.Oxygen.Quantity.ToDouble() - output.Oxygen.Quantity.ToDouble(), water / 2, "shared outlet O2");
        Near((gas.GetTotalMolesGasses - output.GetTotalMolesGasses).ToDouble(), water * 1.5, "total gas");
        Near(gas.Temperature.ToDouble(), 293.15, "outlet temperature", 1e-4);
        double after = m.Air.Room?.GasMixture.TotalEnergy.ToDouble() ?? 0;
        Near(after - before, heat ? 3600 * GameManager.GameTickSpeedSeconds * fraction * HeatFraction : 0,
            "room heat in joules", .001);
    }

    private static void Idle(ElectrolysisMachine m, string why, bool passThrough = false)
    {
        m.UsedPower = 123;
        m.Activate = 1;
        m.ProcessedMoles = new(4);
        double water = m.Input?.GasMixture.Water.Quantity.ToDouble() ?? 0;
        double gas = m.Output?.GasMixture.GetTotalMolesGasses.ToDouble() ?? 0;
        double energy = m.Air.Room.GasMixture.TotalEnergy.ToDouble();
        Check(Harmony.Tick(m) == passThrough, why + " prefix result");
        Check(m.Activate == (passThrough ? 1 : 0), why + " activation");
        Near(m.UsedPower, passThrough ? 123 : 50, why + " watts");
        Near(m.ProcessedMoles.ToDouble(), passThrough ? 4 : 0, why + " processed");
        Near(m.Input?.GasMixture.Water.Quantity.ToDouble() ?? 0, water, why + " water");
        Near(m.Output?.GasMixture.GetTotalMolesGasses.ToDouble() ?? 0, gas, why + " outlet");
        Near(m.Air.Room.GasMixture.TotalEnergy.ToDouble(), energy, why + " room heat");
    }

    private static void FillOutlet(ElectrolysisMachine m, double space, double kelvin = 293.15)
    {
        var temp = new TemperatureKelvin(kelvin);
        double capacity = 6000 / IdealGas.PressurePerMole(temp, m.Output.GetGasVolume()).ToDouble();
        m.Output.GasMixture.Nitrogen.AddAtTemperature(temp, new(capacity - space));
    }

    private static double Generate(ref GasMixture line, double seconds)
    {
        var charge = IdealGas.Quantity(new PressurekPa(100), new VolumeLitres(10), Chemistry.Temperature.TwentyDegrees);
        var intake = FuelGeneratorBalance.Intake(charge, in line, seconds, .17f);
        var chamber = line.Remove(intake, AtmosphereHelper.MatterState.All);
        bool clean = FuelGeneratorBalance.HydrogenFuel(in chamber);
        double fraction = clean ? 1d : .9f;
        double before = FuelGeneratorBalance.HydrogenMoles(in chamber);
        var released = chamber.Combust(fraction, out var burned, out _);
        var calibration = FuelGeneratorBalance.Calibration(clean, before - FuelGeneratorBalance.HydrogenMoles(in chamber),
            seconds, released.ToDouble(), .17f);
        double watts = (released * FuelGeneratorBalance.Efficiency(.17f, calibration)).ToFloat();
        Check(watts * seconds <= released.ToDouble(), "generator energy debit");
        if (clean && burned > MoleQuantity.Zero)
            Near(chamber.Hydrogen.Quantity.ToDouble(), 0, "no second burn of the balanced charge");
        return watts;
    }

    private static void CheckReturn(string start, bool realistic)
    {
        const double expected = 1800;
        var m = Machine(water: 100);
        double used = 0, made = 0;
        for (int i = 0; i < 120; ++i)
        {
            Check(!Harmony.Tick(m), "electrolyzer host hook");
            used += m.UsedPower * .5;
            made += Generate(ref m.Output.GasMixture, .5) * .5;
            Near(m.Output.GasMixture.GetTotalMolesGasses.ToDouble(), 0, "one generator keeps up", 1e-5);
        }
        Near(used, 216000, "one minute electrolysis");
        Near(made, expected * 60, "one minute generation", .02);
        Check(used > made, "no net power from splitting water");
        Near(made / used, .5, "50% at 20 C", 1e-6);
        foreach (float seconds in new[] { .25f, .5f, 1f })
        {
            GameManager.GameTickSpeedSeconds = seconds;
            m = Machine();
            Check(!Harmony.Tick(m), "full charge");
            Near(Generate(ref m.Output.GasMixture, seconds), expected, "full charge, different tick durations", .001);
            var tank = GasMixtureHelper.Create();
            tank.Hydrogen.AddTwentyDegreeC(new(100));
            tank.Oxygen.AddTwentyDegreeC(new(50));
            double stockMoles = IdealGas.Quantity(new PressurekPa(100), new VolumeLitres(10),
                Chemistry.Temperature.TwentyDegrees).ToDouble();
            double stockPower = stockMoles * 2d / 3d * .9f * 306000d * .17f;
            Near(Generate(ref tank, seconds), stockPower, "stored gas reaches vanilla output", .003);
            double dose = realistic ? 3600d * seconds / ElectricalJoules : StockHydrogen(293.15);
            Near(100d - tank.Hydrogen.Quantity.ToDouble(), dose * stockPower / expected,
                "stored H2 draw proportional to full power", 1e-6);
            Near(50d - tank.Oxygen.Quantity.ToDouble(), .5d * dose * stockPower / expected,
                "stored oxygen draw proportional to full power", 1e-6);
        }
        GameManager.GameTickSpeedSeconds = .5f;

        // Generate the same minute of fuel first, then draw it from storage.
        // The last tick is short. Output integrated over time must still match.
        m = Machine(water: 100);
        for (int tick = 0; tick < 120; ++tick) Check(!Harmony.Tick(m), "charge tank");
        double storedJ = 0, peak = 0;
        int ticks = 0;
        while (m.Output.GasMixture.GetTotalMolesGasses.ToDouble() > 1e-8 && ticks < 120)
        {
            double w = Generate(ref m.Output.GasMixture, .5);
            peak = Math.Max(peak, w);
            storedJ += w * .5;
            ticks++;
        }
        Near(storedJ, made, "storage cannot change round-trip efficiency", .03);
        Check(ticks == 17 && peak > 12800 && peak < 12810, "full flow followed by partial tick");
        Console.WriteLine($"PASS {start} stored minute returned {storedJ:F2} J in {ticks} ticks, peak {peak:F2} W");

        m = Machine(water: (realistic ? 1800 / ElectricalJoules : StockHydrogen(293.15)) / 2);
        Check(!Harmony.Tick(m), "half feed");
        Near(Generate(ref m.Output.GasMixture, .5), expected / 2, "half fuel", .001);
        foreach (double kelvin in new[] { 273.15, 353.15, 453.15 })
        {
            m = Machine(kelvin: kelvin);
            Check(!Harmony.Tick(m), "temperature case");
            // Burn even the surplus left in the inlet for hot feeds.
            double total = Generate(ref m.Output.GasMixture, .5);
            if (m.Output.GasMixture.GetTotalMolesGasses > MoleQuantity.Zero)
                total += Generate(ref m.Output.GasMixture, .5);
            Check(total > 0 && total < m.UsedPower, "temperature loop remains lossy");
        }
        Console.WriteLine($"PASS {start} water to generator, {used:F0} J in, {made:F2} J back, {made / 60:F2} W average");
    }

    public static void Main()
    {
        // Confirm the installed game's private API can actually bind the open
        // delegate used by the prefix, independently of the simulated machine.
        var getter = HarmonyLib.AccessTools.DeclaredPropertyGetter(typeof(NativeElectrolyzer), "IsOperable");
        Check(getter?.CreateDelegate<Func<NativeElectrolyzer, bool>>() != null, "native operating checks");
        Check(HarmonyLib.AccessTools.DeclaredMethod(typeof(NativeElectrolyzer), "OnAtmosphericTick",
            Type.EmptyTypes)?.ReturnType == typeof(void), "native atmospheric tick");
        MoleHelper.Initialize();
        using var patch = new FuelElectrolysis();
        // Change the host's world without re-registering the patch. The start in
        // the loaded world controls the rate, even after leaving a harder save.
        foreach (var (start, realistic) in new (string, bool)[]
        {
            ("MillerTideBrutalBrutal", true),
            ("MillerTideBrutal", false),
            ("MillerTideStandard", false),
            ("MillerTideStandardCommunity", false),
            ("MillerTideBrutalCommunity", false),
            ("MillerTideBrutalBrutalCommunity", true)
        })
        {
            WorldSetting.Current = new(new(start));
            CheckReturn(start, realistic);
            double full = realistic ? 1800 / ElectricalJoules : StockHydrogen(293.15);
            var m = Machine();
            Run(m, full);
            GameManager.GameTickSpeedSeconds = .25f;
            Run(m, realistic ? full / 2 : full);
            GameManager.GameTickSpeedSeconds = .5f;
            Run(Machine(kelvin: 353.15), realistic ? full : StockHydrogen(353.15));
            Run(Machine(full / 100), full / 100, .01);
            m = Machine(full / 4);
            Run(m, full / 4, .25);
            Idle(m, "only polluted water and steam left");
            m = Machine();
            FillOutlet(m, full * .75);
            Run(m, full / 2, .5);
            Near(IdealGas.Pressure(m.Output.GasMixture.GetTotalMolesGasses, m.Output.GasMixture.Temperature,
                m.Output.GetGasVolume()).ToDouble(), 6000, "outlet pressure in kPa", .001);
            Idle(m, "6 MPa");
            m.Output.GasMixture = GasMixtureHelper.Create();
            Run(m, full);
            m = Machine();
            FillOutlet(m, 0, 600);
            Idle(m, "hot 6 MPa outlet");
            // A pre-filled pipe exchanges energy only by mixing with the new
            // 20 C products. Never heat (or cool) the existing pipe contents.
            foreach (double pipeK in new[] { 270d, 340d })
            {
                m = Machine();
                m.Output.GasMixture.Nitrogen.AddAtTemperature(new(pipeK), new(10d));
                double pipeJ = m.Output.GasMixture.TotalEnergy.ToDouble();
                double roomJ = m.Air.Room.GasMixture.TotalEnergy.ToDouble();
                Check(!Harmony.Tick(m), "pre-filled outlet tick");
                double productJ = full * (20.4 + .5 * 21.1) * 293.15;
                Near(m.Output.GasMixture.TotalEnergy.ToDouble() - pipeJ, productJ, "products only in pipe", .001);
                Near(m.Air.Room.GasMixture.TotalEnergy.ToDouble() - roomJ, 1800 * HeatFraction, "waste heat in room", .001);
            }
            m = Machine(water: 100);
            for (int tick = 0; tick < 120; tick++) Run(m, full);
            Near(m.Output.GasMixture.Hydrogen.Quantity.ToDouble(), realistic ? .54115775 : 58.49442,
                "H2 over a full minute", .0001);
            Near(m.Output.GasMixture.Oxygen.Quantity.ToDouble(), realistic ? .27057888 : 29.24721,
                "O2 over a full minute", .0001);
            Console.WriteLine($"PASS {start} {(realistic ? "real" : "game")} speed, {full:F8} mol H2 per 0.5 s, mixed gas, clean water, room heat, partial power and 6 MPa cutoff");
        }

        var methane = GasMixtureHelper.Create();
        methane.Methane.AddTwentyDegreeC(new(1));
        methane.Oxygen.AddTwentyDegreeC(new(2));
        Check(!FuelGeneratorBalance.HydrogenFuel(in methane), "methane reaction");
        var mixed = methane;
        mixed.Hydrogen.AddTwentyDegreeC(new(.1d));
        Check(!FuelGeneratorBalance.HydrogenFuel(in mixed), "no hydrogen boost for mixed fuels");
        var normalMethane = methane;
        double methanePower = Generate(ref methane, .5);
        var stockCharge = IdealGas.Quantity(new PressurekPa(100), new VolumeLitres(10), Chemistry.Temperature.TwentyDegrees);
        var stockLine = normalMethane;
        var native = stockLine.Remove(stockCharge, AtmosphereHelper.MatterState.All);
        double stockMethane = (native.Combust(.9f, out _, out _) * .17f).ToFloat();
        Check(methanePower > 0, "methane ignition");
        Near(methanePower, stockMethane, "methane has stock power");
        Near(methane.Methane.Quantity.ToDouble(), stockLine.Methane.Quantity.ToDouble(), "methane has stock draw");
        Near(FuelGeneratorBalance.Efficiency(.001f, 0f), .001f, "no buff to lower efficiency");
        WorldSetting.Current = new(new("MillerTideStandard"));
        Near(Generate(ref normalMethane, .5), methanePower, "same methane output on both starts");
        var blend = GasMixtureHelper.Create();
        blend.Hydrogen.AddTwentyDegreeC(new(.2d));
        blend.Oxygen.AddTwentyDegreeC(new(.11d));
        blend.Methane.AddTwentyDegreeC(new(.00001d));
        double blended = Generate(ref blend, .5d);
        Check(blended > 600 && blended < 700, "trace methane cannot restore stock hydrogen efficiency");
        var inert = GasMixtureHelper.Create();
        inert.Nitrogen.AddTwentyDegreeC(new(1));
        Near(Generate(ref inert, .5), 0, "inert charge");
        var hydrogen = GasMixtureHelper.Create();
        hydrogen.Hydrogen.AddTwentyDegreeC(new(1));
        Near(Generate(ref hydrogen, .5), 0, "no oxygen");

        WorldSetting.Current = null;
        Run(Machine(), StockHydrogen(293.15));
        WorldSetting.Current = new(null);
        Run(Machine(), StockHydrogen(293.15));
        WorldSetting.Current = new(new("MillerTideBrutalBrutal"));
        WorldManager.CurrentWorldId = "Mars";
        Idle(Machine(), "other world", true);
        WorldManager.CurrentWorldId = TidePlugin.WorldId;
        GameManager.RunSimulation = false;
        Idle(Machine(), "client", true);
        GameManager.RunSimulation = true;

        void Disabled(string why, Action<ElectrolysisMachine> disable)
        {
            var m = Machine();
            disable(m);
            Idle(m, why);
        }
        Disabled("switched off", m => m.OnOff = false);
        Disabled("unpowered", m => m.Powered = false);
        Disabled("inoperable", m => m.Operable = false);
        Disabled("mode zero", m => m.Mode = 0);
        Disabled("missing inlet", m => m.InputNetwork = null);
        Disabled("missing outlet", m => m.OutputNetwork = null);
        Disabled("shared inlet and outlet", m => m.OutputNetwork = m.InputNetwork);
        Disabled("destroyed input", m => m.Input.BeingDestroyed = true);
        Disabled("pending outlet", m => m.Output.IsAwaitingEvent = true);
        Disabled("invalid mixture", m => m.Output.GasMixture = default);
        GameManager.GameTickSpeedSeconds = 0;
        Idle(Machine(), "zero duration tick");
        GameManager.GameTickSpeedSeconds = .5f;
        Console.WriteLine("PASS world and host gating, machine controls and stale pipes");

        var sealedRoom = Machine();
        sealedRoom.Air.Sample = null;
        var airCell = sealedRoom.Air.Room;
        double startTemperature = airCell.GasMixture.Temperature.ToDouble();
        for (int tick = 0; tick < 120; ++tick)
        {
            GameManager.GameTickCount = (uint)tick;
            Run(sealedRoom, 1800 / ElectricalJoules);
        }
        double delta = airCell.GasMixture.Temperature.ToDouble() - startTemperature;
        Near(delta, 3600 * 60 * HeatFraction / airCell.GasMixture.HeatCapacity.ToDouble(), "sealed cell warmed", 1e-5);
        Check(airCell.AtmosLifeState == AtmosLifeState.Active && delta > 0, "passive room wakes");
        Console.WriteLine($"PASS full load adds {3600 * HeatFraction:F2} W and raises 100 mol air by {delta:F2} K in one minute");

        var thin = Machine();
        thin.Air.Room.GasMixture.Reset();
        thin.Air.Room.GasMixture.Nitrogen.AddTwentyDegreeC(new(4d));
        var cold = thin.Air.Room.GasMixture.TotalEnergy.ToDouble();
        var ratio = thin.Air.Room.PressureGasses.ToDouble() / Chemistry.ArmstrongLimit.ToDouble();
        Check(ratio > 0 && ratio < 1 && !Harmony.Tick(thin), "thin air setup");
        Near(thin.Air.Room.GasMixture.TotalEnergy.ToDouble() - cold, 1800 * HeatFraction * ratio, "thin air heating", 1e-5);
        var outdoor = Machine();
        outdoor.Air.Local = false;
        Run(outdoor, 1800 / ElectricalJoules);
        var solid = Machine();
        solid.GridController.Solid = true;
        Run(solid, 1800 / ElectricalJoules, heat: false);
        foreach (Action<AtmosphericsController> disable in new Action<AtmosphericsController>[]
        {
            air => { air.Local = false; air.Sample.AboveArmstrong = false; },
            air => { air.Local = false; air.Sample = null; },
            air => air.Room.GasMixture.Reset(),
            air => air.Room.Mode = AtmosphereHelper.AtmosphereMode.Global,
            air => air.Room.Mode = AtmosphereHelper.AtmosphereMode.Network,
            air => air.Room = null,
            air => air.Room.IsAwaitingEvent = true,
            air => air.Room.AtmosLifeState = AtmosLifeState.MarkedForRemoval,
            air => air.Room.GasMixture.SetReadOnly(true),
            air => air.Room.BeingDestroyed = true
        })
        {
            var m = Machine();
            disable(m.Air);
            Run(m, 1800 / ElectricalJoules, heat: false);
        }
        Console.WriteLine("PASS low-pressure heating, vacuum, no shared samples, solid cells or unavailable atmospheres");
    }
}
