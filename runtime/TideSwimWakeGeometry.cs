using UnityEngine;
using static MillersTide.TideWaterfallAtlas;

namespace MillersTide;

// One bent strip per impulse. The outer and inner edges ride the actual
// triangles underneath them. Raising the middle makes a crest visible even
// at grazing angles as the first-person camera comes through the waterline.
internal sealed class TideSwimWakeGeometry
{
    internal const int Limit = 48, Resolution = 128;
    private const int Segments = 36, Spray = 28;
    private const int Capacity = Limit * (3 * (Segments + 1) + 4 * Spray);
    internal readonly Vector3[] Points = new Vector3[Capacity];
    internal readonly Vector2[] UV = new Vector2[Capacity];
    internal readonly Color32[] Colors = new Color32[Capacity];
    internal readonly int[] Indices = new int[Limit * (2 * Segments + Spray) * 6];
    internal int Vertices { get; private set; }
    internal int IndexCount { get; private set; }
    private Vector3 eye, right, up;
    private float daylight, gravity;
    private int impulses;

    internal void Begin(Vector3 observer, Vector3 cameraRight, Vector3 cameraUp, float light, float acceleration)
    {
        eye = observer;
        right = cameraRight;
        up = cameraUp;
        daylight = light;
        gravity = acceleration;
        Vertices = IndexCount = impulses = 0;
    }

    internal void Add(TideSwimWakeSurface surface, Vector3 source, Vector3 direction, TideWakeKind kind,
        float strength, float seconds, float life, int seed)
    {
        if (impulses >= Limit || !(life >= 0f && life < 1f && strength > .01f)) return;
        impulses++;
        bool step = kind == TideWakeKind.Step;
        bool trail = step || kind == TideWakeKind.Trail;
        float remaining = 1f - life;
        float radius = (trail ? .21f : .32f) + life * (1.25f - .25f * life) * (.50f + .66f * strength);
        float width = (.07f + .088f * strength) * (1f + .32f * life);
        float opacity = strength * remaining * (1f + .35f * life);
        float phase = Hash(seed, 129);
        float submerged = Mathf.Clamp01((surface.Level - eye.y - .01f) / .05f);
        float inset = .008f - .016f * submerged;
        int segments = (source - eye).sqrMagnitude < 100f ? Segments : Segments / 2;
        int prior = -1;
        for (int i = 0; i <= segments; ++i)
        {
            float u = i / (float)segments;
            float angle = (u + phase) * 6.2831853f;
            Vector3 radial = new(Mathf.Sin(angle), 0f, Mathf.Sin(angle + 1.5707963f));
            float forward = direction.x * radial.x + direction.z * radial.z;
            float flank = 1f - forward * forward;
            float chop = Hash(seed, i % segments);
            float r = radius + .018f * Mathf.Sin(5f * angle + 3f * life) + .021f * chop;
            // A moving swimmer parts the water at the bow. The two side
            // arcs spread apart and outlive the forward arc in the wake.
            if (trail) r += .14f * flank * life + .055f * forward;
            if (step) r += Mathf.Max(0f, forward) * (.07f + .19f * life);
            float alpha = opacity * (trail ? .18f + .82f * flank + Mathf.Max(0f, forward) * .82f * remaining : 1f);
            float crest = (.018f + strength * (trail ? .042f : .14f) * (.44f + .83f * chop)) * remaining * remaining;
            Vector3 p = source + radial * r;
            Vector3 inner = p - radial * width, outer = p + radial * width;
            if (!surface.Sample(inner.x, inner.z, out float innerY) || !surface.Sample(p.x, p.z, out float level) ||
                !surface.Sample(outer.x, outer.z, out float outerY))
            {
                prior = -1;
                continue;
            }
            inner.y = innerY + inset;
            outer.y = outerY + inset;
            p.y = level + inset + crest * (1f - 1.24f * submerged);
            int current = Vertices;
            float s = phase + u * (trail ? 2f : 3f) - .17f * life;
            Color32 color = Tint(alpha);
            Vertex(inner, s, .514f, color);
            Vertex(p, s, .75f, color);
            Vertex(outer, s, .986f, color);
            if (prior >= 0)
            {
                Quad(prior, prior + 1, current, current + 1);
                Quad(prior + 1, prior + 2, current + 1, current + 2);
            }
            prior = current;
        }

        if (seconds > .62f || trail && strength < .49f) return;
        int drops = step ? 8 : trail ? 5 : kind == TideWakeKind.Entry ? 16 : Spray;
        for (int i = 0; i < drops; ++i)
        {
            float age = seconds - .048f * Hash(seed, 37 + i);
            if (age < 0f) continue;
            float launch = Hash(seed, 73 + i);
            float lift = (step ? .14f : trail ? .075f : kind == TideWakeKind.Surface ? .36f : .25f) * strength;
            float speed = Mathf.Sqrt(2f * gravity * lift * (.26f + .74f * launch));
            float rise = .016f + age * (speed - .5f * gravity * age);
            if (rise < 0f) continue;
            float angle = 6.2831853f * (phase + (i + .68f * Hash(seed, i)) / drops);
            Vector3 radial = new(Mathf.Sin(angle), 0f, Mathf.Sin(angle + 1.5707963f));
            // Water kicked out by a boot fans ahead of a moving player.
            // Keep it local to the same footprint as the ripple samples.
            Vector3 p = source + radial * (.29f + age * (.65f + .92f * Hash(seed, 107 + i)))
                + direction * (age * (step ? 2.35f * strength : .52f));
            p.y += rise;
            if (!surface.Sample(p.x, p.z, out float height) || p.y <= height ||
                (p - eye).sqrMagnitude < .04f) continue;
            float size = (.006f + .013f * Hash(seed, i)) * (.5f + .5f * strength);
            Vector3 dx = right * size, dy = up * (size * (1.15f + .58f * Mathf.Abs(speed - gravity * age)));
            Color32 color = Tint(strength * Mathf.Clamp01((p.y - height) / .04f) * remaining);
            int j = Vertices;
            Vertex(p - dx - dy, .25f, .008f, color);
            Vertex(p + dx - dy, .75f, .008f, color);
            Vertex(p - dx + dy, .25f, .492f, color);
            Vertex(p + dx + dy, .75f, .492f, color);
            Quad(j, j + 1, j + 2, j + 3);
        }
    }

