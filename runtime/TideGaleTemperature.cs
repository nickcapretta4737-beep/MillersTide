using System;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using HarmonyLib;
using Weather;

namespace MillersTide;

internal sealed class TideGaleTemperature : IDisposable
{
    private readonly Harmony patches = new(TidePlugin.ModId + ".galeTemperature");

    internal TideGaleTemperature()
    {
        // The XML weather offset is linear between 70 and 110 degrees. It cannot
        // cancel the island's eased 45–135 degree sunrise or latent heat offsets.
        var temperature = AccessTools.DeclaredMethod(typeof(GlobalGasMix), nameof(GlobalGasMix.GetGlobalGasMixTemperature),
            new[] { typeof(GlobalAtmosphereData), typeof(float), typeof(float) });
        var cache = AccessTools.DeclaredMethod(typeof(PlanetaryAtmosphereSimulation),
            nameof(PlanetaryAtmosphereSimulation.CacheTemperatureCurveOffsets), Type.EmptyTypes);
        if (temperature == null || cache == null)
            throw new MissingMethodException("Stationeers' global atmosphere temperature hooks could not be found.");
        try
        {
            patches.Patch(temperature, postfix: new HarmonyMethod(typeof(TideGaleTemperature), nameof(CoolOutsideAir)));
            patches.Patch(cache, postfix: new HarmonyMethod(typeof(TideGaleTemperature), nameof(UpdateClimateCache)));
        }
        catch
        {
            patches.UnpatchSelf();
            throw;
        }
    }

    // Both overloads use this path to make fresh outdoor air. Leave individual
    // atmosphere cells, sealed rooms and stored gases to the native simulation.
    private static void CoolOutsideAir(GlobalAtmosphereData __0, ref TemperatureKelvin __result)
    {
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId || __0 == null ||
            !ReferenceEquals(__0, WorldSetting.Current?.Data?.GlobalAtmosphereData)) return;
        var climate = TideClimate.Current;
        bool gale = TideDawnStorm.IsActive;
        if (climate.Enabled || gale)
            __result = new TemperatureKelvin(climate.AirKelvin(__result.ToDouble(), gale));
    }

    private static void UpdateClimateCache()
    {
        // Stationeers calculates the climate display separately from the gas
        // mix. Each tick supplies a fresh aggregate, even when the gale ends.
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId) return;
        // Clear the previous offset on every clear tick before applying today's correction.
        if (!WeatherManager.IsWeatherEventRunning)
            PlanetaryAtmosphereSimulation.WeatherOffset = TemperatureKelvin.Zero;
        var climate = TideClimate.Current;
        bool gale = TideDawnStorm.IsActive;
        if (!climate.Enabled && !gale) return;
        var source = PlanetaryAtmosphereSimulation.AggregateTemperature;
        var outside = new TemperatureKelvin(climate.AirKelvin(source.ToDouble(), gale));
        PlanetaryAtmosphereSimulation.WeatherOffset += outside - source;
        PlanetaryAtmosphereSimulation.AggregateTemperature = outside;
    }

    public void Dispose() => patches.UnpatchSelf();
}
