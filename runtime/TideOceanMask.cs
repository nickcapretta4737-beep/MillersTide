using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MillersTide;

internal sealed class TideOceanMask
{
    internal const float PatternSize = 28f;
    private const float CellHalfWidth = 1f;
    private const int AuthoredHalfWidth = 2048;
    private const int LandStep = 8;
    // BuildWorld's unraised seabed peaks below 16 m. These bounds include every raised landform.
    private const float AboveOpenSeabed = 16f;
    private const int RaisedLandMinX = -864;
    private const int RaisedLandMaxX = 1136;
    private const int RaisedLandMinZ = -464;
    private const int RaisedLandMaxZ = 800;
    private static readonly Color32 White = new(255, 255, 255, 255);

    private readonly List<Vector3> vertices = new();
    private readonly List<Vector2> textureCoordinates = new();
    private readonly List<Color32> colors = new();
    private readonly List<int> triangles = new();
    private readonly List<int> calmTriangles = new();
    private readonly List<Interval> row = new();
    private readonly List<MaterialSpan> materialRow = new();
    private readonly List<LandBand> landBands = new();
    private List<Strip> active = new();
    private List<Strip> next = new();
    private Cutout? detailWindow;
    private float? cachedSeaLevel;
    private bool splitMaterials;
    private int nextLandBand;
    private float anchorX;
    private float anchorZ;

    // The inputs are snapped 2 m world cell centers in metres, sorted by Z (y), then X.
    internal void Build(Mesh mesh, float extent, float anchorX, float anchorZ, IReadOnlyList<Vector2Int> sortedCells,
        Cutout? detailWindow = null, float? seaLevel = null)
    {
        this.detailWindow = detailWindow;
        this.anchorX = anchorX;
        this.anchorZ = anchorZ;
        splitMaterials = seaLevel.HasValue && float.IsFinite(seaLevel.Value);
        if (splitMaterials && cachedSeaLevel != seaLevel)
            CacheAuthoredLand(seaLevel.Value);
        nextLandBand = 0;
        vertices.Clear();
        colors.Clear();
        triangles.Clear();
        calmTriangles.Clear();
        active.Clear();
        next.Clear();

        float lastZ = -extent;
        int cellCount = sortedCells?.Count ?? 0;
        for (int start = 0; start < cellCount;)
        {
            int z = sortedCells[start].y;
            int end = start + 1;
            while (end < cellCount && sortedCells[end].y == z)
                end++;

            float localZ = z - anchorZ;
            if (localZ - CellHalfWidth >= extent)
                break;
            float fromZ = Mathf.Max(-extent, localZ - CellHalfWidth);
            float toZ = Mathf.Min(extent, localZ + CellHalfWidth);
            if (fromZ < toZ)
            {
                if (lastZ < fromZ)
                    AddFullWidthBand(extent, lastZ, fromZ);
                ReadOpenIntervals(sortedCells, start, end, extent, anchorX);
                AddBand(fromZ, toZ);
                lastZ = toZ;
            }

            start = end;
        }

        if (lastZ < extent)
            AddFullWidthBand(extent, lastZ, extent);
        foreach (Strip strip in active)
            EmitQuad(strip);

        mesh.Clear(keepVertexLayout: false);
        var format = vertices.Count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16;
        if (mesh.indexFormat != format)
            mesh.indexFormat = format;
        mesh.subMeshCount = splitMaterials ? 2 : 1;
        mesh.SetVertices(vertices);
        ApplyUvs(mesh, Vector2.zero);
        mesh.SetColors(colors);
        mesh.SetTriangles(triangles, 0, calculateBounds: false);
        if (splitMaterials)
            mesh.SetTriangles(calmTriangles, 1, calculateBounds: false);
        mesh.bounds = new Bounds(Vector3.zero, new Vector3(2f * extent, 0f, 2f * extent));
    }

    internal void ApplyUvs(Mesh mesh, Vector2 offset)
    {
        textureCoordinates.Clear();
        foreach (Vector3 vertex in vertices)
        {
            textureCoordinates.Add(new Vector2(vertex.x / PatternSize + offset.x,
                vertex.z / PatternSize + offset.y));
        }
        mesh.SetUVs(0, textureCoordinates);
    }

