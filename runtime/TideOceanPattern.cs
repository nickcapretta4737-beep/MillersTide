using System.Runtime.CompilerServices;
using UnityEngine;

namespace MillersTide;

internal sealed class TideOceanPattern
{
    internal const float OpenWaterMaximumCrest = 0.13f;
    internal const float OpaqueRangeSquared = 24f * 24f;
    internal const int Resolution = 256;
    private static readonly Color32 DeepWater = new(12, 40, 62, 255);
    private static readonly Color32 LitWater = new(47, 87, 114, 255);
    private static readonly Color32 OffshoreTint = new(255, 255, 255, 255);
    private static readonly Color32 ShallowsTint = new(236, 255, 181, 255);
    internal static readonly Color32 StillWaterColor = Color32.Lerp(DeepWater, LitWater, 0.43f);
    private readonly float[] heights = new float[Resolution * Resolution];

    internal TideOceanPattern(out Color32[] pixels)
    {
        pixels = new Color32[heights.Length];
        for (int z = 0; z < Resolution; z++)
        {
            float v = 2f * Mathf.PI * (z + 0.5f) / Resolution;
            for (int x = 0; x < Resolution; x++)
            {
                float u = 2f * Mathf.PI * (x + 0.5f) / Resolution;
                // The second roll stays close to the primary direction. A slow phase shift
                // along the crests gives the swell lines soft breaks without foamy spots.
                float along = u - v;
                float bend = 0.47f * Mathf.Sin(along) + 0.17f * Mathf.Sin(2f * u - v + 0.71f);
                float mainPhase = u + 2f * v + bend;
                float secondPhase = u + 3f * v + 0.51f + 0.32f * Mathf.Sin(along + 1.10f);
                float swell = Mathf.Sin(mainPhase);
                float second = Mathf.Sin(secondPhase);
                float sharpened = 0.83f * swell + 0.09f * (2f * swell * swell - 1f);
                int index = z * Resolution + x;
                heights[index] = OpenWaterMaximumCrest * (sharpened + 0.08f * second);

                // Separate the optical detail from the swell shape. The fine directional slope
                // fields cross here, so a whole wave cannot acquire a uniform bright stripe.
                float gust = 0.69f + 0.22f * Mathf.Sin(along + 0.63f * Mathf.Sin(2f * u + v)) +
                    0.09f * Mathf.Cos(2f * along - 1.26f);
                float capillary = 5f * u + 14f * v + 0.86f * Mathf.Sin(3f * u - 2f * v) +
                    0.37f * Mathf.Sin(4f * u + 5f * v);
                float crossChop = 15f * u + 9f * v + 0.65f * Mathf.Sin(4f * u - 7f * v);
                float crossing = Mathf.Sin(capillary) * 0.62f + Mathf.Sin(crossChop) * 0.38f;
                float slope = 0.17f * Mathf.Cos(mainPhase) + 0.075f * swell + 0.055f * Mathf.Cos(secondPhase);
                float pinpricks = Smooth(0.44f, 0.93f, crossing) * (0.035f + 0.085f * Smooth(-0.26f, 0.9f, swell));
                float tone = 0.44f + gust * (slope + pinpricks) + 0.057f * crossing;
                pixels[index] = Color32.Lerp(DeepWater, LitWater, tone);
            }
        }
    }

    internal static Color32 TintAtDepth(float depth, float coverage) =>
        Color32.Lerp(OffshoreTint, ShallowsTint, (1f - Smooth(0.22f, 4.8f, depth)) * coverage);

    internal static float Clarity(float depth) => Mathf.Lerp(0.28f, 0.12f, Smooth(0.35f, 4f, depth));

    internal static float SurfaceOpacity(float depth, float horizontalSquared, float eyeHeight) =>
        OpacityAtClarity(Clarity(depth), horizontalSquared, eyeHeight);

    internal static float OpacityAtClarity(float clarity, float horizontalSquared, float eyeHeight)
    {
        // Fade back to solid sea well before the edge of the near mesh.
        float heightSquared = eyeHeight * eyeHeight;
        float rangeSquared = horizontalSquared + heightSquared;
        if (rangeSquared >= OpaqueRangeSquared)
            return 1f;

        float angle = (heightSquared + 1f) / (rangeSquared + 1f);
        float transmission = clarity * (0.32f + 0.68f * angle);
        // Soften the sheet crossing the near clip plane in either direction.
        transmission = Mathf.Lerp(0.45f, transmission, Smooth(0f, 4f, rangeSquared));
        return 1f - transmission * (1f - Smooth(8f * 8f, OpaqueRangeSquared, rangeSquared));
    }

    // Use the same wrapped bilinear sampling as the visible texture, including its half-texel origin.
    internal readonly struct AxisSample
    {
        internal readonly int First, Second;
        internal readonly float Fraction;

        internal AxisSample(float coordinate, int stride)
        {
            float texel = coordinate * Resolution - 0.5f;
            int first = Mathf.FloorToInt(texel);
            First = (first & (Resolution - 1)) * stride;
            Second = ((first + 1) & (Resolution - 1)) * stride;
            Fraction = texel - first;
        }
    }

    internal float HeightAt(float u, float v) => HeightAt(new AxisSample(u, 1), new AxisSample(v, Resolution));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal float HeightAt(in AxisSample x, in AxisSample z)
    {
        float low = Mathf.LerpUnclamped(heights[z.First + x.First], heights[z.First + x.Second], x.Fraction);
        float high = Mathf.LerpUnclamped(heights[z.Second + x.First], heights[z.Second + x.Second], x.Fraction);
        return Mathf.LerpUnclamped(low, high, z.Fraction);
    }

    internal static float Smooth(float from, float to, float value)
    {
        float t = Mathf.InverseLerp(from, to, value);
        return t * t * (3f - 2f * t);
    }
}
