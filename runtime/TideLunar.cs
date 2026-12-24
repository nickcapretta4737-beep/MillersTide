using System;
using UnityEngine;

namespace MillersTide;

internal static class TideLunar
{
    internal static float WaterLevelAt(Vector3 point) => TideSchedule.SeaLevelAt(point.x);

    // Slow moving channels bend around the islands. The retreat pulls toward the incoming
    // water. After the passage the wake carries swimmers in the opposite direction.
    internal static Vector3 Flow(Vector3 point, TideSchedule.Frame frame)
    {
        double t = TideSchedule.SecondsSinceCrest(frame, point.x);
        if (t < -100d && frame.PassedSeconds + frame.SunsetInterval < TideSchedule.PassageSeconds + 50d)
        {
            // The forecast can advance to tomorrow while today's wake is still near the far shore.
            frame = new TideSchedule.Frame(frame.WorldSeconds, frame.Pass - 1,
                frame.PassedSeconds + frame.SunsetInterval, frame.SunsetInterval);
            t = TideSchedule.SecondsSinceCrest(frame, point.x);
        }
        double time = frame.WorldSeconds;
        double turn = Math.Sin(point.z * 0.018 + point.x * 0.004 + time * 0.009);
        double channel = Math.Sin(point.x * 0.016 - point.z * 0.007 + turn * 1.8);
        double strength = (0.22 + 0.52 * channel * channel) * (0.78 + 0.22 * Math.Cos(time * 0.013));
        double ebb = Math.Clamp((t + 100d) / 38d, 0d, 1d) * Math.Clamp(-t / 13d, 0d, 1d);
        double wake = Math.Clamp(t / 9d, 0d, 1d) * Math.Clamp((50d - t) / 30d, 0d, 1d);
        double pulse = (0.50 + 0.38 * TideSchedule.Pull(frame.Pass)) * (wake - ebb) * frame.Direction;
        double heading = 2.18 * turn + 0.48 * Math.Sin(time * 0.006);
        double along = strength * Math.Cos(heading);
        // Even a quarter-moon withdrawal should turn a channel against its usual direction.
        if (along * pulse < 0d) along *= 1d - 0.65d * (wake + ebb);
        return new Vector3((float)(along + pulse), 0f, (float)(strength * Math.Sin(heading)));
    }

    internal static bool BloomNight(TideSchedule.Frame frame)
    {
        long night = frame.PassedSeconds < TideSchedule.PassageSeconds * 0.5d ? frame.Pass - 1 : frame.Pass;
        return TideSchedule.MoonPhase(night) is 4 or 7;
    }

    // Long tidal ribbons with smaller, independently shifting knots of plankton.
    // Individual sparks still sample the field directly.
    internal static float Bloom(float x, float z, double seconds)
    {
        double u = x * 0.108 - seconds * 0.065;
        double v = z * 0.071 + seconds * 0.031;
        return BloomIntensity(u, v, 1.7 * Math.Sin(v), Math.Cos(v * 3.1 - u * 0.53), Math.Cos(u * 7.7 + v * 8.9));
    }

    // The mesh samples an entire grid at one instant. Expand the two
    // cosines of sums/differences to reuse their factors along each axis.
    internal readonly struct BloomColumn
    {
        internal readonly double U, BandCos, BandSin, KnotCos, KnotSin;
        internal BloomColumn(float x, double seconds)
        {
            U = x * 0.108 - seconds * 0.065;
            BandCos = Math.Cos(U * 0.53);
            BandSin = Math.Sin(U * 0.53);
            KnotCos = Math.Cos(U * 7.7);
            KnotSin = Math.Sin(U * 7.7);
        }
    }

    internal readonly struct BloomRow
    {
        private readonly double v, bend, bandCos, bandSin, knotCos, knotSin;
        internal BloomRow(float z, double seconds)
        {
            v = z * 0.071 + seconds * 0.031;
            bend = 1.7 * Math.Sin(v);
            bandCos = Math.Cos(v * 3.1);
            bandSin = Math.Sin(v * 3.1);
            knotCos = Math.Cos(v * 8.9);
            knotSin = Math.Sin(v * 8.9);
        }

        internal float At(in BloomColumn x) => BloomIntensity(x.U, v, bend,
            bandCos * x.BandCos + bandSin * x.BandSin, x.KnotCos * knotCos - x.KnotSin * knotSin);
    }

    private static float BloomIntensity(double u, double v, double bend, double bandOffset, double knotOffset)
    {
        double band = Math.Sin(u + bend + 0.46 * bandOffset);
        double knot = Math.Sin(4.8 * u + 2.2 * v + knotOffset);
        double amount = Math.Clamp(0.62 * band + 0.21 * knot + 0.30, 0d, 1d);
        return (float)(amount * amount);
    }
}

internal static class TideVents
{
    // Surveyed seabed pairs near each of the five laboratories.
    internal static readonly Vector3[] Sites =
    {
        new(-156,12.577f,-204), new(-210,12.546f,-172),
        new(242,12.702f,-482), new(188,12.608f,-450),
        new(-612,12.593f,562), new(-666,12.530f,594),
        new(-1564,12.608f,-1406), new(-1618,12.577f,-1374),
        new(1152,12.530f,1096), new(1098,12.608f,1128)
    };

    internal static float Heat(Vector3 point)
    {
        if (point.y < 12f || point.y >= TideLunar.WaterLevelAt(point)) return 0f;
        foreach (var vent in Sites)
        {
            float x = point.x - vent.x, z = point.z - vent.z, y = point.y - vent.y;
            if (y < -0.15f || x * x + z * z >= 25f) continue;
            float weight = Math.Clamp(1f - (x * x + z * z) / 25f, 0f, 1f);
            return weight * weight * Math.Clamp(1f - Math.Max(0f, y - 1f) / 5f, 0f, 1f);
        }
        return 0f;
    }
}
