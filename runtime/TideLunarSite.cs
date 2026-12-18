using System;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

// A fixed local coordinate frame keeps the octree, construction grid, and
// atmospheric cells together. Only the distant sky uses orbital coordinates.
internal static class TideLunarSite
{
    internal const float Radius = 1000f;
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
        float r2 = (d.x * d.x + d.z * d.z) / (Radius * Radius);
        if (r2 > 1.17f) return default;
        float cap = d.y >= 0f ? 140f * Mathf.Sqrt(Mathf.Max(0f, 1f - r2 * r2))
            : 136f * Mathf.Sqrt(Mathf.Max(0f, 1f - r2));
        float gap = Mathf.Max(Mathf.Abs(d.y) - cap, (Mathf.Sqrt(r2) - 1f) * Radius);
        float pull = 9.81f * 0.165f * Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(28f, 62f, gap));
        pull *= Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(24f, 36f, point.y - Layer));
        if (pull <= 0f) return default;
        // Keep the construction plateau and its tunnels level. Round the pull
        // towards the centre near the limb and down to the underside.
        float up = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 62f, d.y));
        return Vector3.Lerp(-d.normalized, Vector3.down, up).normalized * pull;
    }
}
