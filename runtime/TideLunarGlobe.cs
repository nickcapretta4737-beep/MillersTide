using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide;

// Local-space directions also anchor the surface markings. Flying around the Moon
// moves the observer and the limb, never the craters or the solar terminator.
internal sealed class TideLunarGlobe : IDisposable
{
    private const int Sectors = 192, Rings = 96, Stride = Sectors + 1;
    private const string Source = "GameData/Worlds/MillerTide/Textures/LunarGlobe.png";
    private readonly Mesh sphere;
    private readonly Texture2D albedo;
    private readonly Material opaque, lit;
    private readonly int[] triangles, visible;
    private readonly Color32[] shades;
    private readonly Vector3[] points;
    private readonly Plane[] frustum = new Plane[6];
    private Vector3 lastEye, lastSun, visibleEye;
    private bool shaded, linearColors, fading;

    internal TideLunarGlobe()
    {
        try
        {
            Shader solid = Shader.Find("Unlit/Texture"), colored = Shader.Find("Sprites/Default");
            if (!solid || !solid.isSupported || !colored || !colored.isSupported)
                throw new InvalidOperationException("The lunar globe requires the stock texture and sprite shaders.");
            string root = Path.GetDirectoryName(typeof(TideLunarGlobe).Assembly.Location);
            albedo = TideSkyClouds.LoadTexture(root, Source, "Miller's Moon regolith", readable: false);
            albedo.wrapModeV = TextureWrapMode.Clamp;
            opaque = new Material(solid) { name = "Lunar surface", mainTexture = albedo,
                hideFlags = HideFlags.HideAndDontSave };
            lit = new Material(colored) { name = "Lunar sunlight and planetshine", mainTexture = albedo,
                hideFlags = HideFlags.HideAndDontSave, renderQueue = (int)RenderQueue.Transparent - 50 };
            sphere = new Mesh { name = "Miller's Moon", hideFlags = HideFlags.HideAndDontSave };
            sphere.MarkDynamic();
            var data = BuildSphere();
            points = data.unit;
            triangles = data.triangles;
            visible = new int[triangles.Length];
            shades = new Color32[points.Length];
            sphere.vertices = points;
            sphere.uv = data.uv;
            sphere.triangles = triangles;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal static (Vector3[] unit, Vector2[] uv, int[] triangles) BuildSphere()
    {
        var unit = new Vector3[Stride * (Rings + 1)];
        var uv = new Vector2[unit.Length];
        var triangles = new int[6 * Sectors * (Rings - 1)];
        int index = 0;
        for (int j = 0; j <= Rings; j++)
        {
            float v = (float)j / Rings;
            float angle = (v - 0.5f) * Mathf.PI;
            bool pole = j == 0 || j == Rings;
            float y = pole ? j == 0 ? -1f : 1f : Mathf.Sin(angle);
            float radius = pole ? 0f : Mathf.Cos(angle);
            for (int i = 0; i <= Sectors; i++)
            {
                int a = j * Stride + i, b = a + Stride;
                float u = (float)i / Sectors;
                float longitude = i == Sectors ? 0f : 2f * Mathf.PI * u;
                unit[a] = new Vector3(radius * Mathf.Sin(longitude), y, radius * Mathf.Cos(longitude));
                // Each cap triangle has a centered tip UV. Omit the collapsed
                // half of its quad and close the meridian at exactly u = 0.
                uv[a] = new Vector2(pole ? Mathf.Clamp01(u + (j == 0 ? -0.5f : 0.5f) / Sectors) : u, v);
                if (j == Rings || i == Sectors) continue;
                if (j > 0)
                {
                    triangles[index++] = a;
                    triangles[index++] = a + 1;
                    triangles[index++] = b;
                }
                if (j < Rings - 1)
                {
                    triangles[index++] = a + 1;
                    triangles[index++] = b + 1;
                    triangles[index++] = b;
                }
            }
        }
        return (unit, uv, triangles);
    }

    internal void Draw(Camera camera, int layer, Vector3 center, float radius, Vector3 sun, bool linear,
        float opacity = 1f)
    {
        if (!sphere || !camera || layer < 0 || !(radius > 0f) || !(opacity > 0f)) return;
        // Culling at DrawMesh time would still shade every vertex and
        // rebuild the visible hemisphere during a climb facing away.
        GeometryUtility.CalculateFrustumPlanes(camera, frustum);
        if (!GeometryUtility.TestPlanesAABB(frustum, new Bounds(center, Vector3.one * (2f * radius)))) return;
        Vector3 eye = (camera.transform.position - center) * (1f / radius);
        sun = sun.sqrMagnitude > 0.0001f && float.IsFinite(sun.sqrMagnitude) ? sun.normalized : Vector3.up;
        if (!shaded || linearColors != linear || (lastSun - sun).sqrMagnitude > 0.000002f ||
            (lastEye - eye).sqrMagnitude > 0.000004f * Mathf.Max(1f, eye.sqrMagnitude))
        {
            for (int i = 0; i < shades.Length; i++)
            {
                Vector3 normal = points[i];
                var shade = Shade(Vector3.Dot(normal, sun), Vector3.Dot(normal, (eye - normal).normalized));
                shades[i] = linear ? shade.linear : shade;
            }
            sphere.SetColors(shades, 0, shades.Length, MeshUpdateFlags.DontRecalculateBounds);
            lastEye = eye;
            lastSun = sun;
            linearColors = linear;
            shaded = true;
        }

        var world = Matrix4x4.TRS(center, Quaternion.identity, Vector3.one * radius);
        if (opacity >= 1f)
        {
            if (fading) sphere.triangles = triangles;
            // Write depth before the sky renders. Both shaders use the same
            // geometry, so the lit pass cannot expand across a ship or a roof.
            Graphics.DrawMesh(sphere, world, opaque, layer, camera, 0, null, ShadowCastingMode.Off,
                receiveShadows: false, probeAnchor: null, lightProbeUsage: LightProbeUsage.Off);
        }
        else if (!fading || !eye.Equals(visibleEye))
        {
            // Sprites/Default is two-sided and doesn't write depth. During the
            // handoff only submit front faces, leaving real terrain visible.
            int count = SelectFrontFaces(eye, points, triangles, visible);
            sphere.SetTriangles(visible, 0, count, 0, calculateBounds: false);
            visibleEye = eye;
        }
        fading = opacity < 1f;
        lit.color = new Color(1f, 1f, 1f, Mathf.Clamp01(opacity));
        Graphics.DrawMesh(sphere, world, lit, layer, camera, 0, null, ShadowCastingMode.Off,
            receiveShadows: false, probeAnchor: null, lightProbeUsage: LightProbeUsage.Off);
    }

    internal static int SelectFrontFaces(Vector3 eye, Vector3[] points, int[] triangles, int[] visible)
    {
        int count = 0;
        for (int i = 0; i < triangles.Length; i += 3)
        {
            int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
            Vector3 face = Vector3.Cross(points[b] - points[a], points[c] - points[a]);
            if (Vector3.Dot(face, eye - points[a]) <= 0f) continue;
            visible[count++] = a;
            visible[count++] = b;
            visible[count++] = c;
        }
        return count;
    }

    // A rough, airless surface scatters back toward the sun. Mixing a diffuse
    // term with Lommel-Seeliger scattering keeps a crescent bright at the limb.
    internal static Color Shade(float sunDot, float viewDot)
    {
        float incidence = Mathf.Clamp01(sunDot);
        float view = Mathf.Clamp01(viewDot);
        float light = 0.36f + 0.32f * Mathf.Sqrt(incidence) + 0.56f * incidence / (incidence + view + 0.065f);
        float edge = 1f - view;
        float rim = edge * edge * edge * edge * edge;
        float direct = Mathf.SmoothStep(0f, 1f, (sunDot + 0.035f) / 0.085f);
        Color night = new(0.14f + 0.10f * rim, 0.19f + 0.14f * rim, 0.285f + 0.19f * rim);
        Color day = new(light + 0.20f * rim, light * 0.99f + 0.21f * rim, light * 0.965f + 0.23f * rim);
        return Color.Lerp(night, day, direct);
    }

    public void Dispose()
    {
        Object.Destroy(sphere);
        Object.Destroy(lit);
        Object.Destroy(opaque);
        Object.Destroy(albedo);
    }
}
