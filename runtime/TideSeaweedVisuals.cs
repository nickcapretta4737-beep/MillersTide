using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide;

// The harvest check uses the site's surface point. The fronds are purely visual.
internal sealed class TideSeaweedVisuals : IDisposable
{
    private readonly Dictionary<int, GameObject> clumps = new();
    private readonly Canopy[] shapes = new Canopy[4];
    private Material material;
    private Texture2D skin;
    private bool unavailable;

    internal void Show(int id, Vector3 surface, float seconds)
    {
        if (unavailable || Application.isBatchMode) return;
        try
        {
            if (!material) CreateMaterial();
            int variant = id & 3;
            var shape = shapes[variant] ??= new Canopy(variant);
            if (!clumps.TryGetValue(id, out GameObject root) || !root)
            {
                root = new GameObject("Miller's Tide seaweed") { hideFlags = HideFlags.HideAndDontSave };
                clumps[id] = root;
                root.AddComponent<MeshFilter>().sharedMesh = shape.Mesh;
                var renderer = root.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.allowOcclusionWhenDynamic = false;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                root.transform.rotation = Quaternion.Euler(0f, id * 137.508f, 0f);
            }
            Camera camera = CameraController.CurrentCamera;
            int layer = camera && (camera.cullingMask & 1) == 0 ? (int)Layers.Terrain : 0;
            if (root.layer != layer) root.layer = layer;
            shape.Sway(seconds);
            root.transform.position = surface;
            if (!root.activeSelf) root.SetActive(true);
        }
        catch (Exception error)
        {
            unavailable = true;
            Dispose();
            Debug.LogWarning($"Miller's Tide could not draw seaweed. {error}");
        }
    }

    internal void Hide(int id)
    {
        if (clumps.TryGetValue(id, out GameObject root) && root && root.activeSelf)
            root.SetActive(false);
    }

