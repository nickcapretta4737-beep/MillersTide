using MillersTide;
using UnityEngine;
using static MillersTide.TideCelestialView;

internal static class CelestialChecks
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    // Equivalent to the game's two AngleAxis calls without requiring a Unity player.
    static Vector3 Rotate(Vector3 v, Vector3 n, float radians) => v * MathF.Cos(radians) +
        Vector3.Cross(n, v) * MathF.Sin(radians) + n * Vector3.Dot(n, v) * (1f - MathF.Cos(radians));

    internal static void Run()
    {
        Vector3 center = default, bearing = default;
        float radius = 0f;
        foreach (float height in new[] { 2360, 3384 })
        foreach (float x in new[] { -1700, -768, 100 })
        foreach (float clip in new[] { 25000, 38000 })
        {
            var eye = new Vector3(x, height + 1.8f, -768);
            ProjectMiller(eye, clip, ref center, ref radius);
            var offset = center - eye;
            float distance = offset.magnitude;
            var direction = offset.normalized;
            Check(distance - radius > 3500 && distance + radius < 0.9f * clip, "Depth ordering");
            Check(MathF.Abs(MathF.Asin(direction.y) * Mathf.Rad2Deg - 32) < .001f, "Elevation");
            Check(MathF.Abs(MathF.Asin(radius / distance) * Mathf.Rad2Deg - 15) < .001f, "Angular size");
            Check(MathF.Abs(MathF.Atan2(direction.x, direction.z) * Mathf.Rad2Deg - 22.5f) < .001f, "Bearing");
            Check(bearing == default || Vector3.Dot(bearing, direction) > .999999f, "Planet wandered");
            bearing = direction;
        }
        var original = center;
        ProjectMiller(default, float.NaN, ref center, ref radius);
        Check(center == original, "Invalid far clip corrupted native geometry");
        Console.WriteLine("PASS lunar view on both layouts, 32° elevation, 30° diameter and aurora/sky depth");

        var axis = new Vector3(.015f, .99989f, 0).normalized;
        Vector3 pole = OrbitPole(.24f, 0);
        float closest = 180;
        foreach (int season in Enumerable.Range(0, 8))
        {
            Vector3 star = Rotate(Vector3.right, pole, season * Mathf.PI / 4);
            Vector3 previous = default;
            for (int i = 0; i <= 3600; ++i)
            {
                Vector3 Scene(Vector3 v) => Rotate(Rotate(v, axis, i * .1f * Mathf.Deg2Rad),
                    Vector3.right, -76f * Mathf.Deg2Rad);
                Vector3 sun = Scene(star).normalized, normal = Scene(pole);
                DiskAxes(sun, normal, out var right, out var up);
                Check(Vector3.Dot(up, normal) > .99999f && Vector3.Dot(Vector3.Cross(right, up), sun) > .99999f,
                    "Disk is mirrored or detached from the orbital plane");
                Check(i == 0 || Vector3.Dot(previous, right) > .999997f, "Roll discontinuity");
                previous = right;
                closest = Math.Min(closest, MathF.Acos(Vector3.Dot(sun, bearing)) * Mathf.Rad2Deg);
                for (int j = 0; j < 4; ++j)
                {
                    float y = (j < 2 ? -up.y : up.y) + (j % 2 == 0 ? -1 : 1) * 4f / 3 * right.y;
                    float tint = CornerWarmth(j, 4f / 3, right.y, up.y);
                    Check(tint >= .279f && tint <= .781f && y * (tint - .53f) < 1e-5f, "Twilight inverted");
                }
            }
        }
        float corner = MathF.Atan(5f / 3 * MathF.Tan(12f * Mathf.Deg2Rad)) * Mathf.Rad2Deg;
        Check(closest > 15f + corner, "Black hole crosses the lunar planet");
        foreach (var sun in new[] { Vector3.up, Vector3.down })
        {
            DiskAxes(sun, Vector3.forward, out var right, out var up);
            Check(up == Vector3.forward, "Zenith flip");
            DiskAxes(sun, sun, out right, out up);
            Check(Vector3.Cross(right, up) == sun, "Invalid pole fallback");
        }
        Console.WriteLine($"PASS 8 daily solar tracks, continuous disk roll and twilight, closest approach {closest:F1}°");
    }
}
