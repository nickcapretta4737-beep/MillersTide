using System;

namespace MillersTide;

internal static class TideLeakSamples
{
    internal const int Rate = 16000;

    // A rising bubble tone for drops. A trickle adds irregular bubbles to
    // a narrow rush. Spray emphasizes hiss and a jet emphasizes low rumble.
    internal static float[] Create(int stage)
    {
        var noise = new Random(1033 + stage);
        int length = stage == 0 ? Rate / 5 : 2 * Rate;
        var samples = new float[length];
        const int overlap = Rate / 8;
        float fast = 0f, slow = 0f, body = 0f;
        for (int i = -overlap; i < length; ++i)
        {
            float white = 2f * (float)noise.NextDouble() - 1f;
            fast += .64f * (white - fast);
            slow += .17f * (fast - slow);
            body += .036f * (slow - body);
            float value = stage switch
            {
                1 => .43f * (fast - slow),
                2 => .63f * (white - fast) + .38f * (fast - slow),
                3 => .54f * (fast - slow) + 1.45f * (slow - body),
                _ => 0f
            };
            if (i < 0) { samples[length + i] = value; continue; }
            if (i >= length - overlap)
                value += (samples[i] - value) * ((i - length + overlap + 1f) / overlap);
            samples[i] = value;
        }

        for (int start = 0; start < length; start += noise.Next(700, 2300))
        {
            double frequency = 410d + noise.NextDouble() * 640d;
            double gain = stage switch { 0 => .71d, 1 => .19d, _ => .06d };
            for (int i = 0; i < Rate / 6; ++i)
            {
                double t = (double)i / Rate;
                double envelope = Math.Min(1d, t * 480d) * Math.Exp(-49d * t);
                samples[(start + i) % length] += (float)(gain * envelope *
                    Math.Sin(2d * Math.PI * frequency * t * (1d + t * 3.2d)));
            }
            if (stage == 0) break;
        }
        for (int i = 0; i < length; ++i) samples[i] = Math.Clamp(samples[i], -.98f, .98f);
        return samples;
    }
}
