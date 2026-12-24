using System;
using UnityEngine;

namespace MillersTide;

internal sealed class TideWaveShore
{
    internal const float CrestSpeed = 2f * TideSchedule.HalfReach / (float)TideSchedule.PassageSeconds;
    private const float SampleSpacing = 8f;
    private const int SampleSteps = 9;
    private const float LaneSpacing = 13f;
    private const int LanesPerSide = 5;
    private const float AnchorSpacing = 24f;
    private const float FoamDuration = 5f;
    private readonly ShoreContact[] contacts = new ShoreContact[2 * (2 * LanesPerSide + 1)];
    private int count;
    private Vector2Int lastAnchor;
    private int lastCoastRevision = -1;
    private Vector3 lastForward;

    internal readonly record struct ShoreContact(Vector3 Point, Vector3 Offshore, float Steepness, int Seed);

    internal ReadOnlySpan<ShoreContact> ContactsNear(TideOceanCoast coast, Vector3 eye, Vector3 forward,
        Vector3 across, float front, float seaLevel, float tailSeconds)
    {
        float localAge = (front - Vector3.Dot(eye, forward)) / CrestSpeed;
        if (coast.Revision == 0 || Mathf.Abs(eye.y - seaLevel) > TideOceanNearMesh.MaximumViewerElevation ||
            localAge < -2.4f || localAge > tailSeconds + FoamDuration + 2.5f)
            return ReadOnlySpan<ShoreContact>.Empty;

        Vector2Int anchor = new(Mathf.RoundToInt(Vector3.Dot(eye, forward) / AnchorSpacing),
            Mathf.RoundToInt(Vector3.Dot(eye, across) / LaneSpacing));
        if (anchor != lastAnchor || coast.Revision != lastCoastRevision || forward != lastForward)
        {
            Collect(coast, forward, across, seaLevel, anchor);
            lastAnchor = anchor;
            lastCoastRevision = coast.Revision;
            lastForward = forward;
        }
        return contacts.AsSpan(0, count);
    }

    internal static float FoamAge(float secondsSinceCrest, float tailSeconds) => (secondsSinceCrest - tailSeconds) / FoamDuration;

    private void Collect(TideOceanCoast coast, Vector3 forward, Vector3 across, float seaLevel, Vector2Int anchor)
    {
        count = 0;
        for (int lane = anchor.y - LanesPerSide; lane <= anchor.y + LanesPerSide; lane++)
        {
            Vector3 midpoint = forward * (anchor.x * AnchorSpacing) + across * (lane * LaneSpacing) + Vector3.up * seaLevel;
            Vector3 previous = midpoint - forward * (SampleSteps * SampleSpacing);
            coast.Sample(previous.x, previous.z, out float previousShore, out float previousDepth, out bool previousOcean);
            int inLane = 0;
            for (int step = 1 - SampleSteps; step <= SampleSteps; step++)
            {
                Vector3 point = midpoint + forward * (step * SampleSpacing);
                coast.Sample(point.x, point.z, out float shore, out float depth, out bool ocean);
                if (previousOcean && previousShore <= SampleSpacing * 2f && shore >= -SampleSpacing * 2f &&
                    previousDepth > 0f && depth <= 0f)
                {
                    Vector3 contact = Vector3.Lerp(previous, point, previousDepth / (previousDepth - depth));
                    AddContact(coast, contact, forward, previousDepth, depth, lane);
                    if (++inLane == 2)
                        break;
                }
                previous = point;
                previousShore = shore;
                previousDepth = depth;
                previousOcean = ocean;
            }
        }
    }

    private void AddContact(TideOceanCoast coast, Vector3 point, Vector3 forward, float wetDepth, float dryDepth, int lane)
    {
        const float gradientReach = 2f;
        coast.Sample(point.x + gradientReach, point.z, out _, out float east);
        coast.Sample(point.x - gradientReach, point.z, out _, out float west);
        coast.Sample(point.x, point.z + gradientReach, out _, out float north);
        coast.Sample(point.x, point.z - gradientReach, out _, out float south);
        Vector3 offshore = new Vector3(east - west, 0f, north - south).normalized;
        if (Vector3.Dot(offshore, forward) > -0.05f)
            offshore = -forward;

        float steepness = Mathf.InverseLerp(0.3f, 4.6f, wetDepth - dryDepth);
        int seed = unchecked(Mathf.RoundToInt(Vector3.Dot(point, forward) / SampleSpacing) * 7919 + lane);
        contacts[count++] = new ShoreContact(point, offshore, steepness, seed);
    }
}
