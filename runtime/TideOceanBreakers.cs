using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MillersTide;

internal sealed class TideOceanBreakers
{
    private const int Rows = 5;
    private const int VerticesPerRibbon = 2 * Rows;
    private const int IndicesPerRibbon = 6 * (Rows - 1);
    private const int MaximumRibbons = 576;
    private const float CrestFadeStart = 24f;
    private const float CrestFadeEnd = 37f;
    private const float RunupRange = 1.85f;
    private const float RunupRise = 0.19f;
    private const float SwashStart = -0.37f;
    internal const int FoamResolution = 128;

    private readonly List<SurfaceTriangle> breakerCells = new();
    private readonly List<Segment> shore = new();
    private readonly Vector3[] positions = new Vector3[MaximumRibbons * VerticesPerRibbon];
    private readonly Vector2[] foamUvs = new Vector2[MaximumRibbons * VerticesPerRibbon];
    private readonly Color32[] colors = new Color32[MaximumRibbons * VerticesPerRibbon];
    private readonly int[] indices = new int[MaximumRibbons * IndicesPerRibbon];
    private static readonly Vector3[] lip =
    {
        // Across-face offset, relative height, opacity. The raised crest folds over the wave face.
        new(-0.45f, 0.76f, 0f), new(0f, 0.99f, 0.30f), new(0.40f, 1.13f, 0.97f),
        new(0.63f, 0.84f, 0.76f), new(0.49f, 0.46f, 0f)
    };
    private static readonly Vector2[] wash =
    {
        // Position across the wash, opacity.
        new(0f, 0f), new(0.48f, 0.15f), new(0.81f, 0.28f), new(0.94f, 0.73f), new(1f, 0f)
    };

    private bool[] roomQuads;
    private bool[] cappedCorners;
    private float[] depths;
    private Vector3[] waterVertices;
    private int side;
    private int halfWidth;
    private TideOceanNearMesh.SurfaceAxis columns, rows;
    private int ribbonCount;
    private int firstLip;
    private float nightGlow;
    private int uploadedRibbonCount;
    private Vector2Int textureAnchor;
    private float texturePhase;

    private readonly record struct Point(Vector2 Position, Vector2 Landward, float Depth, float Phase, float Height,
        float Breaking, float Slope, float Turbulence);
    private readonly record struct Segment(Point A, Point B);
    private readonly record struct SurfaceTriangle(Point A, Point B, Point C);

    internal TideOceanBreakers()
    {
        for (int ribbon = 0; ribbon < MaximumRibbons; ribbon++)
        {
            for (int row = 0; row < Rows - 1; row++)
            {
                int first = ribbon * VerticesPerRibbon + row * 2;
                int index = ribbon * IndicesPerRibbon + row * 6;
                indices[index] = first;
                indices[index + 1] = first + 2;
                indices[index + 2] = first + 1;
                indices[index + 3] = first + 1;
                indices[index + 4] = first + 2;
                indices[index + 5] = first + 3;
            }
        }
    }

