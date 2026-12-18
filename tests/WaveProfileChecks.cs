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
    }
}
