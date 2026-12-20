using System;
using UnityEngine;

namespace MillersTide;

// Coordinates in the crew's moving reference frame. The native chart supplies
// the distance flown. A stalled engine or a paused tick stops the scenery too.
// Project the two ends onto a finite sky dome, preserving angular size.
internal readonly struct TidePassage
{
    internal readonly string Body;
    internal readonly Vector3 Axis;
    internal readonly float Size;
    internal readonly float Rim;
    internal readonly float BackgroundDisk;

    // Frame the incoming body from the rack's local axes. The station's
    // physical coordinates only become meaningful after the handoff.
    internal static Vector3 Approach(string id) => TideDestinationSky.Kind(id) is null or "Endurance"
        ? new Vector3(.23f, -.62f, .75f).normalized : TideDestinationSky.Bearing(id, default);

    // Network progress arrives in steps. Smooth only the portion already
    // flown. Catch up immediately on a new leg or a position correction.
    internal static float Follow(float previous, float reported, float dt)
    {
        float delta = reported - previous;
        if (delta <= .00005f || delta > .20f || !(dt > 0f)) return reported;
        return previous + delta * (1f - MathF.Exp(-14f * dt));
    }

    internal TidePassage(string from, string to, float progress)
    {
        bool departing = progress < .5f;
        Body = departing ? from : to;
        float t = Math.Clamp(departing ? progress : 1f - progress, 0f, .5f) * 2f;
        string kind = TideDestinationSky.Kind(Body);
        Vector3 axis = Approach(Body);
        BackgroundDisk = TideDestinationSky.Kind(departing ? to : from) == "Gargantua" ?
            Math.Clamp((1f - t) * 3f, 0f, 1f) : 1f;
        // Start tangentially to the world. Pass beneath the departure planet
        // and approach the next from below along the rocket's local +Y axis.
        float side = departing ? -1f : 1f;
        Vector3 delta = axis + new Vector3(.18f, side, -.09f) * (t * (2f + 10f * t));
        float distance = Math.Max(.8f, delta.magnitude);
        Axis = delta.normalized;
        float taper = Math.Clamp((1f - t) * 5f, 0f, 1f);
        Rim = kind is null or "Endurance" ? 0f : taper / distance;
        Size = Math.Min(.36f, TideDestinationSky.RadiusRatio(kind) * Rim);
    }

    internal void Project(Vector3 eye, float clip, out Vector3 center, out float radius)
    {
        float depth = .53f * clip;
        center = eye + Axis * depth;
        radius = Math.Max(.005f, Size * depth);
    }
}
