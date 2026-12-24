using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide;

// Broken pack ice rides the rendered water. No moving collider can trap a
// diver, impart an impulse to a player or obstruct a boat during withdrawal.
internal sealed class TideWinterIceVisuals : IDisposable
{
    private readonly GameObject[] pieces = new GameObject[TideSeaweedBloom.Count];
    private readonly Mesh[] shapes = new Mesh[5];
    private Texture2D frost;
    private Material material;
    private bool unavailable;

    // A shallow atmosphere cell can be partially occupied by sloping ground.
    // Draw and aim at the top of the soil, keeping the original cell for the debit.
    internal static Vector3 Project(Vector3 raw)
    {
        if (Physics.Raycast(raw + Vector3.up * .9f, Vector3.down, out var hit, .9f,
                1 << (int)Layers.Terrain, QueryTriggerInteraction.Ignore))
            raw.y = hit.point.y;
        return raw;
    }

    internal void Show(int id, Vector3 surface, float time, bool ground = false)
    {
        if (unavailable || Application.isBatchMode) return;
        try
        {
            if (!material) MakeMaterial();
            var root = pieces[id];
            if (!root)
            {
                int variant = id % shapes.Length;
                root = pieces[id] = new GameObject(ground ? "Frozen puddle" : "Miller's Tide sea ice")
                    { hideFlags = HideFlags.HideAndDontSave };
                root.AddComponent<MeshFilter>().sharedMesh = shapes[variant] ??= MakeFloe(variant, ground);
                if (ground) root.transform.localScale = new Vector3(.71f, .11f, .71f);
                var renderer = root.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.allowOcclusionWhenDynamic = false;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }
            Camera camera = CameraController.CurrentCamera;
            int layer = camera && (camera.cullingMask & 1) == 0 ? (int)Layers.Terrain : 0;
            if (root.layer != layer) root.layer = layer;
            if (ground)
                root.transform.SetPositionAndRotation(surface + Vector3.up * .008f, Quaternion.identity);
            else
            {
                float phase = .8f * time + id * 2.39996f;
                root.transform.SetPositionAndRotation(surface,
                    Quaternion.Euler(1.4f * Mathf.Sin(phase), id * 137.508f, 1.1f * Mathf.Cos(.91f * phase)));
            }
            if (!root.activeSelf) root.SetActive(true);
        }
        catch
        {
            unavailable = true;
            Dispose();
            throw;
        }
    }

    internal void Hide(int id)
    {
        var root = pieces[id];
        if (root && root.activeSelf) root.SetActive(false);
    }

    private void MakeMaterial()
    {
        Shader shader = Shader.Find("Standard");
        if (!shader || !shader.isSupported) shader = Shader.Find("Legacy Shaders/Diffuse");
        if (!shader || !shader.isSupported) shader = Shader.Find("Unlit/Texture");
        if (!shader || !shader.isSupported) throw new InvalidOperationException("No sea ice shader available.");

        // Small shared palette of granular frost, transparent-looking blue
        // edges and deep teal submerged facets. Opaque depth lets the game's
        // transparent water surface tint only the submerged part.
        Color32[] tones =
        {
            new(37, 96, 134, 255), new(49, 141, 179, 255), new(82, 180, 208, 255),
            new(132, 210, 232, 255), new(163, 225, 244, 255), new(193, 235, 249, 255),
            new(217, 242, 251, 255), new(238, 250, 255, 255)
        };
        const int size = 64;
        var random = new System.Random(1972);
        var pixels = new Color32[size * size * tones.Length];
        for (int i = 0; i < pixels.Length; i++)
        {
            Color baseColor = tones[i / (size * size)];
            float grain = (float)random.NextDouble();
            var color = baseColor * (.94f + .085f * grain);
            if (grain > .98f) color = Color.Lerp(color, Color.white, .25f);
            color.a = 1f;
            pixels[i] = color;
        }
        frost = new Texture2D(size, size * tones.Length, TextureFormat.RGBA32, false)
        {
            name = "Miller's Tide sea ice frost", hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
        };
        frost.SetPixels32(pixels);
        frost.Apply(false, true);
        material = new Material(shader)
        {
            name = "Miller's Tide frozen seawater", hideFlags = HideFlags.HideAndDontSave, mainTexture = frost
        };
        if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", .32f);
    }