    internal void Cache(Vector2Int anchor, Vector3[] surface, TideSurfProfile[] profiles, float[] surfaceDepth,
        float[] shoreDistances, bool[] connected, bool[] flat, bool[] capped, bool[] omitted, int samplesAcross,
        TideOceanNearMesh.SurfaceAxis columnAxis, TideOceanNearMesh.SurfaceAxis rowAxis, int extent)
    {
        breakerCells.Clear();
        shore.Clear();
        depths = surfaceDepth;
        waterVertices = surface;
        roomQuads = omitted;
        cappedCorners = capped;
        side = samplesAcross;
        columns = columnAxis;
        rows = rowAxis;
        halfWidth = extent;
        textureAnchor = anchor;

        for (int z = 0; z < side - 1; z++)
        {
            for (int x = 0; x < side - 1; x++)
            {
                int a = z * side + x;
                int b = a + 1;
                int c = a + side;
                int d = c + 1;
                if (omitted[z * (side - 1) + x] || capped[a] || capped[b] || capped[c] || capped[d])
                    continue;
                bool breakHere = !flat[a] && !flat[b] && !flat[c] && !flat[d] &&
                    (CanBreak(profiles[a]) || CanBreak(profiles[b]) || CanBreak(profiles[c]) || CanBreak(profiles[d]));
                bool atWaterline = (depths[a] <= 0f || depths[b] <= 0f || depths[c] <= 0f || depths[d] <= 0f) &&
                    (Wet(a, connected) || Wet(b, connected) || Wet(c, connected) || Wet(d, connected));
                if (!breakHere && !atWaterline)
                    continue;

                Point p = MakePoint(a, profiles, shoreDistances);
                Point q = MakePoint(b, profiles, shoreDistances);
                Point r = MakePoint(c, profiles, shoreDistances);
                Point s = MakePoint(d, profiles, shoreDistances);
                if (breakHere)
                {
                    breakerCells.Add(new SurfaceTriangle(p, q, r));
                    breakerCells.Add(new SurfaceTriangle(q, s, r));
                }
                if (atWaterline)
                {
                    CacheSwash(p, q, r, Wet(a, connected), Wet(b, connected), Wet(c, connected), anchor);
                    CacheSwash(q, s, r, Wet(b, connected), Wet(d, connected), Wet(c, connected), anchor);
                }
            }
        }
    }

    private bool Wet(int index, bool[] connected) => connected[index] && depths[index] > 0f;

    private static bool CanBreak(TideSurfProfile profile) => profile.Breaking > 0.035f && profile.Amplitude > 0.07f;

    private Point MakePoint(int index, TideSurfProfile[] profiles, float[] shoreDistances)
    {
        int column = index % side;
        int row = index / side;
        int left = column > 0 ? index - 1 : index;
        int right = column + 1 < side ? index + 1 : index;
        int back = row > 0 ? index - side : index;
        int front = row + 1 < side ? index + side : index;
        float spanX = waterVertices[right].x - waterVertices[left].x;
        float spanZ = waterVertices[front].z - waterVertices[back].z;
        var coastDirection = new Vector2((shoreDistances[left] - shoreDistances[right]) / spanX,
            (shoreDistances[back] - shoreDistances[front]) / spanZ);
        var slopeDirection = new Vector2((depths[left] - depths[right]) / spanX, (depths[back] - depths[front]) / spanZ);
        // The usual 0.2 m change over two 1.25 m steps, expressed per metre.
        const float minimumGradient = 0.08f;
        Vector2 landward = coastDirection.sqrMagnitude > minimumGradient * minimumGradient
            ? coastDirection.normalized : slopeDirection.normalized;
        Vector3 vertex = waterVertices[index];
        TideSurfProfile profile = profiles[index];
        float x = textureAnchor.x + vertex.x;
        float z = textureAnchor.y + vertex.z;
        // Slowly changing clumps of whitewater keep long waves uneven without moving the crest.
        float turbulence = 0.55f + 0.28f * Mathf.Sin(0.52f * x + 0.29f * z) +
            0.17f * Mathf.Sin(1.18f * x - 0.74f * z);
        return new Point(new Vector2(vertex.x, vertex.z), landward, depths[index], profile.Phase,
            profile.Amplitude * profile.ShoreBlend, profile.Breaking, Mathf.Max(0f, Vector2.Dot(landward, slopeDirection)),
            turbulence);
    }

    private void CacheSwash(Point a, Point b, Point c, bool wetA, bool wetB, bool wetC, Vector2Int anchor)
    {
        if (!(wetA || wetB || wetC) || !TryContour(a, b, c, a.Depth, b.Depth, c.Depth, out Segment line))
            return;
        shore.Add(new Segment(SwashPoint(line.A, anchor), SwashPoint(line.B, anchor)));
    }

    private static Point SwashPoint(Point point, Vector2Int anchor) => point with
    {
        Phase = TideSurfProfile.At(0f, 0f, point.Position.x + anchor.x, point.Position.y + anchor.y).Phase
    };

