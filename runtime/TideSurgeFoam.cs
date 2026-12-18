using System;
using Assets.Scripts;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide;

// A single depth-tested draw for breaking faces and their short, streaming
// wake. Each patch stays within one clipped native cell, even at turns.
internal sealed class TideSurgeFoam : IDisposable
{
    private const int Limit = 96, Rows = 6, Columns = 9;
    private const int PointsPerFace = Rows * Columns, IndicesPerFace = (Rows - 1) * (Columns - 1) * 6;
    private readonly TideLiquidSurface.Breaker[] samples = new TideLiquidSurface.Breaker[Limit];
    private Vector3[] points;
    private Vector2[] uv;
    private Color32[] tint;
    private int[] indices;
    private int faces;
    private Texture2D texture;
    private Mesh mesh;
    private Material material;
    private bool unavailable;

    internal void Draw(TideLiquidSurface surface)
    {
        if (!surface.HasSurges || unavailable) return;
        try
        {
            var camera = CameraController.CurrentCamera;
            if (!camera || !camera.isActiveAndEnabled) return;
            int layer = TideVisuals.WorldLayer(camera.cullingMask);
            if (layer < 0) return;
            int count = surface.CollectBreakers(camera.transform.position, samples);
            if (count == 0 || !mesh && !Initialize()) return;

            int previous = faces;
            faces = 0;
            for (int i = 0; i < count; ++i) Write(in samples[i]);
            if (faces == 0) return;
            if (previous > faces) mesh.SetTriangles(Array.Empty<int>(), 0, calculateBounds: false);
            mesh.SetVertices(points, 0, faces * PointsPerFace);
            mesh.SetUVs(0, uv, 0, faces * PointsPerFace);
            mesh.SetColors(tint, 0, faces * PointsPerFace);
            if (previous != faces) mesh.SetTriangles(indices, 0, faces * IndicesPerFace, 0);
            else mesh.RecalculateBounds();
            Graphics.DrawMesh(mesh, Matrix4x4.identity, material, layer, camera, 0, null,
                ShadowCastingMode.Off, false, null, LightProbeUsage.Off);
        }
        catch (Exception error)
        {
            // Native water and the moving front remain available without foam.
            unavailable = true;
            Dispose();
            Debug.LogWarning("Miller's Tide skipped the breach foam for this session. " + error);
        }
    }

    private bool Initialize()
    {
        var shader = Shader.Find("Sprites/Default");
        if (!shader || !shader.isSupported)
        {
            unavailable = true;
            return false;
        }
        const string name = "Miller's Tide incoming surge";
        texture = new Texture2D(128, 64, TextureFormat.RGBA32, true)
            { name = name, wrapMode = TextureWrapMode.Repeat, hideFlags = HideFlags.HideAndDontSave };
        texture.SetPixels32(TideSurfProfile.CreateFoamPixels(128, 64));
        texture.Apply(true, true);
        material = new Material(shader) { name = name, mainTexture = texture,
            hideFlags = HideFlags.HideAndDontSave, renderQueue = (int)RenderQueue.Transparent + 2 };
        mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
        mesh.MarkDynamic();
        points = new Vector3[Limit * 2 * PointsPerFace];
        uv = new Vector2[points.Length];
        tint = new Color32[points.Length];
        indices = new int[Limit * 2 * IndicesPerFace];
        int j = 0;
        for (int f = 0; f < Limit * 2; ++f)
        for (int r = 0; r < Rows - 1; ++r)
        for (int c = 0; c < Columns - 1; ++c)
        {
            int a = f * PointsPerFace + r * Columns + c;
            indices[j++] = a; indices[j++] = a + 1; indices[j++] = a + Columns;
            indices[j++] = a + Columns; indices[j++] = a + 1; indices[j++] = a + Columns + 1;
        }
        return true;
    }

    private void Write(in TideLiquidSurface.Breaker s)
    {
        var m = s.Draw;
        bool side = s.Direction.z != 0;
        Vector3 forward = s.Direction.y != 0 ? Vector3.right :
            new Vector3(Math.Sign(s.Direction.x), 0f, Math.Sign(s.Direction.z));
        Vector3 across = new Vector3(-forward.z, 0f, forward.x);
        float width = side ? m.m00 : m.m22;
        float length = side ? m.m22 : m.m00;
        var center = new Vector3(m.m03, m.m13 + m.m11 * .5f, m.m23);
        // The curl turns down the moving face. Across a resting liquid layer
        // only foam travels, never a second wall through the existing water.
        Vector3 leading = center + forward * (length * .5f);
        if (s.Leading)
            Patch(leading, across, width, Vector3.down, m.m11, forward, s.Travel, s.Opacity, true);
        if (!s.Top) return;
        float covered = Mathf.Min(length, s.Travel);
        if (covered > .001f)
            Patch(leading - forward * (length - covered), across, width, -forward, covered,
                Vector3.up, s.Travel, s.Opacity, false);
    }

    private void Patch(Vector3 origin, Vector3 across, float width, Vector3 run, float length,
        Vector3 normal, float travel, float opacity, bool front)
    {
        int i = faces++ * PointsPerFace;
        float lateral = Vector3.Dot(origin, across);
        float phase = Mathf.Max(0f, travel - 2f);
        for (int row = 0; row < Rows; row++)
        {
            float v = row / (Rows - 1f);
            float back = v * length;
            for (int col = 0; col < Columns; col++)
            {
                float u = col / (Columns - 1f);
                float offset = (u - .5f) * width;
                float strand = lateral + offset;
                float ripple = Mathf.Sin(8f * strand + 4f * back - travel * 1.6f);
                float froth = .5f + .5f * Mathf.Sin(strand * 17f - back * 7f + travel * 1.3f);
                float edge = Mathf.Clamp01(Mathf.Min(u, 1f - u) * 9f);
                float strength = front ? 1f - .6f * v : 1f - .28f * v;
                float lift = front ? .003f : .006f + .017f * froth * opacity;
                points[i] = origin + across * offset + run * back + normal * lift;
                uv[i] = new Vector2(back * .53f + .055f * phase + ripple * .04f, strand * .27f + .05f * ripple);
                tint[i++] = new Color32(225, 250, 255, (byte)(245f * opacity * strength * edge));
            }
        }
    }

    internal void Reset() => unavailable = false;

    public void Dispose()
    {
        if (mesh) Object.Destroy(mesh);
        if (material) Object.Destroy(material);
        if (texture) Object.Destroy(texture);
        mesh = null;
        material = null;
        texture = null;
        faces = 0;
    }
}
