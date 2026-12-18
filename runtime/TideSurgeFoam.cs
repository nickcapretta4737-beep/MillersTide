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
    // A falling sheet needs an underside plus the two sides facing the camera.
    private const int Limit = 96, MaxFaces = 3 * Limit, Rows = 9, Columns = 9;
    private const int PointsPerFace = Rows * Columns, IndicesPerFace = (Rows - 1) * (Columns - 1) * 6;
    private enum Sheet { Front, Wake, Cap, Curtain }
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
            Vector3 eye = camera.transform.position;
            int count = surface.CollectBreakers(eye, samples);
            if (count == 0 || !mesh && !Initialize()) return;

            int previous = faces;
            faces = 0;
            for (int i = 0; i < count; ++i) Write(in samples[i], eye);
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
        const int width = 128, height = 64;
        texture = new Texture2D(width, height, TextureFormat.RGBA32, true)
            { name = name, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear,
                hideFlags = HideFlags.HideAndDontSave };
        // The shoreline texture leaves most of the face transparent. Keep
        // solid blue water between the white bands and layer finer streaks
        // across the wash so even a short glimpse shows the moving wall.
        var bands = TideSurfProfile.CreateFoamPixels(width, height);
        var pixels = new Color32[bands.Length];
        for (int y = 0; y < height; ++y)
        for (int x = 0; x < width; ++x)
        {
            int i = x + y * width;
            float foam = bands[i].a / 255f;
            float streak = bands[(3 * x + 2 * y + 31) % width + (2 * y % height) * width].a / 255f;
            float glint = TideWaterfallAtlas.Hash(x, y);
            float light = Mathf.Clamp01(foam * (1.14f + .65f * glint) + streak * (.10f + .26f * glint));
            pixels[i] = Color32.Lerp(new Color32(12, 91, 116, 171), new Color32(240, 253, 255, 255), light);
        }
        texture.SetPixels32(pixels);
        texture.Apply(true, true);
        material = new Material(shader) { name = name, mainTexture = texture,
            hideFlags = HideFlags.HideAndDontSave, renderQueue = (int)RenderQueue.Transparent + 2 };
        mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
        mesh.MarkDynamic();
        points = new Vector3[MaxFaces * PointsPerFace];
        uv = new Vector2[points.Length];
        tint = new Color32[points.Length];
        indices = new int[MaxFaces * IndicesPerFace];
        int j = 0;
        for (int f = 0; f < MaxFaces; ++f)
        for (int r = 0; r < Rows - 1; ++r)
        for (int c = 0; c < Columns - 1; ++c)
        {
            int a = f * PointsPerFace + r * Columns + c;
            indices[j++] = a; indices[j++] = a + 1; indices[j++] = a + Columns;
            indices[j++] = a + Columns; indices[j++] = a + 1; indices[j++] = a + Columns + 1;
        }
        return true;
    }

    private void Write(in TideLiquidSurface.Breaker s, Vector3 eye)
    {
        ref readonly var m = ref s.Draw;
        if (!(m.m00 > .001f && m.m11 > .001f && m.m22 > .001f && s.Opacity > 0f)) return;
        Vector3 center = new(m.m03, m.m13, m.m23);
        if (s.Direction.y != 0)
        {
            // Water entering through a hatch has no visible top from below.
            // Anchor the cap to the actual bottom (or top for rising water)
            // and trail wet curtains up the column from its moving edge.
            Vector3 vertical = s.Direction.y < 0 ? Vector3.down : Vector3.up;
            Vector3 edge = center + vertical * (m.m11 * .5f);
            if (s.Leading)
            {
                Patch(edge - Vector3.forward * (.5f * m.m22), Vector3.right, m.m00,
                    Vector3.forward, m.m22, vertical, in s, Sheet.Cap);
                if (Mathf.Abs(eye.x - center.x) > .5f * m.m00)
                {
                    var normal = eye.x > center.x ? Vector3.right : Vector3.left;
                    Patch(edge + normal * (.5f * m.m00), Vector3.forward, m.m22,
                        -vertical, m.m11, normal, in s, Sheet.Curtain);
                }
                if (Mathf.Abs(eye.z - center.z) > .5f * m.m22)
                {
                    var normal = eye.z > center.z ? Vector3.forward : Vector3.back;
                    Patch(edge + normal * (.5f * m.m22), Vector3.right, m.m00,
                        -vertical, m.m11, normal, in s, Sheet.Curtain);
                }
            }
            else if (s.Top)
                Patch(center + Vector3.up * (.5f * m.m11) - Vector3.forward * (.5f * m.m22),
                    Vector3.right, m.m00, Vector3.forward, m.m22, Vector3.up, in s, Sheet.Wake);
            return;
        }
        bool side = s.Direction.z != 0;
        Vector3 forward = new(Math.Sign(s.Direction.x), 0f, Math.Sign(s.Direction.z));
        Vector3 across = new Vector3(-forward.z, 0f, forward.x);
        float width = side ? m.m00 : m.m22;
        float length = side ? m.m22 : m.m00;
        center.y += m.m11 * .5f;
        // The curl turns down the moving face. Across a resting liquid layer
        // only foam travels, never a second wall through the existing water.
        Vector3 leading = center + forward * (length * .5f);
        if (s.Leading)
            Patch(leading, across, width, Vector3.down, m.m11, forward, in s, Sheet.Front);
        if (!s.Top) return;
        float covered = Mathf.Min(length, s.Travel);
        if (covered > .001f)
            Patch(leading - forward * (length - covered), across, width, -forward, covered,
                Vector3.up, in s, Sheet.Wake);
    }

    private void Patch(Vector3 origin, Vector3 across, float width, Vector3 run, float length,
        Vector3 normal, in TideLiquidSurface.Breaker s, Sheet sheet)
    {
        int i = faces++ * PointsPerFace;
        float lateral = Vector3.Dot(origin, across);
        // LiquidBatched writes depth. Shape the curl with texture coordinates
        // and shade so the troughs don't disappear into the native surface.
        origin += normal * .002f;
        for (int row = 0; row < Rows; row++)
        {
            float v = row / (Rows - 1f);
            float back = v * length;
            float lip = Mathf.Clamp01(1f - Mathf.Abs(v - .125f) * 5f);
            float hollow = Mathf.Clamp01(1f - Mathf.Abs(v - .43f) * 2.1f);
            for (int col = 0; col < Columns; col++)
            {
                float u = col / (Columns - 1f);
                float offset = (u - .5f) * width;
                float strand = lateral + offset;
                float ripple = Mathf.Sin(8f * strand + 4f * back - s.Travel * 1.6f);
                float froth = .5f + .5f * Mathf.Sin(strand * 17f - back * 7f + s.Travel * 1.3f);
                float phase, curl, strength;
                if (sheet == Sheet.Front)
                {
                    // Curl the white lip over a darker hollow at eye level.
                    curl = (.24f + .5f * hollow + .2f * froth) * (1f - lip);
                    phase = (v - .125f) * 1.14f + ripple * (.085f - .06f * lip);
                    strength = .82f + .18f * lip;
                }
                else if (sheet == Sheet.Cap)
                {
                    float rim = 4f * ((v - .5f) * (v - .5f) + (u - .5f) * (u - .5f));
                    curl = Mathf.Clamp01(.36f * rim + .32f * froth);
                    phase = .66f * rim + .09f * ripple - .17f * s.Travel;
                    strength = .94f;
                }
                else
                {
                    // Back increases toward the source. Increasing the
                    // phase advects streaks toward the incoming edge.
                    bool falling = sheet == Sheet.Curtain;
                    curl = (falling ? .32f : .085f) * froth * s.Opacity;
                    phase = back * .62f + .12f * s.Travel + ripple * .07f;
                    strength = (falling ? .95f : .7f) - .35f * v;
                }
                points[i] = origin + across * offset + run * back;
                uv[i] = new Vector2(phase + .16f * curl, strand * .33f + .048f * ripple);
                byte shade = (byte)(255f - 103f * curl);
                tint[i++] = new Color32(shade, shade, (byte)(255f - 55f * curl), (byte)(255f * s.Opacity * strength));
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