    private static bool TryContour(Point a, Point b, Point c, float valueA, float valueB, float valueC, out Segment line)
    {
        line = default;
        bool sideA = valueA > 0f;
        bool sideB = valueB > 0f;
        bool sideC = valueC > 0f;
        if (sideA == sideB && sideB == sideC)
            return false;

        // Visit the same edges regardless of which corner is on the raised side of the contour.
        Point first = sideA != sideB ? Along(a, b, valueA, valueB) : Along(b, c, valueB, valueC);
        Point second = sideA != sideC ? Along(a, c, valueA, valueC) : Along(b, c, valueB, valueC);
        if ((first.Position - second.Position).sqrMagnitude < 0.000004f)
            return false;
        line = new Segment(first, second);
        return true;
    }

    private static Point Along(Point a, Point b, float valueA, float valueB)
    {
        float t = valueA / (valueA - valueB);
        return new Point(a.Position + (b.Position - a.Position) * t, (a.Landward + (b.Landward - a.Landward) * t).normalized,
            Mathf.Lerp(a.Depth, b.Depth, t), Mathf.Lerp(a.Phase, b.Phase, t), Mathf.Lerp(a.Height, b.Height, t),
            Mathf.Lerp(a.Breaking, b.Breaking, t), Mathf.Lerp(a.Slope, b.Slope, t),
            Mathf.Lerp(a.Turbulence, b.Turbulence, t));
    }

    // Fade ordinary foam only after sunset. The plankton color is added later.
    internal static float FoamLight(float daylight, float baseLight) =>
        Mathf.Lerp(baseLight, 1f, daylight) * Mathf.Lerp(0.24f, 1f, TideOceanPattern.Smooth(0f, 0.25f, daylight));

    internal bool Animate(Mesh mesh, Vector3 observer, float cycles, float strength, float daylight, float altitudeFade,
        float plankton)
    {
        ribbonCount = firstLip = 0;
        nightGlow = plankton;
        texturePhase = cycles;
        var eye = new Vector2(observer.x, observer.z);
        float light = FoamLight(daylight, 0.38f);
        if (altitudeFade > 0.003f && strength > 0.003f)
        {
            DrawSwash(eye, cycles, strength, light, altitudeFade);
            firstLip = ribbonCount;
            foreach (SurfaceTriangle cell in breakerCells)
            {
                if (ribbonCount == MaximumRibbons)
                    break;
                float crest = Mathf.CeilToInt(Mathf.Min(cell.A.Phase, Mathf.Min(cell.B.Phase, cell.C.Phase)) + cycles) - cycles;
                if (TryContour(cell.A, cell.B, cell.C, cell.A.Phase - crest, cell.B.Phase - crest, cell.C.Phase - crest,
                        out Segment segment))
                    DrawLip(segment, eye, strength, light, altitudeFade);
            }
        }

        if (ribbonCount == 0)
            return false;
        bool indicesChanged = ribbonCount != uploadedRibbonCount;
        if (indicesChanged && ribbonCount < uploadedRibbonCount)
            mesh.SetTriangles(Array.Empty<int>(), 0, calculateBounds: false);
        mesh.SetVertices(positions, 0, ribbonCount * VerticesPerRibbon, MeshUpdateFlags.DontRecalculateBounds);
        if (indicesChanged)
            mesh.SetTriangles(indices, 0, ribbonCount * IndicesPerRibbon, 0, calculateBounds: false);
        mesh.SetUVs(0, foamUvs, 0, ribbonCount * VerticesPerRibbon);
        mesh.SetColors(colors, 0, ribbonCount * VerticesPerRibbon);
        mesh.bounds = new Bounds(Vector3.zero, new Vector3(halfWidth * 2f, 2.2f * TideSurfProfile.MaximumCrest, halfWidth * 2f));
        uploadedRibbonCount = ribbonCount;
        return true;
    }

