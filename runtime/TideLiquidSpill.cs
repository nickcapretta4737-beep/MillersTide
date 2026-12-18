using System;
using Assets.Scripts;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide;

// One client mesh for all nearby cascades, anchored to the two animated surfaces.
internal sealed class TideLiquidSpill : IDisposable
{
    private const int MaxSheets = 24, Rows = 10, Columns = 7;
    private readonly TideLiquidSurface.Spill[] sheets = new TideLiquidSurface.Spill[MaxSheets];
    private readonly Vector3[] points = new Vector3[MaxSheets * Rows * Columns];
    private readonly Vector2[] uv = new Vector2[MaxSheets * Rows * Columns];
    private readonly Color32[] colors = new Color32[MaxSheets * Rows * Columns];
    private readonly int[] triangles = new int[MaxSheets * (Rows - 1) * (Columns - 1) * 6];
    private Texture2D foam;
    private Mesh mesh;
    private Material material;
    private bool unavailable;

    internal void Draw(TideLiquidSurface surface, GridController world, Vector4[] flows)
    {
        if (unavailable) return;
        Camera camera = CameraController.CurrentCamera;
        if (!camera || !camera.isActiveAndEnabled) return;
        int count = surface.CollectSpills(world, flows, camera.transform.position, sheets);
        if (count == 0) return;
        if (!mesh && !Initialize()) return;
        float time = Time.time * TideFlowTiming.Multiplier;
        for (int i = 0; i < count; i++) WriteSheet(i, time);
        int vertices = count * Rows * Columns;
        mesh.Clear(false);
        mesh.SetVertices(points, 0, vertices);
        mesh.SetColors(colors, 0, vertices);
        mesh.SetUVs(0, uv, 0, vertices);
        mesh.SetTriangles(triangles, 0, count * (Rows - 1) * (Columns - 1) * 6, 0, true);
        Graphics.DrawMesh(mesh, Matrix4x4.identity, material, 0, camera, 0, null, ShadowCastingMode.Off,
            receiveShadows: false, probeAnchor: null, lightProbeUsage: LightProbeUsage.Off);
    }

    private bool Initialize()
    {
        var shader = Shader.Find("Sprites/Default");
        if (!shader || !shader.isSupported) { unavailable = true; return false; }
        // Use the shoreline's foam bands with a translucent film between them.
        var pixels = TideSurfProfile.CreateFoamPixels(128, 64);
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = Color32.Lerp(new Color32(38, 101, 116, 108), new Color32(206, 232, 232, 238), pixels[i].a / 255f);
        foam = new Texture2D(128, 64, TextureFormat.RGBA32, true)
            { wrapMode = TextureWrapMode.Repeat, hideFlags = HideFlags.HideAndDontSave };
        foam.SetPixels32(pixels);
        foam.Apply(true, true);
        material = new Material(shader) { name = "Miller's Tide spill", mainTexture = foam,
            hideFlags = HideFlags.HideAndDontSave, renderQueue = (int)RenderQueue.Transparent + 1 };
        mesh = new Mesh { name = "Miller's Tide cascading water", hideFlags = HideFlags.HideAndDontSave };
        mesh.MarkDynamic();
        int p = 0;
        for (int s = 0; s < MaxSheets; s++)
        for (int row = 0; row < Rows - 1; row++)
        for (int col = 0; col < Columns - 1; col++)
        {
            int a = (s * Rows + row) * Columns + col;
            triangles[p++] = a; triangles[p++] = a + 1; triangles[p++] = a + Columns;
            triangles[p++] = a + Columns; triangles[p++] = a + 1; triangles[p++] = a + Columns + 1;
        }
        return true;
    }

    private void WriteSheet(int index, float time)
    {
        var s = sheets[index];
        float phase = s.Lip.x * .37f + s.Lip.z * .73f;
        float speed = .72f + Mathf.Sqrt(s.Drop) * .65f;
        float strength = Mathf.Clamp01(5f * s.Strength) * Mathf.Clamp01(4f * s.Drop);
        for (int row = 0; row < Rows; row++)
        {
            float t = row / (Rows - 1f);
            float fall = Mathf.Min(1f, t * 1.5f);
            float height = s.Lip.y - s.Drop * fall * fall + .012f;
            float spread = s.Width * (.84f + .16f * t);
            for (int col = 0; col < Columns; col++)
            {
                float lateral = col / (Columns - 1f) - .5f;
                float ripple = Mathf.Sin(phase + 11f * lateral + 6f * t - time * 7f);
                float reach = t * s.Length * (1f - .48f * lateral * lateral + .022f * ripple);
                int k = (index * Rows + row) * Columns + col;
                points[k] = new Vector3(s.Lip.x + reach * s.X - lateral * spread * s.Z,
                    height + .009f * ripple, s.Lip.z + reach * s.Z + lateral * spread * s.X);
                uv[k] = new Vector2(phase + 1.6f * t - speed * time + .07f * ripple, lateral * .52f);
                float fade = Mathf.Min(1f, (1f - t) * 3f) * Mathf.Min(1f, 3f - 6f * Mathf.Abs(lateral));
                colors[k] = new Color32(255, 255, 255, (byte)(208f * fade * strength));
            }
        }
    }

    public void Dispose()
    {
        if (mesh) Object.Destroy(mesh);
        if (material) Object.Destroy(material);
        if (foam) Object.Destroy(foam);
    }
}
