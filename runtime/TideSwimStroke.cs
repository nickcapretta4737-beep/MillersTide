using UnityEngine;

namespace MillersTide;

// One continuous clock per swimmer. Directions below are in the character's
// yaw frame (+Z forward), independent of the avatar's local bone axes.
internal struct TideSwimStroke
{
    private const float Turn = 2f * Mathf.PI;
    private double lastDraw;
    private bool started;
    private float phase;
    private Vector3 motion;
    internal float Weight { get; private set; }
    internal float Wade { get; private set; }
    internal float Arms { get; private set; }
    internal float Effort { get; private set; }
    private float Forward => Mathf.Max(0f, motion.z);
    private float Backward => Mathf.Max(0f, -motion.z);
    internal float Lean => 6f + 39f * Forward - 19f * Backward - 8f * motion.y;
    internal float Bank => -15f * motion.x;
    internal float Roll => (3f + 8f * Forward) * Mathf.Cos(phase - 0.18f);

    internal void Step(double now, long id, float immersion, Vector3 velocity, bool handsFree, float wade = 0f)
    {
        float elapsed = (float)(now - lastDraw);
        if (!started || elapsed < 0f || elapsed > 0.5f)
        {
            this = default;
            started = true;
            phase = Turn * ((id & 63L) / 64f);
            elapsed = 1f / 60f;
        }
        lastDraw = now;
        // Ground contact can chatter near a sill. Ease between the walk and
        // kick using render time, independent of how often physics runs.
        Weight = Mathf.MoveTowards(Weight, Mathf.Clamp01(immersion), elapsed * 4.5f);
        // Yield to aim / first person immediately, then ease back into the stroke.
        Arms = handsFree ? Mathf.Min(Weight, Arms + elapsed * 3.6f) : 0f;

        // Ignore small bobbing and the passive rise from ocean buoyancy. A wave
        // throw cannot spin the swimmer faster than the full-speed cadence.
        if (!float.IsFinite(velocity.sqrMagnitude))
            velocity = default;
        Vector3 target = Vector3.ClampMagnitude(new Vector3(velocity.x, 0f, velocity.z) / TideWaterMotion.MaximumSwimSpeed, 1f);
        // Miller's 12.75 m/s² gravity gives 0.30 * 12.75 / 2.6 = 1.47 m/s of free rise.
        target.y = Mathf.InverseLerp(1.55f, 3.6f, velocity.y) - Mathf.InverseLerp(0.35f, 2.3f, -velocity.y);
        motion = Vector3.Lerp(motion, target, 1f - Mathf.Exp(-7f * elapsed));
        float gait = Mathf.InverseLerp(.001f, .13f, motion.x * motion.x + motion.z * motion.z);
        Wade = Mathf.Min(1f - Weight, Mathf.MoveTowards(Wade, wade * gait, elapsed * 5f));
        float previous = Effort;
        Effort = Mathf.InverseLerp(0.08f, 1f, motion.magnitude);
        float cadence = Mathf.Lerp(0.36f, 0.86f, (previous + Effort) * 0.5f);
        phase = (phase + Turn * elapsed * cadence) % Turn;
    }

    internal void Leg(float side, float lean, out Vector3 thigh, out Vector3 shin, out float ankle)
    {
        // Four alternating beats per complete arm cycle. The knee folds on
        // the return and the boot follows a little later than the hip.
        float beat = 2f * phase + (side < 0f ? 0f : Mathf.PI);
        float sweep = Mathf.Sin(beat);
        float bend = 0.5f + 0.5f * Mathf.Sin(beat - 1.05f);
        float flex = 6f + 18f * (1f - Forward) + (18f + 8f * Effort) * bend * bend;
        float pitch = lean - 15f * (1f - Forward) + (10f + 9f * Effort) * sweep;
        float splay = side * (0.09f + (1f - Forward) * (0.18f + 0.10f * Mathf.Cos(beat)));
        thigh = Down(pitch, splay);
        shin = Down(pitch + flex, splay * 0.7f);
        ankle = 13f + 12f * Effort + 7f * Mathf.Sin(beat - 1.45f);
    }

    private Vector3 Down(float pitch, float splay)
    {
        float radians = pitch * Mathf.Deg2Rad;
        return new Vector3(splay - 0.24f * motion.x, -Mathf.Cos(radians), -Mathf.Sin(radians));
    }

    internal void Arm(float side, out Vector3 upper, out Vector3 forearm, out float wrist)
    {
        float angle = phase + (side < 0f ? 0f : Mathf.PI);
        float reach = Mathf.Cos(angle);
        float pull = Mathf.Sin(angle);
        // Open elbows and scull in an ellipse when treading. A wider sweep
        // on the leading side steers a lateral swim. Backpedalling pushes out.
        float spread = 0.65f + 0.21f * pull + 0.24f * side * motion.x;
        var tread = new Vector3(side * spread, -0.68f + 0.16f * reach - motion.y * 0.28f * pull,
            0.30f + (0.18f + Backward * 0.30f) * reach);
        var scull = new Vector3(side * (0.22f + 0.52f * pull), -0.22f + 0.14f * reach - motion.y * 0.46f * pull,
            0.80f + Backward * 0.35f * reach);

        // Reach ahead, catch with a high elbow, press past the hip, then
        // return wide with the hand leading. Both paths close continuously.
        var stroke = new Vector3(side * (0.34f + 0.54f * pull * pull),
            -0.43f + 0.54f * reach - 0.08f * pull, 0.12f + 0.88f * reach + 0.22f * pull);
        var paddle = new Vector3(side * (0.11f - 0.31f * pull + 0.04f * pull * pull),
            -0.38f + 0.55f * reach - 0.38f * pull, 0.22f + 0.79f * reach - 0.46f * pull);
        upper = Vector3.Lerp(tread, stroke, Forward);
        forearm = Vector3.Lerp(scull, paddle, Forward);
        wrist = 5f + 10f * pull;
    }
}
