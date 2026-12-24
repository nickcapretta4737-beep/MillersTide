using System;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Objects.Pipes;

namespace MillersTide;

internal static class FuelGeneratorBalance
{
    // The generator meters a pressure and volume, then burns 90% of that
    // charge. Use the live metered amount so tank temperature and device
    // settings affect full power in exactly the same way as in the stock tick.
    internal const float NativeBurnFraction = .9f;
    private const double Recovery = .5d;
    private static readonly double HydrogenEnergy = Mole.Enthalpy(Chemistry.GasType.Hydrogen);
    private static readonly double NormalDose = FuelElectrolysis.GameHydrogenRate(Chemistry.Temperature.TwentyDegrees);

    // Steam and stored gas don't retain the source water's temperature. Use
    // the same 20 C reference for all normal-rate electrolyzers.
    private static double HydrogenWattsPerJoule(double seconds)
    {
        double dose = FuelElectrolysis.RealisticRate ? FuelElectrolysis.RealHydrogenRate(seconds) : NormalDose;
        double factor = Recovery * ElectrolysisMachine.ActiveUsedPower / (dose * HydrogenEnergy);
        return seconds > 0 && factor > 0 && double.IsFinite(factor) ? factor : 0d;
    }

    internal static MoleQuantity Intake(MoleQuantity stock, in GasMixture inlet, double seconds, float efficiency)
    {
        if (!HydrogenFuel(in inlet) || !(efficiency > 0f)) return stock;
        double conversion = HydrogenWattsPerJoule(seconds);
        if (!(conversion > 0d)) return MoleQuantity.Zero;
        // Consume the complete metered H2/O2 charge. Matching stock electrical
        // power at full flow requires proportionally more gas from storage.
        return stock * (NativeBurnFraction * (double)efficiency / conversion);
    }

    internal static double HydrogenMoles(in GasMixture mix) =>
        (mix.Hydrogen.Quantity + mix.LiquidHydrogen.Quantity).ToDouble();

    // A zero override selects the native efficiency and energy debit. Do not
    // let a trace of another fuel restore the stock payout on electrolytic H2.
    // Mixed fuels retain their stock intake and never receive the BB boost.
    internal static float Calibration(bool hydrogenFuel, double consumedHydrogen,
        double seconds, double released, float stock)
    {
        if (!(stock > 0f && released > 0d && consumedHydrogen > 0d)) return 0f;
        double conversion = HydrogenWattsPerJoule(seconds);
        if (!(conversion > 0d)) return 0f;
        if (hydrogenFuel) return (float)conversion;
        if (conversion >= stock) return 0f;
        double share = Math.Min(1d, consumedHydrogen * HydrogenEnergy / released);
        return (float)(stock + (conversion - stock) * share);
    }

    internal static float Efficiency(float stock, float calibration) =>
        stock > 0f && calibration > 0f ? calibration : stock;

    internal static bool HydrogenFuel(in GasMixture mix) =>
        mix.Hydrogen.Quantity > MoleQuantity.Zero && mix.Oxygen.Quantity > MoleQuantity.Zero &&
        mix.Hydrogen.Quantity >= mix.TotalFuel && mix.Oxygen.Quantity >= mix.TotalOxidiser &&
        mix.TotalHypergolics <= MoleQuantity.Zero;
}
