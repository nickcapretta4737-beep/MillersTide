using System;

namespace MillersTide;

internal static class TideSchedule
{
    internal const float SeaLevel = 18f;
    internal const float CrestHeight = 210f;
    internal const float PressurePsi = 360f;
    internal const float HalfReach = 2300f;
    internal const double PassageSeconds = 100d;
    internal const double NightStartSeconds = 70d;
    internal const float WaveTailReach = 542f;
    internal const double TailSeconds = WaveTailReach / CrestSpeed;
    internal const double CrestContactSeconds = 55d / CrestSpeed;
    internal const double LocalClockRate = 3d;
    internal const double OutsideYearsPerLocalHour = 7d;
    internal const double CrestSpeed = 2d * HalfReach / PassageSeconds;
    private const double VisiblePassageSeconds = PassageSeconds + TailSeconds;
    private const double MaxRecoverySeconds = 120d;
    private const double SweepClockToleranceSeconds = 0.6d;
    private const double ApproachShakeReach = 1150d;
    private const double CrestContactAhead = 21d;
    private const double StrongSurgeDistance = 55d;
    private const double WakeShakeReach = WaveTailReach + 140d;
    private const double ShakeHeightFalloff = 45d;
    private const float PeakCameraShake = 1.05f;
    private const float ShelteredShakeScale = 0.22f;

    // A pass is indexed by orbital phase. Moon dates count dawns relative to the map's epoch.
    // Before the center crossing the forecast belongs to the following night.
    private static volatile int lunarOffset;
    private sealed class OceanClock
    {
        internal readonly Frame Frame;
        internal OceanClock(Frame frame) => Frame = frame;
    }
    private static volatile OceanClock ocean;
    internal static Frame? OceanFrame => ocean?.Frame;

    internal static void SetMoonDate(Frame frame, long dawn)
    {
        long night = dawn - 1L + (frame.PassedSeconds < PassageSeconds / 2d ? 1L : 0L);
        lunarOffset = (int)((night - frame.Pass) & 7);
    }

    internal static void SetOceanFrame(Frame? frame)
    {
        ocean = frame.HasValue ? new OceanClock(frame.Value) : null;
        if (!frame.HasValue) lunarOffset = 0;
    }

    internal static int MoonPhase(long pass) => (int)((pass + lunarOffset) & 7);
    internal static float Pull(long pass) => (MoonPhase(pass) & 3) switch { 0 => 1f, 2 => 0f, _ => 0.5f };
    internal static float HeightForPass(long pass) => 150f + 60f * Pull(pass);
    internal static float PressureForPass(long pass) => 270f + 90f * Pull(pass);
    internal static string TideName(long pass) => (MoonPhase(pass) & 3) switch
    {
        0 => "Spring tide", 2 => "Neap tide", _ => "Mid tide"
    };

    internal static float SeaLevelAt(float x) => ocean is { } state ? SeaLevelAt(state.Frame, x) : SeaLevel;

    internal static float SeaLevelAt(Frame frame, float x)
    {
        // Local drawdown travels with the crest. The last five seconds bring the water back
        // up to the existing wave foot, so there is no step at impact or at the pass rollover.
        double t = SecondsSinceCrest(frame, x);
        if (t <= -100d || t >= 0d || !IsFinite(t)) return SeaLevel;
        double withdrawal = Smooth01((t + 100d) / 80d) * Smooth01(-t / 5d);
        return SeaLevel - (float)withdrawal * (1.5f + 2f * Pull(frame.Pass));
    }

    internal readonly struct Frame
    {
        internal readonly double WorldSeconds;
        internal readonly long Pass;
        internal readonly double PassedSeconds;
        internal readonly double SunsetInterval;
        internal readonly float Front;

        internal Frame(double worldSeconds, long pass, double passedSeconds, double sunsetInterval)
        {
            WorldSeconds = worldSeconds;
            Pass = pass;
            PassedSeconds = passedSeconds;
            SunsetInterval = sunsetInterval;
            Front = (float)(-HalfReach + CrestSpeed * Math.Min(VisiblePassageSeconds, Math.Max(0d, passedSeconds)));
        }

        internal float Direction => DirectionForPass(Pass);
        internal bool Active => PassedSeconds >= 0d && PassedSeconds < VisiblePassageSeconds;
        internal bool WaveVisible => PassedSeconds >= -ApproachShakeReach / CrestSpeed && PassedSeconds < VisiblePassageSeconds;
        internal float VisualFront => (float)(-HalfReach + CrestSpeed * PassedSeconds);
    }

    internal static Frame AtSunsets(double worldSeconds, double sincePrevious, double untilNext, long nextPass)
    {
        double interval = sincePrevious + untilNext;
        double halfPass = PassageSeconds / 2d;
        return sincePrevious < halfPass + TailSeconds
            ? new Frame(worldSeconds, nextPass - 1, halfPass + sincePrevious, interval)
            : new Frame(worldSeconds, nextPass, halfPass - untilNext, interval);
    }

    internal static bool TryGetElapsedTime(double accumulatedSeconds, out double elapsed)
    {
        elapsed = 0d;
        if (accumulatedSeconds < 0d || !IsFinite(accumulatedSeconds))
            return false;

        elapsed = accumulatedSeconds;
        return true;
    }

    internal static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

