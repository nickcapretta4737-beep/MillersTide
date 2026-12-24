using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Objects;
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
            patches.Patch(AccessTools.DeclaredMethod(typeof(Thing), nameof(Thing.DropReagent), new[] { typeof(bool) }),
                postfix: new HarmonyMethod(typeof(TideOreOffgas), nameof(MarkFurnaceDrop)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(Ore), nameof(Ore.Merge), new[] { typeof(IMergeable) }),
                prefix: new HarmonyMethod(typeof(TideOreOffgas), nameof(BeforeMerge)),
                postfix: new HarmonyMethod(typeof(TideOreOffgas), nameof(AfterMerge)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(Ore), "OnSplitStack", new[] { typeof(Stackable) }),
                postfix: new HarmonyMethod(typeof(TideOreOffgas), nameof(AfterSplit)));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static bool IsMineral(Ore ore) => ore is not null and not (Ice or ISolidFuel or OrganicMaterial or Slag);

    private static bool IsHost => GameManager.RunSimulation && WorldManager.CurrentWorldId == TidePlugin.WorldId;

    // Furnace exports through a connection already set the native, save-backed
    // QuantitySmelted count. Dropping the same reagents into the world uses
    // the Vector3 overload instead, which creates an unmarked stack.
    internal static void MarkFurnaceDrop(Thing __instance, Item __result)
    {
        if (__instance is Furnace or AdvancedFurnace or ArcFurnace &&
            __result is Ore ore && IsMineral(ore) && IsHost)
            ore.QuantitySmelted = Math.Max(0, ore.Quantity);
    }

    private static int Spent(Ore ore) => Math.Max(0, Math.Min(ore.QuantitySmelted, ore.Quantity));

    internal readonly struct MergeState
    {
        internal readonly Ore Source;
        internal readonly int TargetSpent;
        internal readonly int SourceSpent;

        internal MergeState(Ore target, Ore source)
        {
            Source = source;
            TargetSpent = Spent(target);
            SourceSpent = Spent(source);
        }
    }

    // Ore.Merge adds the entire source count even if only part of the stack
    // fits. Keep spent ore in the source first, as the native split does.
    internal static void BeforeMerge(Ore __instance, IMergeable __0, out MergeState __state)
    {
        __state = __0 is Ore source && !ReferenceEquals(source, __instance) &&
            IsMineral(source) && IsMineral(__instance) && IsHost
            ? new MergeState(__instance, source) : default;
    }

    internal static void AfterMerge(Ore __instance, MergeState __state)
    {
        var source = __state.Source;
        if (source is null) return;
        int retained = Math.Min(__state.SourceSpent, Math.Max(0, source.Quantity));
        // A save made with a larger stack limit can make the native merge
        // transfer units backwards. Return their processed count as well.
        int target = __state.TargetSpent + (__state.SourceSpent - retained);
        __instance.QuantitySmelted = Math.Min(target, Math.Max(0, __instance.Quantity));
        source.QuantitySmelted = Math.Min(Math.Max(0, source.Quantity), retained + (target - __instance.QuantitySmelted));
    }

    internal static void AfterSplit(Ore __instance, Stackable __0)
    {
        if (__0 is not Ore split || !IsMineral(split) || !IsMineral(__instance) || !IsHost) return;
        // Both hand splitting and the stacker reduce the original quantity
        // first. Native split copies the excess but leaves it on the parent.
        int retained = Spent(__instance);
        split.QuantitySmelted = Math.Max(0, Math.Min(split.Quantity, __instance.QuantitySmelted - retained));
        __instance.QuantitySmelted = retained;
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
        if (!IsHost || reagents?.Parent is not (Furnace or AdvancedFurnace or ArcFurnace))
            return;

        if (ore is FuelOre { PrefabName: "ItemCharcoal" })
        {
            // Remove the same fraction of every gas and its energy, preserving
            // the native temperature and leaving the fuel prefab untouched.
            var amount = emitted.GetTotalMolesGasses;
            if (amount > MoleQuantity.Zero)
                emitted.Remove(amount * 0.5d, AtmosphereHelper.MatterState.Gas);
            return;
        }
        if (!IsMineral(ore))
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