    private static Mesh MakeFloe(int variant, bool ground)
    {
        var random = new System.Random(4317 + variant);
        var vertices = new List<Vector3>(600);
        var uv = new List<Vector2>(600);
        var faces = new List<int>(600);
        float Range(float a, float b) => Mathf.Lerp(a, b, (float)random.NextDouble());
        void Vertex(Vector3 v, int tone)
        {
            faces.Add(vertices.Count);
            vertices.Add(v);
            uv.Add(new Vector2(.5f + v.x * .23f, (tone + .5f + (v.z + v.y) * .20f) * .125f));
        }
        void Face(Vector3 a, Vector3 b, Vector3 c, int tone)
        {
            Vertex(a, tone);
            Vertex(b, tone);
            Vertex(c, tone);
        }
        void Slab(Vector3 center, float radius, float depth, int n)
        {
            var baseRing = new Vector3[n];
            var rim = new Vector3[n];
            var cap = new Vector3[n];
            Vector3 top = center + Vector3.up * depth * .42f;
            Vector3 bottom = center - Vector3.up * depth;
            for (int i = 0; i < n; i++)
            {
                float angle = (i + Range(-.18f, .18f)) * (2f * Mathf.PI / n);
                var outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle) * .89f) *
                    (radius * Range(.83f, 1.04f));
                baseRing[i] = bottom + outward * Range(.68f, .97f);
                rim[i] = center + outward + Vector3.up * (depth * Range(.12f, .27f));
                cap[i] = top + outward * Range(.78f, .93f);
            }
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                Face(bottom, baseRing[i], baseRing[j], 0);
                Face(baseRing[i], rim[i], rim[j], random.Next(1, 4));
                Face(baseRing[i], rim[j], baseRing[j], random.Next(0, 3));
                Face(rim[i], cap[i], cap[j], random.Next(4, 7));
                Face(rim[i], cap[j], rim[j], random.Next(3, 6));
                Face(top, cap[j], cap[i], random.Next(5, 8));
                if (i % 4 != 0 || n < 8) continue;
                // Two tapered hairline fractures fork from the broken rim.
                var start = cap[i] + Vector3.up * .002f;
                var joint = Vector3.Lerp(start, top + Vector3.up * .002f, .37f);
                var left = (cap[j] - cap[i]).normalized * .017f;
                Face(start, start + left, joint, 3);
                Face(joint, start + left, joint + left * .6f, 4);
                Face(joint, joint + left * .6f, Vector3.Lerp(joint, cap[j], .35f), 4);
                Face(joint, joint + left * .6f, Vector3.Lerp(joint, top, .7f), 3);
            }
        }
        Slab(Vector3.zero, 1.23f, .55f, 9 + variant);
        for (int i = 0; !ground && i < 3; ++i)
        {
            float angle = i * 2.1f + variant * .57f;
            var offset = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * Range(1.38f, 1.54f);
            Slab(offset, Range(.15f, .31f), Range(.13f, .25f), 5 + i);
        }
        var result = new Mesh { name = "Miller's Tide sea ice floe", hideFlags = HideFlags.HideAndDontSave };
        result.SetVertices(vertices);
        result.SetUVs(0, uv);
        result.SetTriangles(faces, 0);
        result.RecalculateNormals();
        result.UploadMeshData(true);
        return result;
    }

    public void Dispose()
    {
        foreach (var piece in pieces)
            if (piece) Object.Destroy(piece);
        foreach (var shape in shapes)
            if (shape) Object.Destroy(shape);
        if (material) Object.Destroy(material);
        if (frost) Object.Destroy(frost);
    }
}
