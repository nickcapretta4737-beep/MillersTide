using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using HarmonyLib;

namespace MillersTide;

internal sealed class TideOutdoorAtmosphere : IDisposable
{
    private static readonly ConditionalWeakTable<AtmosphereSaveData, PendingOutdoorGas> SavedOutdoorCells = new();
    private static bool loggedRefreshFailure;
    private readonly Harmony patches = new(TidePlugin.ModId + ".outdoorAtmosphere");

    internal TideOutdoorAtmosphere()
    {
        var load = AccessTools.DeclaredMethod(typeof(Atmosphere), nameof(Atmosphere.Load),
            new[] { typeof(AtmosphereSaveData) }) ??
            throw new MissingMethodException("Stationeers' saved atmosphere loader could not be found.");
        loggedRefreshFailure = false;
        patches.Patch(load, postfix: new HarmonyMethod(typeof(TideOutdoorAtmosphere), nameof(RefreshLoadedCell)));
        try
        {
            var freshAir = AccessTools.DeclaredMethod(typeof(GasMixtureHelper), nameof(GasMixtureHelper.Create),
                new[] { typeof(GlobalGasMix), typeof(AtmosphereHelper.MatterState) }) ??
                throw new MissingMethodException("Stationeers' planetary air sampler could not be found.");
            patches.Patch(freshAir, postfix: new HarmonyMethod(typeof(TideOutdoorAtmosphere), nameof(DryWinterAir)));
        }
        catch (Exception exception)
        {
            // Keep the save upgrade available even if the game changes how it samples air.
            UnityEngine.Debug.LogWarning($"Miller's Tide could not dry winter air. {exception}");
        }
    }

    // The planetary cache, new cells and outdoor mixing all sample this source.
    // Filter the returned copy only. Existing air exchanges naturally, and the
    // planet's saved moisture, local exhaust, liquids and sealed rooms stay intact.
    internal static void DryWinterAir(GlobalGasMix __0, AtmosphereHelper.MatterState __1, ref GasMixture __result)
    {
        // Freezing nights begin before the daily high is cold enough for coastal ice.
        if (!TideClimate.WinterActive || __1 is not (AtmosphereHelper.MatterState.Gas or AtmosphereHelper.MatterState.All) ||
            __result.Steam.Quantity <= MoleQuantity.Zero || WorldManager.CurrentWorldId != TidePlugin.WorldId ||
            __0 == null || !ReferenceEquals(__0, PlanetaryAtmosphereSimulation.GetGlobalGasMix())) return;
        __result.Steam.Clear();
    }

    private sealed class PendingOutdoorGas
    {
        internal readonly TideAtmosphereUpgrade Upgrade;
        internal readonly double ReferenceTotal;
        internal readonly TideAtmosphereQuantities Reference;
        internal readonly bool SeedLegacyAcid;

        internal PendingOutdoorGas(TideAtmosphereUpgrade upgrade, double referenceTotal, TideAtmosphereQuantities reference,
            bool seedLegacyAcid)
        {
            Upgrade = upgrade;
            ReferenceTotal = referenceTotal;
            Reference = reference;
            SeedLegacyAcid = seedLegacyAcid;
        }
    }

    internal static void Register(IEnumerable<AtmosphereSaveData> entries, TideAtmosphereUpgrade upgrade,
        double referenceTotal, TideAtmosphereQuantities reference, bool seedLegacyAcid)
    {
        if (entries == null)
            return;
        var pending = new PendingOutdoorGas(upgrade, referenceTotal, reference, seedLegacyAcid);
        ConditionalWeakTable<AtmosphereSaveData, PendingOutdoorGas>.CreateValueCallback preset = _ => pending;
        foreach (AtmosphereSaveData entry in entries)
        {
            if (entry != null && entry.NetworkReferenceId == 0L && entry.ThingReferenceId == 0L &&
                entry.MothershipReferenceId == 0L)
                SavedOutdoorCells.GetValue(entry, preset);
        }
    }

