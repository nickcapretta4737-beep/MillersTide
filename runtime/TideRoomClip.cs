using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MillersTide;

internal sealed class TideRoomClip
{
    private const int QuadIndexCount = 12;
    private const int GroupSize = 8;
    private static readonly Color32 White = new(255, 255, 255, 255);

    private readonly List<Vector3> positions = new();
    private readonly List<Vector2> textureCoordinates = new();
    private readonly List<Color32> colors = new();
    private readonly List<int> indices = new();
    private readonly Stack<(int a, int b, int c, int next)> pending = new();
    private readonly List<(Vector3 min, Vector3 max)> boxes = new();
    private readonly List<(float left, float right, float front, float back)> groups = new();
    private readonly List<int> candidates = new();
    private readonly Vertex[] firstPolygon = new Vertex[12];
    private readonly Vertex[] secondPolygon = new Vertex[12];
    private readonly Vertex[] outsidePolygon = new Vertex[12];

    internal void Build(Mesh mesh, Vector3[] vertices, Vector2[] uv, int[] twoSidedIndices, Bounds roomLocal,
        bool fallbackColors, IReadOnlyList<Bounds> volumes = null)
    {
        positions.Clear();
        positions.AddRange(vertices);
        textureCoordinates.Clear();
        textureCoordinates.AddRange(uv);
        indices.Clear();
        pending.Clear();
        boxes.Clear();
        groups.Clear();
        if (volumes != null && volumes.Count > 1)
        {
            for (int i = 0; i < volumes.Count; i++)
            {
                Bounds box = volumes[i];
                boxes.Add((box.min, box.max));
            }
            if (boxes.Count >= 4 * GroupSize) GroupRooms();
        }

        Vector3 minimum = roomLocal.min;
        Vector3 maximum = roomLocal.max;
        for (int i = 0; i < twoSidedIndices.Length; i += QuadIndexCount)
        {
            int a = twoSidedIndices[i];
            int b = twoSidedIndices[i + 1];
            int c = twoSidedIndices[i + 2];
            int d = twoSidedIndices[i + 5];
            if (QuadOutside(vertices[a], vertices[b], vertices[c], vertices[d], minimum, maximum))
            {
                for (int j = 0; j < QuadIndexCount; j++)
                    indices.Add(twoSidedIndices[i + j]);
                continue;
            }

            // Clipping only shrinks the original quad. Reject distant rooms
            // once for both triangles and all their fragments, in source order.
            candidates.Clear();
            if (boxes.Count > 0)
            {
                CollectRooms(vertices[a], vertices[b], vertices[c], vertices[d]);
                if (candidates.Count == 0)
                {
                    AddTriangle(a, b, c);
                    AddTriangle(twoSidedIndices[i + 3], twoSidedIndices[i + 4], d);
                    continue;
                }
            }
            ClipTriangle(a, b, c, minimum, maximum);
            ClipTriangle(twoSidedIndices[i + 3], twoSidedIndices[i + 4], d, minimum, maximum);
        }

        mesh.Clear(keepVertexLayout: false);
        IndexFormat format = positions.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        if (mesh.indexFormat != format)
            mesh.indexFormat = format;
        mesh.SetVertices(positions);
        mesh.SetUVs(0, textureCoordinates);
        if (fallbackColors)
        {
            if (colors.Count > positions.Count)
                colors.RemoveRange(positions.Count, colors.Count - positions.Count);
            while (colors.Count < positions.Count)
                colors.Add(White);
            mesh.SetColors(colors);
        }
        mesh.SetTriangles(indices, 0);
    }

    // Room boxes arrive in grid order. Bound short runs in the horizontal
    // plane to skip entire stretches, without reordering any translucent cut.
    private void GroupRooms()
    {
        for (int i = 0; i + GroupSize <= boxes.Count; i += GroupSize)
        {
            var first = boxes[i];
            float left = first.min.x, right = first.max.x, front = first.min.z, back = first.max.z;
            for (int j = i + 1; j < i + GroupSize; j++)
            {
                var box = boxes[j];
                if (box.min.x < left) left = box.min.x;
                if (box.max.x > right) right = box.max.x;
                if (box.min.z < front) front = box.min.z;
                if (box.max.z > back) back = box.max.z;
            }
            groups.Add((left, right, front, back));
        }
    }

    private void CollectRooms(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        float left = Least(a.x, b.x, c.x, d.x), right = Greatest(a.x, b.x, c.x, d.x);
        float front = Least(a.z, b.z, c.z, d.z), back = Greatest(a.z, b.z, c.z, d.z);
        float bottom = Least(a.y, b.y, c.y, d.y), top = Greatest(a.y, b.y, c.y, d.y);
        int j = 0;
        foreach (var group in groups)
        {
            int end = j + GroupSize;
            if (right >= group.left && left <= group.right && back >= group.front && front <= group.back)
                CollectUntil(end);
            j = end;
        }
        CollectUntil(boxes.Count);

        void CollectUntil(int end)
        {
            for (; j < end; j++)
            {
                var box = boxes[j];
                if (right >= box.min.x && left <= box.max.x && back >= box.min.z && front <= box.max.z &&
                    top >= box.min.y && bottom <= box.max.y)
                    candidates.Add(j);
            }
        }
    }

    private static float Least(float a, float b, float c, float d)
    {
        float ab = a < b ? a : b, cd = c < d ? c : d;
        return ab < cd ? ab : cd;
    }

    private static float Greatest(float a, float b, float c, float d)
    {
        float ab = a > b ? a : b, cd = c > d ? c : d;
        return ab > cd ? ab : cd;
    }

