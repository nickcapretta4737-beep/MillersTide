using UnityEngine;

namespace MillersTide;

internal static class TideWaveImmersion
{
    // Local +Z is the direction of travel. Slice the original (uncompressed)
    // wave mesh at the eye's lateral coordinate, including each quad's diagonal.
    // A vertical height map would soak a player in the air under the curling lip.
    internal static float DepthAt(Vector3 eye, Vector3[] vertices, int columns)
    {
        float column = Mathf.InverseLerp(vertices[0].x, vertices[columns - 1].x, eye.x) * (columns - 1);
        if (column <= 0f || column >= columns - 1)
            return 0f;
        int left = Mathf.FloorToInt(column);
        float t = column - left;
        // Carry the passing surge into the ocean beneath its footprint.
        float height = Mathf.Max(eye.y, 0f);
        bool inside = false;
        float nearestSquared = float.PositiveInfinity;
        Vector3 start = Vector3.Lerp(vertices[left], vertices[left + 1], t);
        for (int i = left + columns; i < vertices.Length; i += columns)
        {
            Vector3 diagonal = Vector3.Lerp(vertices[i], vertices[i - columns + 1], t);
            Vector3 end = Vector3.Lerp(vertices[i], vertices[i + 1], t);
            Sample(start, diagonal);
            Sample(diagonal, end);
            start = end;
        }
        return inside ? Mathf.Sqrt(nearestSquared) : 0f;

        void Sample(Vector3 a, Vector3 b)
        {
            float dy = b.y - a.y, dz = b.z - a.z;
            float y = height - a.y, z = eye.z - a.z;
            // Count intersections toward the front. A shared vertex counts once.
            if ((a.y > height) != (b.y > height) && z < dz * (y / dy))
                inside = !inside;

            // Fade by distance to the nearest face, even on the steep front.
            float lengthSquared = dy * dy + dz * dz;
            if (lengthSquared <= 0f) return;
            float u = Mathf.Clamp01((y * dy + z * dz) / lengthSquared);
            y -= u * dy;
            z -= u * dz;
            nearestSquared = Mathf.Min(nearestSquared, y * y + z * z);
        }
    }
}
