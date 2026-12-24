using UnityEngine;

namespace MillersTide;

// Only movement between the two regions needs a transfer. Loading a save,
// joining a seated pilot and spawning on the plateau are already at the right end.
internal static class TideLunarRoute
{
    internal enum Trip { None, Arrive, Depart }
    internal const float EntryRadius = TideLunarProjection.GlobeRadius + 100f;
    internal const float ArrivalHeight = 76f;
    internal const float DepartureHeight = TideLunarSite.DepartureHeight;
    internal static float ExitY => TideLunarSite.Spawn.y + DepartureHeight;
    internal static float Remaining(Vector3 point) =>
        Mathf.Max(0f, (point - TideLunarProjection.OrbitalCenter).magnitude - EntryRadius);

    internal static Vector3 Destination(Trip trip)
    {
        if (trip == Trip.Arrive) return TideLunarSite.Spawn + Vector3.up * ArrivalHeight;
        Vector3 center = TideLunarProjection.OrbitalCenter;
        // Leave on the Endurance side with ample clearance for braking or turning.
        return center + (new Vector3(1f, 2001f, 1f) - center).normalized * 600f;
    }

    // The original rock is still solid for other players and existing bases.
    // Guard its underside and sides too, without intercepting asteroid flights
    // below it. The margin follows the lower ellipsoid towards the rim.
    internal static bool Inside(Vector3 point)
    {
        if (point.y > ExitY || point.y < TideLunarSite.Layer + 6f) return false;
        return TryLowerBoundary(point, out float bottom) && point.y >= bottom;
    }

    // A launch from low orbit may start directly below the playable Moon.
    // Use the same boundary for the rocket's physical flight and EVA transit.
    internal static bool TryLowerBoundary(Vector3 point, out float bottom)
    {
        Vector3 d = point - TideLunarSite.Center;
        float reach = TideLunarSite.Radius + TideLunarSite.RimBuffer;
        float r2 = (d.x * d.x + d.z * d.z) / (reach * reach);
        bottom = r2 <= 1f ? TideLunarSite.Center.y - 136f * Mathf.Sqrt(1f - r2) - 30f : 0f;
        return r2 <= 1f;
    }

    internal static Trip Crossing(Vector3 point, bool onMap)
    {
        if (onMap) return Inside(point) ? Trip.None : Trip.Depart;
        return Inside(point) || (point - TideLunarProjection.OrbitalCenter).sqrMagnitude <= EntryRadius * EntryRadius
            ? Trip.Arrive : Trip.None;
    }
}
