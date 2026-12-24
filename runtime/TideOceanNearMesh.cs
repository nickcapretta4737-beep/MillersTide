using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MillersTide;

internal sealed partial class TideOceanNearMesh
{
    internal const int HalfWidth = 45;
    internal const int AnchorStep = 8;
    internal const float MaximumViewerElevation = 46f;
    private const float VertexStep = 1.25f;
    private const int QuadsAcross = 72;
    private const int VerticesAcross = QuadsAcross + 1;
    private const int VertexCount = VerticesAcross * VerticesAcross;
    private const float FullRadiusSquared = 30f * 30f;
    private const float FadeRadiusSquared = 40f * 40f;
    // End highlights before the last triangle so interpolation and the
    // normal gap between water updates stay inside a 24 m viewing radius.
    private const float ReflectionRange = 24f;
    private const float ReflectionEnd = ReflectionRange - 3f;
    private const float ReflectionEdge = 0.82f;
    private const float FoamClearance = 0.028f;
    private const float UpdateInterval = 1f / 30f;
    private readonly SurfaceAxis columns = new();
    private readonly SurfaceAxis rows = new();
    private readonly TideOceanPattern.AxisSample[] rippleX = new TideOceanPattern.AxisSample[VerticesAcross];
    private readonly TideOceanPattern.AxisSample[] rippleZ = new TideOceanPattern.AxisSample[VerticesAcross];
    private readonly TideLunar.BloomColumn[] bloomColumns = new TideLunar.BloomColumn[VerticesAcross];
    private readonly float[] distanceXSquared = new float[VerticesAcross];
    private readonly Vector3[] vertices = new Vector3[VertexCount];
    private readonly Vector2[] uvs = new Vector2[VertexCount];
    private readonly Color[] surfaceColors = new Color[VertexCount];
    private readonly Color[] displayColors = new Color[VertexCount];
    private readonly Vector3[] foamVertices = new Vector3[VertexCount];
    private readonly Vector2[] foamUvs = new Vector2[VertexCount];
    private readonly Color32[] foamColors = new Color32[VertexCount];
    private readonly int[] foamIndexByVertex = new int[VertexCount];
    private readonly TideSurfProfile[] surf = new TideSurfProfile[VertexCount];
    private readonly float[] depths = new float[VertexCount];
    private readonly float[] clarity = new float[VertexCount];
    private readonly float[] shoreDistances = new float[VertexCount];
    internal TideOceanBreakers Breakers { get; } = new();
    private readonly List<int> triangles = new(QuadsAcross * QuadsAcross * 12);
    private readonly List<int> calmTriangles = new();
    private readonly List<int> foamTriangles = new(QuadsAcross * QuadsAcross * 6);
    private readonly bool[] omitted = new bool[QuadsAcross * QuadsAcross];
    private readonly bool[] swells = new bool[VertexCount];
    private readonly bool[] flat = new bool[VertexCount];
    private readonly bool[] moving = new bool[VertexCount];
    private readonly bool[] capped = new bool[VertexCount];
    private readonly bool[] roomEdges = new bool[VertexCount];
    private int foamVertexCount;
    private Vector2Int lastAnchor;
    private int lastRoomRevision;
    private int lastDryGroundRevision;
    private TideOceanDryGround lastDryGround;
    private int lastCoastRevision = -1;
    private Vector2 lastUvOffset;
    private float lastUpdate;
    private Vector3 lastObserver;
    private bool still;
    private int surfaceVersion;
    private bool initialized;

    internal bool BreakersVisible { get; private set; }

    // A room wall can land between 1.25 m samples. Move the nearest grid line
    // onto the wall instead of cutting out the entire overlapping strip of sea.
    // Room boundaries are 2 m apart, so consecutive walls never share a line.
    internal sealed class SurfaceAxis
    {
        private readonly float[] positions = new float[VerticesAcross];
        private bool adjusted;
        internal float this[int index] => positions[index];

        internal void Reset()
        {
            adjusted = false;
            for (int i = 0; i < positions.Length; i++)
                positions[i] = i * VertexStep - HalfWidth;
        }

