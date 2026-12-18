using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;
using Reagents;

namespace MillersTide;

internal sealed class TideOreOffgas : IDisposable
{
    private readonly Harmony patches = new(TidePlugin.ModId + ".oreoffgas");

    internal TideOreOffgas()
    {
        var smelt = AccessTools.DeclaredMethod(typeof(Ore), nameof(Ore.Smelt),
            new[] { typeof(Atmosphere), typeof(ReagentMixture) })
            ?? throw new MissingMethodException("Stationeers' ore smelting method could not be found.");
        try
        {
            patches.Patch(smelt, transpiler: new HarmonyMethod(typeof(TideOreOffgas), nameof(PatchOreRelease)));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // Ore.Smelt sets energy on a fresh mixture immediately before queuing it.
    // This point covers the arc furnace's world discharge and both pressure
    // branches of enclosed furnaces. Previously degassed stacks skip it.
    private static IEnumerable<CodeInstruction> PatchOreRelease(IEnumerable<CodeInstruction> instructions)
    {
        var setter = AccessTools.PropertySetter(typeof(GasMixture), nameof(GasMixture.TotalEnergy));
        var release = AccessTools.DeclaredMethod(typeof(TideOreOffgas), nameof(FinishOffgas));
        var result = new List<CodeInstruction>();
        int matches = 0;
        foreach (CodeInstruction instruction in instructions)
        {
            if (!instruction.Calls(setter))
            {
                result.Add(instruction);
                continue;
            }

            // Keep the original branch labels and the ref mixture and energy on the stack.
            instruction.opcode = OpCodes.Ldarg_0;
            instruction.operand = null;
            result.Add(instruction);
            result.Add(new CodeInstruction(OpCodes.Ldarg_2));
            result.Add(new CodeInstruction(OpCodes.Call, release));
            matches++;
        }
        if (matches != 3)
            throw new InvalidOperationException("Stationeers changed its ore gas release paths.");
        return result;
    }

    internal static void FinishOffgas(ref GasMixture emitted, MoleEnergy energy, Ore ore, ReagentMixture reagents)
    {
        emitted.TotalEnergy = energy;
        // Ice and solid fuels are also Ore. IndustrialBurner shares FurnaceBase.
        if (!GameManager.RunSimulation || WorldManager.CurrentWorldId != TidePlugin.WorldId ||
            ore is Ice or ISolidFuel or OrganicMaterial or Slag ||
            reagents?.Parent is not (Furnace or AdvancedFurnace or ArcFurnace))
            return;

        MoleQuantity moles = emitted.GetTotalMolesGasses;
        if (moles <= emitted.Pollutant.Quantity)
            return;

        // Transfer the entire gas phase once, including any existing pollutant.
        // Liquid contents retain their native quantities and share of the heat.
        GasMixture gas = emitted.Remove(moles, AtmosphereHelper.MatterState.Gas);
        emitted.Pollutant.Add(moles, gas.TotalEnergy);
    }

    public void Dispose() => patches.UnpatchSelf();
}
