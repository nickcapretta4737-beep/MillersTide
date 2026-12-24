using System;

namespace MillersTide;

internal static class TideWaveLook
{
    internal const int TextureWidth = 1024;
    private const int SurfTexels = 64;
    internal const int TextureHeight = 192 + SurfTexels;
    internal const int HighestRow = 12;
    internal const int MeshHighestRow = HighestRow * 2;
    internal const float TextureRepeatMetres = 679f;
    private const float DepthScale = 2.8f;

    // The lower face sweeps back into a hollow before the lip pitches forward over it.
    // Keep the summit on the scheduled impact plane and the rolling lip within 21 m of it.
    private static readonly ProfilePoint[] Profile =
    {
        new(   4.3f, 0.000f, 0.00f, 12, 34, 59),
        new(   2.2f, 0.028f, 0.00f,  9, 25, 48),
        new(  -0.9f, 0.140f, 0.00f,  6, 17, 39),
        new(  -3.4f, 0.310f, 0.00f,  4, 12, 32),
        new(  -4.8f, 0.520f, 0.00f,  3, 10, 28),
        new(  -4.0f, 0.680f, 0.04f,  4, 14, 37),
        new(  -1.6f, 0.800f, 0.16f,  6, 22, 50),
        new(   1.9f, 0.880f, 0.51f,  8, 31, 65),
        new(   4.6f, 0.919f, 0.83f, 11, 43, 78),
        new(   6.2f, 0.948f, 1.00f, 16, 56, 93),
        new(   5.4f, 0.975f, 0.91f, 20, 59, 99),
        new(   2.8f, 0.994f, 0.56f, 22, 56, 97),
        new(   0.0f, 1.000f, 0.00f, 22, 54, 94),
        new(  -3.6f, 0.981f, 0.10f, 18, 46, 85),
        new(  -8.6f, 0.925f, 0.00f, 13, 36, 74),
        new( -17.0f, 0.810f, 0.00f, 10, 30, 65),
        new( -32.0f, 0.640f, 0.00f,  9, 27, 57),
        new( -53.0f, 0.420f, 0.00f,  8, 24, 55),
        new( -79.0f, 0.250f, 0.00f,  8, 24, 48),
        new(-112.0f, 0.120f, 0.00f,  9, 27, 51),
        new(-149.0f, 0.045f, 0.00f, 10, 29, 53),
        new(-191.0f, 0.000f, 0.00f, 11, 30, 54)
    };

    internal static int RowCount => Profile.Length;
    internal static int MeshRowCount => Profile.Length + HighestRow;

    // Additional render rows join the low breaker to the ocean even during
    // drawdown. The physical crest and the timing of its impact stay fixed.
    internal const int SurfRows = 6;
    internal static int RenderRows => SurfRows + MeshRowCount + 1;
    private const float Submerged = -6.5f;
    internal const float HalfWidth = 3600f;

    // Roll the outer shoulders back, bringing the front, crest and wake
    // together below the water. Keep the entire near field at full height.
    internal readonly struct Shoulder
    {
        internal readonly float Scale;
        private readonly float retreat;

        internal Shoulder(float lateralFraction)
        {
            float fold = Smooth(0.46f, 1f, Math.Abs(lateralFraction));
            Scale = 1f - fold;
            retreat = 0.15f * HalfWidth * fold;
        }

        internal float Elevation(float y) => y * Scale + Submerged * (1f - Scale);
        internal float Forward(float z) => z * Scale - retreat;
    }

    internal static float ProfileV(float row) =>
        (0.5f + SurfTexels + row * (TextureHeight - SurfTexels - 1f) / (RowCount - 1)) / TextureHeight;

    internal static float MeshV(int row) => ProfileV(row < MeshHighestRow ? row * 0.5f : row - HighestRow);

