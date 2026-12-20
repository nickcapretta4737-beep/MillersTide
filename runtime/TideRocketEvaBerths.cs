using System;
using System.Collections.Generic;
using UnityEngine;

namespace MillersTide;

// Chart nodes are virtual. Give each stop a stable place within the existing
// playable orbit. A survey site approaches its parent's rock from another side.
// Keep every coordinate odd so rocket structures stay on their attachment grid.
internal static class TideRocketEvaBerths
{
    private const int Rings = 7;
    private const int Spacing = 32;
    internal const int Count = (Rings * 2 + 1) * (Rings * 2 + 1);
    internal const int Reach = Rings * Spacing;
    private static readonly Vector3 Fallback = new(-141, 1945, -781); // Red Shoal
    private static readonly Dictionary<string, Vector3> Centers = new(StringComparer.Ordinal)
    {
        ["MillerTideCloseOrbit"] = new(739, 1931, -103),             // Quartz Cap
        ["MillerTideLowOrbit"] = new(665, 1911, 489),                // Ballast
        ["MillerTideEndurance"] = new(-151, 1989, 1),
        ["MillerTideMannOrbit"] = new(-1351, 1925, -1201),           // Outer Anvil
        ["MillerTideMannOrbitSiteCondensate"] = new(-1241, 1925, -1321),
        ["MillerTideGargantuaTransfer"] = new(-1287, 1945, 421),     // Basalt Fork
        ["MillerTideEdmundsOrbit"] = new(-525, 1905, 1311),          // Gilded Chip
        ["MillerTideEdmundsOrbitSiteSilicates"] = new(-407, 1905, 1195),
        ["MillerTideAccretionDebris"] = new(-1371, 1881, 1329),      // Pitch Bastion
        ["MillerTideAccretionDebrisSiteMetals"] = new(-1481, 1881, 1213),
        ["MillerTideGargantuaWormhole"] = new(-1579, 1865, -109),    // Westward
        ["MillerTideSaturnWormhole"] = new(29, 1851, -1385),         // Blue Hook
        ["MillerTideSaturnRings"] = new(1329, 1921, -1319),          // Cobalt Crag
        ["MillerTideSaturnRingsSiteMetals"] = new(1211, 1921, -1441),
        ["MillerTideCooperApproach"] = new(1391, 1935, 1455),        // Lead Lantern
        ["MillerTideCooperApproachSiteSalvage"] = new(1255, 1935, 1335)
    };

    internal static Vector3 Center(string id)
    {
        int i = TideExpeditionLayout.Index(id);
        return i >= 0 ? TideExpeditionLayout.Dock(i, id != TideExpeditionLayout.Id(i)) :
            id != null && Centers.TryGetValue(id, out Vector3 p) ? p : Fallback;
    }

    // A crew member might already be outside when a 0.3.19 save is loaded.
    // Keep the old socket usable for reboarding until the next departure.
    internal static bool Legacy(string id, Vector3 p) => p.y <= 2000 && id != null &&
        TideExpeditionLayout.Index(id) >= 0 && Centers.TryGetValue(id, out Vector3 old) &&
        OnGrid(p - old) && ClearSpace(p);

    private static bool OnGrid(Vector3 d) => d.y == 0 && Math.Abs(d.x) <= Reach && Math.Abs(d.z) <= Reach &&
        d.x % Spacing == 0 && d.z % Spacing == 0;

    internal static bool Matches(string id, Vector3 p) =>
        (OnGrid(p - Center(id)) && ClearSpace(p)) || Legacy(id, p);

    // A replication update can advance CurrentNode before the old berth is vacated.
    internal static bool IsBerth(Vector3 p)
    {
        if (p.y == TideExpeditionLayout.Height)
        {
            int index = TideExpeditionLayout.At(p);
            return index >= 0 && (OnGrid(p - TideExpeditionLayout.Dock(index, false)) ||
                OnGrid(p - TideExpeditionLayout.Dock(index, true))) && ClearSpace(p);
        }
        if (OnGrid(p - Fallback)) return ClearSpace(p);
        foreach (var center in Centers.Values)
            if (OnGrid(p - center)) return ClearSpace(p);
        return false;
    }

    // Check the whole rocket plus clearance on each side, including when the
    // terrain is unloaded. The outer 24 m of an asteroid can still pull an EVA.
    internal static bool ClearSpace(Vector3 p)
    {
        if (p.y == TideExpeditionLayout.Height) return TideExpeditionLayout.Clear(p);
        if (!(Math.Abs(p.x) <= 1750 && Math.Abs(p.z) <= 1750 && p.y >= 1600 && p.y <= 2000) ||
            (p - TideLunarProjection.OrbitalCenter).sqrMagnitude < 600 * 600 ||
            Near(p, TideOrbitalClearance.Endurance)) return false;
        // In legacy saves the curved underside of the Moon is one tile lower.
        // Check the closest edge of the flight corridor to the Moon's axis.
        var moon = TideLunarSite.Center;
        var top = new Vector3(Mathf.Clamp(moon.x, p.x - 40, p.x + 40), p.y + 128,
            Mathf.Clamp(moon.z, p.z - 40, p.z + 40));
        if (TideLunarRoute.Inside(top)) return false;
        foreach (Bounds rock in TideAsteroidLayout.Fields)
            if (Near(p, rock)) return false;
        return true;
    }

    private static bool Near(Vector3 p, Bounds area)
    {
        Vector3 d = p - area.center, e = area.extents;
        return Math.Abs(d.x) <= e.x + 48 && Math.Abs(d.z) <= e.z + 48 &&
            d.y >= -e.y - 144 && d.y <= e.y + 64;
    }

    // Search close to the destination first, then widen around existing bases.
    internal static Vector3 Offset(int index)
    {
        if (index == 0) return default;
        int ring = (int)Math.Ceiling((Math.Sqrt(index + 1) - 1) / 2);
        int start = (2 * ring - 1) * (2 * ring - 1);
        int side = 2 * ring;
        int step = (index - start) % side;
        return Spacing * (((index - start) / side) switch
        {
            0 => new Vector3(ring, 0, step - ring),
            1 => new Vector3(ring - step, 0, ring),
            2 => new Vector3(-ring, 0, ring - step),
            _ => new Vector3(step - ring, 0, -ring)
        });
    }
}
