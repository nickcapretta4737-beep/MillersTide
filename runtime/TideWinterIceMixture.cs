using System.Collections.Generic;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;

namespace MillersTide;

internal sealed partial class TideWinterIce
{
    internal static void Configure(Ice ice)
    {
        // Stock water ice releases 25 mol per unit. These binary-exact
        // quantities give the same total and no nitrogen. Set the melt
        // threshold one kelvin above polluted water's triple point.
        const float kelvin = 277.15f;
        ice.temperature = ice.meltTemperature = kelvin;
        ice.SpawnContents = new List<SpawnGas>
        {
            new(Chemistry.GasType.PollutedWater, 24.75f, kelvin),
            new(Chemistry.GasType.Water, .25f, kelvin)
        };
    }
}
