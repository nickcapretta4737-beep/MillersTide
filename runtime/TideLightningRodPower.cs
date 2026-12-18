using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;

namespace MillersTide;

internal sealed class TideLightningRodPower : IDisposable
{
    private const float StrikeWatts = 5_000f;
    private const float StrikeSeconds = 1f;
    private static readonly object pulseLock = new();
    private static readonly List<StrikePulse> pulses = new();
    private static bool isRegistered;
    private readonly Harmony patches = new Harmony(TidePlugin.ModId + ".lightningrod.power");

    private sealed class StrikePulse
    {
        internal readonly Device Rod;
        internal readonly CableNetwork Output;
        internal float SecondsLeft = StrikeSeconds;
        internal float OfferedWatts;

        internal StrikePulse(Device rod, CableNetwork output)
        {
            Rod = rod;
            Output = output;
        }
    }

    internal TideLightningRodPower()
    {
        var generation = AccessTools.DeclaredMethod(typeof(RadioscopicThermalGenerator), nameof(RadioscopicThermalGenerator.GetGeneratedPower),
            new[] { typeof(CableNetwork) });
        var tick = AccessTools.DeclaredMethod(typeof(ElectricityManager), nameof(ElectricityManager.ElectricityTick), Type.EmptyTypes);
        if (generation == null || tick == null)
            throw new MissingMethodException("Stationeers' electrical supply methods could not be found.");

        try
        {
            patches.Patch(generation, prefix: new HarmonyMethod(typeof(TideLightningRodPower), nameof(OfferRodPower)));
            patches.Patch(tick, prefix: new HarmonyMethod(typeof(TideLightningRodPower), nameof(PreparePulseTick)),
                finalizer: new HarmonyMethod(typeof(TideLightningRodPower), nameof(FinishPulseTick)));
            lock (pulseLock)
                isRegistered = true;
        }
        catch
        {
            patches.UnpatchSelf();
            throw;
        }
    }

    internal static void BeginStrike(Device rod)
    {
        if (!HostIsSimulating() || !CanSupply(rod) || rod.PrefabName != TideLightningRodBuildable.StructureName)
            return;

        CableNetwork output = rod.PowerCableNetwork;
        if (output == null || output.BeingDestroyed)
            return;

        lock (pulseLock)
        {
            if (!isRegistered)
                return;
            foreach (StrikePulse pulse in pulses)
            {
                if (ReferenceEquals(pulse.Rod, rod))
                    return;
            }
            pulses.Add(new StrikePulse(rod, output));
        }
    }

    private static bool HostIsSimulating() => GameManager.RunSimulation && !NetworkManager.IsClient &&
        WorldManager.CurrentWorldId == TidePlugin.WorldId;

    private static void PreparePulseTick()
    {
        lock (pulseLock)
        {
            if (pulses.Count == 0)
                return;

            if (!HostIsSimulating())
            {
                pulses.Clear();
                return;
            }

            // PowerTick queries the same generator twice, including when it creates the provider.
            // Fix the offer for the entire native solve, then age the pulse by simulation time once.
            float tickSeconds = GameManager.GameTickSpeedSeconds;
            for (int i = pulses.Count - 1; i >= 0; i--)
            {
                StrikePulse pulse = pulses[i];
                if (!HasLiveOutput(pulse))
                {
                    pulses.RemoveAt(i);
                    continue;
                }
                pulse.OfferedWatts = OfferForTick(ref pulse.SecondsLeft, tickSeconds);
            }
        }
    }

    private static float OfferForTick(ref float secondsLeft, float tickSeconds)
    {
        if (!float.IsFinite(tickSeconds) || tickSeconds <= 0f || secondsLeft <= 0f)
            return 0f;

        float activeSeconds = Math.Min(tickSeconds, secondsLeft);
        secondsLeft -= activeSeconds;
        return StrikeWatts * (activeSeconds / tickSeconds);
    }

    private static bool OfferRodPower(RadioscopicThermalGenerator __instance, CableNetwork __0, ref float __result)
    {
        if (__instance.PrefabName != TideLightningRodBuildable.StructureName)
            return true;

        __result = 0f;
        lock (pulseLock)
        {
            foreach (StrikePulse pulse in pulses)
            {
                if (ReferenceEquals(pulse.Rod, __instance) && ReferenceEquals(pulse.Output, __0) && HasLiveOutput(pulse))
                {
                    __result = pulse.OfferedWatts;
                    break;
                }
            }
        }
        return false;
    }

    private static bool CanSupply(Device rod) => rod && !rod.IsCursor && !rod.IsBeingDestroyed && !rod.IsBroken &&
        rod.IsStructureCompleted;

    private static bool HasLiveOutput(StrikePulse pulse) => CanSupply(pulse.Rod) && !pulse.Output.BeingDestroyed &&
        ReferenceEquals(pulse.Rod.PowerCableNetwork, pulse.Output);

    private static void FinishPulseTick()
    {
        lock (pulseLock)
        {
            for (int i = pulses.Count - 1; i >= 0; i--)
            {
                StrikePulse pulse = pulses[i];
                pulse.OfferedWatts = 0f;
                if (pulse.SecondsLeft <= 0f)
                    pulses.RemoveAt(i);
            }
        }
    }

    internal static void Reset()
    {
        lock (pulseLock)
            pulses.Clear();
    }

    public void Dispose()
    {
        lock (pulseLock)
        {
            isRegistered = false;
            pulses.Clear();
        }
        patches.UnpatchSelf();
    }
}
