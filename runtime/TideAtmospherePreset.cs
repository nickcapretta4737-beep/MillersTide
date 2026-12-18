using System;

namespace MillersTide;

internal sealed class TideAtmosphereRevision
{
    internal static readonly TideAtmosphereRevision Original = new(0);
    internal static readonly TideAtmosphereRevision LegacyGases = new(1);
    internal static readonly TideAtmosphereRevision Pollutant = new(2);
    internal static readonly TideAtmosphereRevision ReducedOzone = new(3);
    internal static readonly TideAtmosphereRevision OxygenAndSteam = new(4);
    internal static readonly TideAtmosphereRevision Current = new(5);

    internal readonly int Version;

    private TideAtmosphereRevision(int version) => Version = version;
}

internal readonly struct TideAtmosphereQuantities
{
    internal readonly double Nitrogen;
    internal readonly double Oxygen;
    internal readonly double Steam;
    internal readonly double CarbonDioxide;
    internal readonly double Acid;
    internal readonly double Ozone;
    internal readonly double Pollutant;

    internal TideAtmosphereQuantities(double nitrogen, double oxygen, double steam, double carbonDioxide,
        double acid, double ozone, double pollutant)
    {
        Nitrogen = nitrogen;
        Oxygen = oxygen;
        Steam = steam;
        CarbonDioxide = carbonDioxide;
        Acid = acid;
        Ozone = ozone;
        Pollutant = pollutant;
    }

    internal double CarrierGas => Nitrogen + Oxygen;
    internal double Total => CarrierGas + Steam + CarbonDioxide + Acid + Ozone + Pollutant;
}

internal static class TideAtmospherePreset
{
    internal const double OzoneFraction = 0.0075d;
    internal const double OxygenFraction = 0.10d;
    internal const double SteamFraction = 0.02d;
    private const double AmbientMatchTolerance = 0.001d;

    internal static bool TryGetQuantities(double total, TideAtmosphereQuantities source, TideAtmosphereRevision revision,
        out TideAtmosphereQuantities quantities, bool cachedCell = false, bool seedLegacyAcid = true)
    {
        quantities = default;
        if (total <= 0d || !TideSchedule.IsFinite(total) ||
            !IsQuantity(source.Nitrogen) || !IsQuantity(source.Oxygen) || !IsQuantity(source.Steam) ||
            !IsQuantity(source.CarbonDioxide) || !IsQuantity(source.Acid) || !IsQuantity(source.Ozone) ||
            !IsQuantity(source.Pollutant))
            return false;

        bool includeLegacyGases = revision == TideAtmosphereRevision.Original;
        double newCarbonDioxide = includeLegacyGases ? Math.Max(source.CarbonDioxide, total * 0.03d) : source.CarbonDioxide;
        double newAcid = source.Acid;
        if (revision.Version < TideAtmosphereRevision.Current.Version)
        {
            newAcid *= 0.5d;
            if (includeLegacyGases && seedLegacyAcid)
                newAcid = Math.Max(newAcid, total * 0.005d);
        }
        double newPollutant = revision.Version < TideAtmosphereRevision.Pollutant.Version
            ? Math.Max(source.Pollutant, total * 0.01d) : source.Pollutant;
        double newOzone = source.Ozone;
        if (revision.Version < TideAtmosphereRevision.ReducedOzone.Version)
        {
            double target = total * OzoneFraction;
            // Existing exterior cells may already have less ozone after local mixing.
            newOzone = cachedCell && !includeLegacyGases ? Math.Min(source.Ozone, target) : target;
        }
        bool updateOxygenAndSteam = revision.Version < TideAtmosphereRevision.OxygenAndSteam.Version;
        double newOxygen = updateOxygenAndSteam ? total * OxygenFraction : source.Oxygen;
        double newSteam = updateOxygenAndSteam ? total * SteamFraction : source.Steam;
        double nitrogenDebit = newOxygen - source.Oxygen + (newSteam - source.Steam) +
            (newCarbonDioxide - source.CarbonDioxide) + (newAcid - source.Acid) + (newOzone - source.Ozone) +
            (newPollutant - source.Pollutant);
        double newNitrogen = source.Nitrogen - nitrogenDebit;
        if (!IsQuantity(newNitrogen))
            return false;

        quantities = new TideAtmosphereQuantities(newNitrogen, newOxygen, newSteam, newCarbonDioxide, newAcid,
            newOzone, newPollutant);
        return true;
    }

    internal static bool IsAmbientCell(double total, TideAtmosphereQuantities cell,
        double referenceTotal, TideAtmosphereQuantities reference)
    {
        double carrier = cell.CarrierGas;
        double referenceCarrier = reference.CarrierGas;
        if (!TideSchedule.IsFinite(total) || !TideSchedule.IsFinite(referenceTotal) ||
            !(total > 0d && referenceTotal > 0d && carrier > 0d && referenceCarrier > 0d))
            return false;

        // Compare permanent gases independently of water and acid that can condense in place.
        double scale = carrier / referenceCarrier;
        double tolerance = carrier * AmbientMatchTolerance;
        return Math.Abs(cell.Oxygen - reference.Oxygen * scale) <= tolerance &&
            Math.Abs(cell.CarbonDioxide - reference.CarbonDioxide * scale) <= tolerance &&
            cell.Steam <= reference.Steam * scale + tolerance && cell.Acid <= reference.Acid * scale + tolerance &&
            cell.Ozone <= reference.Ozone * scale + tolerance &&
            Math.Abs(cell.Pollutant - reference.Pollutant * scale) <= tolerance &&
            Math.Abs(total - cell.Total - (referenceTotal - reference.Total) * scale) <= tolerance;
    }

    private static bool IsQuantity(double amount) => amount >= 0d && TideSchedule.IsFinite(amount);
}
