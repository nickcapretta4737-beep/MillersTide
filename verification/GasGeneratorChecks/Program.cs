using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects.Electrical;
using HarmonyLib;
using MillersTide;
using Mono.Cecil;
using Console = System.Console;

static void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
}

// Decode the actual inherited device tick without starting the Unity player.
var tick = typeof(GasFuelGenerator).GetMethod(nameof(PowerGeneratorPipe.OnAtmosphericTick), Type.EmptyTypes);
Check(tick?.DeclaringType == typeof(PowerGeneratorPipe) && !tick.IsStatic && tick.ReturnType == typeof(void),
    "Gas Fuel Generator must still use the pipe generator's instance tick");
using var module = ModuleDefinition.ReadModule(tick.Module.FullyQualifiedName);
var body = module.GetType(tick.DeclaringType.FullName).Methods.Single(m => m.Name == tick.Name && !m.HasParameters).Body;
var opcodes = typeof(OpCodes).GetFields().Select(f => (OpCode)f.GetValue(null)).ToDictionary(op => op.Value);
var locals = tick.GetMethodBody().LocalVariables;
var original = body.Instructions.Select(i => new CodeInstruction(opcodes[i.OpCode.Value], i.Operand switch
{
    MethodReference method => tick.Module.ResolveMethod(method.MetadataToken.ToInt32()),
    FieldReference field => tick.Module.ResolveField(field.MetadataToken.ToInt32()),
    Mono.Cecil.Cil.VariableDefinition variable => locals[variable.Index],
    _ => i.Operand
})).ToList();
var il = new DynamicMethod("GeneratorTick", typeof(void), [typeof(PowerGeneratorPipe)]).GetILGenerator();
foreach (var local in locals) il.DeclareLocal(local.LocalType, local.IsPinned);
var patched = TideGasGenerator.BalanceTick(original, il).ToList();
LocalBuilder burnScale = null;

// Walk both streams together. Every other instruction, including all of the
// native pipe transfers, shutdown checks and exhaust cooling, must be retained.
int cursor = 0;
var hooks = new List<string>();
var pipe = typeof(PowerGeneratorPipe);
void Expect(OpCode opcode, object operand = null)
{
    var instruction = patched[cursor++];
    Check(instruction.opcode == opcode && Equals(instruction.operand, operand),
        $"Expected {opcode} {operand} at {cursor - 1}, got {instruction}");
}

void Hook(string name, Type result, params Type[] args)
{
    var method = typeof(TideGasGenerator).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic, null, args, null);
    Check(method?.ReturnType == result, $"Invalid signature for {name}");
    Expect(OpCodes.Call, method);
    hooks.Add(name);
}

