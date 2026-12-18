using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using UnityEngine;

namespace MillersTide;

internal static class TideVentTemperature
{
    internal static TemperatureKelvin At(Vector3 position) =>
        new TemperatureKelvin(TideOceanTemperature.Current.ToDouble() + 110d * TideVents.Heat(position));
}
