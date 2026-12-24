using System;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Motherboards;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;
using UnityEngine;

namespace MillersTide;

internal static class TideWeatherFilters
{
    private const string SaveKey = "MillerTideWeatherFilter";
    internal static readonly int Wave = Animator.StringToHash("Wave");
    internal static readonly int Rain = Animator.StringToHash("Rain");
    internal static readonly int Gale = Animator.StringToHash(TideDawnStorm.EventId);
    internal static readonly int Superstorm = Animator.StringToHash(TideWeatherFront.SuperstormId);
    internal static readonly int OceanFog = Animator.StringToHash(TideWeatherFront.FogId);
    internal static readonly int DeadCalm = Animator.StringToHash(TideWeatherFront.CalmId);

    // A host can restore the device before its network ID is assigned. Clients
    // can receive the selected hash before the station is instantiated.
    private sealed class Selection { internal volatile int Hash; }
    private static readonly ConditionalWeakTable<WeatherStation, Selection> local = new();
    private static readonly ConcurrentDictionary<long, int> remote = new();

    internal static void Register(Harmony patches)
    {
        var canWrite = AccessTools.DeclaredMethod(typeof(WeatherStation), nameof(WeatherStation.CanLogicWrite),
            new[] { typeof(LogicType) });
        var write = AccessTools.DeclaredMethod(typeof(Device), nameof(Device.SetLogicValue),
            new[] { typeof(LogicType), typeof(double) });
        var save = AccessTools.DeclaredMethod(typeof(Structure), nameof(Structure.SerializeSave), Type.EmptyTypes);
        var load = AccessTools.DeclaredMethod(typeof(Structure), nameof(Structure.DeserializeSave),
            new[] { typeof(ThingSaveData) });
        if (canWrite == null || write == null || save == null || load == null)
            throw new MissingMethodException("Weather Station logic or save methods missing.");
        patches.Patch(canWrite, postfix: new HarmonyMethod(typeof(TideWeatherFilters), nameof(AllowFilterWrite)));
        patches.Patch(write, prefix: new HarmonyMethod(typeof(TideWeatherFilters), nameof(WriteFilter)));
        patches.Patch(save, postfix: new HarmonyMethod(typeof(TideWeatherFilters), nameof(SaveFilter)));
        patches.Patch(load, postfix: new HarmonyMethod(typeof(TideWeatherFilters), nameof(LoadFilter)));
    }

    internal static bool IsSupported(int hash) => hash == 0 || hash == Wave || hash == Rain || hash == Gale ||
        hash == Superstorm || hash == OceanFog || hash == DeadCalm;

    internal static int Read(WeatherStation station)
    {
        if (TideWaveSignal.IsDedicated(station)) return Wave;
        if (GameManager.RunSimulation)
            return local.TryGetValue(station, out var selection) ? selection.Hash : 0;
        return remote.TryGetValue(station.ReferenceId, out int hash) ? hash : 0;
    }

    internal static void ApplyRemote(long stationId, int hash)
    {
        if (GameManager.RunSimulation || stationId <= 0 || !IsSupported(hash)) return;
        if (hash == 0) remote.TryRemove(stationId, out _);
        else remote[stationId] = hash;
    }

    internal static void ResetSession()
    {
        if (!remote.IsEmpty) remote.Clear();
    }

    private static bool Configurable(WeatherStation station) =>
        TideWaveSignal.IsMillerStation(station) && !station.IsCursor && station.IsStructureCompleted &&
        WorldManager.HasGravityAtHeight(station.Position.y);

    private static void AllowFilterWrite(WeatherStation __instance, LogicType __0, ref bool __result)
    {
        if (__0 == LogicType.Setting && TideWaveSignal.IsDedicated(__instance))
        {
            __result = false;
            return;
        }
        if (__0 == LogicType.Setting && Configurable(__instance)) __result = true;
    }

    private static bool WriteFilter(Device __instance, LogicType __0, double __1)
    {
        if (__0 != LogicType.Setting || __instance is not WeatherStation station) return true;
        if (TideWaveSignal.IsDedicated(station)) return false;
        if (!Configurable(station)) return true;
        // IC10 hashes are signed integers. Never round-trip them through a float.
        if (!GameManager.RunSimulation || !double.IsFinite(__1) || __1 < int.MinValue || __1 > int.MaxValue ||
            __1 != (int)__1 || !IsSupported((int)__1))
            return false;
        int hash = (int)__1;
        if (Read(station) == hash) return false;
        local.GetValue(station, static _ => new Selection()).Hash = hash;
        TideWeatherFilterNetwork.NotifyChange(station.ReferenceId, hash);
        return false;
    }

    private static void SaveFilter(Structure __instance, ThingSaveData __result)
    {
        if (__instance is not WeatherStation station || !GameManager.RunSimulation ||
            !TideWaveSignal.IsMillerStation(station) || TideWaveSignal.IsDedicated(station) || __result?.States == null) return;
        int hash = Read(station);
        if (hash != 0)
            __result.States.Add(new InteractableState { StateName = SaveKey, State = hash });
    }

    private static void LoadFilter(Structure __instance, ThingSaveData __0)
    {
        if (__instance is not WeatherStation station || __0?.States == null || TideWaveSignal.IsDedicated(station)) return;
        local.Remove(station);
        foreach (var state in __0.States)
        {
            if (state.StateName != SaveKey || state.State == 0 || !IsSupported(state.State)) continue;
            local.GetValue(station, static _ => new Selection()).Hash = state.State;
            break;
        }
    }
}