var ignition = typeof(Atmosphere).GetMethod(nameof(Atmosphere.TryCombust), [typeof(double), typeof(bool)]);
Check(ignition?.ReturnType == typeof(void) && !ignition.IsStatic, "Expected void Atmosphere.TryCombust(double, bool)");
var energy = typeof(MoleEnergy).GetConstructor([typeof(double)]);
foreach (var op in original)
{
    if (op.Calls(ignition))
    {
        // Match the precise native rate used to turn intake into full power.
        Check(original.Any(i => i.opcode == OpCodes.Ldc_R8 &&
            Equals(i.operand, (double)FuelGeneratorBalance.NativeBurnFraction)) ||
            original.Any(i => i.opcode == OpCodes.Ldc_R4 &&
            Equals(i.operand, FuelGeneratorBalance.NativeBurnFraction)), "native burn ratio changed");
        Expect(OpCodes.Ldarg_0);
        Hook("Burn", typeof(float), typeof(Atmosphere), typeof(double), typeof(bool), pipe);
        burnScale = patched[cursor].operand as LocalBuilder;
        Check(burnScale?.LocalType == typeof(float) && burnScale.LocalIndex == locals.Count,
            "Burn calibration has a dedicated float local for this tick");
        Expect(OpCodes.Stloc, burnScale);
    }
    else if (op.opcode == OpCodes.Newobj && energy.Equals(op.operand))
    {
        Expect(OpCodes.Ldarg_0);
        Expect(OpCodes.Ldloc, burnScale);
        Hook("Debit", typeof(MoleEnergy), typeof(double), pipe, typeof(float));
    }
    else
    {
        Expect(op.opcode, op.operand);
        if (op.operand is MethodInfo { Name: "get_IsOperable" })
        {
            Expect(OpCodes.Ldarg_0);
            Expect(OpCodes.Ldarg_0);
            Expect(OpCodes.Ldflda, pipe.GetField("_energyAsPower", BindingFlags.NonPublic | BindingFlags.Instance));
            Hook("ClearOutput", typeof(void), pipe, typeof(float).MakeByRefType());
        }
        else if (op.operand is MethodInfo { Name: nameof(IdealGas.Quantity) } m && m.DeclaringType == typeof(IdealGas))
        {
            Expect(OpCodes.Ldarg_0);
            Hook("Intake", typeof(MoleQuantity), typeof(MoleQuantity), pipe);
        }
        else if (op.opcode == OpCodes.Ldsfld && Equals(op.operand, pipe.GetField(nameof(PowerGeneratorPipe.Efficiency))))
        {
            Expect(OpCodes.Ldarg_0);
            Expect(OpCodes.Ldloc, burnScale);
            Hook("Efficiency", typeof(float), typeof(float), pipe, typeof(float));
        }
    }
}
Check(cursor == patched.Count && hooks.SequenceEqual(["ClearOutput", "Intake", "Burn", "Efficiency", "Debit"]),
    "Generator hooks must occur exactly once and in the expected order");
Console.WriteLine($"PASS {tick.DeclaringType.Name}.{tick.Name} ({original.Count} native instructions), all five generator hooks");

static Atmosphere Feed(PowerGeneratorPipe machine, double hydrogen)
{
    var inlet = (Atmosphere)RuntimeHelpers.GetUninitializedObject(typeof(Atmosphere));
    inlet.Mode = AtmosphereHelper.AtmosphereMode.Network;
    inlet.Volume = new VolumeLitres(1000d);
    inlet.GasMixture = GasMixtureHelper.Create();
    inlet.GasMixture.Hydrogen.AddTwentyDegreeC(new MoleQuantity(hydrogen));
    inlet.GasMixture.Oxygen.AddTwentyDegreeC(new MoleQuantity(hydrogen / 2d));
    machine.InputNetwork = (PipeNetwork)RuntimeHelpers.GetUninitializedObject(typeof(PipeNetwork));
    machine.InputNetwork.AssignAtmosphere(inlet);
    return inlet;
}

