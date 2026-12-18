using UnityEngine;

namespace MillersTide;

internal enum TideWakeKind { None, Trail, Step, Entry, Dive, Surface }

// Per observer, using interpolated remote poses as well as local movement.
// No physics authority or replicated timer is needed for an impact.
internal struct TideSwimWakeMotion
{
    private Vector3 previous, lastEmission;
    private float previousHead, previousFeet, sinceEmission, missed;
    private int side;
    private bool ready, native, firstStep;

    // Brief holes in the rendered liquid batch (e.g. on a doorway seam)
    // must not restart the stride timer. Never extrapolate a water height.
    internal bool MissSurface(float dt)
    {
        if (!ready) return false;
        missed += dt;
        if (!(dt > 0f) || missed > .10f)
            this = default;
        return ready;
    }

    internal TideWakeKind Advance(Vector3 body, float feet, float head, float water, bool localLiquid, float dt,
        out Vector3 direction, out float strength)
    {
        direction = default;
        strength = 0f;
        float clearance = head - water;
        float depth = water - feet;
        bool resampled = missed > 0f || native != localLiquid;
        dt += missed;
        missed = 0f;
        if (!ready || !(dt > 0f && dt < .25f) ||
            (body - previous).sqrMagnitude > 2.25f || !float.IsFinite(clearance) || !float.IsFinite(depth))
        {
            ready = float.IsFinite(clearance) && float.IsFinite(depth);
            native = localLiquid;
            firstStep = true;
            side = clearance < 0f ? -1 : 1;
            previous = lastEmission = body;
            previousHead = clearance;
            previousFeet = depth;
            sinceEmission = 0f;
            return TideWakeKind.None;
        }

        // A change of surface is not a head crossing or a fall. Keep the
        // distance already walked, even when ocean and floor liquid overlap.
        if (resampled)
        {
            native = localLiquid;
            side = clearance < 0f ? -1 : 1;
        }

        Vector3 travel = body - lastEmission;
        travel.y = 0f;
        float distance = Mathf.Sqrt(travel.sqrMagnitude);
        sinceEmission += dt;
        float crossingSpeed = Mathf.Abs(clearance - previousHead) / dt;
        float entrySpeed = (previous.y - body.y) / dt;
        bool entered = !resampled && depth >= .025f && previousFeet < .025f && entrySpeed > .45f;
        previous = body;
        previousFeet = depth;
        previousHead = clearance;

        // Catch the return to air even after a shallow dip. Wait for a few
        // centimetres of clearance before a new dive to suppress chatter.
        TideWakeKind kind = side < 0 && clearance >= 0f ? TideWakeKind.Surface :
            side > 0 && clearance < 0f ? TideWakeKind.Dive : TideWakeKind.None;
        if (kind == TideWakeKind.Dive) side = -1;
        if (kind == TideWakeKind.Surface) side = 0;
        if (Mathf.Abs(clearance) >= .035f) side = clearance < 0f ? -1 : 1;
        if (kind != TideWakeKind.None)
            strength = .65f + .35f * Mathf.Clamp01(crossingSpeed / 2.6f);
        else if (entered)
        {
            kind = TideWakeKind.Entry;
            strength = .32f + .68f * Mathf.Clamp01(entrySpeed / 4f);
        }
        else if (depth > .002f && depth <= clearance && distance > .065f &&
            (firstStep && sinceEmission >= .055f || distance >= .32f && sinceEmission >= .16f || sinceEmission >= .30f))
        {
            kind = TideWakeKind.Step;
            float pace = Mathf.Clamp01(distance / (2.1f * sinceEmission));
            float wet = Mathf.Clamp01(depth / .15f);
            strength = (.48f + .44f * pace) * (.68f + .32f * wet);
        }
        else if (depth > .002f && depth > clearance && clearance > -.32f && sinceEmission >= .145f &&
            (distance > .28f || sinceEmission > .35f && distance > .1f || Mathf.Abs(body.y - lastEmission.y) > .36f))
        {
            kind = TideWakeKind.Trail;
            float speed = Mathf.Sqrt((body - lastEmission).sqrMagnitude) / sinceEmission;
            float proximity = Mathf.Clamp01(1f + clearance / .32f);
            float immersion = Mathf.Clamp01(depth / .58f);
            strength = (.28f + .48f * Mathf.Clamp01(speed / 2.1f)) * (.50f + .50f * immersion) * proximity;
        }
        if (kind != TideWakeKind.None || depth <= .002f || clearance <= -.32f || sinceEmission > .85f)
        {
            if (distance > .02f) direction = travel * (1f / distance);
            firstStep = kind == TideWakeKind.None && (depth <= .002f || sinceEmission > .85f);
            lastEmission = body;
            sinceEmission = 0f;
        }
        return kind;
    }
}
