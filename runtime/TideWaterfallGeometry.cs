using System;
using UnityEngine;
using static MillersTide.TideWaterfallAtlas;

namespace MillersTide;

internal sealed class TideWaterfallGeometry
{
    internal const int MaxFalls = 16;
    private const int MaxRows = 25, MaxColumns = 11, MaxSprites = 68;
    private const int Surface = MaxRows * MaxColumns * 2;
    internal readonly Vector3[] Points = new Vector3[MaxFalls * (Surface + MaxSprites * 4)];
    internal readonly Vector2[] UV = new Vector2[MaxFalls * (Surface + MaxSprites * 4)];
    internal readonly Color32[] Colors = new Color32[MaxFalls * (Surface + MaxSprites * 4)];
    internal readonly int[] Indices = new int[MaxFalls * (Surface + MaxSprites) * 6];
    internal int Vertices { get; private set; }
    internal int Triangles { get; private set; }
    private readonly (int Layout, int TriangleEnd)[] topology = new (int, int)[MaxFalls];
    private int previousCount;
    private bool rebuildIndices;
    internal bool IndicesChanged => rebuildIndices || falls != previousCount;
    private Vector3 right, up;
    private float clock, light, gravity;
    private int falls;

    internal static bool Valid(in TideSpillStream s) =>
        s.Distance > .025f && s.Distance < 1024f && s.Width > .01f && s.Width <= 8f &&
        s.Depth > 0f && s.Depth <= 8f && s.Reach >= 0f && s.Reach < 128f &&
        s.Strength > 0f && s.Strength <= 1f && Mathf.Abs(s.Lip.x) < 1e6f &&
        Mathf.Abs(s.Lip.y) < 1e6f && Mathf.Abs(s.Lip.z) < 1e6f &&
        s.Direction.y == 0f && (s.Direction.sqrMagnitude == 0f || Mathf.Abs(s.Direction.sqrMagnitude - 1f) < .001f);

    internal void Begin(float time, Vector3 cameraRight, Vector3 cameraUp, float daylight, float acceleration)
    {
        clock = time;
        light = .46f + .54f * daylight;
        gravity = acceleration;
        right = cameraRight;
        up = cameraUp;
        previousCount = falls;
        rebuildIndices = false;
        Vertices = Triangles = falls = 0;
    }

