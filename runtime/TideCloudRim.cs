using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MillersTide;

// A thin, backlit strip inside the existing cloud silhouettes. The low deck maps world X/Z
// directly to U/V, so looking up opacity toward Gargantua also works as the clouds drift.
internal sealed class TideCloudRim : IDisposable
{
    private readonly byte[] opacity;
    private readonly Color32[] pixels;
    private Vector2Int lastOffset;
    internal readonly Texture2D Texture;

    internal TideCloudRim(Texture2D source)
    {
        // Half resolution softens the edge and avoids keeping the full bank texture on the CPU.
        int mip = source.mipmapCount > 1 ? 1 : 0;
        // Keep only source alpha. Reuse the returned RGBA array for the output.
        pixels = source.GetPixels32(mip);
        opacity = new byte[pixels.Length];
        for (int i = 0; i < pixels.Length; ++i) opacity[i] = pixels[i].a;
        Texture = new Texture2D(source.width >> mip, source.height >> mip, TextureFormat.RGBA32, mipChain: true)
        {
            name = "Miller's Tide cloud rim",
            hideFlags = HideFlags.HideAndDontSave,
            filterMode = FilterMode.Trilinear,
            wrapMode = TextureWrapMode.Repeat,
            anisoLevel = 4
        };
    }

    internal void Update(Vector2 sunward)
    {
        // Only rebuild when the sun moves to another texel, normally once per horizon crossing.
        Vector2Int offset = Vector2Int.RoundToInt(sunward * 3f);
        if (offset == lastOffset)
            return;

        int width = Texture.width, height = Texture.height;
        int nearStart = (offset.x + width) % width;
        int farStart = (3 * offset.x + width) % width;
        for (int y = 0; y < height; y++)
        {
            int near = ((y + offset.y + height) % height) * width;
            int far = ((y + 3 * offset.y + height) % height) * width;
            int nearX = nearStart, farX = farStart;
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                int closeOpacity = opacity[near + nearX];
                int distantOpacity = opacity[far + farX];
                if (++nearX == width) nearX = 0;
                if (++farX == width) farX = 0;
                float exposed = 1f - (0.68f * closeOpacity + 0.32f * distantOpacity) / 255f;
                pixels[i] = new Color32(255, 255, 255, (byte)(opacity[i] * exposed));
            }
        }
        Texture.SetPixels32(pixels);
        Texture.Apply();
        lastOffset = offset;
    }

    public void Dispose() => Object.Destroy(Texture);
}
