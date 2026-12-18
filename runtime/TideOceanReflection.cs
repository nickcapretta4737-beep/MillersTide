using UnityEngine;

namespace MillersTide;

internal readonly struct TideOceanReflection
{
    // Gamma-space target shared by the textured sea and the distant horizon.
    internal static readonly Color NightWater = new(0.024f, 0.055f, 0.102f);
    internal readonly float Daylight;
    internal readonly float Night;
    internal readonly Vector2 Bearing;
    internal readonly Color Horizon;
    internal readonly float Strength;

    internal TideOceanReflection(Vector3 sun, float transmission)
    {
        TideDayCycle cycle = TideDayCycle.Sample(sun);
        Daylight = cycle.Daylight;
        // The sea keeps its daytime color through sunset, then follows the moon's fade-in.
        Night = TideMoon.Visibility(sun);
        Bearing = new Vector2(sun.x, sun.z).normalized;
        Horizon = cycle.Horizon;
        Strength = Bearing.sqrMagnitude > 0.5f ? cycle.Twilight * transmission : 0f;
        // Let the last sunset glow fade out before the silver path appears.
        if (cycle.Elevation < -0.32f && sun.sqrMagnitude > 0.5f)
        {
            Vector3 moon = TideMoon.Direction(sun);
            Bearing = new Vector2(moon.x, moon.z).normalized;
            Horizon = new Color(0.58f, 0.80f, 1f);
            Strength = Bearing.sqrMagnitude > 0.5f ? 0.60f * transmission * TideMoon.Fraction *
                Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.32f, 0.48f, -cycle.Elevation)) : 0f;
        }
    }

    private Color BaseWater => Color.Lerp(TideOceanPattern.StillWaterColor, NightWater, Night);

    // Raw RGB multiplier for both unlit materials. Compute in the renderer's color
    // space so the textured sea reaches the same shade as the vertex-lit horizon.
    internal Color SurfaceTint()
    {
        if (Night == 0f) return Color.white;
        Color texture = TideOceanPattern.StillWaterColor;
        Color water = BaseWater;
        if (QualitySettings.activeColorSpace == ColorSpace.Linear)
        {
            texture = texture.linear;
            water = water.linear;
        }
        return new Color(water.r / texture.r, water.g / texture.g, water.b / texture.b, 1f);
    }

    // Apply the moon and sunset path relative to the tinted surface, otherwise
    // the material would dim the specular highlights along with the base water.
    internal Color SurfaceGain()
    {
        Color water = BaseWater;
        Color lit = Color.Lerp(water, Horizon, 0.28f * Strength);
        if (QualitySettings.activeColorSpace == ColorSpace.Linear)
        {
            water = water.linear;
            lit = lit.linear;
        }
        return new Color(lit.r / water.r - 1f, lit.g / water.g - 1f, lit.b / water.b - 1f, 0f);
    }

    // Only the local surface reflects the sky. A change in its highlight
    // direction or strength need not invalidate the distant water mesh.
    internal bool MatchesHorizon(in TideOceanReflection other) =>
        Mathf.Abs(Daylight - other.Daylight) < 0.004f &&
        Mathf.Abs(Night - other.Night) < 0.004f;
}
