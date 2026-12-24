using System;

namespace MillersTide;

internal static class TideGroundwater
{
    // Gameplay rates in litres per second for one grid touching soil.
    internal static double Rate(bool frame, bool finished, double damageFraction)
    {
        if (!frame) return 1d;
        if (!finished) return .5d;
        if (!double.IsFinite(damageFraction) || damageFraction <= 0d) return 0d;
        return .1d + 1.9d * Math.Min(1d, damageFraction);
    }

    internal static double Litres(double rate, double depthMetres, double waterHeadMetres,
        double insideKPa, double outsideKPa, double gravity, double seconds)
    {
        if (!double.IsFinite(rate) || rate <= 0d || !double.IsFinite(seconds) || seconds <= 0d ||
            !double.IsFinite(depthMetres) || depthMetres <= 0d ||
            !double.IsFinite(waterHeadMetres) || waterHeadMetres < 0d ||
            !double.IsFinite(insideKPa) || insideKPa < 0d || !double.IsFinite(outsideKPa) || outsideKPa < 0d ||
            !double.IsFinite(gravity) || gravity == 0d) return 0d;

        // Both water columns start at the leak. At 1 kg/L, each metre adds |g| kPa.
        double g = Math.Abs(gravity);
        double gasDifference = outsideKPa - insideKPa;
        double drivingKPa = g * (depthMetres - waterHeadMetres) + gasDifference;
        if (drivingKPa <= 0d) return 0d;

        // Outside gas pressure can raise the equilibrium level. Keep the dry rate
        // capped and reduce it continuously as indoor water builds up.
        double dryKPa = g * depthMetres + Math.Max(0d, gasDifference);
        double multiplier = depthMetres >= 30d ? 5d : depthMetres >= 15d ? 3d : depthMetres >= 5d ? 2d : 1d;
        double litres = rate * multiplier * seconds * (drivingKPa / dryKPa);
        return double.IsFinite(litres) ? litres : 0d;
    }
}