    // Sample only the folded, wet lips drawn this frame. Swash ribbons can
    // run up dry sand and must never leave plankton behind on the beach.
    internal bool TrySampleLip(System.Random random, out Vector3 point)
    {
        point = default;
        if (firstLip >= ribbonCount)
            return false;
        int index = random.Next(firstLip, ribbonCount) * VerticesPerRibbon + 4;
        float along = (float)random.NextDouble();
        if (Mathf.Lerp(colors[index].a, colors[index + 1].a, along) < 65f)
            return false;
        point = new Vector3(textureAnchor.x, 0f, textureAnchor.y) +
            Vector3.Lerp(positions[index], positions[index + 1], along);
        return true;
    }

    private void DrawLip(Segment segment, Vector2 eye, float strength, float light, float altitudeFade)
    {
        Point a = segment.A;
        Point b = segment.B;
        float fadeA = LipOpacity(a, eye, altitudeFade);
        float fadeB = LipOpacity(b, eye, altitudeFade);
        if (fadeA + fadeB < 0.008f || CrossesRoom(a, b, 0.67f))
            return;

        int index = ribbonCount++ * VerticesPerRibbon;
        for (int row = 0; row < Rows; row++)
        {
            Vector3 form = lip[row];
            WriteLip(index++, a, form, strength, fadeA, light, row);
            WriteLip(index++, b, form, strength, fadeB, light, row);
        }
    }

    private static float LipOpacity(Point point, Vector2 eye, float altitudeFade) =>
        NearFade(point.Position, eye) * altitudeFade * point.Breaking * TideOceanPattern.Smooth(0.06f, 0.28f, point.Height) *
        TideOceanPattern.Smooth(0.05f, 0.24f, point.Depth) * Mathf.Lerp(0.68f, 1f, point.Turbulence);

    private void WriteLip(int index, Point point, Vector3 row, float strength, float fade, float light, int rowIndex)
    {
        float height = point.Height * strength;
        float curl = (0.13f + 0.82f * height) * Mathf.Lerp(0.80f, 1.15f, point.Turbulence);
        Vector2 position = point.Position + point.Landward * (row.x * curl);
        GetSurface(position, out _, out float water);
        bool outerRow = rowIndex == 0 || rowIndex == Rows - 1;
        float elevation = (outerRow ? water : Mathf.Max(water, height * row.y)) + 0.012f;
        elevation = Mathf.Min(TideSurfProfile.MaximumCrest, elevation);
        Color32 color = rowIndex <= 1 ? Color(93, 168, 178, light, row.z * fade) : Color(237, 248, 245, light, row.z * fade);
        if (nightGlow > 0f && row.z > 0f && point.Depth > 0.1f)
        {
            // The thin face below the white cap brightens most where it folds.
            float glow = nightGlow * point.Breaking * Mathf.Lerp(0.38f, 0.86f, point.Turbulence);
            color = Color32.Lerp(color, new Color32(28, 165, 255, color.a), rowIndex == 2 ? glow * 0.64f : glow);
        }
        WriteFoamVertex(index, position, elevation, color);
    }

    private void DrawSwash(Vector2 eye, float cycles, float strength, float light, float altitudeFade)
    {
        foreach (Segment segment in shore)
        {
            if (ribbonCount == MaximumRibbons)
                return;
            Point a = segment.A;
            Point b = segment.B;
            (float reachA, float opacityA) = AdvanceSwash(a, eye, cycles, strength, altitudeFade);
            (float reachB, float opacityB) = AdvanceSwash(b, eye, cycles, strength, altitudeFade);
            if (opacityA + opacityB < 0.008f || CrossesRoom(a, b, Mathf.Max(reachA, reachB), SwashStart))
                continue;

            int index = ribbonCount++ * VerticesPerRibbon;
            for (int row = 0; row < Rows; row++)
            {
                WriteSwash(index++, a, wash[row], reachA, opacityA, light);
                WriteSwash(index++, b, wash[row], reachB, opacityB, light);
            }
        }
    }