    private Color32 Tint(float alpha) => new((byte)(85 + 170 * daylight), (byte)(149 + 106 * daylight),
        (byte)(176 + 79 * daylight), (byte)(255f * Mathf.Clamp01(alpha)));

    private void Vertex(Vector3 p, float u, float v, Color32 color)
    {
        Points[Vertices] = p;
        UV[Vertices] = new Vector2(u, v);
        Colors[Vertices++] = color;
    }

    private void Quad(int a, int b, int c, int d)
    {
        Indices[IndexCount++] = a; Indices[IndexCount++] = b; Indices[IndexCount++] = c;
        Indices[IndexCount++] = c; Indices[IndexCount++] = b; Indices[IndexCount++] = d;
    }

    // An irregular, white-tipped ridge above a darker trough, followed by
    // a thinner echo. The other half of the atlas holds a bead of spray.
    internal static Color32[] CreateAtlas()
    {
        var pixels = new Color32[Resolution * Resolution];
        for (int y = 0; y < Resolution / 2; ++y)
        for (int x = 0; x < Resolution; ++x)
        {
            int index = y * Resolution + x;
            float u = (x + .5f) / Resolution;
            float v = 4f * (y + .5f) / Resolution - 1f;
            float dx = 4f * u - 2f;
            float d = dx * dx + v * v;
            float specular = Mathf.Clamp01(1f - 6f * ((dx + .24f) * (dx + .24f) + (v - .32f) * (v - .32f)));
            float drop = Mathf.Clamp01((.82f - d) * 3f);
            pixels[index] = new Color32((byte)(141 + 114 * specular), (byte)(211 + 44 * specular), 255,
                (byte)(255f * drop * (.55f + .45f * Mathf.Max(specular, d))));

            float noise = Hash(x, y);
            float wave = Mathf.Sin(u * 31.41593f) + .48f * Mathf.Sin(u * 81.68141f);
            float t = v + .054f * wave;
            float lip = Mathf.Clamp01(1f - Mathf.Abs(t) * 4.3f);
            float hollow = Mathf.Clamp01(1f - Mathf.Abs(t + .26f) * 3.6f);
            float echo = Mathf.Clamp01(1f - Mathf.Abs(t + .62f) * 6.8f);
            float bubbles = Mathf.Clamp01((noise + .14f * wave - .57f) * 2.2f) * Mathf.Clamp01(1f - Mathf.Abs(v) * 1.58f);
            float white = Mathf.Clamp01(lip * 1.85f + echo * 1.25f + bubbles);
            float alpha = Mathf.Clamp01(lip + .62f * hollow + .49f * echo + bubbles);
            pixels[index + pixels.Length / 2] = new Color32((byte)(11 + 244 * white), (byte)(75 + 180 * white),
                (byte)(95 + 160 * white), (byte)(255f * alpha));
        }
        return pixels;
    }
}