    internal static bool TryFindHorizon(Func<double, float> elevationAt, double origin, double step,
        bool rising, out double crossing)
    {
        crossing = 0d;
        double before = origin;
        float beforeElevation = elevationAt(before);
        for (int index = 1; index <= 128; index++)
        {
            double after = origin + index * step;
            float afterElevation = elevationAt(after);
            if (rising ? beforeElevation < 0f && afterElevation >= 0f : beforeElevation >= 0f && afterElevation < 0f)
            {
                for (int precision = 0; precision < 20; precision++)
                {
                    double middle = (before + after) * 0.5d;
                    float middleElevation = elevationAt(middle);
                    if (rising ? middleElevation < 0f : middleElevation > 0f)
                        before = middle;
                    else
                        after = middle;
                }
                crossing = (before + after) * 0.5d;
                return true;
            }
            before = after;
            beforeElevation = afterElevation;
        }
        return false;
    }

    internal static bool SweepClockRewound(Frame previous, Frame current)
    {
        if (current.WorldSeconds < previous.WorldSeconds - SweepClockToleranceSeconds)
            return true;
        if (current.Pass > previous.Pass)
            return false;

        double movement = current.PassedSeconds - previous.PassedSeconds;
        if (current.Pass < previous.Pass)
        {
            if (current.Pass != previous.Pass - 1)
                return true;
            // Tiny corrections can cross the boundary between the tail of one pass and the next forecast.
            movement -= current.SunsetInterval;
        }

        return movement < -SweepClockToleranceSeconds;
    }

    internal static bool TryGetContinuousSweepEnd(Frame previous, Frame current, out double end)
    {
        end = previous.PassedSeconds;
        double elapsed = current.WorldSeconds - previous.WorldSeconds;
        if (elapsed <= 0d || elapsed > MaxRecoverySeconds || current.Pass < previous.Pass || current.Pass > previous.Pass + 1)
            return false;

        double tideElapsed = current.PassedSeconds - previous.PassedSeconds;
        if (current.Pass != previous.Pass)
            tideElapsed += previous.SunsetInterval;
        if (tideElapsed <= 0d || Math.Abs(tideElapsed - elapsed) > SweepClockToleranceSeconds)
            return false;

        end = Math.Min(VisiblePassageSeconds, previous.PassedSeconds + tideElapsed);
        return end > Math.Max(0d, previous.PassedSeconds);
    }

    internal static double SecondsSinceCrest(Frame frame, float eastCoordinate) =>
        frame.PassedSeconds - TravelSeconds(eastCoordinate, frame.Direction);

    internal static double SecondsToNextCrest(Frame frame, float eastCoordinate)
    {
        double secondsSinceCrest = SecondsSinceCrest(frame, eastCoordinate);
        return secondsSinceCrest <= 0d
            ? -secondsSinceCrest
            : frame.SunsetInterval - frame.PassedSeconds + TravelSeconds(eastCoordinate, DirectionForPass(frame.Pass + 1));
    }

    internal static float DirectionOfNextCrest(Frame frame, float eastCoordinate) =>
        SecondsSinceCrest(frame, eastCoordinate) <= 0d ? frame.Direction : -frame.Direction;

    // The compass places east at -X. The wave travels away from its source.
    internal static int SourceBearing(float travelDirection) => travelDirection > 0f ? 90 : 270;

    internal static float CrestDepthFraction(float height, float seaLevel, float crestHeight) =>
        Math.Clamp((seaLevel + crestHeight - height) / crestHeight, 0f, 1f);

    internal static bool WaveOverlaps(Frame frame, float westEdge, float eastEdge)
    {
        if (!frame.WaveVisible)
            return false;

        float near = Math.Min(westEdge * frame.Direction, eastEdge * frame.Direction);
        float far = Math.Max(westEdge * frame.Direction, eastEdge * frame.Direction);
        return frame.VisualFront + CrestContactAhead >= near && frame.VisualFront - WaveTailReach <= far;
    }

    internal static float CameraShake(Frame frame, float eastCoordinate, float cameraHeight, bool sheltered)
    {
        // Use the predicted crest even before it enters the playable map.
        double offset = SecondsSinceCrest(frame, eastCoordinate) * CrestSpeed;
        double strength;
        if (offset < 0d)
        {
            double approach = Smooth01(1d + offset / ApproachShakeReach);
            double impact = Smooth01(1d + offset / CrestContactAhead);
            strength = 0.42d * approach + 0.58d * impact;
        }
        else
        {
            strength = 1d - Smooth01((offset - StrongSurgeDistance) / (WakeShakeReach - StrongSurgeDistance));
        }

        double aboveCrest = cameraHeight - (SeaLevel + HeightForPass(frame.Pass));
        double heightScale = 1d - Smooth01(aboveCrest / ShakeHeightFalloff);
        return PeakCameraShake * (float)(strength * heightScale) * (sheltered ? ShelteredShakeScale : 1f);
    }

    private static double Smooth01(double value)
    {
        double clamped = Math.Max(0d, Math.Min(1d, value));
        return clamped * clamped * (3d - 2d * clamped);
    }

    private static float DirectionForPass(long pass) => (pass & 1) == 0 ? 1f : -1f;

    private static double TravelSeconds(float eastCoordinate, float direction) =>
        (HalfReach + Math.Max(-HalfReach, Math.Min(HalfReach, eastCoordinate * direction))) / CrestSpeed;
}
