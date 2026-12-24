using System;
using MillersTide;

internal static class WaveProfileChecks
{
    internal static void Run()
    {
        const int top = TideWaveLook.MeshHighestRow;
        var height = new float[TideWaveLook.MeshRowCount];
        var depth = new float[height.Length];
        float smallestBend = float.PositiveInfinity;
        float leastOverhang = float.PositiveInfinity;
        float furthest = 0f;
        for (int lateral = -9300; lateral <= 9300; lateral += 3)
        {
            var column = TideWaveLook.GetColumn(lateral);
            for (int row = 0; row < height.Length; row++)
            {
                column.GetMeshPoint(row, out height[row], out depth[row]);
                if (height[row] is < 0f or > 1f || !float.IsFinite(height[row] + depth[row]) ||
                    depth[row] < -TideSchedule.WaveTailReach || depth[row] > 21f)
                    throw new Exception("The wave exceeded the forecast or room clipping envelope.");
                if (row > 0 && ((row <= top ? height[row] <= height[row - 1] : height[row] >= height[row - 1]) ||
                    TideWaveLook.MeshV(row) <= TideWaveLook.MeshV(row - 1)))
                    throw new Exception("The surface or its texture folded over.");
                if (row >= top || row % 2 == 0)
                {
                    int anchor = row >= top ? row - TideWaveLook.HighestRow : row / 2;
                    column.GetPoint(anchor, out float h, out float d);
                    if (height[row] != h || depth[row] != d || TideWaveLook.MeshV(row) != TideWaveLook.ProfileV(anchor))
                        throw new Exception("The mesh no longer lines up with its spray and foam.");
                }
            }
            if (height[0] != 0f || height[^1] != 0f || depth[top] != 0f || depth[^1] != -191f * 2.8f)
                throw new Exception("The sea, timed crest or trailing edge moved.");

            var shoulder = new TideWaveLook.Shoulder(0f);
            for (int row = 0; row < TideWaveLook.RenderRows; row++)
            {
                column.GetRenderPoint(row, 300f, shoulder, out float h, out float z, out float uv);
                column.GetRenderPoint(row, 300f, shoulder, out float kingH, out float kingZ, out float kingUv, 2f);
                float scale = row > TideWaveLook.SurfRows + top ? 2f : 1f;
                if (kingH != h || kingZ != z * scale || kingUv != uv ||
                    kingZ < -TideSchedule.MaximumTailReach || kingZ > 21f)
                    throw new Exception("King Tide moved the front or missed the extended wake.");
            }

            float hollow = 0f, lip = 0f;
            for (int row = 0; row < top; row++)
            {
                hollow = Math.Min(hollow, depth[row]);
                lip = Math.Max(lip, depth[row]);
                // Check the back of the wave at the same elevation as each point of its face.
                int back = top + 1;
                while (height[back] > height[row]) back++;
                float t = (height[row] - height[back]) / (height[back - 1] - height[back]);
                if (depth[row] <= depth[back] + t * (depth[back - 1] - depth[back]))
                    throw new Exception("A hollow crossed the trailing slope.");
            }
            smallestBend = Math.Min(smallestBend, lip - hollow);
            leastOverhang = Math.Min(leastOverhang, lip - depth[0]);
            furthest = Math.Max(furthest, lip);
        }
        if (smallestBend < 19f || leastOverhang < 0.5f)
            throw new Exception("The crest needs to reach forward over the hollow and the foot.");
        Console.WriteLine($"PASS 6,201 wave profiles, minimum curl {smallestBend:F1} m, maximum reach {furthest:F1} m.");
        CheckBreaker();
    }

    private static void CheckBreaker()
    {
        const int summit = TideWaveLook.SurfRows + TideWaveLook.MeshHighestRow;
        var flat = new TideWaveLook.Shoulder(0f);
        foreach (float height in new[] { 150f, 180f, 210f })
        {
            for (int x = -9300; x <= 9300; x += 3)
            {
                var shape = TideWaveLook.GetColumn(x);
                float lastY = float.NegativeInfinity, lastV = 0f;
                for (int i = 0; i < TideWaveLook.RenderRows; i++)
                {
                    shape.GetRenderPoint(i, height, flat, out float y, out float z, out float v);
                    if (!float.IsFinite(y + z + v) || z < -TideSchedule.WaveTailReach || z > 21f ||
                        v < lastV || v > 1f || (i <= summit ? y <= lastY : y >= lastY))
                        throw new Exception($"Invalid breaking surface at x={x}, row={i}");
                    if ((i == 0 || i == TideWaveLook.RenderRows - 1) && y > -5f ||
                        i == TideWaveLook.SurfRows && y < 1.4f || i == summit && z != 0f)
                        throw new Exception("Gap at the foot, missing bow or changed impact timing.");
                    lastY = y;
                    lastV = v;
                }
            }

            foreach (int sign in new[] { -1, 1 })
            {
                float previous = 1f;
                for (int i = 0; i <= 128; i++)
                {
                    float u = sign * i / 128f;
                    var side = new TideWaveLook.Shoulder(u);
                    if (side.Scale > previous || previous - side.Scale > .023f || i < 58 && side.Scale != 1f ||
                        i == 96 && (side.Scale > .5f || side.Forward(0f) > -250f))
                        throw new Exception("Stepped or missing horizon fold.");
                    previous = side.Scale;
                    var shape = TideWaveLook.GetColumn(u * TideWaveLook.HalfWidth);
                    shape.GetRenderPoint(summit, height, side, out float y, out float z, out _);
                    // Project the silhouette against a trough from beach and airborne viewpoints.
                    foreach (float eye in new[] { 2f, 280f })
                    {
                        float distance = MathF.Sqrt(MathF.Pow(u * TideWaveLook.HalfWidth, 2) + MathF.Pow(2700f - z, 2));
                        if (i >= 124 && MathF.Atan2(y - eye, distance) > MathF.Atan2(-4.5f - eye, distance))
                            throw new Exception("An exposed end cap is visible above a trough.");
                    }
                }
            }
        }
        int light = 0, dark = 0;
        for (int x = 0; x < TideWaveLook.TextureWidth; x++)
        {
            TideWaveLook.GetTexel(x, 36, out byte r, out _, out byte b);
            if (r > 145) light++;
            if (r < 93) dark++;
            if (b < r) throw new Exception("Unexpected warm foam.");
        }
        if (light < 50 || dark < 50) throw new Exception("Missing broken whitewater.");
        Console.WriteLine("PASS submerged seams, bow foam, timing, both shoulders and beach/flight sight lines.");
    }
}
