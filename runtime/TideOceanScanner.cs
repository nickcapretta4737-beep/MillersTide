using System;
using System.Runtime.CompilerServices;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Items;
using HarmonyLib;

namespace MillersTide;

internal sealed class TideOceanScanner : IDisposable
{
    private const Chemistry.GasType Water = Chemistry.GasType.Water;
    private readonly Harmony patches = new(TidePlugin.ModId + ".oceanScanner");
    private static readonly ConditionalWeakTable<AtmosAnalyser, Atmosphere> Samples = new();

    // The UI reads cached totals outside the atmosphere thread. Bind once at
    // registration so a game API change can disable this hook independently.
    private static readonly AccessTools.FieldRef<Atmosphere, VolumeLitres> LiquidVolume;
    private static readonly AccessTools.FieldRef<Atmosphere, MoleQuantity> TotalMoles;
    private static readonly AccessTools.FieldRef<Atmosphere, PressurekPa> Pressure;

    static TideOceanScanner()
    {
        LiquidVolume = AccessTools.FieldRefAccess<Atmosphere, VolumeLitres>("_totalVolumeLiquidsCached");
        TotalMoles = AccessTools.FieldRefAccess<Atmosphere, MoleQuantity>("_totalMolesCached");
        Pressure = AccessTools.FieldRefAccess<Atmosphere, PressurekPa>("_pressureGassesAndLiquidsCached");
    }

    internal TideOceanScanner()
    {
        var scan = AccessTools.DeclaredMethod(typeof(AtmosAnalyser), "GetScannedAtmosphere", Type.EmptyTypes);
        if (scan?.ReturnType != typeof(Atmosphere))
            throw new MissingMethodException("Stationeers handheld atmosphere scan could not be found.");
        patches.Patch(scan, postfix: new HarmonyMethod(typeof(TideOceanScanner), nameof(ReadWater)));
    }

    private static void ReadWater(AtmosAnalyser __instance, ref Atmosphere __result)
    {
        // Keep targeted suit, tank, network and thermal readings intact.
        if (!TidePlugin.IsWorldSession() || __result == null || __result.BeingDestroyed ||
            (__result.Mode != AtmosphereHelper.AtmosphereMode.World &&
             __result.Mode != AtmosphereHelper.AtmosphereMode.Global) || CursorManager.CursorThing is IThermal)
            return;

        Human player = __instance.RootParentHuman;
        if (!player || player != Human.LocalHuman ||
            !TideWaterMotion.TryGetImmersion(player, player.CenterPosition, out Atmosphere liquid))
            return;

        var temperature = TideVentTemperature.At(player.CenterPosition);
        double molarVolume = Mole.MolarVolume(Water).ToDouble();
        if (liquid != null)
        {
            // A pool inside a room may contain a different liquid or a mix.
            double water = (liquid.GasMixture.Water.Quantity.ToDouble() +
                liquid.GasMixture.PollutedWater.Quantity.ToDouble()) * molarVolume * liquid.LiquidWorldVolumeScale;
            if (!(water > 0d && water >= 0.999d * liquid.TotalVolumeLiquids.ToDouble()))
                return;
            temperature = liquid.Temperature;
        }

        VolumeLitres volume = __result.Volume;
        double litres = volume.ToDouble();
        if (!double.IsFinite(litres) || litres <= 0d || !(molarVolume > 0d))
            return;

        // Only the tablet receives this unregistered sample. Global mode lets
        // multiplayer clients read the mixture's own temperature, with no
        // dependency on a server-replicated temperature for this synthetic cell.
        Atmosphere sample = Samples.GetValue(__instance, static _ => new Atmosphere
        {
            WillSave = false, Mode = AtmosphereHelper.AtmosphereMode.Global, IsCachable = true
        });
        var amount = new MoleQuantity(litres / molarVolume);
        var energy = IdealGas.Energy(temperature, Mole.SpecificHeat(Water), amount);
        sample.Volume = volume;
        sample.GasMixture = new GasMixture(new Mole(Water, amount, energy));
        LiquidVolume(sample) = volume;
        TotalMoles(sample) = amount;
        Pressure(sample) = __result.PressureGassesAndLiquids;
        __result = sample;
    }

    public void Dispose() => patches.UnpatchSelf();
}
