using UnityEngine;

namespace MillersTide;

// World-space spray. Both ends of a plume follow one row of the rendered
// breaker, including the curved shoulders. Turning the camera cannot pivot
// a long plume away from the surface or change its direction of travel.
internal readonly record struct TideWaveSpray(int Row, float Offset, float Drift, float Lift,
    float Rise, float Width, float Height, float Opacity)
{
    internal static readonly TideWaveSpray[] Bands =
    {
        new(TideWaveLook.SurfRows + 20, 1.5f, 5f, -3f, 18f, 106f, 31f, .51f),  // curling lip
        new(TideWaveLook.SurfRows - 3, .3f, 1.2f, 1.8f, 4.5f, 73f, 12f, .35f), // bow foam
        new(TideWaveLook.SurfRows + TideWaveLook.HighestRow + 17, -2f, -7f, 5f, 14f, 113f, 32f, .23f)
    };

    internal void Place(Vector3[] mesh, int columns, Vector3 origin, Vector3 forward, Vector3 across,
        float lateral, float age, float variation, float crosswind, out Vector3 center,
        out Vector3 span, out Vector3 vertical)
    {
        float curl = Mathf.Sin(age * Mathf.PI * 2f + variation * Mathf.PI);
        float x = lateral + (crosswind * 10f + (variation - .5f) * 6f) * age + curl * 1.4f;
        float half = .5f * Width * Mathf.Lerp(.55f, 1.45f, age) * Mathf.Lerp(.77f, 1.23f, variation);
        float step = mesh[1].x - mesh[0].x;
        Vector3 a = Sample(mesh, columns, step, x - half);
        Vector3 b = Sample(mesh, columns, step, x + half);
        float scale = new TideWaveLook.Shoulder(x / TideWaveLook.HalfWidth).Scale;
        Vector3 p = (a + b) * .5f;
        // Keep even the farther end of the lip inside the 21 m room-cut envelope.
        p.z += Mathf.Min((Offset + Drift * age) * scale, 21f - Mathf.Max(a.z, b.z));
        p.y += (Lift + Rise * age + Height * .065f * curl) * scale;
        center = origin + across * p.x + Vector3.up * p.y + forward * p.z;
        span = across * (b.x - a.x) + Vector3.up * (b.y - a.y) + forward * (b.z - a.z);
        vertical = Vector3.up * (Height * Mathf.Lerp(.58f, 1.55f, age) * scale);
    }

    private Vector3 Sample(Vector3[] mesh, int columns, float step, float x)
    {
        float u = Mathf.Clamp((x - mesh[0].x) / step, 0, columns - 1);
        int left = Mathf.FloorToInt(u);
        int i = Row * columns + left;
        return left == columns - 1 ? mesh[i] : Vector3.Lerp(mesh[i], mesh[i + 1], u - left);
    }

    // End-on sheets can stack up in a single bright line when viewed down
    // the crest. Feather them as their projected horizontal width vanishes.
    internal static float Visibility(Vector3 span, Vector3 ray)
    {
        float length = Mathf.Sqrt((span.x * span.x + span.z * span.z) * ray.sqrMagnitude);
        if (length < .001f) return 0f;
        float incidence = Mathf.Abs(span.x * ray.z - span.z * ray.x) / length;
        return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.035f, .2f, incidence));
    }
}