    private static (float Reach, float Opacity) AdvanceSwash(Point point, Vector2 eye, float cycles, float strength, float altitudeFade)
    {
        float age = Mathf.Repeat(point.Phase + cycles + 0.025f, 1f);
        float runup = TideOceanPattern.Smooth(0f, 0.24f, age) * (1f - TideOceanPattern.Smooth(0.27f, 0.78f, age));
        float maximum = Mathf.Min(RunupRange, RunupRise / Mathf.Max(0.055f, point.Slope));
        float slopeFade = 1f - TideOceanPattern.Smooth(0.33f, 0.65f, point.Slope);
        float opacity = slopeFade * NearFade(point.Position, eye) * altitudeFade * strength *
            TideOceanPattern.Smooth(0f, 0.17f, age) * (1f - TideOceanPattern.Smooth(0.48f, 0.80f, age));
        return (maximum * runup * strength, opacity);
    }

    private void WriteSwash(int index, Point point, Vector2 stripe, float reach, float opacity, float light)
    {
        float offset = Mathf.Lerp(SwashStart, reach, stripe.x);
        Vector2 position = point.Position + point.Landward * offset;
        GetSurface(position, out float bed, out float water);
        float elevation = Mathf.Min(TideSurfProfile.MaximumCrest, Mathf.Max(bed, water) + 0.022f);
        float shallow = 1f - TideOceanPattern.Smooth(0.20f, 0.31f, bed);
        float alpha = stripe.y * opacity * shallow * Mathf.Lerp(0.62f, 1f, point.Turbulence);
        Color32 color = stripe.x <= 0.81f ? Color(162, 199, 193, light, alpha) : Color(228, 244, 240, light, alpha);
        WriteFoamVertex(index, position, elevation, color);
    }

    private void WriteFoamVertex(int index, Vector2 position, float elevation, Color32 color)
    {
        positions[index] = new Vector3(position.x, elevation, position.y);
        // World-aligned coordinates keep neighboring ribbons continuous across an anchor shift.
        float x = textureAnchor.x + position.x;
        float z = textureAnchor.y + position.y;
        foamUvs[index] = new Vector2(0.24f * x + 0.17f * z - texturePhase,
            0.29f * z - 0.13f * x + 0.45f * elevation);
        colors[index] = color;
    }

    private bool CrossesRoom(Point a, Point b, float forwardReach, float backReach = -0.36f)
    {
        Vector2 endA = a.Position + a.Landward * forwardReach;
        Vector2 endB = b.Position + b.Landward * forwardReach;
        return RoomAt(a.Position) || RoomAt(b.Position) || RoomAt((a.Position + b.Position) * 0.5f) ||
            RoomAt(endA) || RoomAt(endB) || RoomAt((endA + endB) * 0.5f) ||
            RoomAt((a.Position + endA) * 0.5f) || RoomAt((b.Position + endB) * 0.5f) ||
            RoomAt(a.Position + a.Landward * backReach) || RoomAt(b.Position + b.Landward * backReach);
    }

    private bool RoomAt(Vector2 position)
    {
        int column = Mathf.FloorToInt(columns.Coordinate(position.x));
        int row = Mathf.FloorToInt(rows.Coordinate(position.y));
        if ((uint)column >= side - 1 || (uint)row >= side - 1)
            return true;
        int first = row * side + column;
        return roomQuads[row * (side - 1) + column] || cappedCorners[first] || cappedCorners[first + 1] ||
            cappedCorners[first + side] || cappedCorners[first + side + 1];
    }

