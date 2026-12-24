using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Serialization;
using UnityEngine;

namespace MillersTide;

internal static class TideLoadedAtmosphere
{
    internal static bool Upgrade(XmlSaveLoad.WorldData world, TideAtmosphereUpgrade upgrade)
    {
        var planet = world.PlanetaryAtmosphere;
        if (planet == null || !upgrade.Needed)
            return true;

        var saved = planet.GlobalGasMix;
        if (saved == null)
        {
            if (upgrade.ReduceAcid)
                HalveReservoirAcid(planet);
            return true;
        }

        // Let the native snapshot type interpret missing fields and identify the gas phase.
        var mix = new GlobalGasMix(new VolumeLitres(1d));
        mix.Load(saved);
        double total = mix.TotalQuantityGas().ToDouble();
        double Quantity(Chemistry.GasType gas) => mix.Get(gas).ToDouble();
        var source = new TideAtmosphereQuantities(Quantity(Chemistry.GasType.Nitrogen), Quantity(Chemistry.GasType.Oxygen),
            Quantity(Chemistry.GasType.Steam), Quantity(Chemistry.GasType.CarbonDioxide),
            Quantity(Chemistry.GasType.HydrochloricAcid), Quantity(Chemistry.GasType.Ozone), Quantity(Chemistry.GasType.Pollutant));
        bool seedLegacyAcid = upgrade.Source == TideAtmosphereRevision.Original && source.Acid == 0d &&
            !HasAcid(saved) && !HasAcid(planet.LiquidClouds) && !HasAcid(planet.IceClouds) && !HasAcid(planet.IceCaps);
        if (!TideAtmospherePreset.TryGetQuantities(total, source, upgrade, out var target, seedLegacyAcid: seedLegacyAcid))
        {
            Debug.LogWarning("Miller's Tide could not balance the saved atmosphere against its nitrogen reserve.");
            return false;
        }

        TideOutdoorAtmosphere.Register(world.Atmospheres, upgrade, total, source, seedLegacyAcid);
        if (source.Nitrogen != target.Nitrogen)
            saved.Nitrogen = new DoubleReference(target.Nitrogen);
        if (source.Oxygen != target.Oxygen)
            saved.Oxygen = new DoubleReference(target.Oxygen);
        if (source.Steam != target.Steam)
            saved.Steam = new DoubleReference(target.Steam);
        if (source.Pollutant != target.Pollutant)
            saved.Pollutant = new DoubleReference(target.Pollutant);
        if (source.CarbonDioxide != target.CarbonDioxide)
            saved.CarbonDioxide = new DoubleReference(target.CarbonDioxide);
        if (source.Acid != target.Acid)
            saved.HydrochloricAcid = new DoubleReference(target.Acid);
        if (source.Ozone != target.Ozone)
            saved.Ozone = new DoubleReference(target.Ozone);
        if (upgrade.ReduceAcid)
            HalveReservoirAcid(planet);
        Debug.Log($"Miller's Tide updated the outdoor atmosphere to {target.Oxygen / total:P2} oxygen, " +
            $"{target.Steam / total:P2} steam, and {target.Acid / total:P2} hydrochloric acid gas.");
        return true;
    }

    private static bool HasAcid(GlobalGasMixSaveData reservoir) => reservoir != null &&
        (reservoir.HydrochloricAcid is { Value: > 0d } || reservoir.LiquidHydrochloricAcid is { Value: > 0d });

    private static void HalveReservoirAcid(PlanetaryAtmosphereSaveData planet)
    {
        // Native weather can return dissolved or frozen acid to the atmosphere after loading.
        if (planet.GlobalGasMix is { } ground)
            ground.LiquidHydrochloricAcid = HalfAcid(ground.LiquidHydrochloricAcid);
        HalveCloudOrIceAcid(planet.LiquidClouds);
        HalveCloudOrIceAcid(planet.IceClouds);
        HalveCloudOrIceAcid(planet.IceCaps);
    }

    private static void HalveCloudOrIceAcid(GlobalGasMixSaveData reservoir)
    {
        if (reservoir == null)
            return;
        reservoir.HydrochloricAcid = HalfAcid(reservoir.HydrochloricAcid);
        reservoir.LiquidHydrochloricAcid = HalfAcid(reservoir.LiquidHydrochloricAcid);
    }

    private static DoubleReference HalfAcid(DoubleReference acid) => acid is { Value: > 0d } && double.IsFinite(acid.Value)
        ? new DoubleReference(acid.Value * 0.5d) : acid;
}
