using Assets.Scripts;
using Assets.Scripts.Atmospherics;

namespace MillersTide;

// Only newly sourced seawater is mixed. Drains and transfers of existing
// liquid keep the contents they received, including purified water.
internal static class TideSeawater
{
    private const Chemistry.GasType Clean = Chemistry.GasType.Water;
    private const Chemistry.GasType Polluted = Chemistry.GasType.PollutedWater;
    private const double CleanFraction = 0.01d;

    // Both water types occupy 0.018 L/mol. The game weights its world-cell
    // volume multiplier by mole count, separately from pipe and tank litres.
    internal static double MolarVolume => Mole.MolarVolume(Clean).ToDouble();
    internal static double WorldScale => WorldScaleFor(CleanFraction);
    internal static double WorldScaleFor(double cleanFraction) =>
        cleanFraction * MoleHelper.GetInWorldVolumeMultiplier(Clean) +
        (1d - cleanFraction) * MoleHelper.GetInWorldVolumeMultiplier(Polluted);

    internal static GasMixture Create(double moles)
    {
        GasMixture mix = GasMixtureHelper.Create();
        Add(ref mix, moles, TideOceanTemperature.Current);
        return mix;
    }

    internal static void Add(ref GasMixture mix, double moles, TemperatureKelvin temperature)
    {
        double clean = moles * CleanFraction;
        mix.Add(Portion(Clean, clean, temperature));
        mix.Add(Portion(Polluted, moles - clean, temperature));
    }

    private static Mole Portion(Chemistry.GasType type, double moles, TemperatureKelvin temperature)
    {
        var amount = new MoleQuantity(moles);
        return new Mole(type, amount, IdealGas.Energy(temperature, Mole.SpecificHeat(type), amount));
    }
}
