using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Motherboards;
using Assets.Scripts.Objects.Pipes;
using UnityEngine;
using Weather;

namespace MillersTide;

internal sealed class TideGroundLightning
{
    private const double ContactChance = 0.42d;
    private const double GaleContactChance = 0.85d;
    private const double GaleBypassChance = 0.50d;
    private const double ExposedPlayerChance = 0.05d;
    private const double ElevatedPlayerChance = 0.15d;
    private const int MaximumAreasPerCycle = 8;
    private const float SharedAreaRadiusSquared = 95f * 95f;
    private System.Random random = new();
    private readonly List<Device> surgeTargets = new();
    private double electricalStart = -1d;
    private int lastDischarge = -1;
    private readonly List<Vector3> areas = new(MaximumAreasPerCycle);
    private readonly HashSet<long> consideredPlayers = new();
    private readonly TideLightningRodProtection rodProtection = new();
    private readonly TideRodStormBudget rodStorm = new();
    private readonly Action<Vector3, Vector3, int, long> publish;
    private float nextStrike = float.PositiveInfinity;
    private bool wasGale;
    private bool loggedFailure;

    internal TideGroundLightning(Action<Vector3, Vector3, int, long> publish) => this.publish = publish;

    internal static bool IsStormAt(float height) => TideRainVisuals.IsRainingAt(height) ||
        (TideDawnStorm.IsActive && !WeatherManager.IsAboveStormHeight(height));

    internal void Tick(Camera localCamera)
    {
        if (!GameManager.RunSimulation || !IsStormAt(TideSchedule.SeaLevel))
        {
            Reset();
            return;
        }

        bool gale = TideDawnStorm.IsActive;
        TideWeatherFront front = TideWeatherFront.Current;
        bool transition = front.Electrical != (electricalStart >= 0d);
        if (gale != wasGale && !front.Electrical && !transition && !float.IsPositiveInfinity(nextStrike))
            Reset();
        wasGale = gale;
        // If two storms overlap, one continuous period of lightning gets
        // one capture allowance. Returning to rain cannot refill a spent grid.
        rodStorm.Observe(StormStart, transition);
        if (front.Electrical)
        {
            if (electricalStart != front.Start)
            {
                electricalStart = front.Start;
                // Loading mid-event must never repeat the previous discharge.
                lastDischarge = front.Discharge;
                nextStrike = float.PositiveInfinity;
            }
            if (front.Discharge <= lastDischarge) return;
            lastDischarge = front.Discharge;
            random = new System.Random(front.DischargeSeed);
        }
        else
        {
            electricalStart = -1d;
            float now = Time.time;
            if (float.IsPositiveInfinity(nextStrike))
                nextStrike = now + (gale ? Range(1.5f, 3.5f) : Range(4f, 8f));
            if (now < nextStrike) return;
            nextStrike = now + (gale ? Range(4f, 8f) : Range(12f, 28f));
        }
        surgeTargets.Clear();
        try
        {
            rodProtection.Refresh(rodStorm, front.Electrical && lastDischarge % 3 == 2 ? surgeTargets : null);
        }
        catch (Exception error)
        {
            rodProtection.Clear();
            surgeTargets.Clear();
            LogFailure(error);
            // Never trip equipment when we could not establish rod coverage.
            if (front.Electrical) return;
        }
        if (!front.Electrical && !gale && rodProtection.TrySelect(random, rodStorm, out var rainRod, out Vector3 rainTip))
        {
            StrikeRod(rainRod, rainTip);
            return;
        }

        areas.Clear();
        consideredPlayers.Clear();
        foreach (Human player in Human.AllHumans)
        {
            if (!IsOnlineOnSurface(player))
                continue;

            Vector3 position = player.CenterPosition;
            Camera view = !front.Electrical && player.IsLocalPlayer && localCamera && localCamera.isActiveAndEnabled ? localCamera : null;
            if (view)
                position = view.transform.position;
            if (!WorldManager.HasGravityAtHeight(position.y) || !IsStormAt(position.y) || !AddArea(position))
                continue;

            if (front.Electrical || random.NextDouble() < (gale ? GaleContactChance : ContactChance))
            {
                try
                {
                    // Extra gale bolts threaten the surroundings without multiplying player stun rolls.
                    if (front.Electrical)
                        StrikeElectrical(position, player.Forward);
                    else if (gale || !TryStrikePlayers(position))
                        StrikeGround(position, player.Forward, view, gale);
                }
                catch (Exception exception)
                {
                    LogFailure(exception);
                }
            }

            if (areas.Count >= MaximumAreasPerCycle)
                break;
        }
    }

    // A surge can trip a single exposed load in each occupied area. Use the
    // native switch so IC10 can restart it and the host replicates the state.
    internal static bool IsSurgeTarget(Device device) =>
        device is not WeatherStation && !device.Indestructable && device.OnOff && device.Powered && device.HasOnOffState &&
        device.CanLogicWrite(LogicType.On) && device.PowerCableNetwork is { BeingDestroyed: false } network &&
        network.IsNetworkValid();

    private void StrikeElectrical(Vector3 position, Vector3 forward)
    {
        if (surgeTargets.Count != 0)
        {
            int start = random.Next(surgeTargets.Count);
            int probes = 0;
            for (int i = 0; i < surgeTargets.Count && probes < 12; i++)
            {
                Device device = surgeTargets[(start + i) % surgeTargets.Count];
                if (!device || !device.OnOff || (device.CenterPosition - position).sqrMagnitude > 65f * 65f) continue;
                probes++;
                if (!TideLightningTargets.TryFindDevice(position, device, out var strike)) continue;
                if (GroundElectrical(device.CenterPosition) || GroundElectrical(strike.Point)) return;
                device.SetLogicValue(LogicType.On, 0d);
                StrikeSurface(strike);
                return;
            }
        }
        if (GroundElectrical(position) ||
            !TideLightningTargets.TryFindImpact(position, forward, null, random, out var ground) ||
            ground.Target is Human || GroundElectrical(ground.Point) ||
            (ground.Target && GroundElectrical(ground.Target.CenterPosition)))
            return;
        StrikeSurface(ground);
    }