void CheckScope(PowerGeneratorPipe machine, string world, bool simulate, bool active)
{
    GameManager.RunSimulation = simulate;
    MillersTide.WorldManager.CurrentWorldId = world;
    float watts = 900f;
    TideGasGenerator.ClearOutput(machine, ref watts);
    Check(watts == (active ? 0f : 900f), "Power reset scope");
    Check(TideGasGenerator.Debit(900d, machine, .1f).ToDouble() == (active ? 450d : 900d), "Energy debit scope");
    var chamber = (Atmosphere)RuntimeHelpers.GetUninitializedObject(typeof(Atmosphere));
    chamber.Mode = AtmosphereHelper.AtmosphereMode.Thing;
    chamber.GasMixture = GasMixtureHelper.Create();
    chamber.GasMixture.Hydrogen.AddTwentyDegreeC(new MoleQuantity(1d));
    chamber.GasMixture.Oxygen.AddTwentyDegreeC(new MoleQuantity(0.5d));
    float scale = TideGasGenerator.Burn(chamber, 0.9d, true, machine);
    Check(chamber.CombustionEnergy > MoleEnergy.Zero, "Native combustion");
    Check(Math.Abs(chamber.GasMixture.Hydrogen.Quantity.ToDouble() - (active ? 0d : 0.1d)) < 1e-6, "Burn scope");
    chamber.GasMixture.Reset();
    TideGasGenerator.Burn(chamber, 0.9d, true, machine);
    if (active) Check(chamber.CombustionEnergy.ToDouble() == 0d, "No stale energy credit after an empty burn");
    var inlet = Feed(machine, 50d);
    if (active)
    {
        var stockIntake = IdealGas.Quantity(new PressurekPa(100), new VolumeLitres(10), Chemistry.Temperature.TwentyDegrees);
        var metered = TideGasGenerator.Intake(stockIntake, machine);
        Check(metered > stockIntake, "One full electrolyzer charge must fit");
        chamber.GasMixture = inlet.Remove(metered, AtmosphereHelper.MatterState.All);
        scale = TideGasGenerator.Burn(chamber, .9d, true, machine);
        float efficiency = TideGasGenerator.Efficiency(PowerGeneratorPipe.Efficiency, machine, scale);
        float generated = (chamber.CombustionEnergy * efficiency).ToFloat();
        Check(Math.Abs(generated - 12805.63f) < .02f, "Native generator power from storage");
        Check(Math.Abs(TideGasGenerator.Debit(generated, machine, scale).ToDouble() - generated * .5d) < .01d, "Chamber heat debit");
        chamber.GasMixture.Reset();
        chamber.GasMixture.Nitrogen.AddTwentyDegreeC(metered);
        TideGasGenerator.Burn(chamber, .9d, true, machine);
        Check(chamber.CombustionEnergy.ToDouble() == 0d, "Inert gas does not retain the last burn");
        Console.WriteLine($"PASS native 20 C charge {metered.ToDouble():F6} mol, {generated:F2} W, inert and empty burn");
        return;
    }
    Check(TideGasGenerator.Intake(new MoleQuantity(0.01d), machine).ToDouble() == 0.01d, "Intake scope");
    Check(TideGasGenerator.Efficiency(1f, machine, scale) == 1f, "Efficiency scope");
}

MoleHelper.Initialize();
var generator = (GasFuelGenerator)RuntimeHelpers.GetUninitializedObject(typeof(GasFuelGenerator));
CheckScope(generator, "Mars", true, false);
CheckScope(generator, TidePlugin.WorldId, false, false);
CheckScope((PowerGeneratorPipe)RuntimeHelpers.GetUninitializedObject(pipe), TidePlugin.WorldId, true, false);
CheckScope(generator, TidePlugin.WorldId, true, true);
Console.WriteLine("PASS map, authority and generator type checks");

static Atmosphere AirCell(double nitrogen = 330d)
{
    var air = (Atmosphere)RuntimeHelpers.GetUninitializedObject(typeof(Atmosphere));
    air.Mode = AtmosphereHelper.AtmosphereMode.World;
    air.Volume = new VolumeLitres(8000d);
    air.AtmosLifeState = AtmosLifeState.Passive;
    air.GasMixture = GasMixtureHelper.Create();
    if (nitrogen > 0d) air.GasMixture.Nitrogen.AddTwentyDegreeC(new MoleQuantity(nitrogen));
    return air;
}

static double Energy(Atmosphere atmosphere) => atmosphere.GasMixture.TotalEnergy.ToDouble();