    private void GetSurface(Vector2 position, out float bed, out float water)
    {
        float x = Mathf.Clamp(columns.Coordinate(position.x), 0f, side - 1.01f);
        float z = Mathf.Clamp(rows.Coordinate(position.y), 0f, side - 1.01f);
        int row = (int)z;
        int column = (int)x;
        int a = row * side + column;
        int b = a + 1;
        int c = a + side;
        int d = c + 1;
        float u = x - column;
        float v = z - row;
        bed = -Mathf.Lerp(Mathf.Lerp(depths[a], depths[b], u), Mathf.Lerp(depths[c], depths[d], u), v);
        // The surface mesh splits a quad along the edge between b and c.
        float yA = waterVertices[a].y;
        float yB = waterVertices[b].y;
        float yC = waterVertices[c].y;
        float yD = waterVertices[d].y;
        water = u + v <= 1f ? yA + u * (yB - yA) + v * (yC - yA) : yD + (1f - u) * (yC - yD) + (1f - v) * (yB - yD);
    }

    private static float NearFade(Vector2 position, Vector2 eye) =>
        1f - TideOceanPattern.Smooth(CrestFadeStart * CrestFadeStart, CrestFadeEnd * CrestFadeEnd, (position - eye).sqrMagnitude);

    private static Color32 Color(int red, int green, int blue, float light, float opacity) => new(
        (byte)Mathf.RoundToInt(red * light), (byte)Mathf.RoundToInt(green * light), (byte)Mathf.RoundToInt(blue * light),
        (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(opacity)));

    internal static Color32[] CreateFoamPixels()
    {
        var pixels = new Color32[FoamResolution * FoamResolution];
        for (int z = 0; z < FoamResolution; z++)
        {
            float v = 2f * Mathf.PI * (z + 0.5f) / FoamResolution;
            for (int x = 0; x < FoamResolution; x++)
            {
                float u = 2f * Mathf.PI * (x + 0.5f) / FoamResolution;
                float shear = 1.5f * Mathf.Sin(2f * u + 3f * v) + 0.54f * Mathf.Sin(5f * u - 3f * v);
                float px = 24f * (x + 0.5f) / FoamResolution + 0.41f * shear;
                float pz = 24f * (z + 0.5f) / FoamResolution + 0.36f * Mathf.Sin(3f * u - 2f * v);
                float lace = BubbleEdge(px, pz);
                float flecks = TideOceanPattern.Smooth(0.54f, 0.96f,
                    Mathf.Sin(21f * u + 17f * v + 0.85f * Mathf.Cos(8f * u - 12f * v)));
                float banks = TideOceanPattern.Smooth(-0.69f, 0.75f, Mathf.Sin(3f * u - v + 0.38f * shear));
                float alpha = 0.32f + 0.39f * lace + 0.19f * banks + 0.10f * flecks;
                byte lum = (byte)Mathf.RoundToInt(216f + 26f * lace + 13f * banks);
                pixels[z * FoamResolution + x] = new Color32(lum, lum, 255, (byte)Mathf.RoundToInt(255f * alpha));
            }
        }
        return pixels;
    }

    private static float BubbleEdge(float x, float z)
    {
        const int cells = 24;
        int column = Mathf.FloorToInt(x);
        int row = Mathf.FloorToInt(z);
        float nearest = float.MaxValue;
        float second = float.MaxValue;
        for (int dz = -1; dz <= 1; dz++)
        {
            int pz = row + dz;
            for (int dx = -1; dx <= 1; dx++)
            {
                int px = column + dx;
                // Each foam bubble has a stable offset. The wrapped seed gives exact tile continuity.
                int u = (px % cells + cells) % cells;
                int v = (pz % cells + cells) % cells;
                uint seed = unchecked((uint)(1 + u + v * cells) * 0x9e3779b9u);
                seed = unchecked((seed ^ (seed >> 16)) * 0x85ebca6bu);
                float fromX = x - (px + 0.15f + (seed & 255u) * (0.70f / 255f));
                float fromZ = z - (pz + 0.15f + ((seed >> 16) & 255u) * (0.70f / 255f));
                float distance = fromX * fromX + fromZ * fromZ;
                if (distance < nearest)
                {
                    second = nearest;
                    nearest = distance;
                }
                else
                {
                    second = Mathf.Min(second, distance);
                }
            }
        }
        return 1f - TideOceanPattern.Smooth(0.015f, 0.26f, second - nearest);
    }
}
