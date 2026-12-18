using UnityEngine;

namespace MillersTide;

internal static class TideSwimSurf
{
    private const float DerivativeHalfStep = 0.025f;
    private const float GradientSpacing = 1.5f;
    private const float CalmDrift = 0.07f;
    private const float MaximumDrift = 0.30f;

    internal readonly record struct Sample(float Height, float VerticalSpeed, Vector3 Current);

    internal static Sample Read(TideOceanCoast coast, TideOceanPattern pattern, Vector3 point,
        Vector2 rippleTravel, Vector2 rippleVelocity, float strength, float time)
    {
        if (coast == null || pattern == null || !(strength > 0f) || !float.IsFinite(strength) ||
            !float.IsFinite(time) || !float.IsFinite(point.x) || !float.IsFinite(point.z) ||
            !float.IsFinite(rippleTravel.x) || !float.IsFinite(rippleTravel.y) ||
            !float.IsFinite(rippleVelocity.x) || !float.IsFinite(rippleVelocity.y))
            return default;

        coast.Sample(point.x, point.z, out float distance, out float depth, out bool canSwell);
        if (!canSwell || !float.IsFinite(distance) || !float.IsFinite(depth))
            return default;

        TideSurfProfile shore = TideSurfProfile.At(distance, depth, point.x, point.z);
        Vector2 uv = new(point.x / TideOceanMask.PatternSize - rippleTravel.x,
            point.z / TideOceanMask.PatternSize - rippleTravel.y);
        float cycles = Mathf.Repeat(time / TideSurfProfile.Period, 1f);
        float height = Height(pattern, shore, uv, strength, cycles);

        // Advance the moving offshore pattern and the surf clock by the same interval.
        Vector2 step = rippleVelocity * (DerivativeHalfStep / TideOceanMask.PatternSize);
        float cycleStep = DerivativeHalfStep / TideSurfProfile.Period;
        float before = Height(pattern, shore, uv + step, strength, cycles - cycleStep);
        float after = Height(pattern, shore, uv - step, strength, cycles + cycleStep);
        float verticalSpeed = (after - before) / (2f * DerivativeHalfStep);
        Vector3 current = ShoreCurrent(coast, point, shore, distance, depth, cycles, strength);
        return new Sample(height, verticalSpeed, current);
    }

    internal static float Height(TideOceanPattern pattern, TideSurfProfile shore, Vector2 patternCoordinates,
        float strength, float timeCycles)
    {
        float offshore = shore.ShoreBlend < 1f ? pattern.HeightAt(patternCoordinates.x, patternCoordinates.y) : 0f;
        return BlendHeight(shore, offshore, strength, timeCycles);
    }

    internal static float BlendHeight(in TideSurfProfile shore, float offshore, float strength, float timeCycles) =>
        shore.ShoreBlend > 0f ? Mathf.Lerp(offshore, shore.Height(timeCycles), shore.ShoreBlend) * strength : offshore * strength;

    private static Vector3 ShoreCurrent(TideOceanCoast coast, Vector3 point, TideSurfProfile shore,
        float distance, float depth, float cycles, float strength)
    {
        float shallowBand = TideOceanPattern.Smooth(0.05f, 1.5f, distance) *
            (1f - TideOceanPattern.Smooth(16f, 36f, distance)) *
            TideOceanPattern.Smooth(0.03f, 0.3f, depth) *
            (1f - TideOceanPattern.Smooth(1.7f, 4f, depth));
        if (shallowBand <= 0f || shore.ShoreBlend <= 0f)
            return Vector3.zero;

        coast.Sample(point.x - GradientSpacing, point.z, out float west, out _);
        coast.Sample(point.x + GradientSpacing, point.z, out float east, out _);
        coast.Sample(point.x, point.z - GradientSpacing, out float south, out _);
        coast.Sample(point.x, point.z + GradientSpacing, out float north, out _);
        // Positive signed distance points offshore. Reverse its gradient to follow the beach normal.
        Vector3 shoreward = new((west - east) / (2f * GradientSpacing), 0f,
            (south - north) / (2f * GradientSpacing));
        float slope = shoreward.magnitude;
        if (!(slope > 0.12f) || !float.IsFinite(slope))
            return Vector3.zero;

        float gradientQuality = TideOceanPattern.Smooth(0.12f, 0.48f, slope) *
            (1f - TideOceanPattern.Smooth(1.35f, 2.4f, slope));
        float crest = shore.Height(cycles) / Mathf.Max(0.02f, shore.Amplitude);
        float surge = shore.Foam * TideOceanPattern.Smooth(-0.25f, 0.78f, crest);
        float speed = Mathf.Lerp(CalmDrift, MaximumDrift, surge) *
            Mathf.Clamp01(strength) * shallowBand * gradientQuality;
        return shoreward * (speed / slope);
    }
}