    private bool GroundElectrical(Vector3 position)
    {
        if (!rodProtection.TryFindCover(position, out var rod, out Vector3 tip, out long grid)) return false;
        StrikeRod(rod, tip, rodStorm.TryCapture(grid));
        return true;
    }

    private void StrikeRod(Device rod, Vector3 tip, bool supply = true)
    {
        try
        {
            if (supply) TideLightningRodPower.BeginStrike(rod);
        }
        catch (Exception error)
        {
            LogFailure(error);
        }
        try
        {
            publish(tip, Vector3.up, random.Next() | TideLightningNetwork.RodStrikeFlag, 0L);
        }
        catch (Exception error)
        {
            LogFailure(error);
        }
    }

    private bool TryStrikePlayers(Vector3 observer)
    {
        bool struckPlayer = false;
        foreach (Human candidate in Human.AllHumans)
        {
            if (!IsOnlineOnSurface(candidate) || candidate.State != EntityState.Alive || candidate.IsSleeping ||
                !SameArea(candidate.CenterPosition, observer) ||
                !consideredPlayers.Add(candidate.ReferenceId) ||
                rodProtection.Protects(candidate.CenterPosition) ||
                !TideLightningExposure.TryMeasure(candidate, out Vector3 contact, out bool elevated))
                continue;

            if (random.NextDouble() >= (elevated ? ElevatedPlayerChance : ExposedPlayerChance))
                continue;

            struckPlayer = true;
            int seed = random.Next();
            try
            {
                TideLightningCharge.Apply(candidate);
                TideLightningKnockout.Apply(candidate);
            }
            finally
            {
                publish(contact, Vector3.up, seed, candidate.ReferenceId);
            }
        }
        return struckPlayer;
    }

    private void StrikeGround(Vector3 position, Vector3 forward, Camera view, bool gale)
    {
        // Anchor a sheltered area's gale strike at its nearest exposed mast.
        // Check the impact too, for observers outside the protected perimeter.
        if (gale && TryGaleRod(position))
            return;
        if (!TideLightningTargets.TryFindImpact(position, forward, view, random, out var contact))
            return;
        if (gale)
        {
            if (TryGaleRod(contact.Point) || (contact.Target && TryGaleRod(contact.Target.CenterPosition)))
                return;
        }
        else if (rodProtection.Protects(contact.Point) ||
                 (contact.Target && rodProtection.Protects(contact.Target.CenterPosition)))
            return;

        StrikeSurface(contact);
    }

    private bool TryGaleRod(Vector3 point)
    {
        if (!rodProtection.TryFindCover(point, out var rod, out Vector3 tip, out long grid))
            return false;

        // One roll for the whole protected area, even under overlapping rods.
        // A spent grid can still be bypassed but cannot supply another pulse.
        if (random.NextDouble() < GaleBypassChance)
        {
            if (TideLightningTargets.TryFindNearRod(tip, random, out var nearby))
                StrikeSurface(nearby);
        }
        else if (rodStorm.TryCapture(grid))
            StrikeRod(rod, tip);
        return true;
    }

    private void StrikeSurface(TideLightningTargets.Impact contact)
    {
        if (!IsStormAt(contact.Point.y)) return;
        int seed = random.Next();
        try
        {
            TideLightningIgnition.TryIgnite(contact.Target, contact.Point, contact.Normal);
        }
        finally
        {
            publish(contact.Point, contact.Normal, seed, 0L);
        }
    }

    private bool AddArea(Vector3 observer)
    {
        foreach (Vector3 area in areas)
        {
            if (SameArea(area, observer))
                return false;
        }
        areas.Add(observer);
        return true;
    }

    private static bool IsOnlineOnSurface(Human player) => player && !player.IsDead && !player.IsBeingDestroyed &&
        player.ReferenceId > 0 && (player.IsLocalPlayer || player.OrganBrain?.IsOnline == true) &&
        player.GridController == GridController.World;

    private static bool SameArea(Vector3 first, Vector3 second)
    {
        Vector3 offset = first - second;
        return offset.x * offset.x + offset.z * offset.z <= SharedAreaRadiusSquared;
    }

    private float Range(float min, float max) => min + (max - min) * (float)random.NextDouble();

    private static float StormStart => TideWeatherFront.Current.Electrical
        ? -(float)TideWeatherFront.Current.Start : WeatherManager.WeatherStartTime;

    internal string CaptureRodStrikes() => IsStormAt(TideSchedule.SeaLevel)
        ? rodStorm.Capture(StormStart) : null;

    internal void RestoreRodStrikes(string snapshot) => rodStorm.Restore(snapshot);

    internal void Reset()
    {
        electricalStart = -1d;
        lastDischarge = -1;
        surgeTargets.Clear();
        nextStrike = float.PositiveInfinity;
        rodProtection.Clear();
        rodStorm.Restore(null);
    }

    private void LogFailure(Exception error)
    {
        if (loggedFailure)
            return;
        loggedFailure = true;
        Debug.LogWarning($"Miller's Tide skipped part of a nearby lightning strike. {error}");
    }
}
