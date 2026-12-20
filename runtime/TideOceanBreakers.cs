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
    private readonly List<SwashSegment> shore = new();
    private Point[] points;
    private bool[] cachedPoints;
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

    private bool[] blocked;
    private float[] depths;
    private Vector3[] waterVertices;
    private int side;
    private int halfWidth;
    private TideOceanNearMesh.SurfaceAxis columns, rows;
    private int ribbonCount;
    private int firstLip;
    private Segment lastRibbon;
    private float nightGlow;
    private Color32 lipShade, lipCap, washShade, washCap;
    private int uploadedRibbonCount;
    private Vector2Int textureAnchor;
    private float texturePhase;

    private readonly record struct Point(Vector2 Position, Vector2 Landward, float Depth, float Phase, float Height,
        float Breaking, float Slope, float Turbulence);
    private readonly record struct Segment(Point A, Point B);
    private readonly record struct SwashSegment(Segment Line, bool NearRoom);
    private readonly record struct SurfaceTriangle(int A, int B, int C, float FirstPhase, float LastPhase, bool NearRoom);

    internal bool HasCandidates => shore.Count != 0 || breakerCells.Count != 0;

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
        if (points == null || points.Length != surface.Length)
        {
            points = new Point[surface.Length];
            cachedPoints = new bool[surface.Length];
            blocked = new bool[omitted.Length];
        }
        Array.Clear(cachedPoints, 0, cachedPoints.Length);
        side = samplesAcross;
        columns = columnAxis;
        rows = rowAxis;
        halfWidth = extent;
        textureAnchor = anchor;

        for (int z = 0; z < side - 1; z++)
        for (int x = 0; x < side - 1; x++)
        {
            int quad = z * (side - 1) + x;
            int a = z * side + x;
            blocked[quad] = omitted[quad] || capped[a] || capped[a + 1] || capped[a + side] || capped[a + side + 1];
        }

        for (int z = 0; z < side - 1; z++)
        {
            for (int x = 0; x < side - 1; x++)
            {
                int a = z * side + x;
                int b = a + 1;
                int c = a + side;
                int d = c + 1;
                if (blocked[z * (side - 1) + x])
                    continue;
                bool breakHere = !flat[a] && !flat[b] && !flat[c] && !flat[d] &&
                    (CanBreak(profiles[a]) || CanBreak(profiles[b]) || CanBreak(profiles[c]) || CanBreak(profiles[d]));
                bool atWaterline = (depths[a] <= 0f || depths[b] <= 0f || depths[c] <= 0f || depths[d] <= 0f) &&
                    (Wet(a, connected) || Wet(b, connected) || Wet(c, connected) || Wet(d, connected));
                if (!breakHere && !atWaterline)
                    continue;

                CachePoint(a, profiles, shoreDistances);
                CachePoint(b, profiles, shoreDistances);
                CachePoint(c, profiles, shoreDistances);
                CachePoint(d, profiles, shoreDistances);
                bool nearRoom = NearRoom(x, z);
                if (breakHere)
                {
                    CacheTriangle(a, b, c, nearRoom);
                    CacheTriangle(b, d, c, nearRoom);
                }
                if (atWaterline)
                {
                    CacheSwash(points[a], points[b], points[c], Wet(a, connected), Wet(b, connected), Wet(c, connected), anchor, nearRoom);
                    CacheSwash(points[b], points[d], points[c], Wet(b, connected), Wet(d, connected), Wet(c, connected), anchor, nearRoom);
                }
            }
        }
    }

    // Even after wall alignment the nearest blocked cell outside these
    // three neighbours is at least 2.5 m away, beyond the 1.85 m runup.
    private bool NearRoom(int x, int z)
    {
        if (x < 3 || z < 3 || x + 3 >= side - 1 || z + 3 >= side - 1) return true;
        for (int row = z - 3; row <= z + 3; row++)
        for (int col = x - 3; col <= x + 3; col++)
            if (blocked[row * (side - 1) + col]) return true;
        return false;
    }

    private void CacheTriangle(int a, int b, int c, bool nearRoom)
    {
        float p = points[a].Phase, q = points[b].Phase, r = points[c].Phase;
        breakerCells.Add(new SurfaceTriangle(a, b, c, Mathf.Min(p, Mathf.Min(q, r)),
            Mathf.Max(p, Mathf.Max(q, r)), nearRoom));
    }

    private bool Wet(int index, bool[] connected) => connected[index] && depths[index] > 0f;

    private static bool CanBreak(TideSurfProfile profile) => profile.Breaking > 0.035f && profile.Amplitude > 0.07f;

    private void CachePoint(int index, TideSurfProfile[] profiles, float[] shoreDistances)
    {
        if (cachedPoints[index]) return;
        cachedPoints[index] = true;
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
        points[index] = new Point(new Vector2(vertex.x, vertex.z), landward, depths[index], profile.Phase,
            profile.Amplitude * profile.ShoreBlend, profile.Breaking, Mathf.Max(0f, Vector2.Dot(landward, slopeDirection)),
            turbulence);
    }

    private void CacheSwash(in Point a, in Point b, in Point c, bool wetA, bool wetB, bool wetC, Vector2Int anchor, bool nearRoom)
    {
        if (!(wetA || wetB || wetC) || !TryContour(a, b, c, a.Depth, b.Depth, c.Depth, out Segment line))
            return;
        shore.Add(new SwashSegment(new Segment(SwashPoint(line.A, anchor), SwashPoint(line.B, anchor)), nearRoom));
    }

    private static Point SwashPoint(Point point, Vector2Int anchor) => point with
    {
        Phase = TideSurfProfile.At(0f, 0f, point.Position.x + anchor.x, point.Position.y + anchor.y).Phase
    };

    private static bool TryContour(in Point a, in Point b, in Point c, float valueA, float valueB, float valueC, out Segment line)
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

    private static Point Along(in Point a, in Point b, float valueA, float valueB)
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
        if (HasCandidates && altitudeFade > 0.003f && strength > 0.003f)
        {
            float light = FoamLight(daylight, 0.38f);
            lipShade = LitColor(93, 168, 178, light);
            lipCap = LitColor(237, 248, 245, light);
            washShade = LitColor(162, 199, 193, light);
            washCap = LitColor(228, 244, 240, light);
            DrawSwash(eye, cycles, strength, altitudeFade);
            firstLip = ribbonCount;
            foreach (SurfaceTriangle cell in breakerCells)
            {
                if (ribbonCount == MaximumRibbons)
                    break;
                float crest = Mathf.CeilToInt(cell.FirstPhase + cycles) - cycles;
                if (crest >= cell.LastPhase) continue;
                ref readonly Point a = ref points[cell.A];
                ref readonly Point b = ref points[cell.B];
                ref readonly Point c = ref points[cell.C];
                if (TryContour(a, b, c, a.Phase - crest, b.Phase - crest, c.Phase - crest, out Segment segment))
                    DrawLip(segment, eye, strength, altitudeFade, cell.NearRoom);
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

    private void DrawLip(in Segment segment, Vector2 eye, float strength, float altitudeFade, bool nearRoom)
    {
        Point a = segment.A;
        Point b = segment.B;
        float fadeA = LipOpacity(a, eye, altitudeFade);
        float fadeB = LipOpacity(b, eye, altitudeFade);
        if (fadeA + fadeB < 0.008f || (nearRoom && CrossesRoom(a, b, 0.67f)))
            return;

        int index = ribbonCount++ * VerticesPerRibbon;
        if (index == firstLip * VerticesPerRibbon || !CopyEndpoint(index, index, a))
            WriteLip(index, a, strength, fadeA);
        if (index == firstLip * VerticesPerRibbon || !CopyEndpoint(index, index + 1, b))
            WriteLip(index + 1, b, strength, fadeB);
        lastRibbon = segment;
    }

    // Adjacent triangles often meet at the same contour point. Reuse all
    // five samples only when interpolation gave exactly the same endpoint.
    private bool CopyEndpoint(int start, int destination, in Point point)
    {
        int source = start - VerticesPerRibbon;
        if (!point.Position.Equals(lastRibbon.A.Position) || !point.Equals(lastRibbon.A))
        {
            if (!point.Position.Equals(lastRibbon.B.Position) || !point.Equals(lastRibbon.B)) return false;
            source++;
        }
        for (int i = 0; i < Rows; i++, source += 2, destination += 2)
        {
            positions[destination] = positions[source];
            foamUvs[destination] = foamUvs[source];
            colors[destination] = colors[source];
        }
        return true;
    }

    private static float LipOpacity(Point point, Vector2 eye, float altitudeFade) =>
        NearFade(point.Position, eye) * altitudeFade * point.Breaking * TideOceanPattern.Smooth(0.06f, 0.28f, point.Height) *
        TideOceanPattern.Smooth(0.05f, 0.24f, point.Depth) * Mathf.Lerp(0.68f, 1f, point.Turbulence);

    private void WriteLip(int index, in Point point, float strength, float fade)
    {
        float height = point.Height * strength;
        float curl = (0.13f + 0.82f * height) * Mathf.Lerp(0.80f, 1.15f, point.Turbulence);
        float glow = nightGlow > 0f && point.Depth > 0.1f
            ? nightGlow * point.Breaking * Mathf.Lerp(0.38f, 0.86f, point.Turbulence) : 0f;
        // Adjacent pairs of vertices share a mesh row. Follow one end
        // through the five rows so height, curl and glow are computed once.
        for (int i = 0; i < Rows; i++, index += 2)
        {
            Vector3 row = lip[i];
            Vector2 position = point.Position + point.Landward * (row.x * curl);
            GetSurface(position, out _, out float water, sampleBed: false);
            bool outerRow = i == 0 || i == Rows - 1;
            float elevation = (outerRow ? water : Mathf.Max(water, height * row.y)) + 0.012f;
            elevation = Mathf.Min(TideSurfProfile.MaximumCrest, elevation);
            Color32 color = i <= 1 ? lipShade : lipCap;
            color.a = (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(row.z * fade));
            if (glow > 0f && row.z > 0f)
                color = Color32.Lerp(color, new Color32(28, 165, 255, color.a), i == 2 ? glow * 0.64f : glow);
            WriteFoamVertex(index, position, elevation, color);
        }
    }

    private void DrawSwash(Vector2 eye, float cycles, float strength, float altitudeFade)
    {
        foreach (SwashSegment segment in shore)
        {
            if (ribbonCount == MaximumRibbons)
                return;
            Point a = segment.Line.A;
            Point b = segment.Line.B;
            (float reachA, float opacityA) = AdvanceSwash(a, eye, cycles, strength, altitudeFade);
            (float reachB, float opacityB) = AdvanceSwash(b, eye, cycles, strength, altitudeFade);
            if (opacityA + opacityB < 0.008f ||
                ((segment.NearRoom || strength > 1f) && CrossesRoom(a, b, Mathf.Max(reachA, reachB), SwashStart)))
                continue;

            int index = ribbonCount++ * VerticesPerRibbon;
            if (index == 0 || !CopyEndpoint(index, index, a))
                WriteSwash(index, a, reachA, opacityA);
            if (index == 0 || !CopyEndpoint(index, index + 1, b))
                WriteSwash(index + 1, b, reachB, opacityB);
            lastRibbon = segment.Line;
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

    private void WriteSwash(int index, in Point point, float reach, float opacity)
    {
        float turbulence = Mathf.Lerp(0.62f, 1f, point.Turbulence);
        for (int i = 0; i < Rows; i++, index += 2)
        {
            Vector2 stripe = wash[i];
            float offset = Mathf.LerpUnclamped(SwashStart, reach, stripe.x);
            Vector2 position = point.Position + point.Landward * offset;
            GetSurface(position, out float bed, out float water);
            float elevation = Mathf.Min(TideSurfProfile.MaximumCrest, Mathf.Max(bed, water) + 0.022f);
            float shallow = 1f - TideOceanPattern.Smooth(0.20f, 0.31f, bed);
            float alpha = stripe.y * opacity * shallow * turbulence;
            Color32 color = stripe.x <= 0.81f ? washShade : washCap;
            color.a = (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(alpha));
            WriteFoamVertex(index, position, elevation, color);
        }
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
        return blocked[row * (side - 1) + column];
    }

    private void GetSurface(Vector2 position, out float bed, out float water, bool sampleBed = true)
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
        // x and z were clamped before taking their fractional parts.
        bed = sampleBed ? -Mathf.LerpUnclamped(Mathf.LerpUnclamped(depths[a], depths[b], u),
            Mathf.LerpUnclamped(depths[c], depths[d], u), v) : 0f;
        // The surface mesh splits a quad along the edge between b and c.
        float yA = waterVertices[a].y;
        float yB = waterVertices[b].y;
        float yC = waterVertices[c].y;
        float yD = waterVertices[d].y;
        water = u + v <= 1f ? yA + u * (yB - yA) + v * (yC - yA) : yD + (1f - u) * (yC - yD) + (1f - v) * (yB - yD);
    }

    private static float NearFade(Vector2 position, Vector2 eye) =>
        1f - TideOceanPattern.Smooth(CrestFadeStart * CrestFadeStart, CrestFadeEnd * CrestFadeEnd, (position - eye).sqrMagnitude);

    private static Color32 LitColor(int red, int green, int blue, float light) => new(
        (byte)Mathf.RoundToInt(red * light), (byte)Mathf.RoundToInt(green * light), (byte)Mathf.RoundToInt(blue * light), 255);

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