void RoomBurn(double hydrogen, double seconds, bool host = true, string world = "MillerTide",
    Action<Atmosphere> change = null, double expectedWatts = 1800d)
{
    MillersTide.WorldManager.CurrentWorldId = world;
    GameManager.RunSimulation = host;
    GameManager.GameTickSpeedSeconds = (float)seconds;
    var chamber = generator.InternalAtmosphere = (Atmosphere)RuntimeHelpers.GetUninitializedObject(typeof(Atmosphere));
    chamber.Mode = AtmosphereHelper.AtmosphereMode.Thing;
    chamber.GasMixture = GasMixtureHelper.Create();
    chamber.GasMixture.Hydrogen.AddTwentyDegreeC(new MoleQuantity(hydrogen));
    chamber.GasMixture.Oxygen.AddTwentyDegreeC(new MoleQuantity(hydrogen / 2));
    var air = generator.WorldAtmosphere = AirCell();
    change?.Invoke(air);
    var initial = Energy(air);
    float scale = TideGasGenerator.Burn(chamber, .9d, true, generator);
    double beforeDebit = Energy(chamber);
    var generated = (chamber.CombustionEnergy * TideGasGenerator.Efficiency(.17f, generator, scale)).ToFloat();
    var debit = TideGasGenerator.Debit(generated, generator, scale);
    var removed = chamber.GasMixture.RemoveEnergy(debit);
    double heat = Energy(air) - initial;
    Check(Math.Abs(removed.ToDouble() - debit.ToDouble()) < .0001, "full electrical output reserved");
    Check(Math.Abs(beforeDebit - Energy(chamber) - removed.ToDouble() - heat) < .0001, "chamber energy conservation");
    Check(air.GasMixture.Steam.Quantity.ToDouble() == 0d && air.GasMixture.Hydrogen.Quantity.ToDouble() == 0d &&
        air.GasMixture.Oxygen.Quantity.ToDouble() == 0d, "closed exhaust");
    Check(heat == 0d && air.AtmosLifeState == AtmosLifeState.Passive, "no custom generator heat injection");
    if (!host || world != TidePlugin.WorldId) return;
    Check(chamber.GasMixture.Steam.Quantity > MoleQuantity.Zero && Energy(chamber) > 0, "native exhaust retained");
    Check(Math.Abs(generated - expectedWatts) < .01d, "Power follows the calibrated charge");
    Console.WriteLine($"PASS {MillersTide.WorldSetting.Current.StartConditionData.Id} {hydrogen:F6} mol H2 in {seconds:F2} s, {generated:F2} W electrical, no custom generator heat");
}
// Reproduce native stock combustion and the next tick's exhaust transfer
// using the installed game types, including a short final charge from storage.
void MeasureFlow(double dose)
{
    GameManager.GameTickSpeedSeconds = .5f;
    GameManager.RunSimulation = true;
    MillersTide.WorldManager.CurrentWorldId = TidePlugin.WorldId;
    var stock = IdealGas.Quantity(new PressurekPa(100), new VolumeLitres(10), Chemistry.Temperature.TwentyDegrees);
    var stockLine = Feed(generator, 20d);
    var nativeMix = stockLine.Remove(stock, AtmosphereHelper.MatterState.All);
    var reference = (nativeMix.Combust(.9f, out _, out _) * PowerGeneratorPipe.Efficiency).ToDouble();
    double ratio = reference / 1800d;
    Check(ratio > 7.11 && ratio < 7.12, "stock generator multiple");
    var outlet = (Atmosphere)RuntimeHelpers.GetUninitializedObject(typeof(Atmosphere));
    outlet.Mode = AtmosphereHelper.AtmosphereMode.Network;
    outlet.Volume = new VolumeLitres(1000);
    outlet.GasMixture = GasMixtureHelper.Create();
    outlet.GasMixture.Nitrogen.AddTwentyDegreeC(new MoleQuantity(5d));
    var chamber = generator.InternalAtmosphere;
    chamber.GasMixture.Reset();
    var inlet = Feed(generator, dose * (2d * ratio + .5d));
    double lastSteam = 0d, firstDraw = 0d;
    for (int t = 0; t <= 3; t++)
    {
        double was = outlet.GasMixture.Steam.Quantity.ToDouble();
        outlet.Add(chamber.GasMixture);
        chamber.GasMixture.Reset();
        double sent = outlet.GasMixture.Steam.Quantity.ToDouble() - was;
        Check(Math.Abs(sent - lastSteam) < 1e-6, "exhaust received once, including partial final tick");
        Check(outlet.GasMixture.Hydrogen.Quantity.ToDouble() < 1e-7 &&
              outlet.GasMixture.Oxygen.Quantity.ToDouble() < 1e-7, "no reusable gas in balanced exhaust");
        var amount = TideGasGenerator.Intake(stock, generator);
        var actual = inlet.Remove(amount, AtmosphereHelper.MatterState.All);
        double drawn = actual.GetTotalMolesGasses.ToDouble();
        if (t == 0) firstDraw = drawn;
        double expected = t < 2 ? ratio : t == 2 ? .5d : 0d;
        Check(Math.Abs(drawn - 1.5d * dose * expected) < 1e-6, "actual pipe draw");
        chamber.Add(actual);
        float scale = TideGasGenerator.Burn(chamber, .9f, true, generator);
        double power = (chamber.CombustionEnergy * TideGasGenerator.Efficiency(PowerGeneratorPipe.Efficiency, generator, scale)).ToFloat();
        Check(Math.Abs(power - 1800d * expected) < .01d, "stock peak and partial charge payout");
        var debit = TideGasGenerator.Debit(power, generator, scale);
        var actualDebit = chamber.GasMixture.RemoveEnergy(debit);
        Check(Math.Abs(actualDebit.ToDouble() - power * .5d) < .001, "electrical cost paid once");
        lastSteam = chamber.GasMixture.Steam.Quantity.ToDouble();
        Check(Math.Abs(lastSteam - drawn) < 1e-6, "all balanced gas becomes native steam");
    }
    Check(Math.Abs(outlet.GasMixture.Nitrogen.Quantity.ToDouble() - 5d) < .00001, "prior pipe contents unchanged");
    Check(Math.Abs(outlet.GasMixture.Steam.Quantity.ToDouble() - dose * 1.5d * (2d * ratio + .5d)) < 1e-6,
        "conserved cumulative gas output");
    Console.WriteLine($"PASS {MillersTide.WorldSetting.Current.StartConditionData.Id} full flow {firstDraw:F6} mol/tick in and out ({ratio:F4}x), partial and empty charges");
}