    internal static Column GetColumn(float worldLateralMetres)
    {
        float wideSwell = Along(worldLateralMetres / 285f, 19);
        float groupedPeaks = Along(worldLateralMetres / 127f, 73);
        float windRidges = Along(worldLateralMetres / 69f, 101);
        float height = Math.Min(1f, 0.82f + 0.11f * wideSwell + 0.065f * groupedPeaks + 0.025f * windRidges);
        float face = 4.2f * (Along(worldLateralMetres / 182f, 43) - 0.5f);
        float curl = 1.8f * (Along(worldLateralMetres / 102f, 61) - 0.5f);
        float wake = 4f * (Along(worldLateralMetres / 222f, 127) - 0.5f);
        return new Column(height, face, curl, wake);
    }

    internal static void GetTexel(int x, int y, out byte red, out byte green, out byte blue)
    {
        float u = x / (float)TextureWidth;
        float row = Math.Max(0, y - SurfTexels) * (RowCount - 1f) / (TextureHeight - SurfTexels - 1);
        int lower = Math.Min((int)row, RowCount - 2);
        ProfilePoint before = Profile[lower];
        ProfilePoint after = Profile[lower + 1];
        float along = row - lower;

        float swell = TileNoise(u + 0.008f * row, 0.52f * row, 9, 173);
        float crossWater = TileNoise(u - 0.008f * row + swell * 0.018f, 1.12f * row, 31, 227);
        float grain = TileNoise(u + crossWater * 0.007f, 1.7f * row, 89, 271);
        // These ridged, stretched channels run down the face. Broad moving sheets are
        // brighter, with dark grooves and ice-blue scattered light beneath the curling lip.
        float stream = TileNoise(u + 0.021f * swell + 0.0035f * row, 0.19f * row, 57, 701);
        float shear = Smooth(0.17f, 0.84f, 1f - Math.Abs(2f * stream - 1f));
        float exposure = 0.63f + 0.32f * swell + 0.24f * crossWater + 0.19f * shear;
        float glint = Smooth(0.63f, 0.91f, grain) * Smooth(0.37f, 0.77f, crossWater);
        float translucentLip = Smooth(5.6f, 8.55f, row) * (1f - Smooth(10.4f, 12.35f, row));
        float scatter = translucentLip * shear * Smooth(0.25f, 0.78f, crossWater);

        float foam = row < 2f ? SurfFoam(u, (y - SurfTexels) / (float)SurfTexels) : Foam(u, row);
        float foamLight = 0.74f + 0.13f * shear + 0.13f * grain;
        red = Channel(Lerp(Lerp(before.Red, after.Red, along) * exposure + 7f * glint + 7f * scatter, 244f * foamLight, foam));
        green = Channel(Lerp(Lerp(before.Green, after.Green, along) * exposure + 13f * glint + 22f * scatter, 252f * foamLight, foam));
        blue = Channel(Lerp(Lerp(before.Blue, after.Blue, along) * exposure + 18f * glint + 23f * scatter, 255f * foamLight, foam));
    }

    // Broken whitewater fans out over the bow. Distort the fine channels
    // with the larger boils so they do not read as a horizontal stripe.
    private static float SurfFoam(float u, float v)
    {
        float surge = TileNoise(u, v * 1.8f, 22, 811);
        float reach = v + (surge - 0.5f) * 0.38f;
        float band = Smooth(-0.94f, -0.55f, reach) * (1f - Smooth(-0.19f, 0.28f, reach));
        float boil = TileNoise(u + 0.011f * surge, v * 7f, 128, 853);
        float fleck = TileNoise(u + 0.0037f * boil, 23f * v + surge, 395, 859);
        float lace = 1f - Smooth(0.02f, 0.26f, Math.Abs(boil + 0.42f * fleck - 0.72f));
        float froth = Smooth(0.31f, 0.79f, boil * 0.61f + fleck * 0.39f);
        return band * (0.18f + 0.46f * lace + 0.36f * froth);
    }

