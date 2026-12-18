using UnityEngine;

namespace MillersTide;

internal static class TideCelestialView
{
    // Face the capsule exit (SSW). A fixed bearing on the Moon keeps Miller in
    // the same patch of sky as the observer walks, turns or rolls in EVA.
    private const float Elevation = 32f * Mathf.Deg2Rad;
    private const float Yaw = 22.5f * Mathf.Deg2Rad;
    private static readonly Vector3 Bearing = new(
        Mathf.Cos(Elevation) * Mathf.Sin(Yaw), Mathf.Sin(Elevation), Mathf.Cos(Elevation) * Mathf.Cos(Yaw));
    private static readonly float RadiusRatio = Mathf.Sin(15f * Mathf.Deg2Rad);

    internal static void ProjectMiller(Vector3 eye, float farClip, ref Vector3 center, ref float radius)
    {
        // Behind the aurora, inside the star dome. A sphere's apparent radius
        // is asin(radius / distance), unlike the tangent used for a flat quad.
        if (!(farClip > 0f) || !float.IsFinite(farClip) || !float.IsFinite(eye.sqrMagnitude)) return;
        float distance = 0.42f * farClip;
        center = eye + Bearing * distance;
        radius = RadiusRatio * distance;
    }

    // Same plane as Orbit.GetLocalPosition. The game's inclination is in
    // degrees and its ascending node is already in radians.
    internal static Vector3 OrbitPole(float inclination, float node)
    {
        float angle = inclination * Mathf.Deg2Rad;
        float tilt = Mathf.Sin(angle);
        return new Vector3(Mathf.Sin(node) * tilt, Mathf.Cos(angle), -Mathf.Cos(node) * tilt);
    }

    internal static void DiskAxes(Vector3 light, Vector3 pole, out Vector3 right, out Vector3 up)
    {
        right = Vector3.Cross(pole, light);
        // A valid orbital pole is perpendicular to the sun even at zenith.
        // Only fall back if a scene has missing or degenerate orbital data.
        if (!(right.sqrMagnitude > 1e-6f) || !float.IsFinite(right.sqrMagnitude))
            right = Vector3.Cross(Mathf.Abs(light.y) < 0.9f ? Vector3.up : Vector3.forward, light);
        right = right.normalized;
        up = Vector3.Cross(light, right);
    }

    internal static float CornerWarmth(int index, float aspect, float rightY, float upY)
    {
        float y = ((index & 1) == 0 ? -aspect : aspect) * rightY + (index < 2 ? -upY : upY);
        return 0.53f - 0.25f * Mathf.Clamp(y, -1f, 1f);
    }
}
