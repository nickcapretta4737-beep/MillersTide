using System;
using UnityEngine;

namespace ComputeShaders;

// Only a hint for combining rotor turns. Never change renderer visibility,
// shadows, simulation, or a camera's own culling settings. The caller has
// already handled nearby, natively occluded and behind-camera machines.
internal struct MachineFrustum
{
    private const int MinCandidates = 16;
    private const float Clearance = 12f;
    private Plane[] planes;
    private int candidates, outside, retry;
    private bool enabled, sampled, failed;

    // Called once per animation frame. Don't pay for plane extraction with
    // just a handful of machines or with almost everything in view.
    internal void Reset()
    {
        if (sampled && (outside < 4 || outside * 4 < candidates)) retry = 60;
        enabled = !failed && retry == 0 && candidates >= MinCandidates;
        if (retry > 0) --retry;
        candidates = outside = 0;
        sampled = false;
    }

    internal bool Outside(Camera view, Vector3 position)
    {
        ++candidates;
        if (!enabled) return false;
        if (!sampled && !Sample(view)) return false;
        // Only test the four side planes. Fully in view, intersecting, and
        // grazing rotors all retain the game's normal animation cadence.
        for (int i = 0; i < 4; ++i)
        {
            if (planes[i].GetDistanceToPoint(position) < -Clearance)
            {
                ++outside;
                return true;
            }
        }
        return false;
    }

    private bool Sample(Camera view)
    {
        sampled = true;
        enabled = false;
        try
        {
            if (view.stereoEnabled) return false;
            planes ??= new Plane[6];
            GeometryUtility.CalculateFrustumPlanes(view.cullingMatrix, planes);
            for (int i = 0; i < 4; ++i)
            {
                float length = planes[i].normal.sqrMagnitude;
                if (!(length > .99f && length < 1.01f && Math.Abs(planes[i].distance) < float.MaxValue))
                    return false;
            }
            enabled = true;
            return true;
        }
        catch (Exception e)
        {
            failed = true;
            Debug.LogWarning("Compute Shaders kept native offscreen animation. " + e.Message);
            return false;
        }
    }
}
