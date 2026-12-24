using System;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

// A fixed local coordinate frame keeps the octree, construction grid, and
// atmospheric cells together. Only the distant sky uses orbital coordinates.
internal static class TideLunarSite
{
    internal const float Radius = 1000f;
    // Stationeers Worlds/Lunar/Lunar.xml and WorldManager's Earth reference.
    internal const float SurfaceGravity = 1.62f;
    internal const float EarthReference = 9.8f;
    internal const float DepartureHeight = 108f;
    internal const float RimBuffer = 36f;
    // One whole vertical tile separates the two layouts. Keep a saved base
    // with its tunnels and mounts by selecting the layout before terrain loads.
    private static volatile bool legacy;
    internal static bool Legacy => legacy;
    internal static void SelectLayout(bool older) => legacy = older;
    internal static int Layer => Legacy ? 2048 : 3072;
    internal static Vector3 Center => new(-768f, Layer + 172f, -768f);
    internal static Vector3 Spawn => new(-768f, Layer + 312f, -768f);
    internal static Bounds Terrain => new(Center + Vector3.up * 12f, new Vector3(2008f, 336f, 2008f));

    // Only translate the lunar layer. The 48 orbital asteroids are below it.
    internal static Vector3Int WorldRoot(Vector3Int root) => Legacy && root.y >= 3072
        ? new Vector3Int(root.x, root.y - 1024, root.z) : root;
    internal static Vector3Int LayoutRoot(Vector3Int root) => Legacy && root.y >= 2048 && root.y < 3072
        ? new Vector3Int(root.x, root.y + 1024, root.z) : root;

    internal static bool Contains(Vector3 position)
    {
        if (position.y < Layer + 2f || position.y > Layer + 452f) return false;
        float x = position.x - Center.x, z = position.z - Center.z;
        return x * x + z * z <= (Radius + 64f) * (Radius + 64f);
    }

    // Highest authored rock, including crater rims. Use the saved native
    // terrain for collision and occlusion, never this nominal height alone.
    internal static float SurfaceY(float x, float z)
    {
        float a = x - Center.x, b = z - Center.z;
        float r2 = (a * a + b * b) / (Radius * Radius);
        if (r2 >= 1f) return Center.y;
        float approx = Center.y + 140f * Mathf.Sqrt(1f - r2 * r2);
        if (VoxelTerrain.ReadOnlyOctree == null) return approx;
        int ix = (int)Math.Floor(x), iz = (int)Math.Floor(z);
        for (int y = (int)approx + 30; y >= (int)approx - 48; --y)
            if (VoxelTerrain.GetReadonlyDensityWorldSpace(new Vector3Int(ix, y, iz)) >= 128)
                return y + 1f;
        return approx;
    }

    internal static Vector3 Gravity(Vector3 point)
    {
        Vector3 d = point - Center;
        float distanceSquared = d.x * d.x + d.z * d.z;
        float height = point.y - Spawn.y;
        const float outer = Radius + RimBuffer;
        if (!(distanceSquared < outer * outer && height < DepartureHeight && point.y > Layer + 24f)) return default;
        // The entire playable plateau, including the 76 m arrival, has the
        // stock downward field. Fade only at the transition back into orbit.
        float pull = SurfaceGravity;
        if (height > DepartureHeight - 8f)
            pull *= Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(DepartureHeight - 8f, DepartureHeight, height));
        if (distanceSquared > Radius * Radius)
            pull *= Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(Radius * Radius, outer * outer, distanceSquared));
        if (d.y >= 62f) return Vector3.down * pull;
        if (d.y < 0f)
        {
            float r2 = distanceSquared / (Radius * Radius);
            float bottom = -136f * Mathf.Sqrt(Mathf.Max(0f, 1f - r2));
            pull *= Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(bottom - 30f, bottom, d.y));
            pull *= Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(24f, 36f, point.y - Layer));
        }
        if (pull <= 0f) return default;
        // Keep the construction plateau and its tunnels level. Round the pull
        // towards the centre near the limb and down to the underside.
        float up = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 62f, d.y));
        return Vector3.Lerp(-d.normalized, Vector3.down, up).normalized * pull;
    }
}
