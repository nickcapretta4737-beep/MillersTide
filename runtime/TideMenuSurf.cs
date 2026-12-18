using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide;

// All lengths are in the menu camera's reference frustum. With the eye 1.632
// units above the water, the far edge projects to .636 of the image height.
internal sealed class TideMenuSurf : IDisposable
{
    private const float Eye = 1.632f, Far = 12f, Aspect = 16f / 9f;
    private const float Moon = 0.491f, Tau = 2f * Mathf.PI;
    private const float WaveNumber = 3.55f, Speed = 1.93f, Oblique = 0.16f;
    private const int Columns = 217, Rows = 85, Breakers = 8, Sparks = 624;
    private readonly Surface water, foam, glints;
    private readonly Texture2D froth, sparkle;
    private readonly Point[] samples = new Point[Columns * Rows];
    private readonly Point[] reflections = new Point[Sparks];
    private readonly float[] rays = new float[Columns], shoreline = new float[Columns];
    private readonly byte[] channel = new byte[256];
    private float lastFrame = -1f;

    internal TideMenuSurf(Transform parent, int layer)
    {
        try
        {
            var shader = Shader.Find("Sprites/Default");
            if (!shader || !shader.isSupported) throw new InvalidOperationException("Menu surf shader unavailable.");
            bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            for (int i = 0; i < channel.Length; ++i)
                channel[i] = linear ? (byte)Mathf.RoundToInt(Mathf.GammaToLinearSpace(i / 255f) * 255f) : (byte)i;

            froth = MakeTexture(false);
            sparkle = MakeTexture(true);
            water = new Surface(parent, layer, shader, Texture2D.whiteTexture, "Lunar swells", 2980, Columns, Rows, 1);
            foam = new Surface(parent, layer, shader, froth, "Shore break", 2981, Columns, 5, Breakers + 1);
            glints = new Surface(parent, layer, shader, sparkle, "Moon glitter", 2982, 2, 2, Sparks);
            for (int col = 0; col < Columns; ++col)
            {
                // Concentrate vertices in the normal 16:9 view and keep the wings for ultrawide.
                float p = 2f * col / (Columns - 1) - 1f;
                float u = 0.5f + p * (0.63f + 0.47f * p * p);
                rays[col] = (u - 0.5f) * Aspect;
                float shore = shoreline[col] = Shore(u);
                for (int row = 0; row < Rows; ++row)
                {
                    float v = row / (Rows - 1f);
                    float z = Mathf.Lerp(Far, shore, v * (1.5f - 0.5f * v));
                    samples[row * Columns + col] = new Point(rays[col], z, shore);
                }
            }
            var random = new System.Random(7813);
            for (int i = 0; i < Sparks; ++i)
            {
                float offset = (float)random.NextDouble() * 2f - 1f;
                float u = Moon + 0.14f * offset * Mathf.Abs(offset);
                float shore = Shore(u);
                float t = (float)random.NextDouble();
                float z = i % 4 == 0 ? Mathf.Lerp(3.5f, shore, t) : Mathf.Lerp(shore, Far, t * t);
                reflections[i] = new Point((u - 0.5f) * Aspect, z, shore);
            }
            Tick(0f);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static float Shore(float u)
    {
        u = Mathf.Clamp01(u);
        return Eye / (0.422f - 0.24f * u + 0.09f * u * u);
    }

    // Store the spatial phase of three crossing wave trains. The hot loop rotates
    // these by their temporal phases without per-vertex trig or mesh allocations.
    private static Vector2 Phase(float a) => new(Mathf.Sin(a), Mathf.Cos(a));
    private readonly struct Point
    {
        internal readonly float X, Z, Fade, Runup, ShoreDepth, Hx, Hz;
        internal readonly Vector2 A, B, C;
        internal Point(float ray, float z, float shore)
        {
            float x = ray * z;
            X = x;
            Z = z;
            ShoreDepth = z - shore;
            Fade = Mathf.Clamp01((Far - z) * 0.86f);
            Runup = Mathf.Clamp01(1f - ShoreDepth * 1.65f);
            A = Phase(WaveNumber * (z - Oblique * x));
            B = Phase(8.73f * z + 1.43f * x);
            C = Phase(18.79f * z - 5.17f * x);
            // Slope of the half vector between the moon and the viewing direction.
            float inv = 1f / Mathf.Sqrt(x * x + Eye * Eye + z * z);
            float hy = 0.251f + Eye * inv;
            Hx = ((Moon - 0.5f) * Aspect * 0.968f - x * inv) / hy;
            Hz = (0.968f - z * inv) / hy;
        }
    }

    private Vector2 a, b, c;

    private Vector3 Sample(in Point point, out float crest, out float light, out float face)
    {
        float sin = point.A.x * a.y + point.A.y * a.x;
        float cos = point.A.y * a.y - point.A.x * a.x;
        float ripple = point.B.x * b.y + point.B.y * b.x;
        float cross = point.C.x * c.y + point.C.y * c.x;
        float r = point.B.y * b.y - point.B.x * b.x;
        float s = point.C.y * c.y - point.C.x * c.x;
        float wash = point.Runup * point.Runup;
        float strength = point.Fade * (1f - 0.92f * wash);
        float height = (0.054f * sin + 0.012f * ripple + 0.005f * cross) * strength;
        float drift = 0.047f * cos * strength - wash * (0.105f * sin + 0.025f * ripple);
        // Surface gradients including the compression of the crest orbit.
        float slope = 0.192f * cos / (1f - 0.167f * sin);
        float dx = -Oblique * slope + 0.0172f * r - 0.0259f * s;
        float dz = slope + 0.105f * r + 0.094f * s;
        face = Mathf.Clamp01(0.44f + 1.55f * dz);
        crest = Mathf.Clamp01(4.3f * sin - 3.4f + 0.21f * ripple + 0.17f * cross);
        float hx = point.Hx + dx * strength, hz = point.Hz + dz * strength;
        light = 1f / (1f + 105f * hx * hx + 100f * hz * hz);
        return new Vector3(point.X - drift * Oblique, height - Eye, point.Z + drift);
    }

    internal void Tick(float elapsedSeconds)
    {
        if (elapsedSeconds >= lastFrame && elapsedSeconds - lastFrame < 1f / 40f) return;
        lastFrame = elapsedSeconds;
        a = Phase(elapsedSeconds * Speed);
        b = Phase(elapsedSeconds * 3.12f);
        c = Phase(elapsedSeconds * 4.62f);
        for (int i = 0; i < samples.Length; ++i)
        {
            ref readonly Point point = ref samples[i];
            water.Vertices[i] = Sample(point, out float crest, out float light, out float face);
            float silver = light * (0.37f + 0.63f * light);
            float edge = crest * (0.27f + face * 0.58f);
            float alpha = point.Fade * (0.46f + silver * 0.35f) * (1f - 0.67f * point.Runup);
            water.Colors[i] = Tint(5 + 24 * face + 58 * edge + 220 * silver,
                15 + 43 * face + 81 * edge + 211 * silver, 29 + 56 * face + 101 * edge + 204 * silver, alpha);
        }
        water.Upload();
        DrawBreakers(elapsedSeconds);
        DrawReflections(elapsedSeconds);
    }

    private void DrawBreakers(float time)
    {
        // Follow the moving phase maxima, rolling the lip forward while the
        // broken foam trails behind. The last ribbon runs up the wet sand.
        float cycle = Mathf.Repeat(time * Speed, Tau);
        for (int col = 0; col < Columns; ++col)
        {
            float ray = rays[col], shore = shoreline[col];
            float range = (1f - Oblique * ray) * WaveNumber;
            float shorePhase = range * shore + cycle;
            float run = Mathf.Sin(shorePhase);
            for (int strip = 0; strip <= Breakers; ++strip)
            {
                bool swash = strip == Breakers;
                float z = swash ? shore : ((strip + 2.25f) * Tau - cycle) / range;
                float x = z * ray;
                float turbulence = 0.46f + 0.29f * Mathf.Sin(4.38f * x + 1.16f * time)
                    + 0.17f * Mathf.Sin(11.63f * x - 2.41f * time) + 0.11f * Mathf.Cos(23.3f * x + time);
                float strength = swash ? (0.38f + 0.18f * run) * (0.68f + turbulence)
                    : Mathf.Clamp01((z - shore) * 3.5f) * Mathf.Clamp01((Far - z) / 3f)
                        * Mathf.Clamp01(1.65f * turbulence - 0.51f);
                float width = (swash ? 0.11f : 0.19f) * (0.52f + turbulence);
                float edge = swash ? -0.105f * run + 0.026f * Mathf.Sin(x * 11f + time * 3f) : -0.024f;
                float source = Mathf.Clamp(z, shore, Far);
                var point = new Point(ray, source, shore);
                float level = Sample(point, out _, out _, out _).y;
                for (int row = 0; row < 5; ++row)
                {
                    int i = (strip * 5 + row) * Columns + col;
                    float d = row switch { 0 => 1f, 1 => 0.33f, 2 => 0f, 3 => -0.13f, _ => -0.22f };
                    float h = row switch { 0 => -0.012f, 1 => 0f, 2 => 0.014f, 3 => 0.009f, _ => -0.016f };
                    float opacity = row switch { 1 => 0.35f, 2 => 0.93f, 3 => 0.58f, _ => 0f };
                    float depth = Mathf.Clamp(source + edge + d * width, 3.5f, Far);
                    foam.Vertices[i] = new Vector3(depth * ray, level + h * (swash ? 0.32f : turbulence), depth);
                    foam.Uv[i] = new Vector2(x * 0.9f + z * 0.21f, 0.16f * row + time * 0.12f);
                    foam.Colors[i] = Tint(177 + 41 * turbulence, 205 + 30 * turbulence, 254, strength * opacity);
                }
            }
        }
        foam.Upload(updateUv: true);
    }

    private void DrawReflections(float time)
    {
        for (int n = 0; n < Sparks; ++n)
        {
            ref readonly Point point = ref reflections[n];
            Vector3 center = Sample(point, out _, out float light, out _);
            bool beach = point.ShoreDepth < 0f;
            if (beach)
            {
                // The beach is stationary. A draining film catches intermittent highlights.
                center = new Vector3(point.X, -Eye + 0.09f * point.ShoreDepth, point.Z);
                light = 0.49f / (1f + 235f * point.Hx * point.Hx);
            }
            float pulse = 0.5f + 0.5f * Mathf.Sin(n * 13.74f + time * (2.45f + n % 11 * 0.43f));
            float intensity = Mathf.Clamp01(2.85f * light * (0.24f + 0.76f * pulse * pulse) - 0.09f) * point.Fade;
            float length = point.Z * (0.0017f + 0.00046f * (n % 13)) * (0.64f + 0.7f * pulse);
            float depth = 0.00175f * point.Z * point.Z / Eye;
            var tint = Tint(225 + 28 * pulse, 237 + 18 * pulse, 255, intensity);
            for (int corner = 0; corner < 4; ++corner)
            {
                int i = 4 * n + corner;
                float x = (corner & 1) == 0 ? -length : length;
                float z = (corner & 2) == 0 ? depth : -depth;
                glints.Vertices[i] = new Vector3(center.x + x, center.y + x * 0.024f,
                    Mathf.Clamp(center.z + z, 3.5f, Far));
                glints.Colors[i] = tint;
            }
        }
        glints.Upload();
    }

    private Color32 Tint(float r, float g, float b, float alpha) => new(
        channel[Math.Min(255, (int)r)], channel[Math.Min(255, (int)g)], channel[Math.Min(255, (int)b)],
        (byte)(Mathf.Clamp01(alpha) * 255f));

    private static Texture2D MakeTexture(bool star)
    {
        int size = star ? 32 : 128;
        var pixels = new Color32[size * size];
        for (int i = 0; i < pixels.Length; ++i)
        {
            float u = (i % size + 0.5f) / size, v = (i / size + 0.5f) / size;
            float x = u * 2f - 1f, y = v * 2f - 1f;
            float a = star ? Mathf.Max(0f, 1f - x * x - y * y)
                : Mathf.Clamp01(2.9f * Mathf.PerlinNoise(33f * u, 17f * v)
                    + 1.45f * Mathf.PerlinNoise(9f * u, 5f * v) - 1.54f);
            pixels[i] = new Color32(255, 255, 255, (byte)(255f * a * a));
        }
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            name = star ? "Silver reflection" : "Breaking foam", hideFlags = HideFlags.HideAndDontSave,
            wrapMode = star ? TextureWrapMode.Clamp : TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear
        };
        texture.SetPixels32(pixels);
        texture.Apply(true, true);
        return texture;
    }

    private sealed class Surface : IDisposable
    {
        internal readonly Vector3[] Vertices;
        internal readonly Vector2[] Uv;
        internal readonly Color32[] Colors;
        private readonly GameObject root;
        private readonly Mesh mesh;
        private readonly Material material;

        internal Surface(Transform parent, int layer, Shader shader, Texture texture, string name, int queue,
            int width, int height, int count)
        {
            int length = width * height * count;
            Vertices = new Vector3[length];
            Colors = new Color32[length];
            Uv = new Vector2[length];
            var indices = new int[(width - 1) * (height - 1) * count * 6];
            int k = 0;
            for (int i = 0; i < length; ++i)
            {
                int x = i % width, y = i / width % height;
                Uv[i] = new Vector2(x, y);
                if (x == width - 1 || y == height - 1) continue;
                indices[k++] = i;
                indices[k++] = i + 1;
                indices[k++] = i + width;
                indices[k++] = i + width;
                indices[k++] = i + 1;
                indices[k++] = i + width + 1;
            }
            try
            {
                mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
                mesh.MarkDynamic();
                mesh.vertices = Vertices;
                mesh.uv = Uv;
                mesh.triangles = indices;
                mesh.bounds = new Bounds(new Vector3(0, -Eye, 7.75f), new Vector3(48f, 1f, 9f));
                material = new Material(shader) { name = name, mainTexture = texture, renderQueue = queue,
                    hideFlags = HideFlags.HideAndDontSave };
                root = new GameObject(name) { layer = layer, hideFlags = HideFlags.HideAndDontSave };
                root.transform.SetParent(parent, false);
                root.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = root.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal void Upload(bool updateUv = false)
        {
            mesh.SetVertices(Vertices, 0, Vertices.Length, MeshUpdateFlags.DontRecalculateBounds);
            mesh.SetColors(Colors, 0, Colors.Length, MeshUpdateFlags.DontRecalculateBounds);
            if (updateUv) mesh.SetUVs(0, Uv);
        }

        public void Dispose()
        {
            Object.Destroy(root);
            Object.Destroy(mesh);
            Object.Destroy(material);
        }
    }

    public void Dispose()
    {
        water?.Dispose();
        foam?.Dispose();
        glints?.Dispose();
        Object.Destroy(froth);
        Object.Destroy(sparkle);
    }
}
