using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;
using UnityEngine;
using Mode = Assets.Scripts.Atmospherics.AtmosphereHelper.AtmosphereMode;
using State = Assets.Scripts.Atmospherics.AtmosphereHelper.MatterState;

namespace MillersTide;

internal sealed class TideMediumRadiator : IDisposable
{
    private readonly Harmony patches = new(TidePlugin.ModId + ".mediumradiator");

    internal TideMediumRadiator()
    {
        try
        {
            // Retain the game's build-state, port validity and pending network event checks.
            foreach (string name in new[] { nameof(Radiator.OnPreAtmosphere), nameof(Radiator.OnAtmosphericTick) })
            {
                var target = AccessTools.DeclaredMethod(typeof(Radiator), name, Type.EmptyTypes)
                    ?? throw new MissingMethodException(typeof(Radiator).FullName, name);
                patches.Patch(target, transpiler: new HarmonyMethod(typeof(TideMediumRadiator), nameof(PatchPort)));
            }
            if (!Application.isBatchMode && !GameManager.IsBatchMode)
                patches.Patch(AccessTools.DeclaredMethod(typeof(DeviceInputOutput), nameof(DeviceInputOutput.GetPassiveTooltip),
                    new[] { typeof(Collider) }), postfix: new HarmonyMethod(typeof(TideMediumRadiator), nameof(ShowWater)));
        }
        catch
        {
            patches.UnpatchSelf();
            throw;
        }
    }

    internal static IEnumerable<CodeInstruction> PatchPort(IEnumerable<CodeInstruction> instructions)
    {
        var mix = typeof(AtmosphereHelper).GetMethod(nameof(AtmosphereHelper.Mix),
            new[] { typeof(Atmosphere), typeof(Atmosphere), typeof(State) });
        var replacement = typeof(TideMediumRadiator).GetMethod(nameof(MixPort), BindingFlags.NonPublic | BindingFlags.Static);
        if (mix == null || replacement == null) throw new MissingMethodException("Radiator mix method not found.");
        int count = 0;
        foreach (var instruction in instructions)
        {
            if (instruction.Calls(mix))
            {
                count++;
                instruction.opcode = OpCodes.Ldarg_0;
                instruction.operand = null;
                yield return instruction;
                yield return new CodeInstruction(OpCodes.Call, replacement);
            }
            else yield return instruction;
        }
        if (count != 1) throw new InvalidOperationException("Stationeers changed the radiator mixing path.");
    }

    internal static bool IsLiquidModel(string prefab) =>
        prefab is "StructureMediumRadiatorLiquid" or "StructureMediumConvectionRadiatorLiquid";

    private static void MixPort(Atmosphere pipe, Atmosphere chamber, State state, Radiator radiator)
    {
        if (state != State.All || !IsLiquidModel(radiator.PrefabName) || WorldManager.CurrentWorldId != TidePlugin.WorldId)
        {
            AtmosphereHelper.Mix(pipe, chamber, state);
            return;
        }

        if (GameManager.RunSimulation && AtmosphereHelper.CanWriteAccess && !radiator.IsBeingDestroyed)
            Equalize(pipe, chamber);
    }

    private static bool Ready(Atmosphere a, Mode mode) =>
        a != null && a.Mode == mode && !a.BeingDestroyed && a.Volume.ToDouble() > 0d &&
        a.GasMixture.IsValid && Writable(a.GasMixture.Water) && Writable(a.GasMixture.PollutedWater) &&
        Writable(a.GasMixture.Steam);

    private static bool Writable(Mole mole) => mole.IsValid && !mole.ReadOnly;

    private static bool ContainsWater(Atmosphere a) => a.GasMixture.Water.Quantity > MoleQuantity.Zero ||
        a.GasMixture.PollutedWater.Quantity > MoleQuantity.Zero || a.GasMixture.Steam.Quantity > MoleQuantity.Zero;

    internal static void Equalize(Atmosphere pipe, Atmosphere chamber)
    {
        // A one-sided Set can drain a live pipe. Wait for both reservoirs before moving anything.
        if (!Ready(pipe, Mode.Network) || !Ready(chamber, Mode.Thing)) return;
        double volume = pipe.Volume.ToDouble() + chamber.Volume.ToDouble();
        if (!double.IsFinite(volume)) return;
        if (!ContainsWater(pipe) && !ContainsWater(chamber))
        {
            AtmosphereHelper.Mix(pipe, chamber, State.All);
            return;
        }

        // Use the same volume split as AtmosphereHelper.Mix. Two independently rounded float
        // shares can slowly gain or lose mass and heat when the same loop mixes twice per tick.
        double fraction = pipe.Volume.ToDouble() / volume;
        var combined = GasMixtureHelper.Create();
        combined.Add(pipe.GasMixture, State.All);
        combined.Add(chamber.GasMixture, State.All);
        var pipeShare = combined;
        pipeShare.Scale(fraction, State.All);
        combined.Scale(1d - fraction, State.All);
        pipe.GasMixture.Set(pipeShare, State.All);
        chamber.GasMixture.Set(combined, State.All);
    }

    private static void ShowWater(DeviceInputOutput __instance, ref PassiveTooltip __result)
    {
        if (__instance is not MediumRadiatorBase || !IsLiquidModel(__instance.PrefabName) ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId || __instance.IsCursor || !__instance.IsStructureCompleted)
            return;

        string reading = Describe(__instance.InternalAtmosphere, __instance.InputNetwork?.Atmosphere,
            __instance.OutputNetwork?.Atmosphere);
        if (reading == null) return;
        if (string.IsNullOrEmpty(__result.State)) __result.State = reading;
        else __result.Extended = string.IsNullOrEmpty(__result.Extended) ? reading : __result.Extended + "\n" + reading;
    }

    internal static string Describe(Atmosphere chamber, Atmosphere inlet, Atmosphere outlet)
    {
        if (chamber == null || chamber.BeingDestroyed || !chamber.GasMixture.IsValid) return null;
        double steam = 0d;
        double Liquid(Atmosphere a)
        {
            if (a == null || a.BeingDestroyed) return 0d;
            steam += a.GasMixture.Steam.Quantity.ToDouble();
            return a.GasMixture.Water.Quantity.ToDouble() + a.GasMixture.PollutedWater.Quantity.ToDouble();
        }

        double inside = Liquid(chamber);
        double pipes = Liquid(inlet) + (ReferenceEquals(inlet, outlet) ? 0d : Liquid(outlet));
        double total = inside + pipes + steam;
        if (!double.IsFinite(total)) return null;
        if (total == 0d)
            return inlet == null && outlet == null ? null : "No water or steam in radiator or connected pipes";
        double litres = Mole.MolarVolume(Chemistry.GasType.Water).ToDouble();
        return $"Water (clean + polluted)   {inside * litres:0.###} L in radiator   {pipes * litres:0.###} L in pipes\n" +
               $"Total water   {total:0.###} mol including {steam:0.###} mol steam";
    }

    public void Dispose() => patches.UnpatchSelf();
}
