using System;
using UnityEngine;

namespace MillersTide;

// The crew grid stops moving at most 1 km above a pad. Only the local sky
// and chase view follow the rest of the simulated climb or re-entry.
internal readonly struct TideVerticalFlight
{
    private const float Horizon = 880f;
    private const float Scale = 4200f;
    internal const string Orbit = "MillerTideCloseOrbit";
    internal enum Site { Surface, LocalOrbit, Remote }
    private readonly Site site;
    internal readonly bool Active, Launch;
    internal readonly float Altitude, Lift, Trail;
    private readonly float descentScale, descentBase;
    internal bool AboveSurface => Lift > 0f;
    internal float Dust => Math.Clamp((Altitude - 150f) / 650f, 0f, 1f);
    internal float CameraPitch => site == Site.Remote ? 22f :
        20f + 32f * Math.Clamp(Altitude / 820f, 0f, 1f) * (1f - Lift) + 7f * Lift;

    // Keep a stopped rocket at the entry node framed like the first or
    // last chart sample while Stationeers assigns the next transit.
    internal static TideVerticalFlight AtOrbit => new(Site.Surface, false, 0f, 1f, 0f, 0f, Horizon);

    private TideVerticalFlight(Site site, bool launch, float altitude, float lift, float trail, float descent, float floor)
    {
        Active = true;
        this.site = site;
        Launch = launch;
        Altitude = altitude;
        Lift = lift;
        Trail = trail;
        descentScale = descent;
        descentBase = floor;
    }

    private static float LogHeight(float height, float floor) =>
        MathF.Log(1f + Math.Max(0f, height - floor) / Scale);

    internal TideVerticalFlight Sample(Site pad, bool launch, float height, float progress,
        float entryHeight, float dt)
    {
        if (!float.IsFinite(height) || !float.IsFinite(progress)) return default;
        height = Math.Max(0f, height);
        bool follow = Active && pad == site && descentScale > 0f;
        if (follow && dt == 0f) return this;
        float weight = follow && dt > 0f ? 1f - MathF.Exp(-18f * dt) : 1f;
        float altitude = follow ? Altitude + (height - Altitude) * weight : height;
        if (Math.Abs(altitude - height) < .05f) altitude = height;
        float speed = follow && dt > 0f ? (altitude - Altitude) / dt : 0f;
        float trail = Trail + (Math.Clamp(speed / 120f, -1f, 1f) - Trail) * weight;
        float floor = follow ? descentBase : Horizon;

        // Launch ends at a delta-v target, not at a predetermined altitude.
        // Let high-thrust craft reach the orbital framing even on short burns.
        // On descent Progress is always zero. Cover the full re-entry profile
        // and preserve the current horizon if the pilot aborts a launch.
        float descent = follow ? descentScale : 1f / LogHeight(
            float.IsFinite(entryHeight) && entryHeight > Horizon + 1f ? entryHeight : 25000f, Horizon);
        float lift = 0f;
        if (pad != Site.Remote)
        {
            if (launch)
            {
                float distance = Math.Max(0f, altitude - Horizon);
                float start = .8f - .25f * Math.Clamp((altitude - 350f) / (Horizon - 350f), 0f, 1f);
                float burn = Math.Clamp((progress - start) / (1f - start), 0f, 1f);
                burn *= burn * (3f - 2f * burn);
                lift = altitude > 0f ? (distance + Scale * burn) / (distance + Scale) : 0f;
            }
            else
            {
                if (follow && Launch && Lift > 0f && Altitude > 1f)
                {
                    floor = Math.Min(Horizon, Altitude * .75f);
                    descent = Lift / LogHeight(Altitude, floor);
                }
                lift = Math.Min(1f, LogHeight(altitude, floor) * descent);
            }
            if (follow && lift > 0f && lift < 1f)
                lift = Lift + (lift - Lift) * weight;
        }
        return new TideVerticalFlight(pad, launch, altitude, lift, trail, descent, floor);
    }

    // Only drive the atmosphere blend to 100%. The physical camera and
    // native simulation must stay on the cabin, even at 120 km re-entry.
    internal float SkyHeight(float eyeY) =>
        AboveSurface && site == Site.Surface ? 1000f + Math.Min(650f, 3500f * Lift) : eyeY;

    // Keep the near face clear of the entire ship, and align the ocean,
    // atmosphere and next chart leg at exactly the same angular size.
    internal void Project(Vector3 eye, ref float clip, ref Vector3 center, ref float radius)
    {
        float end = TideDestinationSky.RadiusRatio("Miller");
        // A pad on an asteroid starts with the native globe already in view.
        float start = site == Site.LocalOrbit ?
            Math.Clamp(radius / Math.Max(1f, Vector3.Distance(eye, center)), end, .87f) : .87f;
        float size = start + (end - start) * Lift;
        clip = Math.Min(clip, 680f * Math.Max(1f, .28f / (1f - size)));
        Vector3 direction = (Vector3.down * (1f - Lift) + TidePassage.Approach(Orbit) * Lift).normalized;
        float depth = .53f * clip;
        center = eye + direction * depth;
        radius = depth * size;
    }
}
