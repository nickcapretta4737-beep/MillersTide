using UnityEngine;

namespace MillersTide;

// Keep the orbit target in empty space, well clear of both saved terrain layouts.
// The sky, telescope view and flight trigger all refer to this same sphere.
internal readonly record struct TideLunarProjection(Vector3 Center, float Radius, float Opacity, bool ShowTerrain)
{
    internal static readonly Vector3 OrbitalCenter = new(1152f, 2592f, -1152f);
    internal const float GlobeRadius = 320f;

    internal static TideLunarProjection From(Vector3 eye, bool onMap = false)
    {
        // Only the sky handoff fades the sphere. Neither its distance nor a
        // chase camera crossing the terrain bounds can uncover the plateau.
        float rise = onMap ? 0f : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1640f, 1800f, eye.y));
        return new(OrbitalCenter, GlobeRadius, rise, onMap);
    }
}
