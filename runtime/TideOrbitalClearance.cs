using System;
using System.Reflection;
using HarmonyLib;
using Objects.Rockets;
using UnityEngine;

namespace MillersTide;

internal sealed class TideOrbitalClearance : IDisposable
{
    private const float HalfWidth = 100f;
    // Endurance has no preinstalled pad to trigger native mount spacing.
    // Cover its actual frames, utility runs and walkway even when their
    // colliders are unloaded. This only affects random payload deployments.
    internal static readonly Bounds Endurance = new(new Vector3(-44f, 2005f, 1f), new Vector3(88f, 20f, 78f));
    private readonly Harmony patches = new(TidePlugin.ModId + ".orbitalClearance");

    internal TideOrbitalClearance()
    {
        // Reject individual random samples so both CanDeploy and OnDeploy
        // keep their normal retries. Placed and saved mounts never come here.
        var method = typeof(OrbitalLaunchMountPayload).GetMethod("IsClearOfStructures",
            BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(Vector3), typeof(Bounds) }, null);
        if (method?.ReturnType != typeof(bool))
            throw new MissingMethodException(nameof(OrbitalLaunchMountPayload), "IsClearOfStructures");
        patches.Patch(method, postfix: new HarmonyMethod(typeof(TideOrbitalClearance), nameof(CheckCandidate)));
    }

    internal static void CheckCandidate(Vector3 __0, Bounds __1, ref bool __result)
    {
        if (!__result || WorldManager.CurrentWorldId != TidePlugin.WorldId) return;

        // Native clearance uses a 200 m wide column on the Default layer.
        // Voxel rocks can be offscreen and have no active colliders. Use the
        // caller's actual ceiling, including any extension from the Mk3.
        var column = new Bounds(new Vector3(__0.x, __1.center.y, __0.z),
            new Vector3(2f * HalfWidth, __1.size.y, 2f * HalfWidth));
        if (column.Intersects(Endurance))
        {
            __result = false;
            return;
        }
        foreach (Bounds rock in TideAsteroidLayout.Fields)
            if (column.Intersects(rock))
            {
                __result = false;
                return;
            }

        // The widest cross section of the playable lunar cap is at the
        // top. Test the nearest point there to keep the square corners free.
        Vector3 low = column.min, high = column.max;
        Vector3 moon = TideLunarSite.Center;
        Vector3 top = new(Mathf.Clamp(moon.x, low.x, high.x), Mathf.Min(high.y, TideLunarRoute.ExitY),
            Mathf.Clamp(moon.z, low.z, high.z));
        if (top.y >= low.y && TideLunarRoute.Inside(top))
        {
            __result = false;
            return;
        }

        Vector3 globe = TideLunarProjection.OrbitalCenter;
        Vector3 near = new(Mathf.Clamp(globe.x, low.x, high.x), Mathf.Clamp(globe.y, low.y, high.y),
            Mathf.Clamp(globe.z, low.z, high.z));
        // TideLunarTransit searches 5 by 5 slots up to 40 m from the
        // return point and needs another 10 m of clear air around each.
        var exits = new Bounds(TideLunarRoute.Destination(TideLunarRoute.Trip.Depart), new Vector3(100f, 20f, 100f));
        __result = (near - globe).sqrMagnitude > TideLunarRoute.EntryRadius * TideLunarRoute.EntryRadius &&
            !column.Intersects(exits);
    }

    public void Dispose() => patches.UnpatchSelf();
}
