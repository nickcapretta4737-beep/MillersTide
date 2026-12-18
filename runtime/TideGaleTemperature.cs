using System;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using HarmonyLib;
using Weather;

namespace MillersTide;

internal sealed class TideGaleTemperature : IDisposable
{
    private static readonly TemperatureKelvin ColdFront = new(283.15d);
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
        if (TideDawnStorm.IsActive && __0 != null && ReferenceEquals(__0, WorldSetting.Current?.Data?.GlobalAtmosphereData))
            __result = ColdFront;
    }

    private static void UpdateClimateCache()
    {
        // Stationeers calculates the climate display separately from the gas
        // mix. Each tick supplies a fresh aggregate, even when the gale ends.
        if (TideDawnStorm.IsActive)
        {
            PlanetaryAtmosphereSimulation.WeatherOffset += ColdFront - PlanetaryAtmosphereSimulation.AggregateTemperature;
            PlanetaryAtmosphereSimulation.AggregateTemperature = ColdFront;
        }
        else if (!WeatherManager.IsWeatherEventRunning && WorldManager.CurrentWorldId == TidePlugin.WorldId)
        {
            // The native cache leaves the previous weather offset on display.
            PlanetaryAtmosphereSimulation.WeatherOffset = TemperatureKelvin.Zero;
        }
    }

    public void Dispose() => patches.UnpatchSelf();
}
