using UnityEngine;

namespace MillersTide;

internal static class TideSaturnRings
{
    // Annuli in the planet's equatorial plane. The opaque surface hides the
    // back arcs. Leave the large divisions physically open between the bands.
    internal static Mesh Create()
    {
        const int segments = 144;
        (float inner, float outer, Color32 tint)[] bands =
        {
            (1.17f,1.24f, new(161,144,125,43)), (1.24f,1.44f, new(191,168,141,101)),
            (1.45f,1.54f, new(192,168,138,173)), (1.54f,1.68f, new(221,205,178,207)),
            (1.68f,1.73f, new(213,194,161,214)), (1.73f,1.86f, new(227,211,183,222)),
            (1.86f,1.94f, new(235,223,201,228)), (1.965f,1.981f, new(166,151,129,62)),
            (2.02f,2.12f, new(202,190,168,163)), (2.12f,2.20f, new(209,196,171,180)),
            (2.212f,2.27f, new(207,191,164,151)), (2.31f,2.318f, new(233,221,203,111))
        };
        var vertices = new Vector3[bands.Length * segments * 2];
        var colors = new Color32[vertices.Length];
        var triangles = new int[bands.Length * segments * 6];
        int index = 0;
        for (int b = 0; b < bands.Length; ++b)
        for (int i = 0; i < segments; ++i)
        {
            int a = (b * segments + i) * 2;
            int next = (b * segments + (i + 1) % segments) * 2;
            float t = 2f * Mathf.PI * i / segments;
            Vector3 ray = new(Mathf.Cos(t), 0f, Mathf.Sin(t));
            vertices[a] = ray * bands[b].inner;
            vertices[a + 1] = ray * bands[b].outer;
            colors[a] = colors[a + 1] = bands[b].tint;
            triangles[index++] = a;
            triangles[index++] = next;
            triangles[index++] = a + 1;
            triangles[index++] = next;
            triangles[index++] = next + 1;
            triangles[index++] = a + 1;
        }
        var mesh = new Mesh { name = "Saturn ring bands", vertices = vertices, colors32 = colors, triangles = triangles };
        mesh.UploadMeshData(true);
        return mesh;
    }
}
