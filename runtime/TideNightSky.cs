using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide;

// Two depth-tested draws. Star density is baked into a panorama, while the
// moon changes vertex colors once per night over a single crater texture.
internal sealed class TideNightSky : IDisposable
{
    private const string Textures = "GameData/Worlds/MillerTide/Textures/";
    private const int Columns = 128, Rows = 64;
    private const int Sectors = 96, Rings = 40;
    private const float Disc = 0.62f;
    private readonly Texture2D skyTexture;
    private readonly Material stars;
    private readonly Mesh dome;
    private Texture2D moonTexture;
    private Material moon;
    private Mesh face;
    private readonly int[] domeTriangles = GridTriangles(Columns, Rows);
    private readonly Color32[] skyColors = new Color32[(Rows + 1) * (Columns + 1)];
    private readonly float[] horizonFade = new float[Rows + 1];
    private Color32[] shades;
    private Vector2[] normals;
    private readonly List<MeshRenderer> nativeStars = new(2);
    private Camera skyCamera;
    private int coverage = -1;
    private int phase = -1;
    private float starOpacity = -1f, moonOpacity = -1f;
    private byte haloOpacity;
    private bool linearColors;

    // The sea borrows this panorama, including its current orientation.
    internal Texture2D Panorama => skyTexture;
    internal float Yaw { get; private set; }

