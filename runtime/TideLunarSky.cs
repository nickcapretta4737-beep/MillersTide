using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace MillersTide;

// A single transparent, depth-tested draw. The player sees the particle
// curtains against the sky through a window, never through a closed ceiling.
internal sealed class TideLunarSky : IDisposable
{
    private const int Sections = 144;
    private const int Rows = 5;
    private readonly Vector3[] positions = new Vector3[(Sections + 1) * Rows];
    private readonly Color32[] colors = new Color32[(Sections + 1) * Rows];
    private readonly Mesh mesh;
    private readonly Material material;
    private double last = double.NegativeInfinity;

    internal TideLunarSky()
    {
        Shader shader = Shader.Find("Sprites/Default");
        if (!shader || !shader.isSupported) return;
        material = new Material(shader) { name = "Solar wind", hideFlags = HideFlags.HideAndDontSave,
            renderQueue = (int)RenderQueue.Transparent - 42 };
        mesh = new Mesh { name = "Lunar particle curtains", hideFlags = HideFlags.HideAndDontSave };
        mesh.MarkDynamic();
        int[] triangles = new int[Sections * (Rows - 1) * 6];
        int next = 0;
        for (int i = 0; i < Sections; ++i)
        for (int j = 0; j < Rows - 1; ++j)
        {
            int a = i * Rows + j;
            triangles[next++] = a;
            triangles[next++] = a + Rows;
            triangles[next++] = a + 1;
            triangles[next++] = a + 1;
            triangles[next++] = a + Rows;
            triangles[next++] = a + Rows + 1;
        }
        mesh.vertices = positions;
        mesh.uv = new Vector2[positions.Length];
        mesh.triangles = triangles;
    }

    internal void Draw(Camera camera, int layer, double elapsed)
    {
        if (!mesh || layer < 0) return;
        if (Math.Abs(elapsed - last) >= 1d / 16d)
        {
            last = elapsed;
            float t = (float)(elapsed % (Math.PI * 2000d));
            for (int i = 0; i <= Sections; ++i)
            {
                float a = i * (2f * Mathf.PI / Sections);
                float wave = Mathf.Sin(3f * a + 0.12f * t + Mathf.Sin(a * 6f - 0.05f * t));
                float veil = 0.5f + 0.5f * Mathf.Sin(8f * a - 0.27f * t + wave * 0.9f);
                float streak = 0.72f + 0.28f * Mathf.Sin(39f * a + 0.65f * t);
                float alpha = (1f - TideSpaceWeather.LunarYield) * (0.15f + 0.34f * veil) * streak;
                for (int j = 0; j < Rows; ++j)
                {
                    float v = j switch { 0 => 0f, 1 => 0.08f, 2 => 0.20f, 3 => 0.47f, _ => 1f };
                    float h = 0.29f + wave * 0.115f + v * (0.33f + 0.31f * veil);
                    float az = a + 0.18f * v * wave;
                    int k = i * Rows + j;
                    positions[k] = new Vector3(Mathf.Cos(az) * Mathf.Cos(h), Mathf.Sin(h), Mathf.Sin(az) * Mathf.Cos(h));
                    colors[k] = j switch {
                        1 => new Color(1f, 0.34f, 0.13f, alpha * 0.7f),
                        2 => new Color(1f, 0.64f, 0.26f, alpha),
                        3 => new Color(0.81f, 0.28f, 0.73f, alpha * 0.48f),
                        _ => Color.clear
                    };
                }
            }
            mesh.vertices = positions;
            mesh.colors32 = colors;
        }
        var matrix = Matrix4x4.TRS(camera.transform.position, Quaternion.identity, Vector3.one * 3500f);
        Graphics.DrawMesh(mesh, matrix, material, layer, camera, 0, null, ShadowCastingMode.Off,
            receiveShadows: false, probeAnchor: null, lightProbeUsage: LightProbeUsage.Off);
    }

    public void Dispose()
    {
        if (mesh) UnityEngine.Object.Destroy(mesh);
        if (material) UnityEngine.Object.Destroy(material);
    }
}