        internal int Align(float wall)
        {
            int index = Mathf.RoundToInt((wall + HalfWidth) / VertexStep);
            if (index > 0 && index < QuadsAcross && positions[index] != wall)
            {
                positions[index] = wall;
                adjusted = true;
            }
            return index;
        }

        // A line moves by at most half a step. Check the adjacent interval
        // so windows, swimmers and foam all sample the actual drawn triangle.
        internal float Coordinate(float local)
        {
            float regular = (local + HalfWidth) / VertexStep;
            if (!adjusted || !(regular > 0f && regular < QuadsAcross)) return regular;
            int i = (int)regular;
            if (local < positions[i]) i--;
            else if (local >= positions[i + 1]) i++;
            return i + (local - positions[i]) / (positions[i + 1] - positions[i]);
        }
    }

    internal static bool CanReflect(float eyeHeight) =>
        eyeHeight > 0f && eyeHeight < ReflectionEnd + TideSurfProfile.MaximumCrest;

    internal static float ReflectionFade(float rangeSquared) =>
        1f - TideOceanPattern.Smooth(14f * 14f, ReflectionEnd * ReflectionEnd, rangeSquared);

    // Sample the triangles currently on screen, including flattened room edges.
    // Physics continues to sample the continuous swell independently.
    internal float SurfaceHeightAt(Vector3 eye) => SurfaceHeightAt(eye, out _);

    // Positive depth also identifies a patch open to the sea. Keep the actual
    // surface height for camera immersion even when the column is sheltered.
    internal float SurfaceHeightAt(Vector3 eye, out float openDepth)
    {
        float elevation = SampleSurface(eye.x, eye.z, out float depth, out bool calm);
        openDepth = calm ? 0f : depth;
        return elevation;
    }

    // Rain can also land in disconnected pools. Keep these distinct from open
    // sea for surf and plankton, and reject dry or roofed cells for both.
    internal float SampleSurface(float worldX, float worldZ, out float depth, out bool calm)
    {
        depth = 0f;
        calm = false;
        float x = columns.Coordinate(worldX - lastAnchor.x);
        float z = rows.Coordinate(worldZ - lastAnchor.y);
        int column = Mathf.FloorToInt(x);
        int row = Mathf.FloorToInt(z);
        if (!initialized || (uint)column >= QuadsAcross || (uint)row >= QuadsAcross ||
            omitted[row * QuadsAcross + column])
            return 0f;

        int first = row * VerticesAcross + column;
        float u = x - column, v = z - row;
        int second = first + VerticesAcross;
        if (lastCoastRevision >= 0 && !capped[first] && !capped[first + 1] && !capped[second] && !capped[second + 1])
        {
            calm = !swells[first] || !swells[first + 1] || !swells[second] || !swells[second + 1];
            depth = Mathf.Lerp(Mathf.Lerp(depths[first], depths[first + 1], u),
                Mathf.Lerp(depths[second], depths[second + 1], u), v);
        }
        float right = vertices[first + 1].y, far = vertices[first + VerticesAcross].y;
        return u + v <= 1f
            ? (1f - u - v) * vertices[first].y + u * right + v * far
            : (u + v - 1f) * vertices[first + VerticesAcross + 1].y + (1f - v) * right + (1f - u) * far;
    }

