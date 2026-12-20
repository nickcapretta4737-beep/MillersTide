using UnityEngine;

namespace MillersTide;

internal static class TideMistCulling
{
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
