using UnityEngine;

namespace MillersTide;

// Constant bearings in the local reference frame. A rocket, another player
// or the camera moving through the area must never drag a planet across the sky.
internal static class TideDestinationSky
{
    internal static string Kind(string id) => id switch
    {
        "MillerTideMannOrbit" or "MillerTideMannOrbitSiteCondensate" => "Mann",
        "MillerTideEdmundsOrbit" or "MillerTideEdmundsOrbitSiteSilicates" => "Edmunds",
        "MillerTideSaturnRings" or "MillerTideSaturnRingsSiteMetals" => "Saturn",
        "MillerTideCooperApproach" or "MillerTideCooperApproachSiteSalvage" => "Cooper",
        "MillerTideGargantuaWormhole" or "MillerTideSaturnWormhole" => "Wormhole",
        "MillerTideGargantuaTransfer" or "MillerTideAccretionDebris" or "MillerTideAccretionDebrisSiteMetals" => "Gargantua",
        "MillerTideEndurance" => "Endurance",
        "MillerTideCloseOrbit" or "MillerTideLowOrbit" => "Miller",
        _ => null
    };

    internal static Vector3 Bearing(string id, Vector3 observer) => Kind(id) switch
    {
        "Endurance" => (TideOrbitalClearance.Endurance.center - observer).normalized,
        "Mann" => new Vector3(.47f,-.24f,.85f).normalized,
        "Edmunds" => new Vector3(-.71f,-.22f,-.67f).normalized,
        "Gargantua" => new Vector3(.88f,.16f,-.45f).normalized,
        "Wormhole" => new Vector3(-.35f,.12f,.93f).normalized,
        "Saturn" or "Cooper" => new Vector3(-.81f,-.16f,.56f).normalized,
        _ => new Vector3(.23f,-.62f,.75f).normalized
    };

    internal static string Texture(string kind) => kind switch
    {
        "Cooper" => "Saturn",
        "Gargantua" or "Endurance" or "Miller" => null,
        _ => kind
    };

    internal static float RadiusRatio(string kind) => kind switch
    {
        "Saturn" => .235f,
        "Cooper" => .155f,
        "Wormhole" => .23f,
        "Endurance" or "Gargantua" => .14f,
        _ => .34f
    };

    internal static void Project(string id, Vector3 eye, float farClip, ref Vector3 center, ref float radius)
    {
        string kind = Kind(id);
        if (kind == null || !float.IsFinite(farClip) || farClip <= 0f) return;
        // The station is a physical structure. Gargantua already has a sky
        // renderer. Keep Miller small and well away from both sightlines.
        Vector3 axis = kind is "Endurance" or "Gargantua" ?
            new Vector3(-.3f, -.8f, .52f).normalized : Bearing(id, eye);
        float distance = .56f * farClip;
        center = eye + axis * distance;
        radius = distance * RadiusRatio(kind);
    }
}
