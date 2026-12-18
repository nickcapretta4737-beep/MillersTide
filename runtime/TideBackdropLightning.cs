using UnityEngine;

namespace MillersTide;

internal readonly record struct TideBackdropLightning(float Duration, float ThunderGain)
{
    internal const float MinimumDuration = 0.085f;
    internal const float MaximumDuration = 1.00f;
    private const float MinimumThunderGain = 0.45f;
    private const float MaximumThunderGain = 1.35f;

    internal static TideBackdropLightning FromSeed(int seed)
    {
        // Give each existing strike a stable profile without changing the storm's random sequence.
        uint value = unchecked((uint)seed ^ 0x96cbb927u);
        value = unchecked((value ^ (value >> 16)) * 0x7feb352du);
        value = unchecked((value ^ (value >> 15)) * 0x846ca68bu);
        value ^= value >> 16;
        float intensity = (value >> 8) * (1f / 16777215f);
        return new TideBackdropLightning(Mathf.Lerp(MinimumDuration, MaximumDuration, intensity),
            Mathf.Lerp(MinimumThunderGain, MaximumThunderGain, intensity));
    }

    internal static void Evaluate(float seconds, float duration, out float channel, out float cloudAlpha)
    {
        channel = 0f;
        cloudAlpha = 0f;
        if (!(seconds >= 0f && seconds < duration))
            return;

        float phase = seconds / duration;
        float strength = Mathf.InverseLerp(MinimumDuration, MaximumDuration, duration);
        float first = Mathf.Exp(-phase / 0.10f);
        float echo = phase >= 0.43f ? 0.65f * Mathf.Exp(-(phase - 0.43f) / 0.115f) : 0f;
        float afterglow = Mathf.Lerp(0.045f, 0.19f, strength) * (1f - 0.55f * phase);
        float fade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.75f, 1f, phase));
        channel = Mathf.Max(Mathf.Max(first, echo), afterglow) * fade;
        cloudAlpha = (0.125f * first + 0.15f * echo + 0.25f * afterglow) * fade;
    }
}