    private void CreateMaterial()
    {
        // Opaque blades write depth ahead of the transparent sea. The part above
        // water catches the sun while the submerged portion takes the ocean tint.
        Shader shader = Shader.Find("Standard");
        if (!shader || !shader.isSupported) shader = Shader.Find("Legacy Shaders/Diffuse");
        if (!shader || !shader.isSupported) shader = Shader.Find("Unlit/Texture");
        if (!shader || !shader.isSupported) throw new InvalidOperationException("No seaweed shader available.");

        const int band = 64, height = 128;
        var bases = new Color32[] { new(12, 65, 49, 255), new(65, 90, 25, 255), new(12, 73, 65, 255), new(116, 65, 15, 255) };
        var tips = new Color32[] { new(116, 180, 66, 255), new(196, 186, 64, 255), new(46, 157, 108, 255), new(249, 179, 46, 255) };
        int width = band * bases.Length;
        var pixels = new Color32[width * height];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int stripe = x / band;
            float u = Mathf.Abs(2f * ((x % band + 0.5f) / band) - 1f);
            float v = (y + 0.5f) / height;
            Color leaf = Color.Lerp(bases[stripe], tips[stripe], v);
            if (stripe != 3)
            {
                float rib = 1f - Mathf.SmoothStep(0f, 1f, u * 11f);
                float vein = Mathf.Sin(85f * v - 8f * u + Mathf.Sin(v * 14f));
                leaf *= 0.91f + 0.08f * vein + 0.13f * u;
                leaf += new Color(0.24f, 0.18f, 0.02f) * rib;
            }
            leaf.a = 1f;
            pixels[y * width + x] = leaf;
        }
        skin = new Texture2D(width, height, TextureFormat.RGBA32, true)
        {
            name = "Miller's Tide kelp veins", hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear
        };
        skin.SetPixels32(pixels);
        skin.Apply(true, true);
        material = new Material(shader)
        {
            name = "Miller's Tide wet kelp", hideFlags = HideFlags.HideAndDontSave, mainTexture = skin
        };
        if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", 0.4f);
    }

    private sealed class Canopy
    {
        internal readonly Mesh Mesh;
        private readonly List<Vector3> rest = new(2300);
        private readonly List<Vector3> sine = new(2300);
        private readonly List<Vector3> cosine = new(2300);
        private readonly Vector3[] animated;
        private readonly float frequency;
        private int lastFrame = -1;

        internal Canopy(int variant)
        {
            var uv = new List<Vector2>(2300);
            var faces = new List<int>(7200);
            var random = new System.Random(6581 + variant);
            frequency = 1.35f + variant * 0.15f;
            float Range(float lo, float hi) => Mathf.Lerp(lo, hi, (float)random.NextDouble());

            // A low skirt, shorter arched crown and longer submerged blades.
            for (int n = 0; n < 30; n++)
            {
                bool hanging = n >= 18, crown = n >= 11 && !hanging;
                float angle = n * 2.39996f + Range(-0.16f, 0.16f);
                var outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                var side = new Vector3(-outward.z, 0f, outward.x);
                float length = hanging ? Range(0.69f, 1.34f) : crown ? Range(0.28f, 0.52f) : Range(0.58f, 0.84f);
                float lift = crown ? Range(0.21f, 0.285f) : Range(0.10f, 0.18f);
                float breadth = Range(0.048f, 0.092f);
                float phase = Range(0f, 2f * Mathf.PI);
                float twist = Range(-1.7f, 1.7f);
                int stripe = hanging ? 2 : crown ? 1 : 0;
                int start = rest.Count;
                const int steps = 9;
                for (int row = 0; row <= steps; row++)
                {
                    float t = row / (float)steps;
                    float curl = phase + 7.2f * t;
                    float arc = Mathf.Sin(t * Mathf.PI);
                    Vector3 center = outward * (0.026f + (hanging ? 0.40f : length) * t) +
                        side * (0.09f * t * Mathf.Sin(curl)) + Vector3.up * (hanging
                            ? -length * t : lift * arc + (crown ? 0.033f : -0.055f) * t);
                    Vector3 tangent = hanging ? -Vector3.up : outward;
                    float roll = twist * t + 0.46f * Mathf.Sin(curl);
                    Vector3 wide = side * Mathf.Cos(roll) + Vector3.Cross(side, tangent) * Mathf.Sin(roll);
                    Vector3 rib = Vector3.Cross(wide, tangent);
                    float width = breadth * (0.08f + arc * (1.07f - 0.12f * Mathf.Sin(curl * 2.5f)));
                    // Store bend weights in the resting mesh. Tips lag behind the
                    // float mat and move farther, especially below the surface.
                    float lag = phase * 0.4f - 2.8f * t;
                    Vector3 a = hanging ? Vector3.right * (0.16f * t * t) : Vector3.up * (0.042f * t);
                    Vector3 b = side * ((hanging ? 0.080f : 0.034f) * t);
                    Vector3 sin = a * Mathf.Cos(lag) - b * Mathf.Sin(lag);
                    Vector3 cos = a * Mathf.Sin(lag) + b * Mathf.Cos(lag);

                    // Separate back faces keep the lighting correct when seen by a diver.
                    for (int face = 0; face < 2; face++)
                    {
                        int v = rest.Count;
                        for (int edge = -1; edge <= 1; edge++)
                        {
                            Vector3 offset = edge == 0 ? rib * 0.22f : wide * edge;
                            Add(center + offset * width, sin, cos);
                            uv.Add(new Vector2((stripe + 0.5f + edge * 0.44f) * 0.25f, t));
                        }
                        if (row == 0) continue;
                        for (int col = 0; col < 2; col++)
                        {
                            int left = v + col - 6;
                            int right = left + 1;
                            if (face == 1) (left, right) = (right, left);
                            Quad(faces, left, right, right + 6, left + 6);
                        }
                    }
                }
                if (n < 11 && n % 2 == 0)
                {
                    int mid = start + 4 * 6 + 1;
                    FloatPod(rest[mid] + Vector3.up * 0.021f, sine[mid], cosine[mid], uv, faces);
                }
            }
            animated = rest.ToArray();
            Mesh = new Mesh { name = "Miller's Tide kelp canopy", hideFlags = HideFlags.HideAndDontSave };
            Mesh.MarkDynamic();
            Mesh.SetVertices(rest);
            Mesh.SetUVs(0, uv);
            Mesh.SetTriangles(faces, 0);
            Mesh.RecalculateNormals();
            Mesh.bounds = new Bounds(new Vector3(0f, -0.46f, 0f), new Vector3(2.1f, 2.0f, 2.1f));
        }

        private void FloatPod(Vector3 center, Vector3 sin, Vector3 cos, List<Vector2> uv, List<int> faces)
        {
            const int sides = 7;
            for (int ring = 0; ring <= 5; ring++)
            {
                float lat = (ring / 5f - 0.5f) * Mathf.PI;
                float r = 0.033f * Mathf.Cos(lat);
                int row = rest.Count;
                for (int i = 0; i < sides; i++)
                {
                    float a = 2f * Mathf.PI * i / sides;
                    Add(center + new Vector3(r * Mathf.Cos(a), 0.046f * Mathf.Sin(lat), r * Mathf.Sin(a)), sin, cos);
                    uv.Add(new Vector2(0.875f, ring / 5f));
                    if (ring == 0) continue;
                    int v = row + i, w = row + (i + 1) % sides;
                    Quad(faces, v - sides, v, w, w - sides);
                }
            }
        }

        private void Add(Vector3 point, Vector3 sin, Vector3 cos)
        {
            rest.Add(point);
            sine.Add(sin);
            cosine.Add(cos);
        }

        private static void Quad(List<int> faces, int a, int b, int c, int d)
        {
            faces.Add(a); faces.Add(b); faces.Add(c);
            faces.Add(a); faces.Add(c); faces.Add(d);
        }

        internal void Sway(float seconds)
        {
            // Animate each of the four shared shapes at most once per frame.
            if (lastFrame == Time.frameCount) return;
            lastFrame = Time.frameCount;
            float s = Mathf.Sin(seconds * frequency), c = Mathf.Cos(seconds * frequency);
            for (int i = 0; i < animated.Length; i++)
                animated[i] = rest[i] + sine[i] * s + cosine[i] * c;
            Mesh.SetVertices(animated, 0, animated.Length, MeshUpdateFlags.DontRecalculateBounds);
        }
    }

    public void Dispose()
    {
        foreach (var root in clumps.Values)
            if (root) Object.Destroy(root);
        clumps.Clear();
        for (int i = 0; i < shapes.Length; i++)
        {
            if (shapes[i]?.Mesh) Object.Destroy(shapes[i].Mesh);
            shapes[i] = null;
        }
        if (material) Object.Destroy(material);
        if (skin) Object.Destroy(skin);
        material = null;
        skin = null;
    }
}