    internal void Add(in TideSpillStream s, float distance)
    {
        if (falls >= MaxFalls || !Valid(s) || distance >= 64f) return;
        bool near = distance < 21f;
        bool vertical = s.Direction.sqrMagnitude < .5f || s.Reach < .01f;
        Vector3 forward = s.Direction.sqrMagnitude < .5f ? Vector3.forward : s.Direction;
        Vector3 side = new(forward.z, 0f, -forward.x);
        float reach = vertical ? 0f : s.Reach;
        float flight = Mathf.Sqrt(2f * s.Distance / gravity);
        float volume = Mathf.Sqrt(s.Strength);
        float fade = Mathf.Clamp01((64f - distance) / 12f);
        float opacity = fade * (.45f + .55f * volume);
        int seed = Mathf.RoundToInt(s.Lip.x * 10f) * 919 ^ Mathf.RoundToInt(s.Lip.z * 10f);
        float phase = 6.28f * Hash(seed, 387);
        // Shared unwrapped V across each cross-section. Interpolating two
        // independent scrolling clocks on the edge triangles causes aliasing.
        // Speed up the flowing sheet and its beads, keeping the landing
        // spray on the original gravity clock to avoid a strobing splash.
        float flowClock = clock * TideFlowTiming.Multiplier;
        float scroll = Mathf.Repeat(phase - flowClock * 1.57f, 1f);
        int rows = near ? Math.Min(MaxRows, 12 + (int)(s.Distance * 2f)) : 9;
        int cols = near ? MaxColumns : 5;
        float depth = Mathf.Min(s.Depth, s.Distance * .85f);
        // Only the number of rows, columns and impact sprites affects
        // connectivity. Once a layout changes every later offset may move.
        int layout = (rows << 2) | (near ? 2 : 0) | (s.Landed ? 1 : 0);
        if (falls >= previousCount || topology[falls].Layout != layout) rebuildIndices = true;
        int first = Vertices;

        // t is flight time, not height. A constant texture scroll therefore
        // accelerates down the fall. A second surface and two edge strips
        // give the sheet physical thickness even when seen edge-on.
        for (int row = 0; row < rows; row++)
        {
            float t = row / (rows - 1f);
            float age = flowClock - flight * t;
            float motion = phase - age * 9f;
            float swell = Mathf.Sin(motion) + .45f * Mathf.Sin(.61f * motion + phase);
            float width = s.Width * (1f - t * (.14f + .072f * swell));
            float drop = s.Distance * t * t;
            float run = reach * t;
            float velocity = Mathf.Sqrt(reach * reach + 4f * s.Distance * drop);
            float thickness = vertical ? Mathf.Max(.22f * width, Mathf.Min(width, depth)) :
                depth * Mathf.Sqrt(reach / velocity);
            float behind = vertical ? thickness : Mathf.Min(run, thickness * 2f * s.Distance * t / velocity);
            float below = vertical ? 0f : Mathf.Min(s.Distance - drop, thickness * reach / velocity);
            float alpha = opacity * (s.Landed ? 1f : Mathf.Clamp01((1f - t) * 5f));
            Vector3 center = s.Lip + forward * run - Vector3.up * drop;
            float amplitude = Mathf.Min(.065f, width * .055f) * (4f * t * (1f - t));
            // Each front/back pair shares a ripple, texture coordinates
            // and lateral position. Keep both rows contiguous for the mesh.
            float scrollY = scroll + flight * t * 1.57f;
            for (int col = 0; col < cols; ++col)
            {
                float u = col / (cols - 1f), across = u * 2f - 1f;
                float ridge = Mathf.Sin(12f * across + motion) * .55f + Mathf.Sin(7f * across - motion * .73f) * .45f;
                float edge = across * across;
                float taper = 1f - edge * edge * .64f * (vertical ? 1f : t);
                float wave = amplitude * ridge;
                float offset = vertical ? .5f * behind * taper : behind * taper;
                float front = vertical ? wave + offset : Mathf.Clamp(wave, -run, reach - run);
                float back = vertical ? wave - offset : Mathf.Clamp(wave, -run + offset, reach - run + offset) - offset;
                Vector3 mid = center + side * (across * width * .5f);
                Vector3 rear = mid + forward * back;
                rear.y -= below * taper;
                float x = .048f + u * .645f + .019f * ridge;
                float y = scrollY + .025f * ridge + across * .047f;
                float shade = .09f * ridge, fadeEdge = 1f - .19f * edge;
                int index = Vertices + col;
                Points[index] = rear;
                UV[index] = new Vector2(x + .018f, y + .045f * swell);
                Colors[index] = Tint(.73f + shade, alpha * .72f * fadeEdge);
                Points[index + cols] = mid + forward * front;
                UV[index + cols] = new Vector2(x, y);
                Colors[index + cols] = Tint(.94f + shade, alpha * fadeEdge);
            }
            Vertices += 2 * cols;
        }

        if (near)
        {
            // Beads shed from the two ragged edges follow the same parabola.
            for (int i = 0; i < 12; ++i)
            {
                float scatter = Hash(seed, i + 5);
                float t = Mathf.Repeat(flowClock / flight + Hash(seed, i + 30), 1f);
                float fan = (.45f + t * (.21f * scatter - .06f)) * (i % 2 == 0 ? 1f : -1f);
                Vector3 center = s.Lip + side * (s.Width * fan) + forward * (reach * t) - Vector3.up * (s.Distance * t * t);
                float radius = (.005f + .014f * scatter) * volume;
                Sprite(center, right * radius, up * (radius * (1f + 2f * t)), 0, opacity * 2.7f * t * (1f - t));
            }
        }
        if (s.Landed)
            Impact(s.Lip + forward * reach - Vector3.up * s.Distance, forward, side, s.Width,
                Mathf.Min(.6f, s.Distance * .45f) * volume, seed, opacity, near);
        if (rebuildIndices)
        {
            BuildIndices(first, rows, cols);
            topology[falls] = (layout, Triangles);
        }
        else Triangles = topology[falls].TriangleEnd;
        falls++;
    }