    internal bool BuildIfNeeded(Mesh mesh, Mesh foamMesh, Vector2Int anchor, int roomRevision,
        IReadOnlyList<Vector2Int> roomsBelow, IReadOnlyList<Vector2Int> roomsAbove, TideOceanDryGround dryGround = null,
        IReadOnlyList<Vector2Int> roomsUnderneath = null)
    {
        int dryGroundRevision = dryGround?.Revision ?? 0;
        if (initialized && anchor.Equals(lastAnchor) && roomRevision == lastRoomRevision &&
            ReferenceEquals(lastDryGround, dryGround) && dryGroundRevision == lastDryGroundRevision)
            return false;

        columns.Reset();
        rows.Reset();
        Array.Clear(omitted, 0, omitted.Length);
        Array.Clear(capped, 0, capped.Length);
        MarkCells(roomsBelow, anchor, omitted, QuadsAcross, includeBoundary: false);
        MarkCells(roomsAbove, anchor, capped, VerticesAcross, includeBoundary: true);
        // Keep the sea above a submerged roof. Breaker ribbons can span several
        // triangles, so keep them clear of both upper and lower room boundaries.
        Array.Copy(capped, roomEdges, VertexCount);
        if (roomsUnderneath != null)
            MarkCells(roomsUnderneath, anchor, roomEdges, VerticesAcross, includeBoundary: true);
        for (int z = 0; z < VerticesAcross; z++)
        for (int x = 0; x < VerticesAcross; x++)
            vertices[z * VerticesAcross + x] = new Vector3(columns[x], 0f, rows[z]);

        if (!initialized)
        {
            mesh.SetVertices(vertices);
            mesh.subMeshCount = 2;
            var bounds = new Bounds(Vector3.zero, new Vector3(2f * HalfWidth, 2.1f * TideSurfProfile.MaximumCrest, 2f * HalfWidth));
            mesh.bounds = bounds;
            if (foamMesh != null)
            {
                foamMesh.subMeshCount = 1;
                foamMesh.bounds = bounds;
            }
        }

        if (dryGround?.HasCuts == true)
            MarkDryGround(dryGround, anchor);
        lastAnchor = anchor;
        lastRoomRevision = roomRevision;
        lastDryGround = dryGround;
        lastDryGroundRevision = dryGroundRevision;
        lastCoastRevision = -1;
        initialized = true;
        return true;
    }

    private void MarkDryGround(TideOceanDryGround ground, Vector2Int anchor)
    {
        for (int z = 0; z < QuadsAcross; z++)
        {
            float minZ = anchor.y + rows[z], maxZ = anchor.y + rows[z + 1];
            for (int x = 0; x < QuadsAcross; x++)
            {
                int quad = z * QuadsAcross + x;
                omitted[quad] |= ground.Covers(anchor.x + columns[x], anchor.x + columns[x + 1], minZ, maxZ);
            }
        }
    }

    private void MarkCells(IReadOnlyList<Vector2Int> cells, Vector2Int anchor, bool[] marks, int width, bool includeBoundary)
    {
        foreach (Vector2Int cell in cells)
        {
            float x = cell.x - anchor.x;
            float z = cell.y - anchor.y;
            if (Mathf.Abs(x) >= HalfWidth + 1f || Mathf.Abs(z) >= HalfWidth + 1f) continue;
            int extension = includeBoundary ? 1 : 0;
            int minX = Math.Max(0, columns.Align(x - 1f));
            int maxX = Math.Min(width, columns.Align(x + 1f) + extension);
            int minZ = Math.Max(0, rows.Align(z - 1f));
            int maxZ = Math.Min(width, rows.Align(z + 1f) + extension);
            for (int row = minZ; row < maxZ; row++)
            {
                for (int column = minX; column < maxX; column++)
                    marks[row * width + column] = true;
            }
        }
    }

