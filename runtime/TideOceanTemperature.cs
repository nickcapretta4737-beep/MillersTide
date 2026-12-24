using Assets.Scripts;
using Assets.Scripts.Atmospherics;

namespace MillersTide;

internal static class TideOceanTemperature
{
    // Both simulation and client atmosphere ticks cache the current planetary
    // temperature, including the Dawn Gale. Avoid reading a mixed local cell
    // here: it can already contain water from an earlier tick.
    internal static TemperatureKelvin Current
    {
        get
        {
            var climate = TideClimate.Current;
            if (climate.Enabled) return new TemperatureKelvin(climate.SeaC + 273.15d);
            var temperature = PlanetaryAtmosphereSimulation.AggregateTemperature;
            double kelvin = temperature.ToDouble();
            return double.IsFinite(kelvin) && kelvin > 0d ? temperature : new TemperatureKelvin(283.15d);
        }
    }
}