double normal = FuelElectrolysis.GameHydrogenRate(Chemistry.Temperature.TwentyDegrees);
const double realistic = 1800d / 399144.24d;
foreach (var (start, dose) in new[]
{
    ("MillerTideBrutalBrutal", realistic),
    ("MillerTideBrutal", normal),
    ("MillerTideBrutalBrutalCommunity", realistic),
    ("MillerTideBrutalCommunity", normal),
    ("MillerTideStandardCommunity", normal),
    ("MillerTideStandard", normal)
})
{
    MillersTide.WorldSetting.Current = new(new MillersTide.StartCondition(start));
    RoomBurn(dose, .5d);
    MeasureFlow(dose);
    if (start == "MillerTideBrutalBrutal") RoomBurn(dose / 2d, .25d);
}
RoomBurn(normal, .25d);
RoomBurn(realistic, .5d, expectedWatts: 1800d * realistic / normal);
RoomBurn(normal, .5d, host: false);
RoomBurn(normal, .5d, world: "Mars");
foreach (var change in new Action<Atmosphere>[]
{
    air => air.GasMixture.Reset(),
    air => air.BeingDestroyed = true,
    air => air.IsAwaitingEvent = true,
    air => air.GasMixture.SetReadOnly(true),
    air => air.Mode = AtmosphereHelper.AtmosphereMode.Global,
    air => air.Mode = AtmosphereHelper.AtmosphereMode.Network,
    air => air.GasMixture.TotalEnergy = new MoleEnergy(1e9)
})
    RoomBurn(normal, .5d, change: change);
Console.WriteLine("PASS native exhaust, no extra generator room heating, vacuum, hotter room, stale cells, client and map scope");
