using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Objects.Electrical;
using HarmonyLib;

namespace MillersTide;

internal sealed class TideGasGenerator : IDisposable
{
    private readonly Harmony patches = new Harmony(TidePlugin.ModId + ".gasGenerator");

    internal TideGasGenerator()
    {
        var tick = AccessTools.DeclaredMethod(typeof(PowerGeneratorPipe), nameof(PowerGeneratorPipe.OnAtmosphericTick), Type.EmptyTypes)
            ?? throw new MissingMethodException("Stationeers' pipe generator tick could not be found.");
        try
        {
            patches.Patch(tick, transpiler: new HarmonyMethod(typeof(TideGasGenerator), nameof(BalanceTick)));
        }
        catch
        {
            patches.UnpatchSelf();
            throw;
        }
    }

    private static bool Applies(PowerGeneratorPipe machine) =>
        machine is GasFuelGenerator && GameManager.RunSimulation && WorldManager.CurrentWorldId == TidePlugin.WorldId;

    // The powered indicator reads last tick's result before the operability check.
    // From here on, a disconnected or shutting down generator owes the grid zero.
    internal static void ClearOutput(PowerGeneratorPipe machine, ref float watts)
    {
        if (Applies(machine)) watts = 0f;
    }

    internal static MoleQuantity Intake(MoleQuantity stock, PowerGeneratorPipe machine)
    {
        if (!Applies(machine)) return stock;
        var inlet = machine.InputNetwork?.Atmosphere;
        if (inlet == null) return stock;
        return FuelGeneratorBalance.Intake(stock, in inlet.GasMixture, GameManager.GameTickSpeedSeconds,
            PowerGeneratorPipe.Efficiency);
    }

    internal static float Burn(Atmosphere chamber, double rate, bool force, PowerGeneratorPipe machine)
    {
        if (!Applies(machine))
        {
            chamber.TryCombust(rate, force);
            return 0f;
        }
        // TryCombust leaves the last energy reading in place on a failed ignition.
        chamber.CombustionEnergy = MoleEnergy.Zero;
        bool hydrogenFuel = FuelGeneratorBalance.HydrogenFuel(in chamber.GasMixture);
        double before = FuelGeneratorBalance.HydrogenMoles(in chamber.GasMixture);
        chamber.TryCombust(hydrogenFuel ? 1d : rate, force);
        double burned = before - FuelGeneratorBalance.HydrogenMoles(in chamber.GasMixture);
        return FuelGeneratorBalance.Calibration(hydrogenFuel, burned, GameManager.GameTickSpeedSeconds,
            chamber.CombustionEnergy.ToDouble(), PowerGeneratorPipe.Efficiency);
    }

    internal static float Efficiency(float stock, PowerGeneratorPipe machine, float calibration) =>
        Applies(machine) ? FuelGeneratorBalance.Efficiency(stock, calibration) : stock;

    internal static MoleEnergy Debit(double watts, PowerGeneratorPipe machine, float calibration)
    {
        if (!(calibration > 0f) || !Applies(machine)) return new MoleEnergy(watts);
        // Only account for electricity delivered this tick. The game's own
        // convection and exhaust handling govern all remaining generator heat.
        return new MoleEnergy(watts * GameManager.GameTickSpeedSeconds);
    }

    // Keep the native tick, including its pipe, room, shutdown, cooling and network
    // logic. Scope changes to this machine without mutating shared static settings.
    internal static IEnumerable<CodeInstruction> BalanceTick(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var power = AccessTools.DeclaredField(typeof(PowerGeneratorPipe), "_energyAsPower");
        var efficiency = AccessTools.DeclaredField(typeof(PowerGeneratorPipe), nameof(PowerGeneratorPipe.Efficiency));
        var ignition = AccessTools.DeclaredMethod(typeof(Atmosphere), nameof(Atmosphere.TryCombust), new[] { typeof(double), typeof(bool) });
        var energy = typeof(MoleEnergy).GetConstructor(new[] { typeof(double) });
        if (power?.FieldType != typeof(float) || efficiency == null || ignition == null || energy == null)
            throw new MissingMemberException("Stationeers' generator power or combustion API changed.");

        static CodeInstruction Hook(string name) => new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(TideGasGenerator), name));
        // The inlet can be empty by the time power is computed. Carry this
        // particular burn's conversion in a local, isolated from other machines.
        var calibration = generator.DeclareLocal(typeof(float));
        var result = new List<CodeInstruction>();
        int clear = 0, intake = 0, burn = 0, scale = 0, debit = 0;
        foreach (var op in instructions)
        {
            bool ignite = op.Calls(ignition);
            if (ignite || (op.opcode == OpCodes.Newobj && energy.Equals(op.operand)))
            {
                var load = new CodeInstruction(OpCodes.Ldarg_0);
                load.labels.AddRange(op.labels);
                load.blocks.AddRange(op.blocks);
                result.Add(load);
                if (!ignite) result.Add(new CodeInstruction(OpCodes.Ldloc, calibration));
                result.Add(Hook(ignite ? nameof(Burn) : nameof(Debit)));
                if (ignite)
                {
                    result.Add(new CodeInstruction(OpCodes.Stloc, calibration));
                    burn++;
                }
                else debit++;
                continue;
            }
            result.Add(op);
            if (op.operand is MethodInfo method && (op.opcode == OpCodes.Call || op.opcode == OpCodes.Callvirt))
            {
                if (method.Name == "get_IsOperable" && method.ReturnType == typeof(bool))
                {
                    result.Add(new CodeInstruction(OpCodes.Ldarg_0));
                    result.Add(new CodeInstruction(OpCodes.Ldarg_0));
                    result.Add(new CodeInstruction(OpCodes.Ldflda, power));
                    result.Add(Hook(nameof(ClearOutput)));
                    clear++;
                }
                else if (method.DeclaringType == typeof(IdealGas) && method.Name == nameof(IdealGas.Quantity) &&
                         method.ReturnType == typeof(MoleQuantity))
                {
                    result.Add(new CodeInstruction(OpCodes.Ldarg_0));
                    result.Add(Hook(nameof(Intake)));
                    intake++;
                }
            }
            else if (op.opcode == OpCodes.Ldsfld && efficiency.Equals(op.operand))
            {
                result.Add(new CodeInstruction(OpCodes.Ldarg_0));
                result.Add(new CodeInstruction(OpCodes.Ldloc, calibration));
                result.Add(Hook(nameof(Efficiency)));
                scale++;
            }
        }
        if (clear != 1 || intake != 1 || burn != 1 || scale != 1 || debit != 1)
            throw new InvalidOperationException($"Unexpected gas generator tick layout ({clear}, {intake}, {burn}, {scale}, {debit}).");
        return result;
    }

    public void Dispose() => patches.UnpatchSelf();
}
