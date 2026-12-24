using UnityEngine;

namespace MillersTide;

internal static class WaveSprayChecks
{
    internal static void Run()
    {
        const int columns = 257;
        const float step = TideWaveLook.HalfWidth * 2f / (columns - 1);
        var mesh = new Vector3[columns * TideWaveLook.RenderRows];
        int samples = 0;
        foreach (float height in new[] { 150f, 210f })
        foreach (float anchor in new[] { -16f * step, 0f, 23f * step })
        {
            for (int i = 0; i < columns; i++)
            {
                float x = i * step - TideWaveLook.HalfWidth;
                var column = TideWaveLook.GetColumn(x + anchor);
                var side = new TideWaveLook.Shoulder(x / TideWaveLook.HalfWidth);
                for (int row = 0; row < TideWaveLook.RenderRows; row++)
                {
                    column.GetRenderPoint(row, height, side, out float y, out float z, out _);
                    mesh[row * columns + i] = new(x, y, z);
                }
            }

            foreach (float sign in new[] { -1f, 1f })
            foreach (float wind in new[] { -1f, 0f, 1f })
            foreach (var band in TideWaveSpray.Bands)
            for (int lane = -30; lane <= 30; lane++)
            for (int tick = 0; tick <= 10; tick++)
            {
                var forward = new Vector3(sign, 0f, 0f);
                var across = new Vector3(0f, 0f, -sign);
                var origin = across * anchor + Vector3.up * TideSchedule.SeaLevel - forward * 138f;
                float x = lane * 78f;
                float age = tick * .1f;
                float variation = TideWaveLook.Noise(lane, band.Row, 79);
                band.Place(mesh, columns, origin, forward, across, x, age, variation, wind,
                    out var center, out var span, out var vertical);
                if (!(vertical.y > 0f) || vertical.x != 0 || vertical.z != 0 || !(span.z * -sign > 0f))
                    throw new Exception("Mist axes lost alignment with crest.");
                if (TideWaveSpray.Visibility(span, span) != 0f ||
                    TideWaveSpray.Visibility(span, forward * 138f) != 1f)
                    throw new Exception("Grazing mist stacked into a line or front-facing mist disappeared.");
                for (int end = -1; end <= 1; end += 2)
                {
                    var point = center - origin + span * (.5f * end);
                    if (point.y - vertical.y * .5f < -64f || point.y + vertical.y * .5f > height + 64f ||
                        sign * point.x < -TideSchedule.WaveTailReach - 16f || Math.Abs(point.z) > TideWaveLook.HalfWidth)
                        throw new Exception("Spray escaped the receding wave culling envelope.");
                    float u = (-sign * point.z + TideWaveLook.HalfWidth) / step;
                    int left = (int)u;
                    int start = band.Row * columns + left;
                    var surface = Vector3.Lerp(mesh[start], mesh[start + 1], u - left);
                    float drift = sign * point.x - surface.z;
                    if (Math.Abs(drift) > 9.01f || !float.IsFinite(drift) || sign * point.x > 21.001f ||
                        band.Row < TideWaveLook.SurfRows && (drift < 0f || drift > 1.51f))
                        throw new Exception($"Spray detached at row {band.Row}, lane {lane}, tick {tick}, depth {point.x * sign}, drift {drift}.");
                }
                // Freeze the billow cycle and advance just the wave one second.
                var advance = forward * (float)TideSchedule.CrestSpeed;
                band.Place(mesh, columns, origin + advance, forward, across, x, age, variation, wind,
                    out var next, out _, out _);
                if ((next - center - advance).sqrMagnitude > 1e-7f)
                    throw new Exception("Mist is not traveling with the wave.");
                samples++;
            }
        }
        Console.WriteLine($"PASS {samples} mist placements across east/west travel, crosswinds, folded ends and grazing views");
    }
}
