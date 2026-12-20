using UnityEngine;

namespace MillersTide;

internal static class TideVisuals
{
    internal static int WorldLayer(int mask) => throw new InvalidOperationException("Unexpected draw in idle state");
}

internal static class TideDestinationView
{
    internal static bool FinalLeg => throw new InvalidOperationException("Unexpected route lookup while idle");
}

internal static class Program
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }

    private static float Flight(int fps, int packetRate)
    {
        var motion = new TideFlightDust.Motion();
        for (int i = 0; i <= fps * 8; i++)
        {
            float progress = i / (fps / packetRate) / (packetRate * 200f);
            motion.Advance(progress, 1f / fps);
            if (motion.Speed > 24.001f) throw new InvalidOperationException("excess speed");
        }
        return motion.Distance;
    }

    private static void Main()
    {
        var motion = new TideFlightDust.Motion();
        const float dt = 1f / 60f;
        bool idle = true;
        for (int i = 0; i < 100; i++) idle &= !motion.Advance(.65f, dt);
        Check(idle && motion.Distance == 0f, "initial observation and a parked ship create no motion");
        Check(motion.Advance(.66f, dt) && motion.Speed <= 24.001f, "a transit update starts bounded motion");
        float first = motion.Distance;
        Check(motion.Advance(.66f, dt) && motion.Distance > first, "interpolation bridges replicated progress updates");
        for (int i = 0; i < 300; i++) motion.Advance(.66f, dt);
        float stop = motion.Distance;
        Check(!motion.Advance(.66f, dt) && stop == motion.Distance && stop <= 8.001f, "motion stops without further progress");
        Check(!motion.Advance(.01f, dt) && motion.Distance == 0f && !motion.Advance(.72f, dt),
            "a mid-leg reversal or a large network correction resets without a streak");
        Check(!motion.Advance(float.NaN, dt) && !motion.Advance(.8f, 0f), "invalid progress and pause remain idle");
        Check(Math.Abs(Flight(120, 30) - Flight(30, 30)) < .4f &&
            Math.Abs(Flight(120, 30) - Flight(60, 5)) < 2f, "travel remains consistent across frame and packet rates");

        var route = new TideFlightDust.Motion();
        route.Advance(0f, dt);
        Check(route.BeltProgress(false) == 0f, "the first departure starts clear of rocks");
        for (int i = 1; i <= 100; i++) route.Advance(i / 100f, dt);
        float atNode = route.Distance;
        float beforeBelt = route.BeltProgress(false);
        Check(route.BeltProgress(true) == 1f, "the last arrival still fades out");
        Check(route.Advance(0f, dt) && route.Distance >= atNode && route.Distance - atNode <= 24.001f * dt &&
            route.Intensity > .99f, "a 1 to 0 waypoint rollover keeps motion, brightness and travel distance");
        float afterBelt = route.BeltProgress(true);
        Check(beforeBelt < 1f && afterBelt > 0f && Math.Abs(1f - beforeBelt - afterBelt) < .00001f,
            "both sides of the waypoint retain the same rock density");
        var sparse = new TideFlightDust.Motion();
        sparse.Advance(.90f, dt);
        sparse.Advance(.97f, dt);
        float earlier = sparse.Distance;
        Check(sparse.Advance(.03f, dt) && sparse.Distance > earlier && sparse.Distance - earlier <= 24.001f * dt,
            "a packet skipping the waypoint still advances by a bounded step");
        Check(!sparse.Advance(.85f, dt) && !sparse.Advance(.1f, dt) && sparse.Distance == 0f,
            "a correction too large for a normal waypoint starts with a fresh field");

        var random = new System.Random(13857);
        var motes = new TideFlightDust.Mote[TideFlightDust.Count];
        for (int i = 0; i < motes.Length; i++) motes[i] = new TideFlightDust.Mote(random, i);
        int wraps = 0;
        float minRadius = float.MaxValue;
        for (int frame = 0; frame < 600; frame++)
        {
            foreach (var mote in motes)
            {
                float distance = frame * .35f;
                var point = mote.Position(distance, out float visibility);
                var next = mote.Position(distance + .35f, out float other);
                minRadius = Math.Min(minRadius, MathF.Sqrt(point.x * point.x + point.z * point.z));
                if (Math.Abs(point.y) >= 48f || Math.Abs(point.x) >= 48f || Math.Abs(point.z) >= 48f)
                    throw new InvalidOperationException("outside mesh bounds");
                if (next.y < point.y) continue;
                if (visibility > .01f || other > .01f) throw new InvalidOperationException("visible wrap");
                wraps++;
            }
        }
        Check(wraps > motes.Length && minRadius >= 7.5f, "motes pass down the hull and wrap only after fading clear of the cabin");
        foreach (int zoom in new[] { 0, 10, 30 })
        {
            int seen = 0;
            for (int sample = 0; sample < 100; sample++)
                foreach (var mote in motes)
                {
                    var p = mote.Position(sample * 6f, out float edge);
                    float depth = p.z + zoom;
                    if (edge > .25f && depth > 4f && Math.Abs(p.x) < depth && Math.Abs(p.y) < depth * .55f) seen++;
                }
            Check(seen is > 500 and < 7000, $"sparse field at {zoom} m camera offset, {seen / 100f:F1} motes in the average frustum");
        }

        var fragments = new TideFlightDust.Fragment[TideFlightDust.Fragment.Count];
        int departure = 0, middle = 0, approach = 0;
        float nearest = float.MaxValue, farthest = 0f;
        for (int i = 0; i < fragments.Length; i++)
        {
            var rock = fragments[i] = new TideFlightDust.Fragment(random, i);
            Vector3 arriving = rock.Position(atNode, beforeBelt, out float inBelt);
            Vector3 departing = rock.Position(route.Distance, afterBelt, out float outBelt);
            Vector3 continuous = rock.Position(route.Distance, beforeBelt, out float expected);
            if (Math.Abs(expected - outBelt) > .00001f || Vector3.Distance(continuous, departing) > .00001f ||
                Math.Max(inBelt, outBelt) > .01f && Vector3.Distance(arriving, departing) > .401f)
                throw new InvalidOperationException($"rock {i} at waypoint changed from {inBelt} to {outBelt}, expected {expected}");
            rock.Position(0f, 0f, out float start);
            rock.Position(200f, 1f, out float end);
            if (start != 0f || end != 0f) throw new InvalidOperationException("rock visible at berth");
            rock.Position(40f, .08f, out float early);
            rock.Position(40f, .5f, out float mid);
            rock.Position(40f, .92f, out float late);
            if (early > .01f) departure++;
            if (mid > .01f) middle++;
            if (late > .01f) approach++;
            foreach (var face in rock.Faces)
            {
                if (Vector3.Dot(face.Normal, face.A) <= 0f) throw new InvalidOperationException("degenerate face");
                foreach (var other in rock.Faces)
                    if (Vector3.Dot(face.Normal, other.A - face.A) > .0001f)
                        throw new InvalidOperationException("nonconvex fragment");
            }
            for (int frame = 0; frame < 1200; frame++)
            {
                float distance = frame * .4f;
                Vector3 center = rock.Position(distance, .05f, out float fade);
                Vector3 next = rock.Position(distance + .4f, .05f, out float after);
                if (next.y > center.y && (fade > .001f || after > .001f))
                    throw new InvalidOperationException("a fragment wraps while visible");
                Quaternion rotation = rock.Rotation(distance);
                foreach (var face in rock.Faces)
                {
                    var p = center + rotation * face.A;
                    float radius = MathF.Sqrt(p.x * p.x + p.z * p.z);
                    nearest = Math.Min(nearest, radius);
                    farthest = Math.Max(farthest, radius);
                    if (Math.Abs(p.y) >= 150f || face.A.magnitude > 1.501f)
                        throw new InvalidOperationException("outside mesh bounds");
                }
            }
        }
        Check(departure > middle * 3 && approach == departure && middle > 0, "fragment belts concentrate near both ends and disappear at the berth");
        Check(nearest >= 46f && farthest <= 145f, $"convex fragments stay clear of the hull and orbit camera at {nearest:F1}–{farthest:F1} m");

        var dust = new TideFlightDust();
        dust.Tick(null, default, 0f, false);
        float measured = 0f;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < 360; frame++)
        {
            dust.Tick(null, default, 0f, false);
            motion.Advance(frame / 360f, dt);
            foreach (var mote in motes)
                measured += mote.Position(motion.Distance, out float alpha).y * alpha;
            foreach (var rock in fragments)
                measured += rock.Position(motion.Distance, frame / 360f, out float alpha).y * alpha * rock.Rotation(motion.Distance).w;
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(allocated == 0 && float.IsFinite(measured), "idle ticks, interpolation and 360 frames of particle positions allocate no managed memory");
    }
}