    private void ReadOpenIntervals(IReadOnlyList<Vector2Int> cells, int start, int end, float extent, float anchorX)
    {
        row.Clear();
        float fromX = -extent;
        for (int index = start; index < end; index++)
        {
            float localX = cells[index].x - anchorX;
            float cutStart = localX - CellHalfWidth;
            float cutEnd = localX + CellHalfWidth;
            if (cutStart >= extent)
                break;
            if (cutEnd <= fromX)
                continue;
            if (cutStart > fromX)
                row.Add(new Interval(fromX, cutStart));
            fromX = Mathf.Min(extent, cutEnd);
        }

        if (fromX < extent)
            row.Add(new Interval(fromX, extent));
    }

    private void AddFullWidthBand(float extent, float fromZ, float toZ)
    {
        row.Clear();
        row.Add(new Interval(-extent, extent));
        AddBand(fromZ, toZ);
    }

    private void AddBand(float fromZ, float toZ)
    {
        if (splitMaterials)
        {
            while (nextLandBand < landBands.Count)
            {
                LandBand land = landBands[nextLandBand];
                float landMin = land.FromZ - anchorZ;
                float landMax = land.ToZ - anchorZ;
                if (landMin >= toZ)
                    break;
                if (landMax <= fromZ)
                {
                    nextLandBand++;
                    continue;
                }

                float overlapFrom = Mathf.Max(fromZ, landMin);
                float overlapTo = Mathf.Min(toZ, landMax);
                MergeBand(fromZ, overlapFrom, null);
                MergeBand(overlapFrom, overlapTo, land.Columns);
                fromZ = overlapTo;
                if (fromZ >= toZ)
                    return;
                nextLandBand++;
            }
        }
        MergeBand(fromZ, toZ, null);
    }

    private void MergeBand(float fromZ, float toZ, Interval[] land)
    {
        if (fromZ >= toZ)
            return;
        materialRow.Clear();
        int nextLand = 0;
        foreach (Interval span in row)
        {
            float fromX = span.Min;
            int landCount = land?.Length ?? 0;
            while (nextLand < landCount && land[nextLand].Max - anchorX <= fromX)
                nextLand++;
            for (int i = nextLand; i < landCount && fromX < span.Max; i++)
            {
                float landMin = land[i].Min - anchorX;
                if (landMin >= span.Max)
                    break;
                float overlapFrom = Mathf.Max(fromX, landMin);
                float overlapTo = Mathf.Min(span.Max, land[i].Max - anchorX);
                AddSpan(fromX, overlapFrom, calm: false);
                AddSpan(overlapFrom, overlapTo, calm: true);
                fromX = overlapTo;
            }
            AddSpan(fromX, span.Max, calm: false);
        }

        // Continue identical horizontal spans through consecutive rows, so a rectangular
        // room needs only four surrounding quads regardless of its size.
        int index = 0;
        foreach (MaterialSpan span in materialRow)
        {
            while (index < active.Count && active[index].Span.CompareTo(span) < 0)
                EmitQuad(active[index++]);

            float startZ = fromZ;
            if (index < active.Count && active[index].Span.CompareTo(span) == 0)
                startZ = active[index++].FromZ;
            next.Add(new Strip(span, startZ, toZ));
        }

        while (index < active.Count)
            EmitQuad(active[index++]);
        active.Clear();
        (active, next) = (next, active);
    }

    private void AddSpan(float fromX, float toX, bool calm)
    {
        if (fromX < toX)
            materialRow.Add(new MaterialSpan(new Interval(fromX, toX), calm));
    }

    private void CacheAuthoredLand(float seaLevel)
    {
        cachedSeaLevel = seaLevel;
        landBands.Clear();
        bool aboveOpenSeabed = seaLevel >= AboveOpenSeabed;
        int minX = aboveOpenSeabed ? RaisedLandMinX : -AuthoredHalfWidth;
        int maxX = aboveOpenSeabed ? RaisedLandMaxX : AuthoredHalfWidth;
        int minZ = aboveOpenSeabed ? RaisedLandMinZ : -AuthoredHalfWidth;
        int maxZ = aboveOpenSeabed ? RaisedLandMaxZ : AuthoredHalfWidth;
        var columns = new List<Interval>();
        for (int z = minZ; z < maxZ; z += LandStep)
        {
            columns.Clear();
            int landStart = int.MinValue;
            for (int x = minX; x < maxX; x += LandStep)
            {
                bool land = !TideOceanCoast.IsAuthoredWater(x + LandStep * 0.5f, z + LandStep * 0.5f, seaLevel);
                if (land && landStart == int.MinValue)
                    landStart = x;
                else if (!land && landStart != int.MinValue)
                {
                    columns.Add(new Interval(landStart, x));
                    landStart = int.MinValue;
                }
            }
            if (landStart != int.MinValue)
                columns.Add(new Interval(landStart, maxX));
            if (columns.Count == 0)
                continue;

            int last = landBands.Count - 1;
            if (last >= 0 && landBands[last].ToZ == z && SameColumns(landBands[last].Columns, columns))
                landBands[last] = landBands[last] with { ToZ = z + LandStep };
            else
                landBands.Add(new LandBand(z, z + LandStep, columns.ToArray()));
        }
    }

