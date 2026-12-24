using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Assets.Scripts;
using HarmonyLib;
using Objects.Electrical;
using Weather;

namespace MillersTide;

internal static class TideTraderWeather
{
    internal static void Register(Harmony patches)
    {
        var landing = AccessTools.DeclaredMethod(typeof(LandingPadCenter), nameof(LandingPadCenter.CanTraderLand),
            new[] { typeof(TraderContact), typeof(string).MakeByRefType() });
        if (landing == null || landing.IsStatic || landing.ReturnType != typeof(bool))
            throw new MissingMethodException("Trading pad landing checks unavailable.");
        patches.Patch(landing, transpiler: new HarmonyMethod(typeof(TideTraderWeather), nameof(FilterWeather)));
    }

    // Adjust only the result consumed by this pad. Keep native weather live
    // and let the game run its runway exception, pad size and approach tests.
    internal static IEnumerable<CodeInstruction> FilterWeather(IEnumerable<CodeInstruction> instructions)
    {
        var weather = typeof(WeatherManager).GetProperty(nameof(WeatherManager.IsWeatherEventRunning))?.GetMethod;
        var filter = typeof(TideTraderWeather).GetMethod(nameof(BlocksLanding), BindingFlags.NonPublic | BindingFlags.Static);
        var code = new List<CodeInstruction>(instructions);
        bool IsWeatherRead(CodeInstruction i) => i.opcode == OpCodes.Call && Equals(i.operand, weather);
        int index = weather == null ? -1 : code.FindIndex(IsWeatherRead);
        if (index < 0 || filter == null || code.FindLastIndex(IsWeatherRead) != index)
            throw new InvalidOperationException("Expected one native weather check on the trading pad.");
        code.Insert(index + 1, new CodeInstruction(OpCodes.Ldarg_0));
        code.Insert(index + 2, new CodeInstruction(OpCodes.Call, filter));
        return code;
    }

    private static bool BlocksLanding(bool running, LandingPadCenter pad)
    {
        if (!running || WorldManager.CurrentWorldId != TidePlugin.WorldId) return running;
        return !TideWaveSignal.CanLandInRain(pad.CenterPosition.x);
    }
}
