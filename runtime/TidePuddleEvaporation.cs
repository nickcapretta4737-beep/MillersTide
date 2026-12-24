using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using HarmonyLib;

namespace MillersTide;

internal static class TidePuddleEvaporation
{
    internal static void Register(Harmony patches)
    {
        var target = AccessTools.DeclaredMethod(typeof(Atmosphere), nameof(Atmosphere.StateChange), Type.EmptyTypes)
            ?? throw new MissingMethodException("Stationeers' atmosphere phase change could not be found.");
        patches.Patch(target, transpiler: new HarmonyMethod(typeof(TidePuddleEvaporation), nameof(UseCellHumidity)));
    }

    private static IEnumerable<CodeInstruction> UseCellHumidity(IEnumerable<CodeInstruction> instructions)
    {
        var original = AccessTools.DeclaredMethod(typeof(GasMixture), nameof(GasMixture.StateChange),
            new[] { typeof(AtmosphereHelper.MatterState), typeof(PressurekPa), typeof(VolumeLitres) });
        var replacement = AccessTools.DeclaredMethod(typeof(TidePuddleEvaporation), nameof(ChangeCell));
        var result = new List<CodeInstruction>(instructions);
        if (original == null || replacement == null || result.FindAll(i => i.Calls(original)).Count != 1)
            throw new InvalidOperationException("Stationeers changed its atmosphere phase calculation.");

        // Keep the original checks, latent energy accounting and condensation effects.
        int index = result.FindIndex(i => i.Calls(original));
        var call = result[index];
        var cell = new CodeInstruction(OpCodes.Ldarg_0);
        cell.labels.AddRange(call.labels);
        call.labels.Clear();
        result.Insert(index, cell);
        call.opcode = OpCodes.Call;
        call.operand = replacement;
        if (!TideStillWater.PatchIceChecks(result))
            UnityEngine.Debug.LogWarning("Miller's Tide could not identify the world ice checks. Keeping native freezing.");
        return result;
    }

    private static GasMixture ChangeCell(ref GasMixture mix, AtmosphereHelper.MatterState state,
        PressurekPa pressure, VolumeLitres gasVolume, Atmosphere cell)
    {
        if (state != AtmosphereHelper.MatterState.All || cell.Mode != AtmosphereHelper.AtmosphereMode.World ||
            cell.BeingDestroyed || !AtmosphereHelper.CanWriteAccess || !GameManager.RunSimulation ||
            GameManager.GameState != GameState.Running ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId || GridController.World == null ||
            cell.ParentGridController != GridController.World ||
            (mix.Steam.Quantity <= MoleQuantity.Zero && mix.Water.Quantity <= MoleQuantity.Zero &&
             mix.PollutedWater.Quantity <= MoleQuantity.Zero) ||
            !IsShallowCell(cell, gasVolume) ||
            PlanetaryAtmosphereSimulation.IsInSpaceAtmosphere(cell.WorldGrid) || Cell.IsInCrewModule(cell.WorldGrid, out _))
            return mix.StateChange(state, pressure, gasVolume);

        return ChangeWater(ref mix, pressure, gasVolume);
    }

    // World litres include Stationeers' liquid scale. Include dry neighbours so steam can spread
    // through air without immediately condensing on reaching the next cell.
    internal static bool IsShallow(double litres, double capacity) =>
        litres >= 0 && litres <= 25 && capacity > 0 && litres <= capacity * 0.005;

    private static bool IsShallowCell(Atmosphere cell, VolumeLitres gasVolume)
    {
        double capacity = cell.Volume.ToDouble();
        return ShallowFromGasSpace(capacity, gasVolume.ToDouble(), Atmosphere.GetMinimumGasVolume(cell.Mode).ToDouble())
            ?? IsShallow(cell.TotalVolumeLiquids.ToDouble(), capacity);
    }

    // StateChange just computed max(capacity - liquid, minimum gas). Avoid a second
    // pass over every liquid species in humid cells. Read the exact mixture at the
    // clamp or near a cutoff, where subtracting the free volume can lose precision.
    internal static bool? ShallowFromGasSpace(double capacity, double gas, double minimumGas)
    {
        if (!(capacity > 0 && capacity < double.PositiveInfinity && gas > minimumGas && gas <= capacity))
            return null;
        double limit = Math.Min(25d, capacity * .005d);
        double liquid = capacity - gas;
        if (Math.Abs(liquid - limit) <= capacity * 1e-6d) return null;
        return liquid < limit;
    }

    internal static GasMixture ChangeWater(ref GasMixture mix, PressurekPa pressure, VolumeLitres gasVolume)
    {
        var temperature = mix.Temperature;
        if (!(temperature.ToDouble() > 276.15) || !(gasVolume.ToDouble() > 0))
            return mix.StateChange(AtmosphereHelper.MatterState.All, pressure, gasVolume);
        var humidity = IdealGas.Pressure(mix.Steam.Quantity, temperature, gasVolume);
        if (!(humidity.ToDouble() >= 0 && humidity < pressure))
            return mix.StateChange(AtmosphereHelper.MatterState.All, pressure, gasVolume);

        // Only water uses partial pressure. Keep the native phase rules for all other species.
        Mole steam = mix.Steam, water = mix.Water, polluted = mix.PollutedWater;
        GasMixture products;
        try
        {
            mix.Steam = mix.Water = mix.PollutedWater = default;
            products = mix.StateChange(AtmosphereHelper.MatterState.All, pressure, gasVolume);
        }
        finally
        {
            mix.Steam = steam;
            mix.Water = water;
            mix.PollutedWater = polluted;
        }

        var condensed = mix.Steam.ChangeState(humidity, gasVolume, TemperatureKelvin.Zero, true);
        if (condensed.IsValid)
        {
            if (!products.IsValid)
                products = GasMixtureHelper.Create();
            products.Add(condensed);
        }
        var cleanVapor = mix.Water.ChangeState(humidity, gasVolume, TemperatureKelvin.Zero, true);
        var dirtyVapor = mix.PollutedWater.ChangeState(humidity, gasVolume, TemperatureKelvin.Zero, true);
        if (cleanVapor.IsValid || dirtyVapor.IsValid)
        {
            // Share evaporative cooling with the cell before the game's ice check.
            if (cleanVapor.IsValid)
                mix.Add(cleanVapor);
            if (dirtyVapor.IsValid)
                mix.Add(dirtyVapor);
            mix.EqualiseInternalEnergy();
        }
        return products;
    }
}
