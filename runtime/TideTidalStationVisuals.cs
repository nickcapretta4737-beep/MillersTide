using System.Collections.Generic;
using Assets.Scripts.Objects;
using UnityEngine;
using static MillersTide.TideLightningRodVisuals;

namespace MillersTide;

internal static class TideTidalStationVisuals
{
    // One shared mesh and material for all four instrument plates. The plates
    // sit below the switch and rotor, inside the native one-metre footprint.
    internal static void Fit(WeatherStation station)
    {
        var finished = station.BuildStates[station.BuildStates.Count - 1];
        var shader = FindShader("Standard") ?? FindShader("Legacy Shaders/Diffuse") ??
            FindShader("Unlit/Texture");
        if (!shader || !finished.Visualizer) return;

        const int size = 128;
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            pixels[y * size + x] = Dial((x + .5f) / size * 2f - 1f, (y + .5f) / size * 2f - 1f);

        var face = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true)
            { name = "Tidal station enamel", wrapMode = TextureWrapMode.Clamp };
        face.SetPixels32(pixels);
        face.Apply(updateMipmaps: true, makeNoLongerReadable: true);
        var enamel = Material(shader, "Tide gauge", Color.white, .24f, .43f);
        enamel.mainTexture = face;
        var gauge = AddRenderer(finished.Visualizer.transform, "Tidal gauges",
            new Model(Plates(), new[] { enamel }), castShadows: false);
        finished.LinkedGameObjects.Add(gauge);
        station.Thumbnail = finished.Thumbnail = CreateIcon(pixels, size, "Tidal Weather Station");
        station.Thumbnails = System.Array.Empty<Sprite>();
    }

    private static Color32 Dial(float x, float y)
    {
        float ax = Mathf.Abs(x), ay = Mathf.Abs(y);
        float edge = Mathf.Max(Mathf.Max(ax, ay), (ax + ay) / 1.75f);
        if (edge > 1f) return default;
        if (edge > .95f) return new Color32(18, 37, 51, 255);
        if (edge > .89f) return y > x ? new Color32(204, 227, 228, 255) : new Color32(91, 137, 147, 255);
        if ((ax - .72f) * (ax - .72f) + (ay - .72f) * (ay - .72f) < .0025f)
            return new Color32(205, 226, 220, 255);

        // A sun over three breaking lines, flanked by high/low gauge marks.
        if (x * x + (y - .31f) * (y - .31f) < .068f)
            return new Color32(255, 183, 75, 255);
        if (ax > .63f && ax < .81f && ay < .5f && Mathf.Abs(y - .2f * Mathf.Round(y * 5f)) < .021f)
            return new Color32(118, 202, 205, 255);
        if (ax < .56f)
        {
            float wave = y - .075f * Mathf.Sin(9f * x);
            if (Mathf.Abs(wave + .10f) < .057f) return new Color32(232, 253, 250, 255);
            if (Mathf.Abs(wave + .33f) < .057f) return new Color32(87, 226, 222, 255);
            if (Mathf.Abs(wave + .56f) < .057f) return new Color32(31, 178, 207, 255);
        }
        return new Color32(9, (byte)(58 + 21 * y), (byte)(79 + 18 * y), 255);
    }

    private static Mesh Plates()
    {
        Vector2[] corners = { new(-.75f, -1), new(.75f, -1), new(1, -.75f), new(1, .75f),
            new(.75f, 1), new(-.75f, 1), new(-1, .75f), new(-1, -.75f) };
        var points = new List<Vector3>(64);
        var uv = new List<Vector2>(64);
        var indices = new List<int>(264);
        var center = new Vector3(0, .96f, -.25f);
        for (int side = 0; side < 4; side++)
        {
            var turn = Quaternion.Euler(0, 90 * side, 0);
            int first = points.Count;
            foreach (var p in corners)
            {
                points.Add(center + turn * new Vector3(p.x * .217f, p.y * .217f, .486f));
                uv.Add(new Vector2(.5f - p.x * .5f, .5f + p.y * .5f));
                points.Add(center + turn * new Vector3(p.x * .231f, p.y * .231f, .416f));
                uv.Add(uv[uv.Count - 1]);
            }
            for (int i = 0; i < 8; i++)
            {
                int a = first + i * 2, b = first + (i + 1) % 8 * 2;
                if (i > 0 && i < 7) indices.AddRange(new[] { first, a, b });
                indices.AddRange(new[] { a, a + 1, b, b, a + 1, b + 1 });
            }
        }
        var mesh = new Mesh { name = "Tidal station instrument panels" };
        mesh.SetVertices(points);
        mesh.SetUVs(0, uv);
        mesh.SetTriangles(indices, 0);
        mesh.RecalculateNormals();
        return mesh;
    }
}
