using System;
using Assets.Scripts;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MillersTide;

// A single light-space mask follows the local camera. The native directional light
// projects it onto terrain, roofs and walls at their actual heights.
internal sealed class TideCloudShadows : IDisposable
{
    private const int Side = 80;
    private const float Span = 800f;
    private const float Interval = 0.1f;
    private readonly AlphaMap banks, cirrus;
    private readonly Color32[] pixels = new Color32[Side * Side];
    private readonly float[] fade = new float[Side * Side];
    private Texture2D mask;
    private Light attached;
    private Camera owner;
    private float originalSize;
    private Vector3 lastCenter, lastRight, lastDirection;
    private float lastTime;
    private bool ready;

    // Capture just a softened alpha mip before the renderer releases both CPU images.
    internal sealed class AlphaMap
    {
        private readonly byte[] alpha;
        private readonly int width, height;

        internal AlphaMap(Texture2D source)
        {
            int mip = Math.Min(2, source.mipmapCount - 1);
            width = Math.Max(1, source.width >> mip);
            height = Math.Max(1, source.height >> mip);
            Color32[] data = source.GetPixels32(mip);
            if (data.Length != width * height) throw new InvalidOperationException("Unexpected cloud mip dimensions.");
            alpha = new byte[data.Length];
            for (int i = 0; i < data.Length; i++) alpha[i] = data[i].a;
        }

        internal float Sample(float u, float v)
        {
            // Bilinear repeat including the seam and non-power-of-two cirrus map.
            float x = u * width - 0.5f, y = v * height - 0.5f;
            int left = (int)Math.Floor(x), top = (int)Math.Floor(y);
            x -= left;
            y -= top;
            left %= width;
            top %= height;
            if (left < 0) left += width;
            if (top < 0) top += height;
            int right = left + 1 == width ? 0 : left + 1;
            int bottom = top + 1 == height ? 0 : (top + 1) * width;
            top *= width;
            int a = alpha[top + left], b = alpha[bottom + left];
            float first = a + x * (alpha[top + right] - a);
            float second = b + x * (alpha[bottom + right] - b);
            return (first + y * (second - first)) * (1f / 255f);
        }
    }

    internal readonly struct Deck
    {
        private readonly Vector2 offset;
        private readonly float rise, inverseTile, inverseReachSquared, curve;
        private readonly bool high;
        internal readonly float Opacity;

        internal Deck(Vector2 offset, float rise, float tile, float reach, float sag, float opacity, bool high)
        {
            this.offset = offset;
            this.rise = rise;
            inverseTile = 1f / tile;
            inverseReachSquared = 1f / (reach * reach);
            curve = sag * inverseReachSquared;
            this.high = high;
            Opacity = opacity;
        }

        internal float Coverage(AlphaMap alpha, float x, float y, float z, Vector3 sun)
        {
            if (Opacity <= 0f) return 0f;
            // Intersect the line through this cookie texel toward Gargantua with the
            // same shallow bowl used by DrawDeck. Coordinates are relative to the eye.
            float a = curve * (sun.x * sun.x + sun.z * sun.z);
            float b = sun.y + 2f * curve * (x * sun.x + z * sun.z);
            float c = rise - y - curve * (x * x + z * z);
            float discriminant = b * b + 4f * a * c;
            if (!(discriminant > 0f)) return 0f;
            float divisor = b + (float)Math.Sqrt(discriminant);
            if (!(divisor > 0f)) return 0f;
            float distance = 2f * c / divisor;
            x += sun.x * distance;
            z += sun.z * distance;
            float radius2 = (x * x + z * z) * inverseReachSquared;
            if (!(radius2 < 1f)) return 0f;
            float edge = radius2 <= 0.43f ? 1f : TideSkyClouds.DeckFade(radius2);
            return Opacity * edge * alpha.Sample(offset.x + (high ? z : x) * inverseTile,
                offset.y + (high ? -x : z) * inverseTile);
        }
    }

    internal TideCloudShadows(Texture2D low, Texture2D high)
    {
        banks = new AlphaMap(low);
        cirrus = new AlphaMap(high);
        for (int y = 0, i = 0; y < Side; y++)
        for (int x = 0; x < Side; x++, i++)
        {
            float u = (2f * x + 1f) / Side - 1f, v = (2f * y + 1f) / Side - 1f;
            fade[i] = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.52f, 0.96f, u * u + v * v));
            pixels[i] = new Color32(255, 255, 255, 255);
        }
        Camera.onPostRender += EndCamera;
    }

    internal void Apply(Camera camera, Vector3 sun, in Deck low, in Deck high)
    {
        Light light = OrbitalSimulation.WorldSun;
        if (!(sun.y > 0.04f) || (low.Opacity <= 0f && high.Opacity <= 0f) ||
            !light || !light.isActiveAndEnabled || light.type != LightType.Directional ||
            !(light.intensity > 0f) || light.cookie)
        {
            ready = false;
            return;
        }

        Transform plane = light.transform;
        Vector3 center = plane.position, right = plane.right;
        float now = Time.time;
        // The game moves the directional light with the player. Refresh immediately
        // for teleports, time skips and a roll of the light basis at noon.
        if (!ready || now < lastTime || now - lastTime >= Interval ||
            (center - lastCenter).sqrMagnitude > 16f || (sun - lastDirection).sqrMagnitude > 0.000025f ||
            (right - lastRight).sqrMagnitude > 0.0001f)
        {
            if (!mask)
                mask = new Texture2D(Side, Side, TextureFormat.RGBA32, mipChain: false)
                {
                    name = "Miller's Tide cloud transmission",
                    hideFlags = HideFlags.HideAndDontSave,
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
            Refresh(center - camera.transform.position, right, plane.up, sun, low, high);
            lastTime = now;
            lastCenter = center;
            lastRight = right;
            lastDirection = sun;
            ready = true;
        }
        originalSize = light.cookieSize;
        owner = camera;
        attached = light;
        light.cookie = mask;
        light.cookieSize = Span;
    }

    private void Refresh(Vector3 origin, Vector3 right, Vector3 up, Vector3 sun, in Deck low, in Deck high)
    {
        float strength = 0.78f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.04f, 0.17f, sun.y));
        Vector3 step = right * (Span / Side);
        for (int row = 0, i = 0; row < Side; row++)
        {
            Vector3 start = origin + up * ((row + 0.5f - Side * 0.5f) * (Span / Side));
            for (int col = 0; col < Side; col++, i++)
            {
                if (fade[i] == 0f) continue;
                float shift = col + 0.5f - Side * 0.5f;
                float x = start.x + step.x * shift, y = start.y + step.y * shift, z = start.z + step.z * shift;
                float bank = low.Coverage(banks, x, y, z, sun);
                float wisp = high.Coverage(cirrus, x, y, z, sun);
                float blocked = bank + (1f - bank) * wisp;
                byte transmission = (byte)(255.5f - 255f * strength * fade[i] * blocked);
                pixels[i] = new Color32(255, 255, 255, transmission);
            }
        }
        mask.SetPixels32(pixels);
        mask.Apply(updateMipmaps: false);
    }

    private void EndCamera(Camera camera)
    {
        if (camera == owner) Restore();
    }

    internal void Restore()
    {
        if (attached && attached.cookie == mask)
        {
            attached.cookie = null;
            if (attached.cookieSize == Span) attached.cookieSize = originalSize;
        }
        attached = null;
        owner = null;
    }

    public void Dispose()
    {
        Camera.onPostRender -= EndCamera;
        Restore();
        Object.Destroy(mask);
    }
}
