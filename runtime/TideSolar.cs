using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using Assets.Scripts.Objects.Electrical;
using HarmonyLib;
using Weather;

namespace MillersTide;

internal sealed class TideSolar : IDisposable
{
    // Installed Vulcan2 uses Janus's 2402 W/m² at 1 AU, and its closest
    // distance is 1.2 AU × (1 - 0.30) = 0.84 AU.
    private const float VulcanPeakIrradiance = 2402f / (0.84f * 0.84f);
    private const float OutputMultiplier = 0.75f;
    private const float FogMultiplier = 0.10f;
    private readonly Harmony patches = new Harmony(TidePlugin.ModId + ".solar");

    internal TideSolar()
    {
        var output = AccessTools.DeclaredMethod(typeof(SolarPanel), nameof(SolarPanel.PowerGenerated), Type.EmptyTypes)
            ?? throw new MissingMethodException("Stationeers' solar panel output method could not be found.");
        try
        {
            patches.Patch(output,
                transpiler: new HarmonyMethod(typeof(TideSolar), nameof(UseMillerPanelRules)),
                postfix: new HarmonyMethod(typeof(TideSolar), nameof(ScalePanelOutput)));
        }
        catch
        {
            patches.UnpatchSelf();
            throw;
        }
    }

    private static IEnumerable<CodeInstruction> UseMillerPanelRules(IEnumerable<CodeInstruction> instructions)
    {
        var irradiance = AccessTools.PropertyGetter(typeof(OrbitalSimulation), nameof(OrbitalSimulation.SolarIrradiance));
        var benchmark = AccessTools.DeclaredMethod(typeof(TideSolar), nameof(PanelIrradiance));
        var weather = AccessTools.DeclaredMethod(typeof(WeatherManager), nameof(WeatherManager.CurrentEventAffects),
            new[] { typeof(float) });
        var panelWeather = AccessTools.DeclaredMethod(typeof(TideSolar), nameof(StormAffectsPanel));
        if (irradiance == null || benchmark == null || weather == null || panelWeather == null)
            throw new MissingMethodException("Stationeers panel irradiance or weather lookup could not be found.");

        var result = new List<CodeInstruction>(instructions);
        int irradianceMatches = 0;
        int weatherMatches = 0;
        foreach (CodeInstruction instruction in result)
        {
            if (instruction.Calls(irradiance))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = benchmark;
                irradianceMatches++;
            }
            else if (instruction.Calls(weather))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = panelWeather;
                weatherMatches++;
            }
        }
        if (irradianceMatches != 1 || weatherMatches != 1)
            throw new InvalidOperationException("Stationeers changed the solar panel output calculation.");
        return result;
    }

    private static float PanelIrradiance() =>
        WorldManager.CurrentWorldId == TidePlugin.WorldId ? VulcanPeakIrradiance : OrbitalSimulation.SolarIrradiance;

    // The dawn gale leaves the panel's nonlinear efficiency on its clear-weather curve.
    private static bool StormAffectsPanel(float height) =>
        !TideDawnStorm.IsActive && WeatherManager.CurrentEventAffects(height);

    private static void ScalePanelOutput(SolarPanel __instance, ref float __result)
    {
        // Scale the output after the stock nonlinear limit. Incidence and panel
        // damage are applied separately by SolarPanel.GenerationRate.
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId) return;
        var position = __instance.Position;
        float scale = OutputMultiplier;
        // Fog and eclipses cover the same surface layer, including tall bases.
        if (position.y < 1000f)
        {
            scale *= TideClimate.Current.Solar * (1f - 0.90f * TideMoon.Eclipse);
            if (TideWeatherFront.FogCalm) scale *= FogMultiplier;
        }
        else if (TideLunarSite.Contains(position))
            scale *= TideSpaceWeather.LunarYield;
        __result *= scale;
    }

    public void Dispose() => patches.UnpatchSelf();
}
