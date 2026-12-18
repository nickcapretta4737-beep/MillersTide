using UnityEngine;

namespace MillersTide;

// The date is the dawn following this sunset, shared with the tide and storm schedulers.
internal static class TideMoon
{
    internal static int Phase { get; private set; }
    internal static float Fraction { get; private set; } = 1f;
    private static float front = 1f;
    private static float side;
    private static bool tracking;
    internal static float OrbitAngle { get; private set; }
    internal static float Eclipse { get; private set; }

    // The same dawn counter drives tide strength, phase and the orbit. The
    // angular correction places conjunction near local noon rather than midnight.
    internal static void Track(long dawn, double secondsToDawn, double period, Vector3 sun)
    {
        if (!(period > 0d) || !double.IsFinite(secondsToDawn) || !double.IsFinite(period)) return;
        double days = ((dawn - 1) & 7L) + 0.25d - secondsToDawn / period;
        float mean = (float)(days * (System.Math.PI / 4d));
        OrbitAngle = mean - 0.20412f * (1f - Mathf.Cos(mean));
        tracking = true;
        float alignment = -Mathf.Cos(OrbitAngle);
        Eclipse = sun.y > 0.03f ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.9895f, 0.9999f, alignment)) : 0f;
    }

    internal static void ResetOrbit()
    {
        tracking = false;
        OrbitAngle = Eclipse = 0f;
    }

    internal static float Approach(float height) =>
        Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1400f, 1800f, height));

    internal static void SetNight(long dawn)
    {
        int phase = (int)((dawn & 7L) + 7L) & 7;
        if (phase == Phase) return;
        Phase = phase;
        float angle = phase * (Mathf.PI / 4f);
        front = Mathf.Cos(angle);
        side = -Mathf.Sin(angle);
        Fraction = 0.5f + 0.5f * front;
    }

    internal static float Visibility(Vector3 sun) => sun.sqrMagnitude > 0.5f ?
        Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.025f, 0.32f, -sun.normalized.y)) : 0f;

    internal static Vector3 Direction(Vector3 sun)
    {
        if (!tracking)
            return new Vector3(-sun.x, -0.58f * sun.y, -sun.z - 0.60f * sun.y).normalized;
        var tangent = new Vector3(sun.y, -sun.x, 0f);
        if (tangent.sqrMagnitude < 0.00001f) tangent = new Vector3(1f, 0f, 0f);
        return (sun.normalized * -Mathf.Cos(OrbitAngle) + tangent.normalized * Mathf.Sin(OrbitAngle)).normalized;
    }

    // Rotate the light across a spherical face. The unlit portion still
    // occludes the stars and picks up faint blue light from the planet.
    internal static Color Shade(float x, float z)
    {
        float dot = z * front + x * side;
        float light = 0.68f + 0.32f * Mathf.Max(0f, dot);
        float lit = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.045f, 0.045f, dot));
        return Color.Lerp(new Color(0.065f, 0.093f, 0.15f), new Color(light, light, light), lit);
    }
}