    private static float Foam(float u, float row)
    {
        if (row <= 5.7f || row >= 15.5f)
            return 0f;

        float roll = TileNoise(u, 0f, 8, 311);
        float breaks = 0.64f * TileNoise(u, 0f, 11, 379) + 0.36f * TileNoise(u, 0f, 29, 421);
        float capRow = 10.25f + (roll - 0.5f) * 1.45f + (breaks - 0.5f) * 0.60f;
        float capDistance = Math.Abs(row - capRow);
        float capWidth = 0.36f + 0.89f * Smooth(0.24f, 0.77f, breaks);
        float bubbles = TileNoise(u + 0.004f * row, 2.2f * row, 76, 479);
        float cap = (1f - Smooth(0.15f, capWidth, capDistance)) *
            Smooth(0.27f, 0.67f, breaks) * (0.89f + 0.18f * bubbles);

        float underLip = Smooth(5.7f, 8.75f, row) * (1f - Smooth(capRow - 0.2f, capRow + 0.3f, row));
        float fall = capRow - row;
        float drift = u + (0.004f + 0.011f * roll) * fall + (roll - 0.4f) * 0.014f * fall * fall;
        float rivulets = TileNoise(drift, 0.26f * row, 49, 521);
        float spill = underLip * Smooth(0.64f, 0.89f, rivulets) * (0.31f + 0.44f * breaks);

        float onTop = Smooth(capRow + 0.1f, capRow + 0.9f, row) * (1f - Smooth(12.8f, 15.5f, row));
        float lace = TileNoise(u - row * 0.013f + 0.02f * roll, 1.1f * row, 39, 569);
        float foamOnBack = onTop * Smooth(0.57f, 0.88f, lace) * (0.30f + 0.34f * breaks);
        return Math.Min(1f, Math.Max(cap, spill) + foamOnBack);
    }

    private static float Along(float x, uint seed)
    {
        int left = (int)Math.Floor(x);
        return Lerp(Noise(left, 0, seed), Noise(left + 1, 0, seed), Ease(x - left));
    }

    private static float TileNoise(float u, float v, int horizontalCells, uint seed)
    {
        float x = u * horizontalCells;
        int left = (int)Math.Floor(x);
        int bottom = (int)Math.Floor(v);
        float h = Ease(x - left);
        float k = Ease(v - bottom);
        int wrappedLeft = left % horizontalCells;
        if (wrappedLeft < 0)
            wrappedLeft += horizontalCells;
        int wrappedRight = (wrappedLeft + 1) % horizontalCells;
        float low = Lerp(Noise(wrappedLeft, bottom, seed), Noise(wrappedRight, bottom, seed), h);
        float high = Lerp(Noise(wrappedLeft, bottom + 1, seed), Noise(wrappedRight, bottom + 1, seed), h);
        return Lerp(low, high, k);
    }

    internal static float Noise(int x, int y, uint seed)
    {
        unchecked
        {
            uint bits = (uint)x * 0x9e3779b9u ^ (uint)y * 0x85ebca6bu ^ seed;
            bits = (bits ^ (bits >> 16)) * 0x7feb352du;
            bits = (bits ^ (bits >> 15)) * 0x846ca68bu;
            return ((bits ^ (bits >> 16)) >> 8) / 16777215f;
        }
    }

    private static float Lerp(float first, float last, float t) => first + (last - first) * t;
    private static float Ease(float t) => t * t * (3f - 2f * t);
    private static float Smooth(float first, float last, float value) =>
        Ease(Math.Max(0f, Math.Min(1f, (value - first) / (last - first))));
    private static byte Channel(float value) => (byte)Math.Round(Math.Max(0f, Math.Min(255f, value)));