    private static void RefreshLoadedCell(Atmosphere __instance, AtmosphereSaveData __0)
    {
        if (__0 == null || !SavedOutdoorCells.TryGetValue(__0, out var pending) ||
            !SavedOutdoorCells.Remove(__0) ||
            !GameManager.RunSimulation ||
            WorldSetting.Current?.Id != TidePlugin.WorldId || __instance.Mode != AtmosphereHelper.AtmosphereMode.World ||
            __0.NetworkReferenceId != 0L || __0.ThingReferenceId != 0L || __0.MothershipReferenceId != 0L)
            return;

        try
        {
            RefreshOutdoorGas(__instance, pending);
        }
        catch (Exception exception)
        {
            if (!loggedRefreshFailure)
            {
                loggedRefreshFailure = true;
                UnityEngine.Debug.LogWarning($"Miller's Tide skipped a saved outdoor atmosphere cell: {exception}");
            }
        }
    }

    private static void RefreshOutdoorGas(Atmosphere atmosphere, PendingOutdoorGas pending)
    {
        GridController world = GridController.World;
        if (world?.RoomController == null || atmosphere.ParentGridController != world || atmosphere.BeingDestroyed ||
            atmosphere.Room != null)
            return;
        WorldGrid grid = atmosphere.WorldGrid;
        if (PlanetaryAtmosphereSimulation.IsInSpaceAtmosphere(grid) || world.RoomController.GetRoom(grid) != null ||
            Cell.IsInCrewModule(grid, out _) || !world.CanContainAtmos(grid, allowCrewModules: false))
            return;

        GasMixture original = atmosphere.GasMixture;
        GasMixture gas = original;
        double total = gas.GetTotalMolesGasses.ToDouble();
        var source = new TideAtmosphereQuantities(gas.Nitrogen.Quantity.ToDouble(), gas.Oxygen.Quantity.ToDouble(),
            gas.Steam.Quantity.ToDouble(), gas.CarbonDioxide.Quantity.ToDouble(), gas.HydrochloricAcid.Quantity.ToDouble(),
            gas.Ozone.Quantity.ToDouble(), gas.Pollutant.Quantity.ToDouble());
        // Let native mixing refresh exterior pockets whose saved gas differs from the old outdoor mix.
        if (!TideAtmospherePreset.IsAmbientCell(total, source, pending.ReferenceTotal, pending.Reference) ||
            !TideAtmospherePreset.TryGetQuantities(total, source, pending.Upgrade, out var quantities, cachedCell: true,
                seedLegacyAcid: pending.SeedLegacyAcid))
            return;

        TemperatureKelvin temperature = gas.Temperature;
        if (!double.IsFinite(temperature.ToDouble()) || temperature <= TemperatureKelvin.Zero)
            return;
        if (quantities.Nitrogen != source.Nitrogen)
            gas.Nitrogen = AtTemperature(Chemistry.GasType.Nitrogen, quantities.Nitrogen, temperature);
        if (quantities.Oxygen != source.Oxygen)
            gas.Oxygen = AtTemperature(Chemistry.GasType.Oxygen, quantities.Oxygen, temperature);
        if (quantities.Steam != source.Steam)
            gas.Steam = AtTemperature(Chemistry.GasType.Steam, quantities.Steam, temperature);
        if (quantities.Pollutant != source.Pollutant)
            gas.Pollutant = AtTemperature(Chemistry.GasType.Pollutant, quantities.Pollutant, temperature);
        if (quantities.CarbonDioxide != source.CarbonDioxide)
            gas.CarbonDioxide = AtTemperature(Chemistry.GasType.CarbonDioxide, quantities.CarbonDioxide, temperature);
        if (quantities.Acid != source.Acid)
            gas.HydrochloricAcid = AtTemperature(Chemistry.GasType.HydrochloricAcid, quantities.Acid, temperature);
        if (quantities.Ozone != source.Ozone)
            gas.Ozone = AtTemperature(Chemistry.GasType.Ozone, quantities.Ozone, temperature);
        atmosphere.GasMixture = gas;
        try
        {
            atmosphere.UpdateCache();
        }
        catch
        {
            atmosphere.GasMixture = original;
            throw;
        }
    }

    private static Mole AtTemperature(Chemistry.GasType gas, double quantity, TemperatureKelvin temperature)
    {
        var moles = new MoleQuantity(quantity);
        return new Mole(gas, moles, IdealGas.Energy(temperature, Mole.SpecificHeat(gas), moles));
    }

    public void Dispose() => patches.UnpatchSelf();
}
