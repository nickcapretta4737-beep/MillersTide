using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.Objects;
using HarmonyLib;
using UnityEngine;
using Weather;

namespace MillersTide;

internal sealed class TideDawnStorm : IDisposable
{
    internal const string EventId = "MillerTideDawnGale";
    private const double ForecastSeconds = 120d;
    private const double DawnGraceSeconds = 5d;
    private const int MinimumFirstStormDay = 6;
    private const int AverageStormInterval = 7;

    private readonly Harmony patches = new(TidePlugin.ModId + ".dawnstorm");
    private long lastStartedDay = long.MinValue;
    private long forecastDay = long.MinValue;
    private bool loggedError;

    internal TideDawnStorm()
    {
        try
        {
            var update = AccessTools.DeclaredMethod(typeof(WeatherManager), nameof(WeatherManager.ManagerUpdate))
                ?? throw new MissingMethodException("Stationeers' native weather update could not be found.");
            patches.Patch(update, transpiler: new HarmonyMethod(typeof(TideDawnStorm), nameof(UseDawnScheduler)));
        }
        catch
        {
            patches.UnpatchSelf();
            throw;
        }
    }

    internal static bool IsCurrent => IsMillerWorld && IsDawnGale;
    internal static bool IsActive => IsCurrent && WeatherManager.IsWeatherEventRunning;

    internal void Tick(SolarTides sun)
    {
        if (!IsMillerWorld || !GameManager.RunSimulation || !WeatherManager.Instance || sun == null ||
            WeatherManager.IsWeatherEventRunning || (WeatherManager.IsWeatherEventScheduled && !IsDawnGale))
            return;

        try
        {
            if (!sun.TryGetDawn(out long day, out double untilDawn))
                return;
            Advance(day, untilDawn);
        }
        catch (Exception exception)
        {
            if (!loggedError)
            {
                loggedError = true;
                Debug.LogWarning($"Miller's Tide could not schedule its dawn gale. {exception.Message}");
            }
        }
    }

    private void Advance(long day, double untilDawn)
    {
        if (day <= lastStartedDay || untilDawn < -DawnGraceSeconds || untilDawn > ForecastSeconds ||
            !IsStormDawn(WorldManager.Seed, day))
        {
            if (IsDawnGale)
            {
                WeatherManager.StopCurrentWeatherEvent();
                WeatherStation.SetWeatherScheduled(scheduled: false);
            }
            forecastDay = long.MinValue;
            return;
        }

        if (!IsDawnGale)
        {
            var gale = DataCollection.Get<WeatherEvent>(EventId);
            if (gale == null || !gale.IsValid())
                throw new InvalidOperationException("The Miller's Tide dawn gale definition is unavailable.");
            WeatherManager.ScheduleWeatherEvent(gale);
        }
        else if (forecastDay != day && untilDawn > 0d)
        {
            // Native save data restores the pending event and offset. Refresh the station's warning for this session.
            WeatherStation.SetWeatherScheduled(scheduled: true);
        }
        forecastDay = day;

        // Native saves and stations use this forecast, while the astronomical crossing starts the event.
        WeatherManager.WeatherStartTime = GameManager.GameTime + (float)Math.Max(0d, untilDawn);
        if (untilDawn <= 0d)
        {
            WeatherManager.Instance.StartWeatherEventServer();
            lastStartedDay = day;
        }
    }

    internal void ResetSession()
    {
        lastStartedDay = long.MinValue;
        forecastDay = long.MinValue;
        loggedError = false;
    }

    internal static bool IsStormDawn(int seed, long day)
    {
        int firstDay = MinimumFirstStormDay + (int)(Hash(seed, -1) % 3);
        if (day < firstDay)
            return false;

        long elapsed = day - firstDay;
        long interval = elapsed / AverageStormInterval;
        long remainder = elapsed % AverageStormInterval;
        int startBias = (int)(Hash(seed, 0) & 1);
        int thisBias = (int)(Hash(seed, interval) & 1) - startBias;
        int nextBias = (int)(Hash(seed, interval + 1) & 1) - startBias;
        // Shifting each 7-day mark by zero or one day yields gaps of 6, 7 or 8 days.
        return remainder == thisBias || remainder - AverageStormInterval == nextBias;
    }

    private static uint Hash(int seed, long interval)
    {
        unchecked
        {
            uint value = (uint)seed ^ (uint)interval * 0x9e3779b9u ^ (uint)(interval >> 32) * 0x85ebca6bu;
            value = (value ^ (value >> 16)) * 0x7feb352du;
            value = (value ^ (value >> 15)) * 0x846ca68bu;
            return value ^ (value >> 16);
        }
    }

    private static bool IsMillerWorld => WorldManager.CurrentWorldId == TidePlugin.WorldId;
    private static bool IsDawnGale => WeatherManager.CurrentWeatherEvent?.Id == EventId;

    private static IEnumerable<CodeInstruction> UseDawnScheduler(IEnumerable<CodeInstruction> instructions)
    {
        var canSchedule = AccessTools.DeclaredMethod(typeof(WeatherManager), nameof(WeatherManager.CanScheduleWeatherEvent));
        var canStart = AccessTools.DeclaredMethod(typeof(WeatherManager), nameof(WeatherManager.CanWeatherEventBecomeActive));
        var scheduleNormally = AccessTools.DeclaredMethod(typeof(TideDawnStorm), nameof(CanScheduleNormally));
        var startNormally = AccessTools.DeclaredMethod(typeof(TideDawnStorm), nameof(CanStartNormally));
        if (canSchedule == null || canStart == null || scheduleNormally == null || startNormally == null)
            throw new MissingMethodException("Stationeers' native weather scheduling calls could not be found.");

        var result = new List<CodeInstruction>(instructions);
        int scheduleCalls = 0;
        int startCalls = 0;
        foreach (CodeInstruction instruction in result)
        {
            if (instruction.Calls(canSchedule))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = scheduleNormally;
                scheduleCalls++;
            }
            else if (instruction.Calls(canStart))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = startNormally;
                startCalls++;
            }
        }
        if (scheduleCalls != 1 || startCalls != 1)
            throw new InvalidOperationException("Stationeers changed its native weather update.");
        return result;
    }

    private static bool CanScheduleNormally() => !IsMillerWorld && WeatherManager.CanScheduleWeatherEvent();

    private static bool CanStartNormally() => !IsCurrent && WeatherManager.CanWeatherEventBecomeActive();

    public void Dispose() => patches.UnpatchSelf();
}
