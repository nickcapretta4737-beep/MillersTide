using UnityEngine;

namespace MillersTide;

// Generate the orbital texture offline so the game only uploads a mipmapped
// texture on first ascent. Run LunarGlobeChecks with --bake and an output path.
internal static class LunarAlbedo
{
    private const int Width = 1536, Height = Width / 2;
    // The old moon is a disc with a blue halo. Project its rocky interior from
    // six bearings, each with a different crop and orientation. All blending
    // takes place on the sphere, so longitude wraps and both poles converge.
    internal static Color32[] BakeSurface(Color32[] source, int width, int height)
    {
        var pixels = new Color32[Width * Height];
        var sine = new float[Width];
        var cosine = new float[Width];
        for (int i = 0; i < Width; i++)
        {
            float longitude = (i + 0.5f) * (2f * Mathf.PI / Width);
            sine[i] = MathF.Sin(longitude);
            cosine[i] = MathF.Cos(longitude);
        }

        // Only raw arrays and arithmetic run off the Unity thread. Bake once,
        // then release both sets of CPU pixels after uploading the mip chain.
        Parallel.For(0, Height, new ParallelOptions { MaxDegreeOfParallelism = 4 }, j =>
        {
            float latitude = ((j + 0.5f) / Height - 0.5f) * Mathf.PI;
            float y = MathF.Sin(latitude), radius = MathF.Cos(latitude);
            for (int i = 0; i < Width; i++)
            {
                float x = sine[i] * radius, z = cosine[i] * radius;
                float a = Weight(x), b = Weight(y), c = Weight(z);
                float sum = 0f;
                if (a > 0f) sum += a * (x > 0f
                    ? Sample(0.80f * z - 0.15f, 0.80f * y - 0.06f)
                    : Sample(0.64f * y + 0.48f * z + 0.08f, 0.64f * z - 0.48f * y - 0.21f));
                if (b > 0f) sum += b * (y > 0f
                    ? Sample(0.94f * x, -0.94f * z)
                    : Sample(0.50f * x + 0.64f * z, 0.64f * x - 0.50f * z - 0.12f));
                if (c > 0f) sum += c * (z > 0f
                    ? Sample(-0.82f * x + 0.33f * y + 0.07f, -0.33f * x - 0.82f * y + 0.096f)
                    : Sample(x, y));
                // NightSky.mjs encodes the original scalar albedo most fully in
                // red. G and B already clip in the bright highlands.
                byte value = (byte)Math.Clamp(1.22f * sum / (a + b + c) - 47f, 0f, 255f);
                pixels[j * Width + i] = new Color32(value, value, value, 255);
            }
        });
        return pixels;

        static float Weight(float n)
        {
            float t = MathF.Max(0f, MathF.Abs(n) - 0.38f);
            return t * t;
        }

        float Sample(float u, float v)
        {
            float px = (0.5f + 0.31f * u) * width - 0.5f;
            float py = (0.5f + 0.31f * v) * height - 0.5f;
            int k = (int)py * width + (int)px;
            float fx = px - (int)px, fy = py - (int)py;
            float low = source[k].r + fx * (source[k + 1].r - source[k].r);
            float high = source[k + width].r + fx * (source[k + width + 1].r - source[k + width].r);
            return low + fy * (high - low);
        }
    }
}
