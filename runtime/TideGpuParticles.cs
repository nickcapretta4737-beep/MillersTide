using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide;

// Optional detail layer. The original rain, breakers, lightning and voxel
// meshes remain in charge of shelter, contact, visibility and simulation.
internal sealed class TideGpuParticles : IDisposable
{
    private const int Weather = 9, Orbit = 10, Row = 128, RowsPerLevel = 16;
    private const int MaxQuads = Row * RowsPerLevel * 3 / 4;
    private Vector4[] weather, orbit;
    private Vector4 strike, strikeNormal;
    private bool takingRain, failed;
    private int columns;
    private Mesh mesh;
    private Material material;
    private Texture2D sprites;
    private Vector3[] vertices;
    private Color32[] colors;
    private Vector2[] uv;
    private int[] indices;

    internal void Strike(Vector3 point, Vector3 normal, int seed)
    {
        if (TideGpu.Level(Weather) == 0 || failed) return;
        strike = Pack(point, Time.time);
        strikeNormal = Pack(normal.sqrMagnitude > .01f ? normal.normalized : Vector3.up, (seed & 65535) / 65536f);
    }

    private static Vector4 Pack(Vector3 v, float w) => new(v.x, v.y, v.z, w);

    private void Rain(bool enable)
    {
        if (takingRain == enable) return;
        takingRain = enable;
        if (enable) TideRainVisuals.TestedColumn += Column;
        else
        {
            TideRainVisuals.TestedColumn -= Column;
            Array.Clear(weather, 16, 48);
            columns = 0;
        }
    }

    // 100 traced columns/second. Retain every eighth one for about two seconds.
    private void Column(Vector3 top, float stop)
    {
        if ((columns++ & 7) != 0) return;
        int i = 16 + 2 * (columns / 8 % 24);
        weather[i] = Pack(top, Time.time);
        weather[i + 1] = new Vector4(stop, 1f, 0f, 0f);
    }

    private Vector4[] Fields()
    {
        if (orbit != null) return orbit;
        orbit = new Vector4[64];
        var fields = TideAsteroidLayout.Fields;
        for (int i = 0; i < Math.Min(48, fields.Length); ++i)
        {
            var b = fields[i];
            orbit[16 + i] = Pack(b.center, Math.Max(b.extents.x, Math.Max(b.extents.z, b.extents.y)));
        }
        return orbit;
    }