    private void BuildIndices(int first, int rows, int cols)
    {
        int stride = 2 * cols;
        for (int row = 1; row < rows; row++)
        {
            int start = first + row * stride;
            int previous = start - stride;
            for (int c = 0; c < cols - 1; ++c)
            {
                Quad(previous + c, previous + c + 1, start + c, start + c + 1);
                Quad(previous + c + cols, previous + c + cols + 1, start + c + cols, start + c + cols + 1);
            }
            Quad(previous, previous + cols, start, start + cols);
            Quad(previous + cols - 1, previous + stride - 1, start + cols - 1, start + stride - 1);
        }
        for (int sprite = first + rows * stride; sprite < Vertices; sprite += 4)
            Quad(sprite, sprite + 1, sprite + 2, sprite + 3);
    }

    private void Impact(Vector3 basePoint, Vector3 forward, Vector3 side, float width, float height,
        int seed, float alpha, bool near)
    {
        Vector3 contact = basePoint + Vector3.up * .012f;
        for (int i = 0; i < (near ? 6 : 3); ++i)
        {
            float t = Mathf.Repeat(clock * (.9f + .55f * Hash(seed, i + 98)) + i * .618f, 1f);
            Vector3 corner = contact + side * ((Hash(seed, i + 160) - .5f) * width * .77f);
            float radius = (.12f + .55f * t) * (.48f + height);
            Sprite(corner, side * radius, forward * (radius * .84f), 2, alpha * (1f - t));
            float fan = width / (near ? 6f : 3f);
            Vector3 plume = contact + side * ((i + .5f) * fan - width * .5f);
            Sprite(plume, side * (fan * 1.2f), forward * (.17f + .4f * height), 3, alpha * (.68f + .23f * Mathf.Sin(10f * clock + i)));
            Sprite(plume + Vector3.up * (height * .19f), right * (fan * 1.05f), up * (.048f + height * .51f),
                1, alpha * (.49f + .26f * Mathf.Sin(13f * clock + i * 2.6f)));
        }
        if (!near) return;
        for (int i = 0; i < 36; ++i)
        {
            float strength = Hash(seed, i + 230);
            float rise = height * (.11f + strength * strength * .86f);
            float life = Mathf.Max(.06f, Mathf.Sqrt(8f * rise / gravity));
            float t = Mathf.Repeat(clock / life + Hash(seed, i + 290), 1f);
            float along = (Hash(seed, i + 330) - .5f) * width * (.87f + .48f * t);
            float outwards = (Hash(seed, i + 400) - .24f) * t * (.18f + height);
            float size = .009f + .025f * (1f - strength);
            Vector3 center = contact + side * along + forward * outwards + Vector3.up * (4f * rise * t * (1f - t));
            Sprite(center, right * size, up * (size * (1f + Mathf.Abs(2f * t - 1f))), 0, alpha * 3.7f * t * (1f - t));
        }
    }

    private Color32 Tint(float value, float alpha)
    {
        float level = value * light;
        return new Color32((byte)(230f * level), (byte)(240f * level), (byte)(244f * level), (byte)(255f * alpha));
    }

    private void Sprite(Vector3 center, Vector3 x, Vector3 y, int tile, float alpha)
    {
        float v = .25f * tile;
        var tint = Tint(1f, alpha);
        Vertex(center - x - y, .754f, v + .004f, tint);
        Vertex(center + x - y, .996f, v + .004f, tint);
        Vertex(center - x + y, .754f, v + .246f, tint);
        Vertex(center + x + y, .996f, v + .246f, tint);
    }

    private void Vertex(Vector3 position, float u, float v, Color32 color)
    {
        Points[Vertices] = position;
        UV[Vertices] = new Vector2(u, v);
        Colors[Vertices++] = color;
    }

    private void Quad(int a, int b, int c, int d)
    {
        int offset = Triangles * 3;
        Indices[offset] = a; Indices[offset + 1] = b; Indices[offset + 2] = c;
        Indices[offset + 3] = c; Indices[offset + 4] = b; Indices[offset + 5] = d;
        Triangles += 2;
    }
}