    internal readonly struct Column
    {
        private readonly float height;
        private readonly float face;
        private readonly float curl;
        private readonly float wake;

        internal Column(float height, float face, float curl, float wake)
        {
            this.height = height;
            this.face = face;
            this.curl = curl;
            this.wake = wake;
        }

        internal void GetPoint(int row, out float heightFraction, out float depthMetres)
        {
            ProfilePoint point = Profile[row];
            // Broad, world-anchored bows across the hollow taper toward the foot and lip.
            float faceWeight = row < HighestRow
                ? (0.25f + 0.75f * Smooth(0f, 0.42f, point.Height)) * (1f - Smooth(0.57f, 0.92f, point.Height))
                : 0f;
            float wakeWeight = point.Height * (1f - point.Height);
            heightFraction = point.Height * height;
            depthMetres = (point.Depth + face * faceWeight + curl * point.Curl + wake * wakeWeight) * DepthScale;
        }

        // Subdivide only the steep face. Mist, foam and the summit retain their authored anchors.
        internal void GetMeshPoint(int row, out float heightFraction, out float depthMetres)
        {
            if (row >= MeshHighestRow || (row & 1) == 0)
            {
                GetPoint(row >= MeshHighestRow ? row - HighestRow : row / 2, out heightFraction, out depthMetres);
                return;
            }

            int i = row / 2;
            GetPoint(i, out float h1, out float d1);
            GetPoint(i + 1, out float h2, out float d2);
            GetPoint(i + 2, out float h3, out float d3);
            float h0 = 2f * h1 - h2, d0 = 2f * d1 - d2;
            if (i > 0) GetPoint(i - 1, out h0, out d0);
            heightFraction = Midpoint(h0, h1, h2, h3);
            depthMetres = Midpoint(d0, d1, d2, d3);
        }

        internal void GetRenderPoint(int row, float crestHeight, in Shoulder side,
            out float y, out float z, out float v, float wakeScale = 1f)
        {
            int body = row - SurfRows;
            float bow = 2.1f + 0.24f * wake + 0.18f * curl;
            if (body < 0)
            {
                GetPoint(0, out _, out float foot);
                // Round off the front under the foamy shoulder. Maximum reach
                // is 20.82 m, inside the room-cut and exposure query bounds.
                (float rise, float ahead, float uv) = row switch
                {
                    0 => (Submerged, 7.3f, 0f),
                    1 => (-1.3f, 7.2f, 0.14f),
                    2 => (0f, 6.8f, 0.31f),
                    3 => (0.43f * bow, 5.9f, 0.47f),
                    4 => (0.78f * bow, 4.5f, 0.65f),
                    _ => (0.96f * bow, 2.5f, 0.82f)
                };
                y = rise;
                z = foot + ahead;
                v = (0.5f + SurfTexels * uv) / TextureHeight;
            }
            else if (body == MeshRowCount)
            {
                y = Submerged;
                z = -541f;
                v = MeshV(MeshRowCount - 1);
            }
            else
            {
                GetMeshPoint(body, out float fraction, out z);
                y = fraction * crestHeight;
                if (body < 4) y += bow * (1f - Smooth(0f, 4f, body));
                v = MeshV(body);
            }
            y = side.Elevation(y);
            z = side.Forward(body > MeshHighestRow ? z * wakeScale : z);
        }

        // Monotone cubic interpolation keeps even the strongest curl inside its endpoints.
        private static float Midpoint(float a, float b, float c, float d)
        {
            static float Slope(float x, float y) => x * y <= 0f ? 0f : 2f * x * y / (x + y);
            return 0.5f * (b + c) + 0.125f * (Slope(b - a, c - b) - Slope(c - b, d - c));
        }
    }

    private readonly struct ProfilePoint
    {
        internal readonly float Depth;
        internal readonly float Height;
        internal readonly float Curl;
        internal readonly byte Red;
        internal readonly byte Green;
        internal readonly byte Blue;

        internal ProfilePoint(float depth, float height, float curl, byte red, byte green, byte blue)
        {
            Depth = depth;
            Height = height;
            Curl = curl;
            Red = red;
            Green = green;
            Blue = blue;
        }
    }
}