    internal void Draw(Camera camera, int layer, bool surface, bool submerged, TideSchedule.Frame frame,
        Vector3 sun, TideVisuals visuals, bool sheltered)
    {
        int effect = surface ? Weather : Orbit;
        int quality = TideGpu.Level(effect);
        if (failed || quality < 1 || quality > 3 || layer < 0 || sheltered || camera.orthographic)
        {
            Rain(false);
            return;
        }
        try
        {
            Transform view = camera.transform;
            Vector3 eye = view.position;
            float now = Time.time;
            Vector4[] args;
            bool rain = surface && !submerged && TideRainVisuals.IsRainingAt(eye.y);
            if (surface) weather ??= new Vector4[64];
            Rain(rain);
            if (surface)
            {
                float age = now - strike.w;
                bool sparks = age >= 0f && age < 1.3f && strikeNormal.sqrMagnitude > .5f;
                bool spray = !submerged && visuals.WaveVisible && Math.Abs(eye.x * frame.Direction - frame.VisualFront) < 385f;
                float sea = TideSchedule.SeaLevelAt(eye.x);
                bool bubbles = submerged && visuals.WaterVisible && eye.y < sea;
                if (!rain && !spray && !sparks && !bubbles) return;
                args = weather;
                args[5] = new Vector4(rain ? 1f : 0f, bubbles ? 1f : 0f, spray ? 1f : 0f, sea);
                if (spray)
                {
                    args[6] = new Vector4(frame.VisualFront, frame.Direction, TideSchedule.HeightForPass(frame.Pass), (float)TideSchedule.CrestSpeed);
                    Vector3 wind = TideWind.TryGetCoastalAir(out Vector3 dir, out float speed) ? dir * speed : Vector3.zero;
                    args[9] = new Vector4(wind.x, wind.z, TideSchedule.SeaLevel, 0f);
                }
                args[7] = new Vector4(strike.x, strike.y, strike.z, sparks ? age : -1f);
                args[8] = strikeNormal;
            }
            else args = Fields();

            float half = Mathf.Tan(.5f * Mathf.Deg2Rad * camera.fieldOfView);
            args[0] = Pack(eye, now);
            args[1] = Pack(view.forward, half);
            args[2] = Pack(view.right, half * camera.aspect);
            args[3] = Pack(view.up, 1f);
            args[4] = Pack(sun, Mathf.Clamp01(.28f + 1.7f * sun.y));
            var data = TideGpu.Data(effect, surface ? 30 : 31, Row, RowsPerLevel * quality,
                surface ? 15f + 5f * quality : 8f, args);
            if (data == null || data.Length < 8 || data.Length > MaxQuads * 4) return;
            float delay = now - Float(data[0]);
            if (!(delay >= 0f && delay <= (surface ? .14f : .4f))) return;
            Vector3 origin = new(Float(data[1]), Float(data[2]), Float(data[3]));
            if (!((origin - eye).sqrMagnitude < (surface ? 16f * 16f : 225f * 225f))) return;
            DrawRecords(camera, layer, origin, delay, data, args);
        }
        catch (Exception e)
        {
            failed = true;
            Dispose();
            Debug.LogWarning("Optional GPU particle detail disabled. " + e.Message);
        }
    }

    private static float Float(uint word) => BitConverter.Int32BitsToSingle(unchecked((int)word));

