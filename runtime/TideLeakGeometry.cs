using UnityEngine;
using static MillersTide.TideWaterfallAtlas;

namespace MillersTide;

// Short arcs in the receiving 2 m cell. A fixed quad budget covers eight
// jets, including the breaking droplets and the soft mist around each one.
internal sealed class TideLeakGeometry
{
    internal const int Capacity = 8;
    private const int Segments = 12, Spray = 24;
    private const int Quads = Capacity * (Segments + Spray);
    internal readonly Vector3[] Points = new Vector3[4 * Quads];
    internal readonly Color32[] Colors = new Color32[4 * Quads];
    internal readonly Vector2[] UV = new Vector2[4 * Quads];
    internal readonly int[] Indices = new int[6 * Quads];
    internal int Vertices { get; private set; }
    private Vector3 right, up, view, cell;
    private float clock, gravity;

    internal TideLeakGeometry()
    {
        for (int q = 0, i = 0; q < Quads; ++q)
        {
            int v = 4 * q;
            Indices[i++] = v; Indices[i++] = v + 1; Indices[i++] = v + 2;
            Indices[i++] = v + 2; Indices[i++] = v + 1; Indices[i++] = v + 3;
        }
    }

    internal void Begin(float time, Vector3 cameraRight, Vector3 cameraUp, float acceleration)
    {
        Vertices = 0;
        clock = time;
        gravity = Mathf.Clamp(acceleration, 1f, 30f);
        right = cameraRight;
        up = cameraUp;
        view = Vector3.Cross(right, up);
    }

    internal static float Phase(long id, float clock) => Mathf.Repeat(clock * .93f + Hash((int)id, 47), 1f);

    internal void Add(in TideLeakSource source, float opacity)
    {
        if (!source.Valid || opacity <= 0f || Vertices > Points.Length - 4 * (Segments + Spray)) return;
        int stage = source.Stage, seed = (int)source.Id;
        Vector3 normal = source.Direction;
        cell = source.Face + normal;
        Vector3 start = source.Face + normal * .055f;
        float phase = Phase(source.Id, clock);
        // A floor crack wells upward. A wall or ceiling crack falls with
        // gravity. Limit a jet to the near cell even at very low gravity.
        float speed = stage switch { 0 => .36f, 1 => 1.45f, 2 => 2.5f, _ => 4.1f };
        float rise = stage switch { 0 => .11f, 1 => .33f, 2 => .66f, _ => 1.23f };
        float width = stage switch { 1 => .026f, 2 => .042f, _ => .083f };
        if (source.IsGroundwater)
        {
            // Keep even deep seeps close to the soil. The square root keeps
            // small drips visible as the room approaches pressure balance.
            float flow = Mathf.Sqrt(source.Strength * .1f);
            opacity *= .52f + .32f * flow;
            speed = .2f + .55f * flow;
            rise = .055f + .16f * flow;
            width = .012f + .01f * flow;
        }
        if (normal.y > 0f)
            speed = Mathf.Sqrt(2f * gravity * rise);
        float flight = normal.y > 0f ? 2f * speed / gravity :
            normal.y < 0f ? (Mathf.Sqrt(speed * speed + 3.48f * gravity) - speed) / gravity :
            Mathf.Min(1.66f / speed, Mathf.Sqrt(1.72f / gravity));
        Vector3 side = normal.y != 0f ? Vector3.right : new Vector3(normal.z, 0f, -normal.x);
        Vector3 across = Vector3.Cross(side, normal);
        // Offset the returning water from a floor outlet so it forms a small arch.
        Vector3 run = normal * (speed * flight) + (normal.y > 0f ? side * .25f : default);
        Vector3 drop = Vector3.up * (.5f * gravity * flight * flight);
        if (stage == 0)
        {
            // The bead swells at the source between individual releases.
            Sprite(start, .012f + .025f * phase, .015f + .024f * phase, opacity * .84f);
            float t = phase / Mathf.Min(.65f, flight * .93f);
            if (t < 1f) Sprite(start + run * t - drop * (t * t), .028f, .038f + .02f * t,
                opacity * Mathf.Clamp01(6f * (1f - t)));
            return;
        }

        Vector3 previous = start, previousEdge = default;
        float previousAlpha = opacity;
        for (int i = 0; i <= Segments; ++i)
        {
            float t = i / (float)Segments;
            float ripple = Mathf.Sin(31f * (clock - t * flight) + seed % 31);
            Vector3 center = start + run * t - drop * (t * t);
            Vector3 axis = Vector3.Cross(view, run - drop * (2f * t));
            if (axis.sqrMagnitude < .0001f) axis = right;
            else axis *= 1f / Mathf.Sqrt(axis.sqrMagnitude);
            if (Vector3.Dot(axis, previousEdge) < 0f) axis *= -1f;
            Vector3 edge = axis * (width * (1f + .12f * ripple + (stage == 2 ? .85f : -.2f) * t));
            float alpha = opacity * (.8f + .18f * ripple) * Mathf.Clamp01(4f * (1f - t));
            if (i > 0)
            {
                Vertex(previous - previousEdge, 0f, .5f, previousAlpha);
                Vertex(previous + previousEdge, 1f, .5f, previousAlpha);
                Vertex(center - edge, 0f, .5f, alpha);
                Vertex(center + edge, 1f, .5f, alpha);
            }
            previous = center;
            previousEdge = edge;
            previousAlpha = alpha;
        }

        int beads = stage == 1 ? 5 : Spray;
        float spread = stage switch { 1 => .04f, 2 => .34f, _ => .19f };
        for (int i = 0; i < beads; i++)
        {
            float t = Mathf.Repeat(clock / flight + Hash(seed, i), 1f);
            Vector3 scatter = side * (Hash(seed, i + 40) - .5f) + across * (Hash(seed, i + 80) - .5f);
            Vector3 center = start + run * t - drop * (t * t) + scatter * (spread * 2f * t);
            if (normal.y == 0f) center.y = Mathf.Max(center.y, start.y - .86f);
            bool mist = stage >= 2 && i % 3 == 0;
            float size = mist ? .07f + .13f * t : .012f + .012f * Hash(seed, i + 97);
            Sprite(center, size, mist ? size : size * 1.45f,
                opacity * t * (1f - t) * (mist ? .55f : 3.75f));
        }
    }

    private void Sprite(Vector3 center, float radius, float height, float alpha)
    {
        Vector3 x = right * radius, y = up * height;
        Vertex(center - x - y, 0f, 0f, alpha);
        Vertex(center + x - y, 1f, 0f, alpha);
        Vertex(center - x + y, 0f, 1f, alpha);
        Vertex(center + x + y, 1f, 1f, alpha);
    }

    private void Vertex(Vector3 point, float u, float v, float alpha)
    {
        // Keep even the edges of camera-facing mist sprites off the far
        // side of a thin wall or floor when seen at a grazing angle.
        point.x = Mathf.Clamp(point.x, cell.x - .99f, cell.x + .99f);
        point.y = Mathf.Clamp(point.y, cell.y - .99f, cell.y + .99f);
        point.z = Mathf.Clamp(point.z, cell.z - .99f, cell.z + .99f);
        Points[Vertices] = point;
        UV[Vertices] = new Vector2(u, v);
        Colors[Vertices++] = new Color32(164, 229, 255, (byte)(255f * Mathf.Clamp01(alpha)));
    }
}
