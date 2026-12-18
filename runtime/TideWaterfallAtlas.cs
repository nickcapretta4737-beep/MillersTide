using UnityEngine;

namespace MillersTide;

// Left three quarters are a film of falling water, seamless in V. The
// remaining column holds a drop, a soft plume, a broken ring and foam.
internal static class TideWaterfallAtlas
{
    internal const int Size = 256;

    internal static Color32[] Create()
    {
        var pixels = new Color32[Size * Size];
        int tile = Size / 4;
        for (int y = 0; y < Size; ++y)
        for (int x = 0; x < Size; ++x)
        {
            float u = (x + .5f) / Size, v = (y + .5f) / Size;
            if (x < tile * 3)
            {
                float drift = Noise(7f * u, v, 4) - .5f;
                float strand = u + .045f * drift;
                float channel = Noise(21f * strand, v, 3);
                float filament = Noise(81f * strand + 1.8f * channel, v, 9);
                float glint = Mathf.Clamp01((filament - .53f) * 2.2f);
                float froth = Mathf.Clamp01((channel + .47f * filament + .27f * Noise(134f * strand, v, 45) - 1.02f) * 2.9f);
                float sheen = .28f * glint + .72f * froth;
                pixels[y * Size + x] = new Color32((byte)(40 + 196 * sheen), (byte)(111 + 134 * sheen),
                    (byte)(130 + 125 * sheen), (byte)(84 + 64 * channel + 107 * sheen));
                continue;
            }

            float dx = (u - .875f) * 8f, dy = ((y % tile + .5f) / tile - .5f) * 2f;
            float r = Mathf.Sqrt(dx * dx + dy * dy);
            float noise = Noise(48f * u, v, 44);
            float alpha = (y / tile) switch
            {
                0 => Mathf.Clamp01((.91f - r) * 3f),
                1 => Mathf.Clamp01(1f - r * 1.12f) * (.5f + .5f * noise),
                2 => Mathf.Clamp01(1f - Mathf.Abs(.74f + .08f * noise - r) * 9f) * noise,
                _ => Mathf.Clamp01((.96f - r) * 2.5f) * (.28f + .72f * noise)
            };
            pixels[y * Size + x] = new Color32(235, 249, 255, (byte)(alpha * 255f));
        }
        return pixels;
    }

    private static float Noise(float x, float v, int period)
    {
        float y = v * period;
        int i = Mathf.FloorToInt(x), j = (int)y, k = (j + 1) % period;
        x -= i;
        y -= j;
        x *= x * (3f - 2f * x);
        y *= y * (3f - 2f * y);
        return Mathf.Lerp(Mathf.Lerp(Hash(i, j), Hash(i + 1, j), x), Mathf.Lerp(Hash(i, k), Hash(i + 1, k), x), y);
    }

    internal static float Hash(int x, int y)
    {
        unchecked
        {
            uint n = (uint)x * 0x9e3779b9u ^ (uint)y * 0x85ebca77u;
            n = (n ^ (n >> 16)) * 0x7feb352du;
            n = (n ^ (n >> 15)) * 0x846ca68bu;
            return (n ^ (n >> 16)) * (1f / 4294967296f);
        }
    }
}