    private void ClipTriangle(int a, int b, int c, Vector3 minimum, Vector3 maximum)
    {
        if (boxes.Count == 0)
        {
            if (QuadOutside(positions[a], positions[b], positions[c], positions[c], minimum, maximum))
                AddTriangle(a, b, c);
            else
                Cut(a, b, c, minimum, maximum, 0);
            return;
        }

        // Subtract the union of room boxes. Each surviving fragment only
        // needs to visit the remaining boxes, even where the padding overlaps.
        pending.Push((a, b, c, 0));
        while (pending.Count > 0)
        {
            var (i, j, k, next) = pending.Pop();
            if (next >= candidates.Count)
            {
                AddTriangle(i, j, k);
                continue;
            }
            Vector3 p = positions[i], q = positions[j], r = positions[k];
            bool cut = false;
            while (next < candidates.Count)
            {
                int index = candidates[next++];
                var box = boxes[index];
                if (QuadOutside(p, q, r, r, box.min, box.max))
                    continue;
                // Preserve stack order for transparent triangles when only
                // rejected boxes remain at the end of the original list.
                Cut(i, j, k, box.min, box.max, index + 1 < boxes.Count ? next : 0);
                cut = true;
                break;
            }
            if (!cut) AddTriangle(i, j, k);
        }
    }

    private void Cut(int a, int b, int c, Vector3 minimum, Vector3 maximum, int nextVolume)
    {
        Vertex[] current = firstPolygon;
        Vertex[] next = secondPolygon;
        Vector3 p = positions[a], q = positions[b], r = positions[c];
        current[0] = new Vertex(p, textureCoordinates[a]);
        current[1] = new Vertex(q, textureCoordinates[b]);
        current[2] = new Vertex(r, textureCoordinates[c]);
        int count = 3;
        // Release each outside piece once. Only the portion inside all six planes is discarded.
        for (int axis = 0; axis < 3 && count >= 3; axis++)
        {
            // A plane enclosing the entire triangle also encloses all of
            // its clipped pieces. Avoid copying those polygons between buffers.
            float lo = minimum[axis], hi = maximum[axis];
            float pa = p[axis], pb = q[axis], pc = r[axis];
            if (pa < lo || pb < lo || pc < lo)
            {
                count = SplitPolygon(current, count, next, axis, lo, 1f, nextVolume);
                (current, next) = (next, current);
            }
            if (count < 3)
                break;
            if (pa > hi || pb > hi || pc > hi)
            {
                count = SplitPolygon(current, count, next, axis, hi, -1f, nextVolume);
                (current, next) = (next, current);
            }
        }
    }

    private int SplitPolygon(Vertex[] polygon, int count, Vertex[] retained, int axis, float plane, float sign, int nextVolume)
    {
        int innerCount = 0;
        int outerCount = 0;
        Vertex previous = polygon[count - 1];
        float previousDistance = (previous.Position[axis] - plane) * sign;
        for (int i = 0; i < count; i++)
        {
            Vertex current = polygon[i];
            float distance = (current.Position[axis] - plane) * sign;
            if ((previousDistance >= 0f) != (distance >= 0f))
            {
                float along = previousDistance / (previousDistance - distance);
                Vector3 point = Vector3.LerpUnclamped(previous.Position, current.Position, along);
                point[axis] = plane;
                var boundary = new Vertex(point, Vector2.LerpUnclamped(previous.Uv, current.Uv, along));
                if (previousDistance != 0f && distance != 0f)
                    Append(retained, ref innerCount, boundary);
                Append(outsidePolygon, ref outerCount, boundary);
            }
            if (distance >= 0f)
                Append(retained, ref innerCount, current);
            else
                Append(outsidePolygon, ref outerCount, current);
            previous = current;
            previousDistance = distance;
        }

        EmitOutside(RemoveClosingDuplicate(outsidePolygon, outerCount), nextVolume);
        return RemoveClosingDuplicate(retained, innerCount);
    }

    private void EmitOutside(int count, int nextVolume)
    {
        if (count < 3)
            return;
        int start = positions.Count;
        for (int i = 0; i < count; i++)
        {
            positions.Add(outsidePolygon[i].Position);
            textureCoordinates.Add(outsidePolygon[i].Uv);
        }
        for (int i = 1; i < count - 1; i++)
        {
            if (nextVolume > 0)
                pending.Push((start, start + i, start + i + 1, nextVolume));
            else
                AddTriangle(start, start + i, start + i + 1);
        }
    }

    private void AddTriangle(int a, int b, int c)
    {
        indices.Add(a);
        indices.Add(b);
        indices.Add(c);
        indices.Add(a);
        indices.Add(c);
        indices.Add(b);
    }

    private static void Append(Vertex[] polygon, ref int count, Vertex vertex)
    {
        if (count == 0 || !polygon[count - 1].Position.Equals(vertex.Position))
            polygon[count++] = vertex;
    }

    private static int RemoveClosingDuplicate(Vertex[] polygon, int count) =>
        count > 1 && polygon[0].Position.Equals(polygon[count - 1].Position) ? count - 1 : count;

    private static bool QuadOutside(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 min, Vector3 max) =>
        (a.x < min.x && b.x < min.x && c.x < min.x && d.x < min.x) ||
        (a.x > max.x && b.x > max.x && c.x > max.x && d.x > max.x) ||
        (a.y < min.y && b.y < min.y && c.y < min.y && d.y < min.y) ||
        (a.y > max.y && b.y > max.y && c.y > max.y && d.y > max.y) ||
        (a.z < min.z && b.z < min.z && c.z < min.z && d.z < min.z) ||
        (a.z > max.z && b.z > max.z && c.z > max.z && d.z > max.z);

    private readonly struct Vertex
    {
        internal readonly Vector3 Position;
        internal readonly Vector2 Uv;

        internal Vertex(Vector3 position, Vector2 uv)
        {
            Position = position;
            Uv = uv;
        }
    }
}
