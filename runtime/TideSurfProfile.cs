using UnityEngine;

namespace MillersTide;

internal readonly struct TideSurfProfile
{
    internal const float MaximumCrest = 0.80f;
    internal const float Period = 2.8f;
    private const float Gravity = 12.75f;
    private const float NearshoreDepth = 0.34f;
    private const float BeachSlope = 0.12f;
    private const float MaximumShoreDistance = 39f;

    internal readonly float Phase;
    internal readonly float Amplitude;
    internal readonly float ShoreBlend;
    internal readonly float Foam;
    internal readonly float Breaking;
    internal readonly float Runup;

    private TideSurfProfile(float phase, float amplitude, float shoreBlend, float foam, float breaking, float runup)
    {
        Phase = phase;
        Amplitude = amplitude;
        ShoreBlend = shoreBlend;
        Foam = foam;
        Breaking = breaking;
        Runup = runup;
    }

    internal static TideSurfProfile At(float shoreDistance, float waterDepth, float worldX, float worldZ)
    {
        if (shoreDistance >= MaximumShoreDistance || shoreDistance <= -2.4f || waterDepth <= -0.30f)
            return default;

        float shoreBlend = 1f - TideOceanPattern.Smooth(16f, MaximumShoreDistance, shoreDistance);
        float shallowing = 1f - TideOceanPattern.Smooth(1.1f, 3.8f, waterDepth);
        float approach = 1f - TideOceanPattern.Smooth(5f, 32f, shoreDistance);
        float incoming = Mathf.Lerp(0.14f, MaximumCrest, 0.58f * shallowing + 0.42f * approach);
        // A shallow breaker can only support a crest proportional to local water depth.
        float depthLimit = Mathf.Max(0f, 0.435f * waterDepth);
        float spilling = TideOceanPattern.Smooth(0.70f, 1.13f, incoming / Mathf.Max(0.05f, depthLimit));
        float wetFront = TideOceanPattern.Smooth(0.21f, 0.72f, waterDepth) *
            TideOceanPattern.Smooth(0.15f, 1.5f, shoreDistance);
        float breaking = shoreBlend * spilling * wetFront;
        float swashEdge = TideOceanPattern.Smooth(-2.4f, -0.16f, shoreDistance);
        float runup = swashEdge * TideOceanPattern.Smooth(-0.24f, -0.035f, waterDepth) *
            (1f - TideOceanPattern.Smooth(0.10f, 0.69f, waterDepth));
        float amplitude = Mathf.Max(Mathf.Min(incoming, depthLimit), 0.17f * runup);
        float wash = spilling * swashEdge * TideOceanPattern.Smooth(-0.26f, 0.12f, waterDepth);
        float foam = shoreBlend * Mathf.Max(wash, 0.6f * runup);

        float bend = 0.10f * Mathf.Sin(0.086f * worldX + 0.059f * worldZ) +
            0.06f * Mathf.Sin(0.032f * worldX - 0.047f * worldZ);
        return new TideSurfProfile(TravelCycles(shoreDistance) + bend, amplitude, shoreBlend, foam, breaking, runup);
    }

    // Integrated shallow-water travel time on a gently sloping bottom. Crests slow and bunch up near shore.
    internal static float TravelCycles(float shoreDistance)
    {
        if (shoreDistance < 0f)
            return shoreDistance / (Period * Mathf.Sqrt(Gravity * NearshoreDepth));

        float depth = NearshoreDepth + BeachSlope * shoreDistance;
        return 2f * (Mathf.Sqrt(depth) - Mathf.Sqrt(NearshoreDepth)) / (Period * BeachSlope * Mathf.Sqrt(Gravity));
    }

    internal float WrappedPhase(float timeCycles) => Mathf.Repeat(Phase + timeCycles + 0.5f, 1f) - 0.5f;

    internal float Height(float timeCycles)
    {
        float phase = WrappedPhase(timeCycles);
        float swell = Mathf.Cos(phase * (2f * Mathf.PI));
        float spill = Mathf.Clamp01(1.16f * Breaking + 0.68f * Runup);
        if (spill <= 0f)
            return Amplitude * swell;

        // Phase grows seaward. The negative side forms the steep advancing face, then water trails off behind it.
        float frontWidth = Mathf.Max(Mathf.Lerp(0.19f, 0.087f, Breaking), 0.21f * Amplitude);
        float backWidth = Mathf.Lerp(0.37f, 0.46f, Runup);
        float width = frontWidth + backWidth;
        float trough = Mathf.Lerp(-width / (2f - width), 0f, Runup);
        float crest = phase < 0f ? TideOceanPattern.Smooth(-frontWidth, 0f, phase)
            : 1f - TideOceanPattern.Smooth(0f, backWidth, phase);
        return Amplitude * Mathf.Lerp(swell, Mathf.Lerp(trough, 1f, crest), spill);
    }

    internal static Color32[] CreateFoamPixels(int width, int height)
    {
        var pixels = new Color32[width * height];
        for (int z = 0; z < height; z++)
        {
            float along = (z + 0.5f) * (2f * Mathf.PI / height);
            float ragged = 0.011f * Mathf.Sin(3f * along) + 0.005f * Mathf.Sin(11f * along);
            for (int x = 0; x < width; x++)
            {
                float phase = Mathf.Repeat((x + 0.5f) / width + 0.5f + ragged, 1f) - 0.5f;
                float crest = 1f - TideOceanPattern.Smooth(0.011f, 0.047f, Mathf.Abs(phase - 0.005f));
                float face = TideOceanPattern.Smooth(-0.14f, -0.036f, phase) *
                    (1f - TideOceanPattern.Smooth(-0.025f, 0.014f, phase));
                float wash = TideOceanPattern.Smooth(0.023f, 0.064f, phase) *
                    (1f - TideOceanPattern.Smooth(0.12f, 0.39f, phase));
                float strands = 0.54f + 0.21f * Mathf.Sin(5f * along - phase * 38f) +
                    0.16f * Mathf.Sin(13f * along + phase * 67f) + 0.09f * Mathf.Sin(23f * along - phase * 52f);
                float foamAlpha = 0.98f * crest + 0.53f * wash * strands;
                float faceAlpha = 0.57f * face;
                float alpha = Mathf.Clamp01(foamAlpha + faceAlpha);
                float white = alpha > 0.0001f ? foamAlpha / alpha : 0f;
                // The thin, translucent face tints the water before the white crest spills over it.
                var color = Color32.Lerp(new Color32(40, 126, 147, 255), new Color32(228, 243, 246, 255), white);
                color.a = (byte)Mathf.RoundToInt(255f * alpha);
                pixels[z * width + x] = color;
            }
        }
        return pixels;
    }
}
