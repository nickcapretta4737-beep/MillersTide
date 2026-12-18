using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace MillersTide;

internal sealed partial class TideOceanNearMesh
{
    // A small window into the same grid, swells and cutouts as the visible
    // surface. Only allocate it on the first clear night near the water.
    internal sealed class Starlight
    {
        private const int Side = (int)(2f * ReflectionRange / VertexStep) + 2;
        private const int Capacity = Side * Side;
        private readonly Vector3[] points = new Vector3[2 * Capacity];
        private readonly Vector2[] uv = new Vector2[2 * Capacity];
        private readonly Color32[] colors = new Color32[2 * Capacity];
        private readonly int[] wrapped = new int[Capacity];
        private readonly int[] indices = new int[6 * (Side - 1) * (Side - 1)];
        private int count, used;
        private int lastVersion = -1;
        private Vector3 lastEye;
        private float lastYaw;

        internal bool Build(Mesh mesh, TideOceanNearMesh sea, Vector3 eye, float yaw)
        {
            if (!CanReflect(eye.y) || sea.lastCoastRevision < 0)
                return false;

            // Follow the water's 30 Hz cadence during ordinary movement.
            // Large camera jumps and time skips must update immediately.
            if (lastVersion == sea.surfaceVersion && (eye - lastEye).sqrMagnitude < 0.4f * 0.4f &&
                Mathf.Abs(yaw - lastYaw) < 0.25f)
                return used > 0;
            lastVersion = sea.surfaceVersion;
            lastEye = eye;
            lastYaw = yaw;
            used = 0;
            // Leave a row for central differences. Use the actual eye position
            // within the snapped patch so that crossing anchors stays seamless.
            int left = Math.Max(1, Mathf.CeilToInt((eye.x + HalfWidth - ReflectionRange) / VertexStep));
            int right = Math.Min(QuadsAcross - 1, Mathf.FloorToInt((eye.x + HalfWidth + ReflectionRange) / VertexStep));
            int bottom = Math.Max(1, Mathf.CeilToInt((eye.z + HalfWidth - ReflectionRange) / VertexStep));
            int top = Math.Min(QuadsAcross - 1, Mathf.FloorToInt((eye.z + HalfWidth + ReflectionRange) / VertexStep));
            if (left >= right || bottom >= top)
                return false;
            int width = right - left + 1;
            count = width * (top - bottom + 1);
            float visibility = TideOceanPattern.Smooth(0f, 0.48f, eye.y);
            Vector3[] surface = sea.vertices;
            for (int z = bottom; z <= top; z++)
            for (int x = left; x <= right; x++)
            {
                int source = z * VerticesAcross + x;
                int i = (z - bottom) * width + x - left;
                points[i] = surface[source];
                Vector3 ray = points[i] - eye;
                float rangeSquared = ray.sqrMagnitude;
                wrapped[i] = 0;
                colors[i] = default;
                if (rangeSquared >= ReflectionRange * ReflectionRange || sea.capped[source] || sea.depths[source] <= 0f)
                    continue;

                // Soften the geometric slope to approximate rough water. A pool
                // has zero slope and reflects a steadier patch of the sky.
                float nx = (surface[source - 1].y - surface[source + 1].y) * 0.32f /
                    (sea.columns[x + 1] - sea.columns[x - 1]);
                float nz = (surface[source - VerticesAcross].y - surface[source + VerticesAcross].y) * 0.32f /
                    (sea.rows[z + 1] - sea.rows[z - 1]);
                float k = 2f * (ray.x * nx + ray.y + ray.z * nz) / (1f + nx * nx + nz * nz);
                Vector3 r = new Vector3(ray.x - k * nx, ray.y - k, ray.z - k * nz).normalized;
                float u = 0.5f + Mathf.Atan2(r.x, r.z) / (2f * Mathf.PI) - yaw / 360f;
                float v = 0.5f + Mathf.Asin(Mathf.Clamp01(r.y)) / Mathf.PI;
                uv[i] = new Vector2(Mathf.Repeat(u, 1f), v);

                // Match the dome at the horizon and let the eye see into the
                // shallows when looking straight down instead of seeing a mirror.
                float fresnel = Mathf.Lerp(1f, 0.25f, r.y);
                float radius = ray.x * ray.x + ray.z * ray.z;
                float alpha = visibility * fresnel * Mathf.SmoothStep(0f, 1f, r.y / 0.16f) *
                    ReflectionFade(rangeSquared) *
                    TideOceanPattern.Smooth(1f, 7f, radius) * (1f - TideOceanPattern.Smooth(0.90f, 0.99f, r.y));
                colors[i] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * alpha));
            }

            // Match BuildSurfaceTriangles for both open sea and still pools.
            // The sprite shader already draws both sides.
            for (int z = bottom; z < top; z++)
            for (int x = left; x < right; x++)
            {
                if (sea.omitted[z * QuadsAcross + x])
                    continue;
                int a = (z - bottom) * width + x - left;
                Append(a, a + width, a + 1, a + width + 1);
            }
            if (used == 0)
                return false;

            if (mesh.vertexCount > count)
                mesh.SetTriangles(System.Array.Empty<int>(), 0, calculateBounds: false);
            mesh.SetVertices(points, 0, count, MeshUpdateFlags.DontRecalculateBounds);
            mesh.SetUVs(0, uv, 0, count);
            mesh.SetColors(colors, 0, count);
            mesh.SetTriangles(indices, 0, used, 0, calculateBounds: false);
            return true;
        }

        private void Append(int a, int b, int c, int d)
        {
            if (colors[a].r == 0 || colors[b].r == 0 || colors[c].r == 0 || colors[d].r == 0 ||
                (colors[a].a | colors[b].a | colors[c].a | colors[d].a) == 0)
                return;
            float low = Mathf.Min(Mathf.Min(uv[a].x, uv[b].x), Mathf.Min(uv[c].x, uv[d].x));
            float high = Mathf.Max(Mathf.Max(uv[a].x, uv[b].x), Mathf.Max(uv[c].x, uv[d].x));
            if (high - low > 0.5f)
            {
                a = Wrap(a);
                b = Wrap(b);
                c = Wrap(c);
                d = Wrap(d);
                // Skip the cell directly below the eye if it spans the pole.
                low = Mathf.Min(Mathf.Min(uv[a].x, uv[b].x), Mathf.Min(uv[c].x, uv[d].x));
                high = Mathf.Max(Mathf.Max(uv[a].x, uv[b].x), Mathf.Max(uv[c].x, uv[d].x));
                if (high - low > 0.5f) return;
            }
            indices[used++] = a;
            indices[used++] = b;
            indices[used++] = c;
            indices[used++] = c;
            indices[used++] = b;
            indices[used++] = d;
        }

        // At the panorama seam interpolate e.g. 0.99 to 1.01, never across
        // the whole galaxy. Each shared vertex needs at most one extra copy.
        private int Wrap(int i)
        {
            if (uv[i].x >= 0.5f) return i;
            if (wrapped[i] != 0) return wrapped[i];
            points[count] = points[i];
            colors[count] = colors[i];
            uv[count] = uv[i] + Vector2.right;
            return wrapped[i] = count++;
        }
    }
}