    private static bool SameColumns(Interval[] before, List<Interval> after)
    {
        if (before.Length != after.Count)
            return false;
        for (int i = 0; i < before.Length; i++)
        {
            if (before[i].CompareTo(after[i]) != 0)
                return false;
        }
        return true;
    }

    private void EmitQuad(Strip strip)
    {
        float minX = strip.Span.X.Min;
        float maxX = strip.Span.X.Max;
        float minZ = strip.FromZ;
        float maxZ = strip.ToZ;
        List<int> indices = strip.Span.Calm ? calmTriangles : triangles;
        if (detailWindow is not Cutout window || maxX <= window.MinX || minX >= window.MaxX ||
            maxZ <= window.MinZ || minZ >= window.MaxZ)
        {
            EmitQuad(minX, maxX, minZ, maxZ, indices);
            return;
        }

        float lower = Mathf.Max(minZ, window.MinZ);
        float upper = Mathf.Min(maxZ, window.MaxZ);
        EmitQuad(minX, maxX, minZ, lower, indices);
        EmitQuad(minX, maxX, upper, maxZ, indices);
        EmitQuad(minX, Mathf.Max(minX, window.MinX), lower, upper, indices);
        EmitQuad(Mathf.Min(maxX, window.MaxX), maxX, lower, upper, indices);
    }

    private void EmitQuad(float minX, float maxX, float minZ, float maxZ, List<int> indices)
    {
        if (maxX <= minX || maxZ <= minZ)
            return;
        int first = vertices.Count;
        vertices.Add(new Vector3(minX, 0f, minZ));
        vertices.Add(new Vector3(maxX, 0f, minZ));
        vertices.Add(new Vector3(minX, 0f, maxZ));
        vertices.Add(new Vector3(maxX, 0f, maxZ));
        colors.Add(White);
        colors.Add(White);
        colors.Add(White);
        colors.Add(White);
        AddTwoSidedQuad(indices, first, first + 1, first + 2, first + 3);
    }

    internal static void AddTwoSidedQuad(List<int> triangles, int first, int right, int far, int farRight)
    {
        // Keep both windings so the surface is visible from above and below the sea.
        triangles.Add(first);
        triangles.Add(far);
        triangles.Add(right);
        triangles.Add(right);
        triangles.Add(far);
        triangles.Add(farRight);
        triangles.Add(first);
        triangles.Add(right);
        triangles.Add(far);
        triangles.Add(right);
        triangles.Add(farRight);
        triangles.Add(far);
    }

    internal readonly struct Cutout
    {
        internal readonly float MinX;
        internal readonly float MaxX;
        internal readonly float MinZ;
        internal readonly float MaxZ;

        internal Cutout(float x, float z, float halfWidth)
        {
            MinX = x - halfWidth;
            MaxX = x + halfWidth;
            MinZ = z - halfWidth;
            MaxZ = z + halfWidth;
        }
    }

    private readonly struct Interval
    {
        internal readonly float Min;
        internal readonly float Max;

        internal Interval(float min, float max)
        {
            Min = min;
            Max = max;
        }

        internal int CompareTo(Interval other)
        {
            int compare = Min.CompareTo(other.Min);
            return compare != 0 ? compare : Max.CompareTo(other.Max);
        }
    }

    private readonly record struct LandBand(float FromZ, float ToZ, Interval[] Columns);

    private readonly record struct MaterialSpan(Interval X, bool Calm)
    {
        internal int CompareTo(MaterialSpan other)
        {
            int compare = X.CompareTo(other.X);
            return compare != 0 ? compare : Calm.CompareTo(other.Calm);
        }
    }

    private readonly record struct Strip(MaterialSpan Span, float FromZ, float ToZ);
}