    internal void ApplyUvs(Mesh mesh, Vector2 offset, bool topologyChanged)
    {
        if (!topologyChanged && offset.Equals(lastUvOffset))
            return;
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 vertex = vertices[i];
            uvs[i] = new Vector2(vertex.x / TideOceanMask.PatternSize + offset.x,
                vertex.z / TideOceanMask.PatternSize + offset.y);
        }
        mesh.SetUVs(0, uvs);
        lastUvOffset = offset;
    }

    private void CacheShore(Mesh mesh, Mesh foamMesh, Mesh breakerMesh, TideOceanCoast coast)
    {
        bool topologyChanged = lastCoastRevision < 0;
        lastCoastRevision = coast.Revision;
        for (int i = 0; i < vertices.Length; i++)
        {
            float x = lastAnchor.x + vertices[i].x;
            float z = lastAnchor.y + vertices[i].z;
            coast.Sample(x, z, out float shoreDistance, out float waterDepth, out bool canSwell);
            topologyChanged |= swells[i] != canSwell;
            swells[i] = canSwell;
            depths[i] = waterDepth;
            shoreDistances[i] = shoreDistance;
            surf[i] = canSwell ? TideSurfProfile.At(shoreDistance, waterDepth, x, z) : default;
        }

        if (topologyChanged)
            BuildSurfaceTriangles(mesh);
        still = true;
        for (int i = 0; i < vertices.Length; i++)
        {
            var vertex = vertices[i];
            moving[i] = swells[i] && !flat[i];
            if (moving[i]) still = false;
            else vertices[i].y = 0f;
            clarity[i] = TideOceanPattern.Clarity(depths[i]);
            float towardOuterEdge = Mathf.Max(Mathf.Abs(vertex.x), Mathf.Abs(vertex.z));
            float coverage = moving[i] && !capped[i]
                ? 1f - TideOceanPattern.Smooth(HalfWidth - 9f, HalfWidth, towardOuterEdge)
                : 0f;
            surfaceColors[i] = TideOceanPattern.TintAtDepth(depths[i], coverage);
        }
        if (breakerMesh != null)
        {
            Breakers.Cache(lastAnchor, vertices, surf, depths, shoreDistances, swells, flat, roomEdges, omitted,
                VerticesAcross, columns, rows, HalfWidth);
            still &= !Breakers.HasCandidates;
        }

        foamTriangles.Clear();
        foamVertexCount = 0;
        Array.Fill(foamIndexByVertex, -1);
        if (foamMesh == null)
            return;
        for (int z = 0; z < QuadsAcross; z++)
        {
            for (int x = 0; x < QuadsAcross; x++)
            {
                int first = z * VerticesAcross + x;
                int second = first + VerticesAcross;
                if (omitted[z * QuadsAcross + x] || !swells[first] || !swells[first + 1] ||
                    !swells[second] || !swells[second + 1] ||
                    !(HasFoam(first) || HasFoam(first + 1) || HasFoam(second) || HasFoam(second + 1)))
                    continue;
                int nearLeft = FoamIndex(first);
                int nearRight = FoamIndex(first + 1);
                int farLeft = FoamIndex(second);
                int farRight = FoamIndex(second + 1);
                foamTriangles.Add(nearLeft);
                foamTriangles.Add(farLeft);
                foamTriangles.Add(nearRight);
                foamTriangles.Add(nearRight);
                foamTriangles.Add(farLeft);
                foamTriangles.Add(farRight);
            }
        }
    }

    private void BuildSurfaceTriangles(Mesh mesh)
    {
        Array.Clear(flat, 0, flat.Length);
        triangles.Clear();
        calmTriangles.Clear();
        for (int z = 0; z < QuadsAcross; z++)
        {
            for (int x = 0; x < QuadsAcross; x++)
            {
                if (omitted[z * QuadsAcross + x])
                    continue;
                int first = z * VerticesAcross + x;
                int second = first + VerticesAcross;
                bool calm = !swells[first] || !swells[first + 1] || !swells[second] || !swells[second + 1];
                TideOceanMask.AddTwoSidedQuad(calm ? calmTriangles : triangles, first, first + 1, second, second + 1);
                // A shared vertex must also stay at datum on the still-water side of the edge.
                if (calm)
                    flat[first] = flat[first + 1] = flat[second] = flat[second + 1] = true;
            }
        }
        mesh.SetTriangles(triangles, 0, calculateBounds: false);
        mesh.SetTriangles(calmTriangles, 1, calculateBounds: false);
    }

    private bool HasFoam(int vertex) => !flat[vertex] && !capped[vertex] && surf[vertex].Foam > 0.003f;

    private int FoamIndex(int oceanVertex)
    {
        int index = foamIndexByVertex[oceanVertex];
        if (index < 0)
        {
            index = foamVertexCount++;
            foamIndexByVertex[oceanVertex] = index;
            Vector3 point = vertices[oceanVertex];
            foamVertices[index] = point;
            foamUvs[index].y = (lastAnchor.x + point.x) * 0.022f + (lastAnchor.y + point.z) * 0.027f;
        }
        return index;
    }

    internal bool Animate(Mesh mesh, Mesh foamMesh, TideOceanPattern pattern, TideOceanCoast coast, Vector3 observer,
        Vector2 phase, float strength, in TideOceanReflection reflection, float now, bool force, Mesh breakerMesh = null,
        float plankton = 0f)
    {
        bool shorelineChanged = lastCoastRevision != coast.Revision;
        if (!shorelineChanged && ((triangles.Count == 0 && calmTriangles.Count == 0) ||
            (!force && now >= lastUpdate && now - lastUpdate < UpdateInterval)))
            return foamTriangles.Count > 0;
        if (shorelineChanged)
            CacheShore(mesh, foamMesh, breakerMesh, coast);
        lastUpdate = now;
        // Disconnected pools have fixed positions and no foam. Only an eye
        // movement can change their opacity until the next terrain or room edit.
        if (still && !shorelineChanged && observer.Equals(lastObserver))
            return false;
        lastObserver = observer;
        surfaceVersion++;
        // Restore the opaque shore tints in bulk. Only nearby transparency,
        // reflected light and plankton need individual color writes.
        Array.Copy(surfaceColors, displayColors, VertexCount);
        for (int x = 0; x < VerticesAcross; x++)
        {
            float dx = columns[x] - observer.x;
            distanceXSquared[x] = dx * dx;
        }
        if (still)
        {
            BreakersVisible = false;
            if (shorelineChanged)
            {
                mesh.SetVertices(vertices, 0, vertices.Length, MeshUpdateFlags.DontRecalculateBounds);
                if (foamMesh != null)
                    foamMesh.SetTriangles(foamTriangles, 0, calculateBounds: false);
            }
            // Still pools only change within transmission range of the eye.
            int first = 0, end = VerticesAcross;
            while (first < end && distanceXSquared[first] >= TideOceanPattern.OpaqueRangeSquared) first++;
            while (end > first && distanceXSquared[end - 1] >= TideOceanPattern.OpaqueRangeSquared) end--;
            for (int z = 0; z < VerticesAcross; z++)
            {
                float dz = rows[z] - observer.z;
                float dzSquared = dz * dz;
                if (dzSquared + observer.y * observer.y >= TideOceanPattern.OpaqueRangeSquared) continue;
                for (int x = first; x < end; x++)
                {
                    int i = z * VerticesAcross + x;
                    displayColors[i].a = TideOceanPattern.OpacityAtClarity(clarity[i], distanceXSquared[x] + dzSquared, observer.y);
                }
            }
            mesh.SetColors(displayColors);
            return false;
        }
        float verticalFade = 1f - TideOceanPattern.Smooth(26f, MaximumViewerElevation, Mathf.Abs(observer.y));
        float surfTime = Mathf.Repeat(now / TideSurfProfile.Period, 1f);
        float daylight = reflection.Daylight;
        byte foamLight = (byte)Mathf.RoundToInt(255f * TideOceanBreakers.FoamLight(daylight, 0.48f));
        bool reflect = reflection.Strength > 0f && CanReflect(observer.y) && triangles.Count > 0;
        Color gain = reflect ? reflection.SurfaceGain() * TideOceanPattern.Smooth(0f, 0.45f, observer.y) : default;
        bool drawFoam = foamVertexCount > 0;
        var ocean = TideSchedule.OceanFrame;
        bool bloom = plankton > 0.01f && ocean.HasValue && TideLunar.BloomNight(ocean.Value);
        double bloomTime = bloom ? ocean.Value.WorldSeconds : 0d;
        if (bloom)
            for (int x = 0; x < VerticesAcross; x++)
                bloomColumns[x] = new TideLunar.BloomColumn(lastAnchor.x + columns[x], bloomTime);
        // Even where the grid snaps to room walls, a column shares one X
        // coordinate and a row shares one Z. Wrap each axis just once.
        for (int i = 0; i < VerticesAcross; i++)
        {
            rippleX[i] = new(columns[i] / TideOceanMask.PatternSize + phase.x, 1);
            rippleZ[i] = new(rows[i] / TideOceanMask.PatternSize + phase.y, TideOceanPattern.Resolution);
        }
        for (int z = 0; z < VerticesAcross; z++)
        {
            float dz = rows[z] - observer.z;
            float dzSquared = dz * dz;
            var bloomRow = bloom ? new TideLunar.BloomRow(lastAnchor.y + rows[z], bloomTime) : default;
            for (int x = 0; x < VerticesAcross; x++)
            {
                int i = z * VerticesAcross + x;
                float radiusSquared = distanceXSquared[x] + dzSquared;
                float elevation = 0f;
                float foamAlpha = 0f;
                int foamIndex = foamIndexByVertex[i];
                if (radiusSquared < FadeRadiusSquared && moving[i])
                {
                    float fade = radiusSquared <= FullRadiusSquared ? verticalFade :
                        (1f - TideOceanPattern.Smooth(FullRadiusSquared, FadeRadiusSquared, radiusSquared)) * verticalFade;
                    ref readonly TideSurfProfile shore = ref surf[i];
                    float offshore = shore.ShoreBlend < 1f ? pattern.HeightAt(rippleX[x], rippleZ[z]) : 0f;
                    elevation = shore.ShoreBlend > 0f ? TideSwimSurf.BlendHeight(shore, offshore, fade * strength, surfTime)
                        : offshore * (fade * strength);
                    // Clamp only motion toward a room. Foam uses the same elevation.
                    if (roomEdges[i])
                        elevation = capped[i] ? Mathf.Min(0f, elevation) : Mathf.Max(0f, elevation);
                    if (!capped[i] && foamIndex >= 0)
                    {
                        float overlay = breakerMesh != null ? Mathf.Lerp(0.78f, 0.29f, shore.Breaking) : 1f;
                        foamAlpha = shore.Foam * fade * overlay * (0.42f + 0.58f * strength);
                    }
                    if (bloom && !capped[i] && radiusSquared < 45f * 45f)
                    {
                        float glow = bloomRow.At(in bloomColumns[x]);
                        glow *= plankton * fade * TideOceanPattern.Smooth(0.15f, 1.2f, depths[i]) *
                            (1f - TideOceanPattern.Smooth(24f * 24f, 45f * 45f, radiusSquared));
                        displayColors[i] += new Color(0.018f, 0.53f, 0.43f, 0f) * glow;
                    }
                    if (reflect && radiusSquared < ReflectionEnd * ReflectionEnd && !capped[i])
                    {
                        // Favor the low sightlines toward the sun, with a moving glint on the higher ripples.
                        float dx = columns[x] - observer.x;
                        float along = dx * reflection.Bearing.x + dz * reflection.Bearing.y;
                        float distanceSquared = radiusSquared + observer.y * observer.y + 4f;
                        if (along > 0f && along * along > ReflectionEdge * distanceSquared)
                        {
                            float alignment = along * along / distanceSquared;
                            float glint = Mathf.Clamp(0.70f + 3f * elevation, 0.35f, 1f);
                            float height = observer.y - elevation;
                            float path = ReflectionFade(radiusSquared + height * height);
                            displayColors[i] += gain * (path * glint * TideOceanPattern.Smooth(ReflectionEdge, 1f, alignment));
                        }
                    }
                }
                vertices[i].y = elevation;
                if (radiusSquared < TideOceanPattern.OpaqueRangeSquared)
                    displayColors[i].a = TideOceanPattern.OpacityAtClarity(clarity[i], radiusSquared, observer.y - elevation);
                if (foamIndex >= 0)
                {
                    foamVertices[foamIndex].y = elevation + FoamClearance;
                    foamUvs[foamIndex].x = surf[i].Phase + surfTime;
                    foamColors[foamIndex] = new Color32(foamLight, foamLight, foamLight, (byte)Mathf.RoundToInt(255f * foamAlpha));
                }
            }
        }
        mesh.SetVertices(vertices, 0, vertices.Length, MeshUpdateFlags.DontRecalculateBounds);
        mesh.SetColors(displayColors);
        if (drawFoam)
        {
            if (shorelineChanged && foamMesh.vertexCount > foamVertexCount)
                foamMesh.SetTriangles(Array.Empty<int>(), 0, calculateBounds: false);
            foamMesh.SetVertices(foamVertices, 0, foamVertexCount, MeshUpdateFlags.DontRecalculateBounds);
            if (shorelineChanged)
                foamMesh.SetTriangles(foamTriangles, 0, calculateBounds: false);
            foamMesh.SetUVs(0, foamUvs, 0, foamVertexCount);
            foamMesh.SetColors(foamColors, 0, foamVertexCount);
        }
        else if (shorelineChanged && foamMesh != null)
            foamMesh.SetTriangles(foamTriangles, 0, calculateBounds: false);
        BreakersVisible = breakerMesh != null && Breakers.Animate(breakerMesh, observer, surfTime, strength, daylight,
            verticalFade, plankton);
        return drawFoam;
    }
}