    // See Mark in Particles.hlsl. Zero alpha is the GPU's visibility result.
    // Extrapolate short movements between samples, but always use the current
    // view axes. Space debris uses the captured world origin, never camera drift.
    private void DrawRecords(Camera camera, int layer, Vector3 origin, float delay, uint[] data, Vector4[] args)
    {
        Vector3 forward = args[1], right = args[2], up = args[3];
        int count = 0;
        for (int i = 4; i + 3 < data.Length; i += 4)
        {
            uint color = data[i + 3];
            if (color == 0) continue;
            uint xy = data[i], zs = data[i + 1], v = data[i + 2];
            int style = (int)(zs >> 29);
            // Drop stale samples immediately on entering/leaving water or a storm.
            if (style > 4 || (style < 3 && args[5][style] < .5f) || (style == 3 && args[7].w < 0f)) continue;
            if (mesh == null) Initialize();
            float step = style == 4 ? 1f / 16f : style == 2 ? 1f / 64f : 1f / 1024f;
            float radius = (zs >> 16 & 8191u) * (.125f * step);
            Vector3 p = new Vector3((short)xy, (short)(xy >> 16), (short)zs) * step;
            Vector3 motion = new Vector3((int)(v << 22) >> 22, (int)(v << 12) >> 22, (int)(v << 2) >> 22) * .125f;
            if (style != 4) p += motion * delay;
            Vector3 x = right * radius, y = up * radius;
            if (style == 0) y = Vector3.up * (radius * 14f);
            else if (style == 3)
            {
                y += motion * .012f;
                x = Vector3.Cross(forward, y).normalized * radius;
            }
            else if (style == 4)
            {
                x = Vector3.Cross(forward, motion).normalized * radius;
                y = Vector3.Cross(x, forward) * .8f;
            }
            var tint = new Color32((byte)color, (byte)(color >> 8), (byte)(color >> 16), (byte)(color >> 24));
            int a = 4 * count++;
            vertices[a] = p - x - y;
            vertices[a + 1] = p + x - y;
            vertices[a + 2] = p + x + y;
            vertices[a + 3] = p - x + y;
            colors[a] = colors[a + 1] = colors[a + 2] = colors[a + 3] = tint;
            float left = (style + .016f) / 5f, end = (style + .984f) / 5f;
            uv[a] = new Vector2(left, 0f);
            uv[a + 1] = new Vector2(end, 0f);
            uv[a + 2] = new Vector2(end, 1f);
            uv[a + 3] = new Vector2(left, 1f);
        }
        if (count == 0) return;
        mesh.Clear();
        mesh.SetVertices(vertices, 0, count * 4);
        mesh.SetColors(colors, 0, count * 4);
        mesh.SetUVs(0, uv, 0, count * 4);
        mesh.SetTriangles(indices, 0, count * 6, 0, calculateBounds: false);
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * (args == orbit ? 2800f : 820f));
        Graphics.DrawMesh(mesh, Matrix4x4.Translate(origin), material, layer, camera, 0, null,
            ShadowCastingMode.Off, receiveShadows: false, probeAnchor: null, lightProbeUsage: LightProbeUsage.Off);
    }

    private void Initialize()
    {
        Shader shader = Shader.Find("Sprites/Default");
        if (!shader || !shader.isSupported) throw new InvalidOperationException("Sprite shader unavailable.");
        vertices = new Vector3[4 * MaxQuads];
        colors = new Color32[vertices.Length];
        uv = new Vector2[vertices.Length];
        indices = new int[MaxQuads * 6];
        for (int i = 0; i < MaxQuads; ++i)
        {
            int a = i * 4, j = i * 6;
            indices[j] = indices[j + 3] = a;
            indices[j + 1] = a + 1;
            indices[j + 2] = indices[j + 4] = a + 2;
            indices[j + 5] = a + 3;
        }
        const int side = 32;
        var pixels = new Color32[side * side * 5];
        for (int i = 0; i < pixels.Length; ++i)
        {
            float x = ((i % side) + .5f) / 16f - 1f, y = (i / (side * 5) + .5f) / 16f - 1f;
            float r = Mathf.Sqrt(x*x + y*y);
            float soft = Mathf.Clamp01(1f - r);
            float gray = 1f, a = soft;
            switch (i / side % 5)
            {
                case 0: a = soft * (1f - .7f * y); break;
                case 1:
                    float rim = Mathf.Clamp01(1f - Math.Abs(.79f - r) * 6f);
                    float glint = Mathf.Clamp01(1f - 16f * ((x + .4f) * (x + .4f) + (y - .5f) * (y - .5f)));
                    a = rim * .7f + glint + soft * .17f;
                    break;
                case 2: a = soft * (1f + .27f * Mathf.Sin(16f * y + Mathf.Sin(21f * x))); break;
                case 3: a = soft * soft * 2.1f; break;
                case 4:
                    a = Mathf.Clamp01((.88f - Math.Max(Math.Abs(x + y * .28f), Math.Abs(y) + Math.Abs(x) * .41f)) * 14f);
                    gray = x < y * .4f ? .53f : y > x * .2f ? 1f : .76f;
                    break;
            }
            byte shade = (byte)(gray * 255f);
            pixels[i] = new Color32(shade, shade, shade, (byte)(Mathf.Clamp01(a) * 255f));
        }
        sprites = new Texture2D(side * 5, side, TextureFormat.RGBA32, false)
            { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
        sprites.SetPixels32(pixels);
        sprites.Apply(false, true);
        material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave, mainTexture = sprites,
            renderQueue = (int)RenderQueue.Transparent - 5 };
        mesh = new Mesh { name = "Tidal droplets and orbital grit", hideFlags = HideFlags.HideAndDontSave };
        mesh.MarkDynamic();
    }

    public void Dispose()
    {
        Rain(false);
        if (mesh) Object.Destroy(mesh);
        if (material) Object.Destroy(material);
        if (sprites) Object.Destroy(sprites);
        mesh = null;
        material = null;
        sprites = null;
    }
}
