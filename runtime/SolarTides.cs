using System;

namespace MillersTide;

internal sealed class SolarTides
{
    private readonly OrbitalSimulation preview;
    private readonly Func<double, float> elevationAt;
    private readonly double cyclePhase;
    private readonly double dawnReferencePhase;
    private double previousSunset;
    private double nextSunset;
    private double dawnEpoch = double.NaN;
    private double dawnAfterSunset = double.NaN;
    private double dawnPhase;
    private int direction;

    internal SolarTides(WorldSetting world)
    {
        preview = OrbitalSimulation.GetSimulation(world, OrbitalSimulation.System.DayLengthSeconds);
        elevationAt = GetSunElevation;
        // The player body orbits the light source directly. This estimates the
        // search interval. The native positions determine each crossing.
        cyclePhase = 360d / Math.Abs(1d - preview.PlayerBody.DaysPerPlanetYear);
        double offsetSeconds = world.CelestialConstants?.TimeOffset?.GetTotalSeconds() ?? 0d;
        dawnReferencePhase = offsetSeconds * (preview.DayLengthSeconds / 1200d) * preview.TimeScale;
    }

    internal bool TryGetNightStart(out double phase)
    {
        phase = 0d;
        if (!TryGetFrame(0d, out var frame))
            return false;

        // Start in the night before the original dawn. The last edge clears
        // 50 s after sunset plus 11.8 s of tail and 5 s of station margin.
        // Keep that clearance on short days and the same sky angle on long days.
        double afterSunset = TideSchedule.NightStartSeconds * Math.Max(1d, frame.SunsetInterval / 1200d);
        phase = previousSunset + afterSunset * OrbitalSimulation.System.TimeScale;
        return TideSchedule.IsFinite(phase) && afterSunset < frame.SunsetInterval / 2d &&
            elevationAt(phase) < 0f;
    }

    internal bool TryGetFrame(double elapsed, out TideSchedule.Frame frame)
    {
        frame = default;
        OrbitalSimulation live = OrbitalSimulation.System;
        double phase = live.SimulationTimeSeconds;
        double scale = live.TimeScale;
        if (!TideSchedule.IsFinite(phase) || !TideSchedule.IsFinite(scale) || scale == 0d ||
            !TideSchedule.IsFinite(cyclePhase) || cyclePhase <= 0d)
            return false;

        int liveDirection = scale > 0d ? 1 : -1;
        if (direction != liveDirection)
        {
            dawnEpoch = double.NaN;
            dawnAfterSunset = double.NaN;
        }
        if (direction != liveDirection || (phase - previousSunset) * liveDirection < 0d ||
            (nextSunset - phase) * liveDirection <= 0d)
        {
            double step = liveDirection * cyclePhase / 64d;
            if (!TideSchedule.TryFindHorizon(elevationAt, phase, -step, rising: true, out previousSunset) ||
                !TideSchedule.TryFindHorizon(elevationAt, phase, step, rising: false, out nextSunset))
            {
                direction = 0;
                return false;
            }
            direction = liveDirection;
        }

        double sincePrevious = (phase - previousSunset) / scale;
        double untilNext = (nextSunset - phase) / scale;
        if (!TideSchedule.IsFinite(sincePrevious) || !TideSchedule.IsFinite(untilNext))
            return false;
        long nextPass = (long)Math.Floor(nextSunset * liveDirection / cyclePhase + 0.5d);
        frame = TideSchedule.AtSunsets(elapsed, sincePrevious, untilNext, nextPass);
        return true;
    }

    // The storm scheduler calls this after TryGetFrame has found the current sunset interval.
    internal bool TryGetDawn(out long day, out double secondsUntilDawn)
    {
        day = 0L;
        secondsUntilDawn = 0d;
        OrbitalSimulation live = OrbitalSimulation.System;
        if (direction == 0 || !(direction * live.TimeScale > 0d))
            return false;

        // Miller's short orbital period makes native simulation time decrease
        // as local time advances. Search in the same direction as the sunset clock.
        double step = direction * cyclePhase / 64d;
        if (!TideSchedule.IsFinite(dawnEpoch) &&
            !TideSchedule.TryFindHorizon(elevationAt, dawnReferencePhase - direction * cyclePhase * 0.5d, step, rising: true, out dawnEpoch))
        {
            dawnEpoch = double.NaN;
            return false;
        }
        if (dawnAfterSunset != previousSunset)
        {
            if (!TideSchedule.TryFindHorizon(elevationAt, previousSunset, step, rising: true, out dawnPhase) ||
                direction * (dawnPhase - nextSunset) >= 0d)
                return false;
            dawnAfterSunset = previousSunset;
        }

        secondsUntilDawn = (dawnPhase - live.SimulationTimeSeconds) / live.TimeScale;
        double daysElapsed = Math.Round(direction * (dawnPhase - dawnEpoch) / cyclePhase);
        if (!TideSchedule.IsFinite(secondsUntilDawn) || !TideSchedule.IsFinite(daysElapsed) ||
            daysElapsed < long.MinValue || daysElapsed >= long.MaxValue)
            return false;
        day = (long)daysElapsed;
        return true;
    }

    private float GetSunElevation(double phase)
    {
        // Sample the detached native solar model without advancing the live world.
        preview.PrimaryBody.Set(phase);
        preview.PrimaryBody.SetPlayerVectorTo(preview.PlayerBody);
        return preview.PrimaryBody.WorldVector.y;
    }
}
