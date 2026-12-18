using System;

namespace MillersTide;

// One listener per client. Settings, distance and shelter still belong to
// each individual voice. The menu never uses this environmental mix.
internal static class TideSound
{
    private const float AirGraceSeconds = 1f;
    private static float lastAirGain;
    private static double airGraceRemaining;
    internal static bool HasRecentAir => airGraceRemaining > 0d;
    internal static bool Vacuum { get; private set; }
    internal static float Immersion { get; private set; }
    internal static float Surge { get; private set; }
    internal static float Gain { get; private set; } = 1f;
    internal static float Cutoff { get; private set; } = 22000f;
    private static float depthBlend, phase;

    internal static bool HasAir(float pressureKPa) => float.IsFinite(pressureKPa) && pressureKPa >= 1f;

    internal static void ForgetAir()
    {
        airGraceRemaining = 0d;
        lastAirGain = 0f;
    }

    internal static void Update(float pressureKPa, float depth, float waveDepth, float deltaTime)
    {
        // Match Stationeers' local wind threshold. A flooded cell can contain
        // no gas at all and still transmit sound through its liquid.
        bool wet = float.IsFinite(depth) && depth > 0.02f;
        float elapsed = float.IsFinite(deltaTime) ? Math.Max(0f, deltaTime) : 0f;
        // Newly excavated cells can report no gas until the next atmosphere
        // ticks. Keep both the playing loops and their previous air volume.
        // Starting in vacuum or surfacing into it has no dry air to carry over.
        if (wet)
            ForgetAir();
        else if (HasAir(pressureKPa))
        {
            lastAirGain = Math.Min(1f, pressureKPa / 3f);
            airGraceRemaining = AirGraceSeconds;
        }
        else
            airGraceRemaining = Math.Max(0d, airGraceRemaining - elapsed);

        Vacuum = !wet && !HasRecentAir;
        if (Vacuum)
        {
            Immersion = Surge = depthBlend = 0f;
            Gain = 0f;
            Cutoff = 22000f;
            return;
        }

        float dt = Math.Min(elapsed, 0.5f);
        float blend = 1f - (float)Math.Exp(-dt / (wet ? 0.075f : 0.14f));
        Immersion += ((wet ? 1f : 0f) - Immersion) * blend;
        if (!wet && Immersion < 0.001f)
            Immersion = 0f;
        float churn = wet && float.IsFinite(waveDepth) ? Math.Clamp(waveDepth / 1.25f, 0f, 1f) : 0f;
        Surge += (churn - Surge) * blend;
        depthBlend += ((wet ? Math.Clamp(depth / 7f, 0f, 1f) : 0f) - depthBlend) * blend;

        float air = wet ? 1f : lastAirGain;
        Gain = air * (1f - Immersion * (0.29f + 0.12f * depthBlend + 0.16f * Surge));
        if (Immersion == 0f)
        {
            Cutoff = 22000f;
            return;
        }

        // A gently shifting low-pass removes sharp transients. Interpolating
        // in octaves keeps the transition audible right at the waterline.
        phase = (phase + dt * (1.7f + Surge)) % (2f * (float)Math.PI);
        float muffled = 1050f - 365f * depthBlend - 255f * Surge + 62f * (float)Math.Sin(phase);
        Cutoff = 22000f * (float)Math.Pow(muffled / 22000f, Immersion);
    }

    internal static void Reset()
    {
        ForgetAir();
        Vacuum = false;
        Immersion = Surge = depthBlend = phase = 0f;
        Gain = 1f;
        Cutoff = 22000f;
    }
}
