using System;

namespace MillersTide;

internal static class TideTidalHydraulics
{
    internal const double MinimumDropMetres = 2d;
    internal const double FullPowerDropMetres = 4d;
    private const double MaximumPressureHeadMetres = 12d;
    internal const double LitresPerSecond = 10d;
    internal const double MaximumWatts = 90d * LitresPerSecond;
    internal const double Gravity = 12.75d;
    private const double WaterKgPerLitre = 0.997d;
    private const double OneFrameJoulesPerLitre = MinimumDropMetres * Gravity * WaterKgPerLitre * 0.60d;

    internal static double JoulesPerLitre(double drop, double inletKpa, double outletKpa)
    {
        if (!double.IsFinite(drop) || !double.IsFinite(inletKpa) || !double.IsFinite(outletKpa) ||
            drop < MinimumDropMetres || inletKpa < 0d || outletKpa < 0d)
            return 0d;

        // Keep the one-frame rating and ramp to full power at exactly two frames.
        const double rated = MaximumWatts / LitresPerSecond;
        double fraction = Math.Min(1d, (drop - MinimumDropMetres) / (FullPowerDropMetres - MinimumDropMetres));
        double output = OneFrameJoulesPerLitre + fraction * (rated - OneFrameJoulesPerLitre);

        // Extra height can still overcome outlet pressure without increasing the rating.
        double headKpa = Math.Min(drop, MaximumPressureHeadMetres) * Gravity * WaterKgPerLitre;
        double backpressure = Math.Max(0d, outletKpa - inletKpa);
        return output * Math.Max(0d, 1d - backpressure / headKpa);
    }

    internal static double TransferLitres(double seconds, double waterLitres, double freeLitres)
    {
        if (!double.IsFinite(seconds) || !double.IsFinite(waterLitres) || !double.IsFinite(freeLitres) ||
            !(seconds > 0d) || !(waterLitres > 0d) || !(freeLitres > 0d))
            return 0d;

        return Math.Min(seconds * LitresPerSecond, Math.Min(waterLitres, freeLitres));
    }

    internal static float ReserveWatts(ref double joules, double seconds)
    {
        if (!double.IsFinite(seconds) || !(seconds > 0d) || !(joules > 0d))
            return 0f;

        double offer = Math.Min(MaximumWatts, joules / seconds);
        joules = Math.Max(0d, joules - offer * seconds);
        return (float)offer;
    }
}
