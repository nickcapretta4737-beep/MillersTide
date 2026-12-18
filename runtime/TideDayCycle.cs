using UnityEngine;

namespace MillersTide;

// The orbit drives all surface colors. Sampling the same direction also works
// immediately after a load, a time skip or a multiplayer clock correction.
internal readonly struct TideDayCycle
{
    internal readonly float Elevation;
    internal readonly float Morning;
    internal readonly float Daylight;
    internal readonly float Direct;
    internal readonly float Twilight;
    internal readonly Color Horizon;
    internal readonly Color SunTint;

    internal static TideDayCycle Sample(Vector3 solarDirection)
    {
        Vector3 sun = solarDirection.normalized;
        if (!(sun.sqrMagnitude > 0.5f))
            return new TideDayCycle(-1f, 0.5f);
        // On Miller the rising and setting arcs have opposite X components.
        // Crossfade near the meridian, where the horizon tints have faded.
        return new TideDayCycle(sun.y, Smooth(-0.28f, 0.28f, -sun.x));
    }

    internal static float DaylightAt(float elevation) => Smooth(-0.34f, 0.60f, elevation);

    private TideDayCycle(float elevation, float morning)
    {
        Elevation = elevation;
        Morning = morning;
        Daylight = DaylightAt(elevation);
        // Direct light needs a clear horizon. Diffuse light extends into both
        // twilights. Leave a gentle increase in direct light until near noon.
        Direct = 0.73f * Smooth(0f, 0.48f, elevation) + 0.27f * Smooth(0f, 0.91f, elevation);
        Twilight = Smooth(-0.32f, -0.025f, elevation) * (1f - Smooth(0.03f, 0.47f, elevation));

        // Gamma colors, from blue hour through a rose afterglow to low gold.
        Color rose = Color.Lerp(new Color(0.87f, 0.34f, 0.47f), new Color(0.88f, 0.50f, 0.62f), morning);
        Color ember = Color.Lerp(new Color(1f, 0.36f, 0.15f), new Color(1f, 0.57f, 0.36f), morning);
        Color gold = Color.Lerp(new Color(1f, 0.67f, 0.32f), new Color(1f, 0.78f, 0.55f), morning);
        Color sky = Color.Lerp(new Color(0.32f, 0.37f, 0.68f), rose, Smooth(-0.24f, -0.11f, elevation));
        sky = Color.Lerp(sky, ember, Smooth(-0.11f, -0.04f, elevation));
        sky = Color.Lerp(sky, gold, Smooth(-0.04f, 0.09f, elevation));
        Horizon = Color.Lerp(sky, new Color(1f, 0.90f, 0.72f), Smooth(0.09f, 0.36f, elevation));
        SunTint = Color.Lerp(Color.white, Horizon, 0.84f * (1f - Smooth(0.04f, 0.70f, elevation)));
    }

    private static float Smooth(float start, float end, float value)
    {
        float t = Mathf.Clamp01((value - start) / (end - start));
        return t * t * (3f - 2f * t);
    }
}
