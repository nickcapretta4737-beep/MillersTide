using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;

namespace MillersTide;

internal sealed class FuelElectrolysis : IDisposable
{
    private const double OutputLimitKpa = 6000d;
    private const double ProductMolesPerWaterMole = 1.5d;
    private readonly Harmony patches = new Harmony(TidePlugin.ModId + ".electrolysis");

    internal FuelElectrolysis()
    {
        var tick = AccessTools.DeclaredMethod(typeof(ElectrolysisMachine), nameof(ElectrolysisMachine.OnAtmosphericTick), Type.EmptyTypes)
            ?? throw new MissingMethodException("Stationeers' electrolyzer tick could not be found.");
        try
        {
            patches.Patch(tick, prefix: new HarmonyMethod(typeof(FuelElectrolysis), nameof(IdleAtLimit)),
                transpiler: new HarmonyMethod(typeof(FuelElectrolysis), nameof(PatchWaterConsumption)));
        }
        catch
        {
            patches.UnpatchSelf();
            throw;
        }
    }

    private static bool IdleAtLimit(ElectrolysisMachine __instance)
    {
        if (!IsMillerHost() || !__instance.OnOff || !__instance.Powered || __instance.Mode == 0 ||
            WaterBudget(__instance.OutputNetwork?.Atmosphere) > 0.0001d)
            return true;

        __instance.UsedPower = ElectrolysisMachine.IdleUsedPower;
        __instance.ProcessedMoles = MoleQuantity.Zero;
        if (__instance.Activate == 1)
            OnServer.Interact(__instance.InteractActivate, 0, false);
        return false;
    }

    private static IEnumerable<CodeInstruction> PatchWaterConsumption(IEnumerable<CodeInstruction> instructions)
    {
        var remove = AccessTools.DeclaredMethod(typeof(GasMixture), nameof(GasMixture.Remove),
            new[] { typeof(Chemistry.GasType), typeof(MoleQuantity) });
        var limitedRemove = AccessTools.DeclaredMethod(typeof(FuelElectrolysis), nameof(RemoveWater));
        var result = new List<CodeInstruction>();
        int matches = 0;
        foreach (CodeInstruction instruction in instructions)
        {
            if (!instruction.Calls(remove))
            {
                result.Add(instruction);
                continue;
            }

            instruction.opcode = OpCodes.Ldarg_0;
            instruction.operand = null;
            result.Add(instruction);
            result.Add(new CodeInstruction(OpCodes.Call, limitedRemove));
            matches++;
        }

        if (matches != 1)
            throw new InvalidOperationException("Stationeers changed the electrolyzer water consumption path.");
        return result;
    }

    private static Mole RemoveWater(ref GasMixture source, Chemistry.GasType gas, MoleQuantity requested,
        ElectrolysisMachine machine)
    {
        if (IsMillerHost() && gas == Chemistry.GasType.Water)
            requested = new MoleQuantity(Math.Min(requested.ToDouble(), WaterBudget(machine.OutputNetwork?.Atmosphere)));
        return source.Remove(gas, requested);
    }

    private static double WaterBudget(Atmosphere output)
    {
        if (output == null || output.BeingDestroyed)
            return 0d;

        var temperature = new TemperatureKelvin(Math.Max(ElectrolysisMachine.OutputTemperature.ToDouble(),
            output.GasMixture.Temperature.ToDouble()));
        double pressurePerMole = IdealGas.PressurePerMole(temperature, output.GetGasVolume()).ToDouble();
        if (!TideSchedule.IsFinite(pressurePerMole) || pressurePerMole <= 0d)
            return 0d;

        double remaining = OutputLimitKpa / pressurePerMole - output.GasMixture.GetTotalMolesGasses.ToDouble();
        return Math.Max(0d, remaining / ProductMolesPerWaterMole);
    }

    private static bool IsMillerHost() => GameManager.RunSimulation && WorldManager.CurrentWorldId == TidePlugin.WorldId;

    public void Dispose() => patches.UnpatchSelf();
}
