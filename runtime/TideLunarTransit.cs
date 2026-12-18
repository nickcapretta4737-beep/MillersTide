using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using TerrainSystem;
using UnityEngine;
using Trip = MillersTide.TideLunarRoute.Trip;

namespace MillersTide;

// Local pilot or EVA only. The native physics owner sends the snapped pose
// through the normal movement stream. Other clients keep their own view.
internal sealed class TideLunarTransit
{
    private const float FadeOut = 0.22f;
    private const float Settle = 0.55f;
    private const float FadeIn = 0.5f;
    private DynamicThing previous;
    private Vector3 lastPosition;
    private Trip trip;
    private float started, retryAt;
    private bool moved;
    internal bool OnMap { get; private set; }
    internal bool InRocket { get; private set; }
    internal string Notice { get; private set; }

    internal void Reset()
    {
        previous = null;
        OnMap = false;
        InRocket = false;
        Cancel();
    }

    private void Cancel()
    {
        trip = Trip.None;
        moved = false;
        retryAt = 0f;
        Notice = null;
    }

    internal Vector3 Tick(Vector3 eye)
    {
        DynamicThing root = TideLunarMotion.LocalRoot();
        Vector3 point = root ? root.Position : Human.LocalHuman ? Human.LocalHuman.Position : eye;
        // A native rocket crosses the EVA boundary during its approach.
        // Follow the current leg without braking or relocating its occupants.
        InRocket = TideMannedRoutes.TryCrewView(Human.LocalHuman, out bool lunarApproach);
        if (InRocket)
        {
            Cancel();
            OnMap = lunarApproach;
            previous = null;
            lastPosition = point;
            return point;
        }
        if (!root || previous != root || (point - lastPosition).sqrMagnitude > 120f * 120f)
        {
            // A spawn, seat change, remote snap or reconnect is not a flight
            // across the boundary. Never relocate a resident of a lunar base.
            Cancel();
            OnMap = Human.LocalHuman && TideLunarRoute.Inside(point);
            previous = root;
        }
        lastPosition = point;
        if (!root || !float.IsFinite(point.sqrMagnitude)) return point;
        float now = Time.unscaledTime;
        if (moved)
        {
            if (now < started + Settle + FadeIn) return point;
            Cancel();
        }
        Trip crossing = TideLunarRoute.Crossing(point, OnMap);
        if (crossing == Trip.None)
        {
            if (trip != Trip.None || Notice != null) Cancel();
            return point;
        }

        if (!TideLunarMotion.CanPilot(root))
        {
            // A passenger follows the pilot's replicated transform. Do not
            // issue a second move, or treat a rocket crew seat as free EVA.
            Cancel();
            return point;
        }
        if (!TideAsteroidTerrain.LunarTerrainLoaded() || VoxelTerrain.Octree == null)
        {
            Cancel();
            return point;
        }
        if (now < retryAt) return point;
        if (!TideLunarMotion.CrewReady(root))
        {
            Wait(root, now, "Moon transfer paused    •    Unpark and seat everyone aboard");
            return point;
        }
        if (trip != crossing)
        {
            Notice = null;
            trip = crossing;
            started = now;
            // Stop before fading. A fast climb on the high layout has only
            // eight metres of headroom at the Mk3 flight ceiling.
            TideLunarMotion.Brake(root);
            return point;
        }
        if (now - started < FadeOut) return point;

        if (!TryDestination(trip, root, out var destination))
        {
            Wait(root, now, "Moon transfer paused    •    Arrival area obstructed");
            return point;
        }
        if (!TideLunarMotion.Move(root, destination))
        {
            Cancel();
            return point;
        }
        moved = true;
        OnMap = trip == Trip.Arrive;
        lastPosition = destination;
        started = now;
        Debug.Log($"Miller's Tide lunar transfer {trip} for {root.PrefabName} from {point} to {destination}.");
        return destination;
    }

    private void Wait(DynamicThing root, float now, string message)
    {
        TideLunarMotion.Brake(root);
        Cancel();
        Notice = message;
        retryAt = now + 0.75f;
    }

    private static bool TryDestination(Trip trip, DynamicThing root, out Vector3 destination)
    {
        // Distant structures and other shuttles may not have live colliders.
        Vector3 center = TideLunarRoute.Destination(trip);
        var occupied = new List<Bounds>();
        foreach (var thing in OcclusionManager.AllThings.Active())
        {
            if (!thing || thing == root || thing.IsCursor || thing.IsBeingDestroyed) continue;
            Vector3 p = thing.CenterPosition;
            if ((p - center).sqrMagnitude > 150f * 150f) continue;
            occupied.Add(new Bounds(p, Vector3.one * Mathf.Max(1.2f, thing.Bounds.size.magnitude)));
        }
        const int radius = 10;
        // Stagger simultaneous pilots across the central 3x3. The largest
        // offset is 40 m on each axis, within the flat landing shelf.
        foreach (Vector3 offset in ArrivalOffsets(root.ReferenceId))
        {
            Vector3 candidate = center + offset;
            if (occupied.Exists(box => box.SqrDistance(candidate) <= radius * radius) ||
                Physics.CheckSphere(candidate, radius, Physics.AllLayers, QueryTriggerInteraction.Ignore) ||
                !ClearAir(Vector3Int.RoundToInt(candidate), radius)) continue;
            destination = candidate;
            return true;
        }
        destination = default;
        return false;
    }

    private static IEnumerable<Vector3> ArrivalOffsets(long reference)
    {
        int first = (int)((ulong)reference % 9);
        for (int i = 0; i < 9; i++)
        {
            int slot = (i + first) % 9;
            yield return new Vector3((slot % 3 - 1) * 20, 0, (slot / 3 - 1) * 20);
        }
        for (int z = -40; z <= 40; z += 20)
        for (int x = -40; x <= 40; x += 20)
            if (Math.Abs(x) == 40 || Math.Abs(z) == 40)
                yield return new Vector3(x, 0, z);
    }

    private static bool ClearAir(Vector3Int center, int radius)
    {
        // Include player-added terrain, even before the detailed mesh loads.
        for (int z = -radius; z <= radius; ++z)
        for (int y = -radius; y <= radius; ++y)
        for (int x = -radius; x <= radius; ++x)
            if (x*x + y*y + z*z <= radius*radius &&
                VoxelTerrain.GetDensityWorldSpace(center + new Vector3Int(x, y, z)) >= 127f / 255f)
                return false;
        return true;
    }

    internal bool Draw()
    {
        if (trip == Trip.None || Event.current.type != EventType.Repaint) return false;
        float elapsed = Time.unscaledTime - started;
        float alpha = moved ? 1f - Mathf.InverseLerp(Settle, Settle + FadeIn, elapsed)
            : Mathf.InverseLerp(0f, FadeOut, elapsed);
        if (alpha <= 0f || elapsed > 2f) return false;
        alpha = Mathf.SmoothStep(0f, 1f, alpha);
        Color saved = GUI.color;
        GUI.color = new Color(0.012f, 0.021f, 0.037f, alpha);
        GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
        GUI.color = new Color(0.88f, 0.93f, 1f, alpha);
        string label = trip == Trip.Arrive ? "Arriving at Miller's Moon" : "Returning to orbit";
        GUI.Label(new Rect(0f, Screen.height * 0.5f - 20f, Screen.width, 40f), label,
            new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 20 });
        GUI.color = saved;
        return true;
    }
}
