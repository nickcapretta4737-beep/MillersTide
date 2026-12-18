using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide;

// Build one world-anchored discharge per strike. Only its vertex colours need
// updating while the leading edge and return strokes travel along the channels.
internal sealed class TideGaleLightning : IDisposable
{
    internal const float Duration = 2.6f;
    private const int Span = 128;
    private const int Forks = 8;
    private const int Branch = 32;
    private const int Twig = 8;
    private const int Glows = 8;
    private const int Points = Span + 1 + Forks * (Branch + Twig + 2);
    private const int GlowVertices = Glows * 4;
    private readonly Vector3[] path = new Vector3[Points];
    private readonly float[] starts = new float[Points];
    private readonly float[] energy = new float[Points];
    private readonly Vector3[] vertices = new Vector3[GlowVertices + Points * 2];
    private readonly Color32[] colors = new Color32[GlowVertices + Points * 2];
    private readonly Texture2D atlas;
    private readonly Material material;
    private readonly Mesh mesh;
    private int lastSeed;
    private Vector3 anchor;
    private bool built;

    internal TideGaleLightning()
    {
        Shader shader = Shader.Find("Sprites/Default");
        if (!shader || !shader.isSupported)
            throw new InvalidOperationException("Missing sprite shader for gale lightning.");
        try
        {
            atlas = CreateAtlas();
            material = new Material(shader)
            {
                name = "Miller's Tide sheet lightning", hideFlags = HideFlags.HideAndDontSave,
                mainTexture = atlas, renderQueue = (int)RenderQueue.Transparent - 14
            };
            mesh = new Mesh { name = "Miller's Tide cloud discharge", hideFlags = HideFlags.HideAndDontSave };
            mesh.MarkDynamic();
            CreateTopology();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void Show(Camera camera, int layer, Vector3 origin, int seed, float age, bool electrical = false)
    {
        if (!camera || camera.orthographic || layer < 0 || !(age >= 0f && age < Duration))
        {
            Hide();
            return;
        }
        if (!built || lastSeed != seed || anchor != origin)
        {
            Vector3 ray = origin - camera.transform.position;
            if (!(ray.sqrMagnitude > 1f)) return;
            Build(ray, seed);
            mesh.vertices = vertices;
            mesh.RecalculateBounds();
            lastSeed = seed;
            anchor = origin;
            built = true;
        }
        Illuminate(age, seed, electrical);
        mesh.SetColors(colors, 0, colors.Length, MeshUpdateFlags.DontRecalculateBounds);
        // Draw only in the local world camera. Opaque roofs, terrain and walls
        // still occlude the channels and their halos through the depth buffer.
        Graphics.DrawMesh(mesh, Matrix4x4.Translate(anchor), material, layer, camera, 0, null,
            ShadowCastingMode.Off, receiveShadows: false, probeAnchor: null, lightProbeUsage: LightProbeUsage.Off);
    }

    internal void Hide() => built = false;

    private static float Crossing(int seed) => 0.97f + ((uint)seed & 255) * (0.37f / 255f);
    private static float Echo(int seed) => 1.78f + (((uint)seed >> 8) & 255) * (0.26f / 255f);

    internal static float EvaluateSkyFlash(float age, int seed)
    {
        if (!(age >= 0f && age < Duration)) return 0f;
        float crossing = Crossing(seed);
        return Mathf.Clamp01(0.34f * Pulse(age, 0.22f) + 0.54f * Pulse(age - 0.45f * crossing, 0.33f)
            + 0.94f * Pulse(age - crossing, 0.39f) + 0.68f * Pulse(age - Echo(seed), 0.35f)) * Fade(age);
    }

    private static float Fade(float age) =>
        1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(2.24f, Duration, age));

    private static float Pulse(float elapsed, float width)
    {
        if (elapsed < 0f) return 0f;
        float x = Mathf.Max(0f, elapsed - 0.045f) / width;
        return 1f / (1f + x * x);
    }

    private void Illuminate(float age, int seed, bool electrical)
    {
        float crossing = Crossing(seed);
        float echo = Echo(seed);
        float opacity = Fade(age);
        for (int i = 0; i < Points; i++)
        {
            float t = starts[i];
            float forward = Pulse(age - t * crossing, 0.32f);
            // Current flows back along the same path, then a shorter second
            // leader re-energizes the trunk and the inner ends of the forks.
            float back = Pulse(age - crossing - (1f - t) * 0.24f, 0.18f);
            float second = Pulse(age - echo - t * 0.21f, 0.22f);
            float brightness = Mathf.Clamp01(forward + back + second * (i <= Span ? 0.93f : 0.56f));
            int v = GlowVertices + i * 2;
            byte alpha = (byte)(255f * brightness * opacity * energy[i]);
            // The superstorm's white trunk feeds cyan branches in violet haze.
            colors[v] = colors[v + 1] = electrical && i > Span
                ? new Color32(136, 248, 255, alpha) : new Color32(255, 255, 255, alpha);
        }
        for (int i = 0; i < Glows; i++)
        {
            int v = 4 * i;
            byte flash = colors[GlowVertices + GlowPoint(i) * 2].a;
            var tint = electrical ? new Color32(183, 137, 255, (byte)(flash * 0.84f)) :
                new Color32(168, 195, 255, (byte)(flash * 0.54f));
            colors[v] = colors[v + 1] = colors[v + 2] = colors[v + 3] = tint;
        }
    }

    private static int GlowPoint(int index) => (2 * index + 1) * Span / (2 * Glows);

    private void Build(Vector3 ray, int seed)
    {
        var random = new System.Random(seed);
        float distance = ray.magnitude;
        Vector3 right = Vector3.Cross(Vector3.up, ray).normalized;
        if (right.sqrMagnitude < 0.1f) right = Vector3.right;
        if (random.Next(2) == 0) right = -right;
        Vector3 across = right * distance;
        Vector3 up = Vector3.up * distance;
        Vector3 depth = Vector3.Cross(right, Vector3.up) * distance;
        float lowerLimit = -Mathf.Min(0.23f * distance, Mathf.Max(0f, ray.y * 0.6f));

        Vector3 start = -across * Range(0.87f, 1.10f) + up * Range(-0.10f, 0.12f);
        Vector3 end = across * Range(0.86f, 1.11f) + up * Range(-0.08f, 0.10f);
        Channel(0, Span, start, end, 0f, 1f, 0.134f, 0.009f, 1f);
        for (int f = 0; f < Forks; f++)
        {
            int join = 8 + f * 14 + random.Next(0, 10);
            int first = Span + 1 + f * (Branch + Twig + 2);
            float side = ((seed + f) & 1) == 0 ? 1f : -1f;
            Vector3 tip = path[join] + across * Range(0.12f, 0.39f) + up * (side * Range(0.09f, 0.25f))
                + depth * Range(-0.16f, 0.19f);
            Channel(first, Branch, path[join], tip, starts[join], Range(0.08f, 0.17f), 0.06f, 0.0056f, 0.88f);
            int split = first + random.Next(8, 22);
            Vector3 twig = path[split] + across * Range(-0.09f, 0.14f) + up * (side * Range(0.03f, 0.12f));
            Channel(first + Branch + 1, Twig, path[split], twig, starts[split], 0.065f, 0.028f, 0.0031f, 0.7f);
        }
        for (int i = 0; i < Glows; i++)
        {
            Vector3 center = path[GlowPoint(i)];
            Vector3 dx = across * Range(0.21f, 0.37f);
            Vector3 dy = Vector3.up * Mathf.Min(distance * Range(0.12f, 0.21f), 0.92f * (ray.y + center.y));
            int v = 4 * i;
            vertices[v] = center - dx - dy;
            vertices[v + 1] = center - dx + dy;
            vertices[v + 2] = center + dx - dy;
            vertices[v + 3] = center + dx + dy;
        }

        float Range(float a, float b) => a + (b - a) * (float)random.NextDouble();

        void Channel(int first, int length, Vector3 from, Vector3 to, float onset, float travel, float jitter,
            float width, float strength)
        {
            path[first] = from;
            to.y = Mathf.Max(to.y, lowerLimit);
            path[first + length] = to;
            starts[first] = onset;
            starts[first + length] = Mathf.Min(1f, onset + travel);
            // Midpoint subdivision gives irregular bends on several scales.
            // Inherit the arrival time at the joint so no fork sparks in isolation.
            for (int step = length; step > 1; step /= 2)
            {
                for (int i = first; i < first + length; i += step)
                {
                    int mid = i + step / 2;
                    Vector3 point = (path[i] + path[i + step]) * 0.5f +
                        (up * Range(-1f, 1f) + across * Range(-0.62f, 0.62f) + depth * Range(-1f, 1f)) * jitter;
                    point.y = Mathf.Max(point.y, lowerLimit);
                    path[mid] = point;
                    starts[mid] = Mathf.Lerp(starts[i], starts[i + step], Range(0.36f, 0.64f));
                }
                jitter *= 0.57f;
            }
            for (int i = first; i <= first + length; i++)
            {
                float t = (i - first) / (float)length;
                float taper = first == 0 ? 1f - Mathf.Pow(2f * t - 1f, 4f) * 0.72f : 1f - 0.78f * t;
                Vector3 tangent = path[i == first + length ? i : i + 1] - path[i == first ? i : i - 1];
                Vector3 normal = Vector3.Cross(ray + path[i], tangent).normalized;
                Vector3 offset = normal * (distance * width * taper);
                int v = GlowVertices + i * 2;
                vertices[v] = path[i] - offset;
                vertices[v + 1] = path[i] + offset;
                energy[i] = strength * Range(0.88f, 1f);
            }
        }
    }

    private void CreateTopology()
    {
        var uv = new Vector2[vertices.Length];
        var indices = new int[6 * (Glows + Span + Forks * (Branch + Twig))];
        int index = 0;
        for (int i = 0; i < Glows; i++)
        {
            int v = i * 4;
            uv[v] = new Vector2(0.5f, 0f);
            uv[v + 1] = new Vector2(0.5f, 1f);
            uv[v + 2] = new Vector2(1f, 0f);
            uv[v + 3] = new Vector2(1f, 1f);
            Quad(v);
        }
        Strip(0, Span);
        for (int f = 0; f < Forks; f++)
        {
            int first = Span + 1 + f * (Branch + Twig + 2);
            Strip(first, Branch);
            Strip(first + Branch + 1, Twig);
        }
        mesh.vertices = vertices;
        mesh.uv = uv;
        mesh.triangles = indices;

        void Strip(int first, int length)
        {
            for (int i = first; i <= first + length; i++)
            {
                int v = GlowVertices + 2 * i;
                uv[v] = new Vector2(0.25f, 0f);
                uv[v + 1] = new Vector2(0.25f, 1f);
                if (i < first + length) Quad(v);
            }
        }
        void Quad(int v)
        {
            indices[index++] = v;
            indices[index++] = v + 1;
            indices[index++] = v + 2;
            indices[index++] = v + 2;
            indices[index++] = v + 1;
            indices[index++] = v + 3;
        }
    }

    private static Texture2D CreateAtlas()
    {
        // A cross-section of the filament and a soft cloud halo share one draw.
        const int size = 64;
        var data = new Color32[size * size * 2];
        for (int y = 0; y < size; y++)
        {
            float dy = 2f * y / (size - 1f) - 1f;
            float core = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(0.085f, 0.24f, Mathf.Abs(dy)));
            Color arc = Color.Lerp(new Color(0.36f, 0.53f, 1f), Color.white, core);
            arc.a = Mathf.Max(core, 0.65f * Mathf.Pow(1f - Mathf.Abs(dy), 2f));
            for (int x = 0; x < size; x++)
            {
                float dx = 2f * x / (size - 1f) - 1f;
                int pixel = y * size * 2 + x;
                data[pixel] = x == size - 1 ? default : (Color32)arc;
                float halo = Mathf.Clamp01(1f - dx * dx - dy * dy);
                data[pixel + size] = new Color32(255, 255, 255, (byte)(255f * halo * halo * halo));
            }
        }
        var texture = new Texture2D(size * 2, size, TextureFormat.RGBA32, false)
        {
            name = "Gale lightning channel and halo", hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
        };
        texture.SetPixels32(data);
        texture.Apply(false, true);
        return texture;
    }

    public void Dispose()
    {
        Object.Destroy(mesh);
        Object.Destroy(material);
        Object.Destroy(atlas);
    }
}
