using UnityEngine;

namespace MillersTide;

internal static class TideMistCulling
{
    // The wake spans 542 m or 1,084 m. Leave another 7.5 s at 46 m/s for shoreline
    // foam and a small margin. Even the folded shoulders are beyond the eye.
    internal static bool ClearOfWake(float distance, float height = 0f) => distance > 900f +
        (height > TideSchedule.CrestHeight ? TideSchedule.WaveTailReach : 0f);

    // In perspective every view ray lies inside the cone of these four rays.
    // A wide or off-centre view with even one grazing corner keeps the mesh.
    internal static bool LookingAway(Vector3 forward, Vector3 a, Vector3 b, Vector3 c, Vector3 d) =>
        Vector3.Dot(forward, a) < -.001f && Vector3.Dot(forward, b) < -.001f &&
        Vector3.Dot(forward, c) < -.001f && Vector3.Dot(forward, d) < -.001f;

    // The four corners are bottom-left, bottom-right, top-left and top-right.
    // Test side planes through the eye only. Moving distant points along their
    // view rays preserves the sign of each test, even beyond the far clip.
    internal static bool OutsideWave(Vector3 forward, float distance, float seaOffset, float crestHeight,
        Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        if (!ClearOfWake(distance, crestHeight)) return false;
        if (LookingAway(forward, a, b, c, d)) return true;

        // The mesh reaches 21 m forward and up to 1,084 m back. Allow for spray
        // drift, the full card height and the nearest-column anchor snap
        // (14.1 m). Local impact spray and shore foam are gated separately.
        const float halfWidth = TideWaveLook.HalfWidth + 16f;
        float tail = crestHeight > TideSchedule.CrestHeight ? TideSchedule.MaximumTailReach : TideSchedule.WaveTailReach;
        float near = distance - tail - 16f, far = distance + 32f;
        float bottom = seaOffset - 64f, top = seaOffset + crestHeight + 64f;
        Vector3 across = Vector3.Cross(Vector3.up, forward);
        return Misses(a, b, c) || Misses(b, d, a) || Misses(d, c, b) || Misses(c, a, d);

        bool Misses(Vector3 p, Vector3 q, Vector3 inside)
        {
            Vector3 n = Vector3.Cross(p, q);
            if (Vector3.Dot(n, inside) < 0f) n = n * -1f;
            float along = Vector3.Dot(n, forward);
            float furthest = along * (along < 0f ? near : far) + n.y * (n.y < 0f ? bottom : top)
                + Mathf.Abs(Vector3.Dot(n, across)) * halfWidth;
            return furthest < -.1f;
        }
    }

    // A spray quad can straddle the screen with its center off-screen.
    // Test its full projected half-extent. The horizon moves along eye rays
    // for short draw distances, so the far plane must never reject a card.
    internal static bool Outside(Plane[] planes, Vector3 center, Vector3 width, Vector3 height)
    {
        for (int i = 0; i < 4; i++)
        {
            ref readonly Plane plane = ref planes[i];
            float distance = plane.GetDistanceToPoint(center);
            if (distance >= -.05f) continue;
            float reach = .5f * (Mathf.Abs(Vector3.Dot(plane.normal, width)) +
                Mathf.Abs(Vector3.Dot(plane.normal, height)));
            if (distance + reach < -.05f) return true;
        }
        return false;
    }
}
