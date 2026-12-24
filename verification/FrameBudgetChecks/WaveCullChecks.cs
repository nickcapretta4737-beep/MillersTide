using MillersTide;
using UnityEngine;

internal static class WaveCullChecks
{
    internal static void Run()
    {
        const int columns = 257;
        const float sea = -3f, height = 210f, halfWidth = TideWaveLook.HalfWidth;
        var points = new Vector3[columns * TideWaveLook.RenderRows];
        var output = new Vector3[points.Length];
        float minY = 0, minZ = 0, maxY = 0, maxZ = 0;
        for (int i = 0; i < columns; i++)
        {
            float x = (i - columns / 2) * (2f * halfWidth / (columns - 1));
            var column = TideWaveLook.GetColumn(x);
            var shoulder = new TideWaveLook.Shoulder(x / halfWidth);
            for (int row = 0; row < TideWaveLook.RenderRows; row++)
            {
                column.GetRenderPoint(row, height, shoulder, out float y, out float z, out _);
                points[row * columns + i] = new(x, y, z);
                minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                minZ = Math.Min(minZ, z); maxZ = Math.Max(maxZ, z);
            }
        }
        var bounds = new Bounds(new(0, .5f * (minY + maxY), .5f * (minZ + maxZ)),
            new(halfWidth, .5f * (maxY - minY), .5f * (maxZ - minZ)));
        if (minY < -64 || maxY > height + 64 || minZ < -558 || maxZ > 32)
            throw new Exception("The wave outgrew the culling envelope");

        // Put a real crest point just inside each corner of a rolled, shifted
        // frustum. Test both camera handednesses and opposite travel directions.
        static Vector3 Unit(Vector3 p) => p * (1f / MathF.Sqrt(Vector3.Dot(p, p)));
        foreach (float sign in new[] { -1f, 1f })
        foreach (float hand in new[] { -1f, 1f })
        foreach (float x in new[] { -1.24f, 1.24f })
        foreach (float y in new[] { -.69f, .69f })
        for (int i = 0; i < points.Length; i += 17)
        {
            Vector3 forward = new(sign, 0, 0), p = points[i];
            Vector3 target = Unit(new(sign * (2300 + p.z), p.y + sea, -sign * p.x));
            Vector3 axis = Unit(Vector3.Cross(Vector3.up, target));
            Vector3 vertical = Vector3.Cross(target, axis);
            Vector3 right = (axis * .8f + vertical * .6f) * hand;
            Vector3 up = vertical * .8f - axis * .6f;
            Vector3 origin = target - right * x - up * y;
            Vector3 Ray(float u, float v) => Unit(origin + right * u + up * v);
            if (TideMistCulling.OutsideWave(forward, 2300, sea, height,
                Ray(-1.25f,-.7f), Ray(1.25f,-.7f), Ray(-1.25f,.7f), Ray(1.25f,.7f)))
                throw new Exception("Lost a visible crest in a shifted, rolled camera");
        }

        // Sweep 16:9 perspective views with a 70-degree vertical FOV and a
        // 1 km clip. Count only calls the original bounds test would project.
        float v = MathF.Tan(35f * MathF.PI / 180f), h = v * 16f / 9f;
        int views = 0, original = 0, skipped = 0, uploads = 0;
        foreach (float sign in new[] { -1f, 1f })
        foreach (float distance in new[] { 875f, 910f, 1600f, 2300f, 2800f })
        for (int yaw = 0; yaw < 360; yaw += 5)
        for (int pitch = -80; pitch <= 80; pitch += 10)
        {
            var forward = new Vector3(sign, 0, 0);
            float az = yaw * MathF.PI / 180f, el = pitch * MathF.PI / 180f;
            Vector3 view = new(MathF.Cos(az) * MathF.Cos(el), MathF.Sin(el), MathF.Sin(az) * MathF.Cos(el));
            Vector3 right = new(MathF.Sin(az), 0, -MathF.Cos(az)), up = Vector3.Cross(view, right);
            Vector3 a = view - right*h - up*v, b = view + right*h - up*v;
            Vector3 c = view - right*h + up*v, d = view + right*h + up*v;
            bool hidden = TideMistCulling.OutsideWave(forward, distance, sea, height, a, b, c, d);
            views++;
            if (distance <= 900)
            {
                if (hidden) throw new Exception("Skipped local foam before it cleared");
                continue;
            }
            if (TideMistCulling.LookingAway(forward, a, b, c, d)) continue;
            Vector3 eye = new(0, -sea, -distance), localView = new(-sign * view.z, view.y, sign * view.x);
            bool project = TideWaveDepth.MayExceed(bounds, eye, localView, 900);
            if (project) original++;
            if (!hidden) continue;

            // Independent camera-space test. One plane must exclude the
            // entire box, including drift, anchor error and tall spray.
            int outside = 15;
            foreach (float along in new[] { distance - 558f, distance + 32f })
            foreach (float y in new[] { sea - 64f, sea + height + 64f })
            foreach (float side in new[] { -3616f, 3616f })
            {
                Vector3 p = new(sign * along, y, side);
                float x = Vector3.Dot(p, right), z = Vector3.Dot(p, view), dy = Vector3.Dot(p, up);
                if (x >= -h*z) outside &= ~1;
                if (x <= h*z) outside &= ~2;
                if (dy >= -v*z) outside &= ~4;
                if (dy <= v*z) outside &= ~8;
            }
            if (outside == 0) throw new Exception($"Culled a grazing wave at {yaw}, {pitch}, {distance}");
            if (!project) continue;
            skipped++;
            if (TideWaveDepth.Project(points, output, eye, localView, 900, 990)) uploads++;
        }
        if (skipped < 100 || uploads < 100) throw new Exception("Offscreen wave projection savings missing");
        Console.WriteLine($"PASS {views} camera views, saved {skipped}/{original} projections " +
            $"({skipped * points.Length} vertex tests) and {uploads} projected uploads");
    }
}
