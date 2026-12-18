using System;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Mode = Assets.Scripts.Atmospherics.AtmosphereHelper.AtmosphereMode;
using State = Assets.Scripts.Atmospherics.AtmosphereHelper.MatterState;

namespace MillersTide;

// Passive inlets have about two metres of water head. Even in a high-pressure
// room they must leave ample margin for pipes continuing into lower pressure.
internal static class TidePassiveDrain
{
    private const double HeadKPa = 20d;
    private static double Limit(Atmosphere source) => Math.Min(source.PressureGasses.ToDouble() + HeadKPa,
        Chemistry.Limits.MAXPressureLiquidPipe.ToDouble() * .5d);

    private static bool Ready(Atmosphere source, Atmosphere pipe) =>
        GameManager.RunSimulation && GameManager.GameState == GameState.Running && !WorldManager.IsGamePaused &&
        AtmosphereHelper.CanWriteAccess && Valid(source, Mode.World) && Valid(pipe, Mode.Network);

    private static bool Valid(Atmosphere a, Mode mode) => a != null && a.Mode == mode &&
        !a.BeingDestroyed && !a.IsAwaitingEvent && a.GasMixture.IsValid &&
        a.Volume.ToDouble() > 0d && double.IsFinite(a.Volume.ToDouble());

    // The native .99 safety factor limits each transfer. Apply it to the total
    // contents too, so repeated ticks or adjacent inlets cannot fill the reserve.
    private static double Capacity(Atmosphere pipe, double safetyRatio) =>
        Math.Min(pipe.Volume.ToDouble() * Math.Min(.99d, safetyRatio),
            (pipe.Volume - Atmosphere.GetMinimumGasVolume(Mode.Network)).ToDouble() - .01d) -
        pipe.GasMixture.VolumeLiquids.ToDouble();

    // Only replaces DrainLiquids inside FloorDrain.DrainFromNextShell. Preview a
    // proportional sample on a copy and let the stock transfer move the real mix.
    internal static double CollectLiquid(Atmosphere source, Atmosphere pipe, VolumeLitres limit, float safetyRatio)
    {
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId)
        {
            AtmosphereHelper.DrainLiquids(source, pipe, limit, safetyRatio);
            return 0d;
        }
        if (!Ready(source, pipe)) return 0d;
        double scale = source.LiquidWorldVolumeScale;
        double litres = Math.Min(limit.ToDouble() / scale, Capacity(pipe, safetyRatio));
        if (!(scale > 0d && litres > 0d) || !double.IsFinite(scale) || !double.IsFinite(litres)) return 0d;
        var sample = source.GasMixture;
        double molarVolume = sample.GetMolarVolumeLiquids().ToDouble();
        if (!(molarVolume > 0d)) return 0d;
        litres = Math.Min(litres, sample.VolumeLiquids.ToDouble());
        var incoming = sample.Remove(new MoleQuantity(litres / molarVolume), State.Liquid);
        double fraction = AcceptedFraction(pipe, incoming, Limit(source));
        if (!(fraction > 0d)) return 0d;
        // Only count water actually removed by the native transfer. A pressure
        // limit, a full pipe or a non-water spill must not cause suction.
        double before = WaterMoles(source);
        AtmosphereHelper.DrainLiquids(source, pipe, new VolumeLitres(litres * fraction * scale), safetyRatio);
        return Math.Max(0d, before - WaterMoles(source)) * TideSeawater.MolarVolume * scale;
    }

    private static double WaterMoles(Atmosphere cell) =>
        cell.GasMixture.Water.Quantity.ToDouble() + cell.GasMixture.PollutedWater.Quantity.ToDouble();

    internal static double CollectOcean(Atmosphere source, Atmosphere pipe, double requested, TemperatureKelvin temperature)
    {
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId || !Ready(source, pipe)) return 0d;
        double litres = Math.Min(requested, Capacity(pipe, .99d));
        if (!(litres > 0d) || !double.IsFinite(requested)) return 0d;
        var water = GasMixtureHelper.Create();
        TideSeawater.Add(ref water, litres / TideSeawater.MolarVolume, temperature);
        double fraction = AcceptedFraction(pipe, water, Limit(source));
        if (!(fraction > 0d)) return 0d;
        if (fraction < 1d) water.Scale(fraction, State.Liquid);
        pipe.Add(water);
        return litres * fraction;
    }

    private static double AcceptedFraction(Atmosphere pipe, GasMixture incoming, double limit)
    {
        if (!(pipe.PressureGassesAndLiquids.ToDouble() < limit) || !incoming.IsValid) return 0d;
        var gas = pipe.GasMixture.GetTotalMolesGasses;
        if (gas.ToDouble() == 0d) return 1d;
        double space = pipe.GetGasVolume().ToDouble();
        double heat = pipe.GasMixture.TotalEnergy.ToDouble();
        double capacity = pipe.GasMixture.HeatCapacity.ToDouble();
        double volume = incoming.VolumeLiquids.ToDouble();
        double addedHeat = incoming.TotalEnergy.ToDouble();
        double addedCapacity = incoming.HeatCapacity.ToDouble();
        // Liquid displaces gas and can heat it. Use the same mixed temperature
        // and ideal gas law as Atmosphere before taking anything from the world.
        bool Fits(double f)
        {
            double kelvin = (heat + addedHeat * f) / (capacity + addedCapacity * f);
            return IdealGas.Pressure(gas, new TemperatureKelvin(kelvin), new VolumeLitres(space - volume * f))
                .ToDouble() <= limit;
        }
        if (Fits(1d)) return 1d;
        double low = 0d, high = 1d;
        for (int i = 0; i < 28; i++)
        {
            double mid = (low + high) * .5d;
            if (Fits(mid)) low = mid;
            else high = mid;
        }
        return low;
    }

    internal static bool AllowGasMix(Atmosphere source, Atmosphere pipe)
    {
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId) return true;
        if (!Ready(source, pipe)) return false;
        // Native equalisation divides all gases by available headspace, then
        // combines their energy with the liquid already in each destination.
        var mix = GasMixtureHelper.Create();
        mix.Add(source.GasMixture, State.Gas);
        mix.Add(pipe.GasMixture, State.Gas);
        var space = pipe.GetGasVolume();
        mix.Scale((space / (source.GetGasVolume() + space)).ToFloat(), State.Gas);
        var preview = pipe.GasMixture;
        preview.Set(mix, State.Gas);
        double pressure = IdealGas.Pressure(preview.GetTotalMolesGasses, preview.Temperature, space).ToDouble();
        return pressure <= Limit(source) || pressure < pipe.PressureGasses.ToDouble();
    }
}
