using System;
using UnityEngine;

namespace MillersTide;

// Separate, grid-aligned EVA areas in the empty upper part of the world.
// Each site, its approaches and all the players who visit it share real
// coordinates. Neither voxel layout has lunar terrain in these volumes.
internal static class TideExpeditionLayout
{
    internal const int Count = 8;
    internal const int Height = 3241;
    internal const float Radius = 398f;
    private static readonly string[] Names =
    {
        "MillerTideMannOrbit", "MillerTideEdmundsOrbit", "MillerTideSaturnRings",
        "MillerTideCooperApproach", "MillerTideAccretionDebris", "MillerTideGargantuaTransfer",
        "MillerTideGargantuaWormhole", "MillerTideSaturnWormhole"
    };

    internal static string Id(int index) => Names[index];
    internal static int Index(string id) => id switch
    {
        "MillerTideMannOrbit" or "MillerTideMannOrbitSiteCondensate" => 0,
        "MillerTideEdmundsOrbit" or "MillerTideEdmundsOrbitSiteSilicates" => 1,
        "MillerTideSaturnRings" or "MillerTideSaturnRingsSiteMetals" => 2,
        "MillerTideCooperApproach" or "MillerTideCooperApproachSiteSalvage" => 3,
        "MillerTideAccretionDebris" or "MillerTideAccretionDebrisSiteMetals" => 4,
        "MillerTideGargantuaTransfer" => 5,
        "MillerTideGargantuaWormhole" => 6,
        "MillerTideSaturnWormhole" => 7,
        _ => -1
    };

    internal static Vector3 Landmark(int index) => index switch
    {
        < 4 => new Vector3(-1343 + 896 * index, Height + 16, 1345),
        < 7 => new Vector3(1345, Height + 16, -1343 + 896 * (index - 4)),
        _ => new Vector3(449, Height + 16, 449)
    };

    // Frame the installation against its destination. Site and survey berths
    // are on different 32 m lattices, with overlap checked by the host.
    internal static Vector3 Dock(int index, bool survey)
    {
        (int x, int z) = index switch
        {
            0 => (-44, -80),
            1 => (66, 62),
            2 or 3 => (76, -52),
            4 or 5 => (-82, 42),
            _ => (32, -86)
        };
        return Landmark(index) + new Vector3(x + (survey ? z : 0), -16, z - (survey ? x : 0));
    }

    internal static int At(Vector3 point)
    {
        if (Math.Abs(point.y - (Height + 16)) > Radius) return -1;
        for (int i = 0; i < Count; i++)
            if ((point - Landmark(i)).sqrMagnitude <= Radius * Radius) return i;
        return -1;
    }

    internal static bool Clear(Vector3 p)
    {
        if (p.y != Height) return false;
        int index = At(p);
        if (index < 0) return false;
        Vector3 d = p - Landmark(index);
        return d.sqrMagnitude <= 298f * 298f && (Math.Abs(d.x) > 44 || Math.Abs(d.z) > 44);
    }
}