    internal TideNightSky()
    {
        try
        {
            string folder = Path.GetDirectoryName(typeof(TideNightSky).Assembly.Location);
            Shader shader = Shader.Find("Sprites/Default");
            skyTexture = TideSkyClouds.LoadTexture(folder, Textures + "MidnightSky.png", "Miller's Tide stars");
            skyTexture.wrapModeV = TextureWrapMode.Clamp;
            stars = TideSkyClouds.MakeMaterial(shader, skyTexture, (int)RenderQueue.Transparent - 52);
            dome = MakeDome();
            Camera.onPostRender += RestoreNativeStars;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void Draw(Camera camera, int layer, Vector3 sun, float opacity, float space, bool linear, bool hideMoon = false)
    {
        Vector3 eye = camera.transform.position;
        float clip = camera.farClipPlane;
        // Above the local horizon, the material blends daylight and weather into
        // clear space. Below it, only the space contribution should be visible.
        int cover = (int)(255f * Mathf.Clamp01(space / opacity) + 0.5f);
        if (cover != coverage)
        {
            // Grid rows run south to north. At the surface all vertices up
            // through the equator have zero alpha. Restore the full sphere on
            // the first visible orbital blend, including on direct loads.
            if ((cover == 0) != (coverage == 0))
            {
                int first = cover == 0 ? domeTriangles.Length / 2 : 0;
                dome.SetTriangles(domeTriangles, first, domeTriangles.Length - first, 0, calculateBounds: false);
            }
            for (int row = 0, i = 0; row <= Rows; row++)
            {
                Color32 tint = new Color(1f, 1f, 1f, Mathf.Lerp(horizonFade[row], 1f, cover / 255f));
                for (int column = 0; column <= Columns; column++) skyColors[i++] = tint;
            }
            dome.SetColors(skyColors, 0, skyColors.Length, MeshUpdateFlags.DontRecalculateBounds);
            coverage = cover;
        }
        if (opacity != starOpacity)
        {
            stars.color = new Color(1f, 1f, 1f, opacity);
            starOpacity = opacity;
        }
        // At 0.01 m near / 25 km far the rounded projection can clip several
        // percent early. The centre ray loses the dome first, leaving a black
        // circle. Keep the lunar halo inside the dome and both inside that limit.
        float skyRadius = clip * Mathf.Lerp(0.997f, 0.90f, space);
        Yaw = 20f * sun.x;
        var sky = Matrix4x4.TRS(eye, Quaternion.AngleAxis(Yaw, Vector3.up), Vector3.one * skyRadius);
        Graphics.DrawMesh(dome, sky, stars, layer, camera, 0, null, ShadowCastingMode.Off,
            receiveShadows: false, probeAnchor: null, lightProbeUsage: LightProbeUsage.Off);
        HideNativeStars(camera);

        if (hideMoon || !(sun.sqrMagnitude > 0.5f)) return;
        float approach = TideAsteroidView.IsReady ? TideMoon.Approach(eye.y) : 0f;
        if (approach >= 1f) return;
        Vector3 direction = TideMoon.Direction(sun);
        float extent = 0.145f;
        if (approach > 0f)
        {
            // Finish turning the sky disc to the true bearing before starting
            // the crossfade. Match the spherical limb's angular radius so the
            // ascent never shows two Moons or a smaller disc inside the new one.
            var view = TideLunarProjection.From(eye);
            Vector3 offset = view.Center - eye;
            float turn = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1400f, 1640f, eye.y));
            direction = Vector3.Slerp(direction, offset.normalized, turn);
            float tangent = view.Radius / Mathf.Sqrt(Mathf.Max(1f, offset.sqrMagnitude - view.Radius * view.Radius));
            extent = Mathf.Lerp(extent, tangent / Disc, turn);
            approach = view.Opacity;
        }
        // Let the depth-writing globe eclipse the moon in orbit, even at local noon.
        opacity = Mathf.Lerp(space, opacity, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.03f, 0.18f, direction.y)));
        // The sphere is drawn over this face. Keep the disc solid beneath it
        // so stars can't bleed through both layers halfway through the fade.
        opacity = Mathf.Max(opacity, TideMoon.Eclipse);
        if (opacity <= 0.003f) return;
        // An orbital start or a rocket in transit can draw thousands of
        // star frames without ever using the surface Moon.
        if (!face) LoadMoon();
        byte haloAlpha = (byte)(255f * TideMoon.Fraction * (1f - approach) + 0.5f);
        bool updateFace = phase != TideMoon.Phase || linearColors != linear;
        if (updateFace)
        {
            for (int i = 0; i < normals.Length; i++)
            {
                Color tint = TideMoon.Shade(normals[i].x, normals[i].y);
                shades[i] = linear ? tint.linear : tint;
            }
        }
        if (updateFace || haloAlpha != haloOpacity)
        {
            haloOpacity = haloAlpha;
            // A narrow extra ring separates the halo from the dark limb.
            Color halo = new Color(1f, 1f, 1f, haloAlpha / 255f);
            for (int i = normals.Length; i < shades.Length; i++) shades[i] = halo;
            face.SetColors(shades, 0, shades.Length, MeshUpdateFlags.DontRecalculateBounds);
            phase = TideMoon.Phase;
            linearColors = linear;
        }
        if (opacity != moonOpacity)
        {
            moon.color = new Color(1f, 1f, 1f, opacity);
            moonOpacity = opacity;
        }
        float distance = clip * Mathf.Lerp(0.985f, 0.88f, space);
        if (extent > 0.145f) distance = Mathf.Min(distance, skyRadius * 0.995f / Mathf.Sqrt(1f + extent * extent));
        var disc = Matrix4x4.TRS(eye + direction * distance, Quaternion.LookRotation(direction, Vector3.up),
            Vector3.one * (distance * extent));
        Graphics.DrawMesh(face, disc, moon, layer, camera, 0, null, ShadowCastingMode.Off,
            receiveShadows: false, probeAnchor: null, lightProbeUsage: LightProbeUsage.Off);
    }

    // The game's separate star meshes are independent of RenderSettings.skybox.
    // Hide only those meshes while the local camera draws our panorama.
    private void HideNativeStars(Camera camera)
    {
        var controller = SkyBoxController.Instance;
        if (!controller || controller.Starfields == null) return;
        skyCamera = camera;
        foreach (StarfieldSkybox field in controller.Starfields)
        {
            MeshRenderer renderer = field?.Renderer;
            if (!renderer || renderer.forceRenderingOff) continue;
            nativeStars.Add(renderer);
            renderer.forceRenderingOff = true;
        }
    }

    private void RestoreNativeStars(Camera camera)
    {
        if (camera != skyCamera) return;
        foreach (MeshRenderer renderer in nativeStars)
            if (renderer) renderer.forceRenderingOff = false;
        nativeStars.Clear();
        skyCamera = null;
    }

    private Mesh MakeDome()
    {
        var points = new Vector3[(Columns + 1) * (Rows + 1)];
        var uv = new Vector2[points.Length];
        Span<Vector2> bearings = stackalloc Vector2[Columns + 1];
        for (int k = 0; k <= Columns; k++)
        {
            float angle = k == Columns ? -Mathf.PI : ((float)k / Columns - 0.5f) * 2f * Mathf.PI;
            bearings[k] = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
        }
        for (int j = 0, i = 0; j <= Rows; j++)
        {
            float v = (float)j / Rows;
            float latitude = (v - 0.5f) * Mathf.PI;
            float height = Mathf.Sin(latitude), radius = j == 0 || j == Rows ? 0f : Mathf.Cos(latitude);
            horizonFade[j] = Mathf.SmoothStep(0f, 1f, height / 0.16f);
            for (int k = 0; k <= Columns; k++, i++)
            {
                float u = (float)k / Columns;
                points[i] = new Vector3(bearings[k].x * radius, height, bearings[k].y * radius);
                uv[i] = new Vector2(u, v);
            }
        }
        return new Mesh { name = "Miller's Tide night sky", hideFlags = HideFlags.HideAndDontSave,
            vertices = points, uv = uv, triangles = domeTriangles };
    }

    private void LoadMoon()
    {
        string folder = Path.GetDirectoryName(typeof(TideNightSky).Assembly.Location);
        moonTexture = TideSkyClouds.LoadTexture(folder, Textures + "TideMoon.png", "Miller's Tide moon");
        moonTexture.wrapMode = TextureWrapMode.Clamp;
        moon = TideSkyClouds.MakeMaterial(Shader.Find("Sprites/Default"), moonTexture, (int)RenderQueue.Transparent - 51);
        shades = new Color32[(Rings + 3) * (Sectors + 1)];
        normals = new Vector2[(Rings + 1) * (Sectors + 1)];
        var points = new Vector3[shades.Length];
        var uv = new Vector2[points.Length];
        Span<Vector2> bearings = stackalloc Vector2[Sectors + 1];
        for (int k = 0; k <= Sectors; k++)
        {
            float angle = k * (2f * Mathf.PI / Sectors);
            bearings[k] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        }
        for (int j = 0, i = 0; j <= Rings + 2; j++)
        {
            float latitude = j * (0.5f * Mathf.PI / Rings);
            float radius = j <= Rings ? Disc * Mathf.Sin(latitude) : j == Rings + 1 ? Disc + 0.002f : 1f;
            float elevation = Mathf.Cos(latitude);
            for (int k = 0; k <= Sectors; k++, i++)
            {
                float x = radius * bearings[k].x, y = radius * bearings[k].y;
                points[i] = new Vector3(x, y, 0f);
                uv[i] = new Vector2(0.5f + x * 0.5f, 0.5f + y * 0.5f);
                if (j <= Rings) normals[i] = new Vector2(x / Disc, elevation);
            }
        }
        face = new Mesh { name = "Miller's Tide lunar disc", hideFlags = HideFlags.HideAndDontSave,
            vertices = points, uv = uv, triangles = GridTriangles(Sectors, Rings + 2) };
    }

    private static int[] GridTriangles(int columns, int rows)
    {
        var indices = new int[rows * columns * 6];
        for (int j = 0, i = 0; j < rows; j++)
        for (int k = 0; k < columns; k++)
        {
            int a = j * (columns + 1) + k, b = a + columns + 1;
            indices[i++] = a;
            indices[i++] = b;
            indices[i++] = a + 1;
            indices[i++] = b;
            indices[i++] = b + 1;
            indices[i++] = a + 1;
        }
        return indices;
    }

    public void Dispose()
    {
        Camera.onPostRender -= RestoreNativeStars;
        RestoreNativeStars(skyCamera);
        Object.Destroy(dome);
        Object.Destroy(face);
        Object.Destroy(stars);
        Object.Destroy(moon);
        Object.Destroy(skyTexture);
        Object.Destroy(moonTexture);
    }
}
