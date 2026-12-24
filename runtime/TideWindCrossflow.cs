using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Structures;
using Assets.Scripts.Util;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

internal sealed class TideWindCrossflow
{
    private const int MaximumNodes = 512;
    private const int MaximumPathLength = 24;
    private const float CrosswindSpeed = 0.6f;
    private const float RoofCheckHeight = 96f;
    private const float FaceInset = 0.05f;
    private const float SolidDensity = 127f / 255f;
    private const float StandardDoorwayArea = 0.72f;
    private const float LargeDoorwayArea = 0.94f;
    private const float CoveredSpeed = 0.95f;
    private const float LossPerExtraCell = 0.055f;
    private const float LossPerTurn = 0.13f;
    private const int MaximumStraightSide = 9;
    private const int CorridorLaneCount = 9;
    private const float WideRunLossPerCell = 0.014f;
    private const float FullCorridorArea = 5f;

    private readonly record struct PathNode(Grid3 Grid, Grid3 FirstStep, Grid3 LastStep,
        int Length, int Turns, float Aperture, int Parent, int CellIndex);
    private readonly record struct Opening(Grid3 FirstStep, Grid3 FaceDirection, Grid3 Outside, float Quality, int Parent);
    private readonly PathNode[] queue = new PathNode[MaximumNodes];
    private Link[] links = Array.Empty<Link>();
    private int linkCount, search;
    private readonly Dictionary<Grid3, int> cellIndices = new(MaximumNodes);
    private CellSample[] cells = new CellSample[MaximumNodes];
    private readonly Dictionary<Grid3, float> faceAreas = new();
    private readonly RaycastHit[] roofHits = new RaycastHit[12];

    // Cache by cell for this synchronous survey only. A null native cell
    // can still be open air, so keep the atmosphere result separately.
    private struct CellSample
    {
        internal Cell Native;
        internal bool Air, SkyKnown, OpenSky, NoCrossflow;
        internal int Tested, Blocked;
        internal int FirstLink, LinkCount, Visited;
    }

    // Each rotor keeps its own path and turn costs. Only the ordered
    // neighbours and physical apertures are shared during this sample.
    private struct Link
    {
        internal Grid3 Grid;
        internal int Target;
        internal float Area;
    }

    internal void BeginSample()
    {
        Array.Clear(cells, 0, cellIndices.Count);
        cellIndices.Clear();
        faceAreas.Clear();
        linkCount = search = 0;
    }

    // Native room membership can disappear as soon as a door opens. Read actual cell faces on the main thread.
    internal float Measure(GridController world, Vector3 rotor, Vector3 downwind, out bool covered)
    {
        covered = false;
        RoomController rooms = world?.RoomController;
        if (rooms == null || !world.IsWorld || !WorldManager.HasGravityAtHeight(rotor.y) || IsWet(rooms, rotor))
            return 0f;

        Grid3 start = new WorldGrid(rotor).Value;
        int startIndex = CellIndex(world, start);
        if (!cells[startIndex].Air)
            return 0f;

        downwind.y = 0f;
        if (!TideSchedule.IsFinite(downwind.sqrMagnitude) || downwind.sqrMagnitude < 0.0001f)
            return 0f;
        if (cells[startIndex].NoCrossflow)
        {
            covered = true;
            return 0f;
        }
        downwind.Normalize();

        bool rotorHasOpenSky = HasOpenSky(world, start);
        covered = !rotorHasOpenSky;
        float straight;
        if (rotorHasOpenSky)
        {
            bool eastWest = HasOpenRun(world, rooms, start, Grid3.East) && HasOpenRun(world, rooms, start, Grid3.West);
            bool northSouth = HasOpenRun(world, rooms, start, Grid3.North) && HasOpenRun(world, rooms, start, Grid3.South);
            if (eastWest && northSouth)
                return 1f;
            straight = eastWest ? BlendWind(downwind.x) : northSouth ? BlendWind(downwind.z) : 0f;
        }
        else
            straight = MeasureStraightCorridor(world, rooms, start, downwind);
        if (straight >= CoveredSpeed)
            return straight;
        return MeasureOpenings(world, rooms, start, downwind, rotorHasOpenSky, straight);
    }

    // Wind across a real opening still draws air through a bay. Blend the projected
    // and transverse components continuously as the prevailing heading turns.
    private static float BlendWind(float alignment) =>
        Mathf.Sqrt(CrosswindSpeed * CrosswindSpeed + (1f - CrosswindSpeed * CrosswindSpeed) * alignment * alignment);

    private float MeasureStraightCorridor(GridController world, RoomController rooms, Grid3 start, Vector3 downwind)
    {
        float east = Mathf.Abs(downwind.x);
        float north = Mathf.Abs(downwind.z);
        bool eastWest = east >= north;
        float mainAlignment = eastWest ? east : north;
        float crossAlignment = eastWest ? north : east;
        Grid3 axis = eastWest ? Grid3.East : Grid3.North;
        Grid3 otherAxis = eastWest ? Grid3.North : Grid3.East;
        float main = MeasureStraightAxis(world, rooms, start, axis, otherAxis, mainAlignment);
        if (main >= CoveredSpeed * BlendWind(Mathf.Sqrt(crossAlignment)))
            return main;
        return Mathf.Max(main, MeasureStraightAxis(world, rooms, start, otherAxis, axis, crossAlignment));
    }

    private float MeasureStraightAxis(GridController world, RoomController rooms, Grid3 start,
        Grid3 axis, Grid3 across, float alignment)
    {
        Grid3 reverse = default(Grid3) - axis;
        int ahead = TraceStraightRun(world, rooms, start, axis);
        if (ahead == 0)
            return 0f;
        int behind = TraceStraightRun(world, rooms, start, reverse);
        if (behind == 0)
            return 0f;

        Grid3 opposite = default(Grid3) - across;
        Span<Grid3> offsets = stackalloc Grid3[CorridorLaneCount]
        {
            default, across, opposite, Grid3.Up, Grid3.Down,
            across + Grid3.Up, opposite + Grid3.Up, across + Grid3.Down, opposite + Grid3.Down
        };
        Span<float> aheadLanes = stackalloc float[CorridorLaneCount];
        Span<float> behindLanes = stackalloc float[CorridorLaneCount];
        float aheadArea = MeasureStraightLanes(world, rooms, start, axis, ahead, offsets, aheadLanes);
        if (aheadArea <= 1f)
            return 0f;
        float behindArea = MeasureStraightLanes(world, rooms, start, reverse, behind, offsets, behindLanes);
        if (behindArea <= 1f)
            return 0f;

        float matchingLanes = 0f;
        for (int i = 0; i < CorridorLaneCount; i++)
            matchingLanes += Mathf.Min(aheadLanes[i], behindLanes[i]);
        // Cross-section connectivity lets air change lanes, with less credit for offset openings.
        float effectiveArea = Mathf.Lerp(matchingLanes, Mathf.Min(aheadArea, behindArea), 0.35f);
        float width = Mathf.Clamp01((effectiveArea - 1f) / (FullCorridorArea - 1f));
        float centralClearance = Mathf.Sqrt(Mathf.Min(aheadLanes[0], behindLanes[0]));
        float windAlignment = Mathf.Lerp(alignment, Mathf.Sqrt(alignment), width);
        float extraCells = (ahead + behind) * 0.5f - 1f;
        float loss = Mathf.Lerp(LossPerExtraCell, WideRunLossPerCell, width) * extraCells;
        return CoveredSpeed * centralClearance * BlendWind(windAlignment) / (1f + loss);
    }

    private int TraceStraightRun(GridController world, RoomController rooms, Grid3 grid, Grid3 step)
    {
        for (int i = 1; i <= MaximumStraightSide; i++)
        {
            Grid3 next = grid + step;
            if (FaceArea(world, rooms, grid, next) <= 0f)
                return 0;
            if (HasOpenSky(world, next))
                return i;
            grid = next;
        }
        return 0;
    }

    private float MeasureStraightLanes(GridController world, RoomController rooms, Grid3 grid, Grid3 step,
        int length, ReadOnlySpan<Grid3> offsets, Span<float> lanes)
    {
        lanes.Fill(1f);
        Span<float> links = stackalloc float[CorridorLaneCount];
        for (int index = 1; index <= length; index++)
        {
            Grid3 next = grid + step;
            bool atOpening = index == length;
            lanes[0] = Mathf.Min(lanes[0], FaceArea(world, rooms, grid, next));
            for (int i = 1; i <= 4; i++)
                links[i] = FaceArea(world, rooms, grid, grid + offsets[i]);
            for (int i = 5; i < CorridorLaneCount; i++)
            {
                if (lanes[i] <= 0f)
                    continue;
                Grid3 corner = grid + offsets[i];
                int lateral = 1 + (i - 5) % 2;
                int vertical = 3 + (i - 5) / 2;
                float link = links[lateral] > 0f
                    ? Mathf.Min(links[lateral], FaceArea(world, rooms, grid + offsets[lateral], corner)) : 0f;
                if (link < 1f && links[vertical] > 0f)
                    link = Mathf.Max(link, Mathf.Min(links[vertical], FaceArea(world, rooms, grid + offsets[vertical], corner)));
                links[i] = link;
            }

            float sideArea = 0f;
            for (int i = 1; i < CorridorLaneCount; i++)
            {
                float area = Mathf.Min(lanes[i], links[i]);
                if (area > 0f)
                {
                    Grid3 from = grid + offsets[i];
                    Grid3 to = next + offsets[i];
                    area = Mathf.Min(area, FaceArea(world, rooms, from, to));
                    // An exterior cell beside the shed cannot masquerade as part of its cross-section.
                    if (area > 0f && (HasOpenSky(world, from) || HasOpenSky(world, to) != atOpening))
                        area = 0f;
                }
                lanes[i] = area;
                sideArea += area;
            }
            if (sideArea <= 0f || atOpening)
                return lanes[0] + sideArea;
            grid = next;
        }
        return 0f;
    }

    private bool HasOpenRun(GridController world, RoomController rooms, Grid3 start, Grid3 step)
    {
        Grid3 first = start + step;
        Grid3 second = first + step;
        return FaceArea(world, rooms, start, first) >= 1f && FaceArea(world, rooms, first, second) >= 1f &&
            HasOpenSky(world, first) && HasOpenSky(world, second);
    }

    private Span<Link> Neighbors(GridController world, in PathNode node, Span<Grid3> scratch)
    {
        ref CellSample sample = ref cells[node.CellIndex];
        if (sample.LinkCount == 0)
        {
            int count = 0;
            world.GetNeighborCells(node.Grid, scratch, ref count);
            if (linkCount + count > links.Length)
                Array.Resize(ref links, Math.Max(MaximumNodes * GridController.CARDINAL_NEIGHBOUR_COUNT, links.Length * 2));
            sample.FirstLink = linkCount;
            sample.LinkCount = count;
            for (int n = 0; n < count; n++)
                links[linkCount++] = new Link { Grid = scratch[n], Target = -1, Area = -1f };
        }
        return links.AsSpan(sample.FirstLink, sample.LinkCount);
    }

    private float MeasureOpenings(GridController world, RoomController rooms, Grid3 start, Vector3 downwind,
        bool rotorHasOpenSky, float best, Opening? reserved = null, ReadOnlySpan<Grid3> blocked = default)
    {
        // Grow one tree from the rotor. Branches with different first steps cannot
        // share a choke point. Keep the best route per first step and exterior wall.
        int visit = ++search;
        int startIndex = cellIndices[start];
        cells[startIndex].Visited = visit;
        int count = 1;
        Span<Opening> openings = stackalloc Opening[GridController.CARDINAL_NEIGHBOUR_COUNT * 4];
        int openingCount = 0;
        if (reserved is Opening route)
        {
            openings[openingCount++] = route;
            foreach (Grid3 grid in blocked)
                cells[cellIndices[grid]].Visited = visit;
        }
        queue[0] = new PathNode(start, default, default, 0, 0, 1f, -1, startIndex);
        Span<Grid3> neighbors = stackalloc Grid3[GridController.CARDINAL_NEIGHBOUR_COUNT];
        bool complete = !rotorHasOpenSky && !reserved.HasValue && best == 0f;
        for (int index = 0; index < count; index++)
        {
            ref readonly PathNode node = ref queue[index];
            if (node.Length >= MaximumPathLength)
            {
                complete = false;
                break; // Breadth first: later paths cannot be shorter.
            }
            if (best > 0f)
            {
                // Use the same rounding order as the per-edge test. No
                // child can gain clearance or lose a turn.
                float lengthCost = 1f + LossPerExtraCell * node.Length;
                if (1f / lengthCost * CoveredSpeed <= best) break;
                if (Mathf.Sqrt(node.Aperture) / (lengthCost + LossPerTurn * node.Turns) * CoveredSpeed <= best)
                    continue;
            }
            Span<Link> adjacent = Neighbors(world, node, neighbors);
            for (int n = 0; n < adjacent.Length; n++)
            {
                ref Link link = ref adjacent[n];
                int target = link.Target;
                if (link.Area == 0f || (target >= 0 && cells[target].Visited == visit)) continue;
                Grid3 next = link.Grid;
                Grid3 step = next - node.Grid;
                bool vertical = step == Grid3.Up || step == Grid3.Down;
                if (vertical && rotorHasOpenSky)
                    continue;
                // Do not probe blocked paths or new vertical neighbours
                // until the current search would actually enter them.
                if (target < 0)
                {
                    target = link.Target = CellIndex(world, next);
                    if (cells[target].Visited == visit) continue;
                }
                if (link.Area < 0f) link.Area = FaceArea(world, rooms, node.Grid, next, node.CellIndex, target);
                float aperture = Mathf.Min(node.Aperture, link.Area);
                if (aperture <= 0f)
                    continue;

                Grid3 first = node.Length == 0 ? step : node.FirstStep;
                int length = node.Length + 1;
                int turns = node.Turns + (node.Length != 0 && step != node.LastStep ? 1 : 0);
                // With no competing straight path, every positive aperture
                // advances. Only the exits need the square root and division.
                float quality = 0f;
                if (best > 0f)
                {
                    quality = PathQuality(aperture, length, turns);
                    if (quality * CoveredSpeed <= best) continue;
                }

                if (HasOpenSky(world, next, target) && (!rotorHasOpenSky || HasOpenRun(world, rooms, next, step)))
                {
                    // Stop at outside air. A skylight or the far edge of one hangar door isn't another side.
                    if (vertical)
                    {
                        complete = false;
                        continue;
                    }
                    if (openingCount > 0 && step != openings[0].FaceDirection)
                        complete = false;
                    if (best == 0f) quality = PathQuality(aperture, length, turns);
                    int i = 0;
                    while (i < openingCount && (openings[i].FirstStep != first || openings[i].FaceDirection != step))
                        i++;
                    if (i == openingCount || quality > openings[i].Quality)
                        openings[i] = new Opening(first, step, next, quality, index);
                    if (i == openingCount)
                        openingCount++;
                    continue;
                }

                if (count < queue.Length)
                {
                    cells[target].Visited = visit;
                    queue[count++] = new PathNode(next, first, step, length, turns, aperture, index, target);
                }
                else complete = false;
            }
        }
        // Straight lanes require opposite exits and bent routes require
        // different exit normals. If a full unpruned search found zero
        // exits or just one side, no covered rotor here can use either.
        if (complete)
        {
            for (int i = 0; i < count; i++)
                cells[queue[i].CellIndex].NoCrossflow = true;
            return 0f;
        }
        Opening firstRoute = default, secondRoute = default;
        for (int i = 0; i < openingCount; i++)
        for (int j = 0; j < i; j++)
        {
            Opening a = openings[i], b = openings[j];
            if (a.FaceDirection == b.FaceDirection || a.Outside == b.Outside)
                continue;
            if (a.FirstStep == b.FirstStep)
            {
                if (Mathf.Min(a.Quality, b.Quality) > Mathf.Min(firstRoute.Quality, secondRoute.Quality))
                    (firstRoute, secondRoute) = (a, b);
                continue;
            }
            // Grid steps are 2 m. Opposing exit normals have a 4 m difference.
            float alignment = Vector3.Dot((a.FaceDirection - b.FaceDirection).ToVector3() * 0.25f, downwind);
            best = Mathf.Max(best, CoveredSpeed * Mathf.Min(a.Quality, b.Quality) * BlendWind(alignment));
        }
        // Both shortest paths to offset doors can start the same way. Reserve each
        // route in turn and look for a separate return path around it.
        if (best == 0f && !reserved.HasValue && firstRoute.Quality > 0f)
        {
            Span<Grid3> pathA = stackalloc Grid3[MaximumPathLength];
            Span<Grid3> pathB = stackalloc Grid3[MaximumPathLength];
            int lengthA = TraceRoute(firstRoute, pathA);
            int lengthB = TraceRoute(secondRoute, pathB);
            best = MeasureOpenings(world, rooms, start, downwind, rotorHasOpenSky, best, firstRoute, pathA[..lengthA]);
            if (best == 0f)
                best = MeasureOpenings(world, rooms, start, downwind, rotorHasOpenSky, best, secondRoute, pathB[..lengthB]);
        }
        return best;
    }

    private static float PathQuality(float aperture, int length, int turns) =>
        Mathf.Sqrt(aperture) / (1f + LossPerExtraCell * (length - 1) + LossPerTurn * turns);

    private int TraceRoute(Opening opening, Span<Grid3> path)
    {
        int length = 0;
        for (int i = opening.Parent; i > 0; i = queue[i].Parent)
            path[length++] = queue[i].Grid;
        return length;
    }

    private float FaceArea(GridController world, RoomController rooms, Grid3 from, Grid3 to,
        int aIndex = -1, int bIndex = -1)
    {
        Grid3 face = from.Middle(to);
        if (faceAreas.TryGetValue(face, out float area))
            return area;

        if (aIndex < 0) aIndex = CellIndex(world, from);
        if (bIndex < 0 && cells[aIndex].Air) bIndex = CellIndex(world, to);
        if (bIndex < 0 || !CellAllowsAir(aIndex, bIndex, face))
        {
            faceAreas.Add(face, 0f);
            return 0f;
        }

        // Grid3 components are decimetres. Keep centres, probes and layer
        // thresholds together in world metres on both sides of the face.
        Vector3 center = face.ToVector3();
        Vector3 fromCenter = from.ToVector3(), toCenter = to.ToVector3();
        Vector3 normal = (toCenter - fromCenter) * 0.5f;
        Vector3 right = normal.x != 0f ? Vector3.forward : Vector3.right;
        Vector3 up = normal.y != 0f ? Vector3.forward : Vector3.up;
        Vector3 inset = normal * FaceInset;
        Vector3 half = normal * 0.5f;
        ref CellSample sideA = ref cells[aIndex];
        ref CellSample sideB = ref cells[bIndex];
        // Each clear aperture already requires an empty voxel on BOTH
        // sides. That implies the native IsVoxelFaceOpen test (at least one
        // open voxel per side) without a second set of terrain reads.
        int open = 0;
        for (int a = -1; a <= 1; a += 2)
        {
            for (int b = -1; b <= 1; b += 2)
            {
                Vector3 sample = center + (right * a + up * b) * 0.5f;
                if (!IsWetFace(rooms, ref sideA, fromCenter.y, sample - inset) &&
                    !IsWetFace(rooms, ref sideB, toCenter.y, sample + inset) &&
                    !IsSolid(ref sideA, fromCenter, sample - half) && !IsSolid(ref sideB, toCenter, sample + half))
                    open++;
            }
        }

        area = open * 0.25f;
        if (area > 0f)
        {
            foreach (Structure structure in world.GetFaceStructures(face))
            {
                if (structure is Door door)
                {
                    area *= door.BlockingGrids is { Length: > 1 } ? LargeDoorwayArea : StandardDoorwayArea;
                    break;
                }
            }
        }
        faceAreas.Add(face, area);
        return area;
    }

    private bool CellAllowsAir(int from, int to, Grid3 face) =>
        cells[to].Air && cells[from].Native?.IsOpenAir(face, allowCrewModules: false) != false &&
        cells[to].Native?.IsOpenAir(face, allowCrewModules: false) != false;

    private int CellIndex(GridController world, Grid3 grid)
    {
        if (cellIndices.TryGetValue(grid, out int index)) return index;
        Cell cell = world.GetCell(grid);
        bool air = !Cell.IsInCrewModule(cell, out _) && world.CanContainAtmos(grid, allowCrewModules: false) &&
            AtmosphereHelper.CanContainAtmos(grid);
        index = cellIndices.Count;
        if (index == cells.Length) Array.Resize(ref cells, index * 2);
        cells[index] = new CellSample { Native = cell, Air = air };
        cellIndices.Add(grid, index);
        return index;
    }

    private bool HasOpenSky(GridController world, Grid3 grid) => HasOpenSky(world, grid, CellIndex(world, grid));

    private bool HasOpenSky(GridController world, Grid3 grid, int index) =>
        cells[index].SkyKnown ? cells[index].OpenSky : ProbeSky(world, grid, index);

    private bool ProbeSky(GridController world, Grid3 grid, int index)
    {
        Grid3 above = grid + Grid3.Up;
        Grid3 face = grid.Middle(above);
        Span<Vector3> faceVoxels = stackalloc Vector3[4];
        // A dry path already tested a matching pair of open voxels through
        // this face. A zero area could just be water, so still check the sky.
        bool open = faceAreas.TryGetValue(face, out float area) && area > 0f;
        if (!open)
            open = cells[index].Air && CellAllowsAir(index, CellIndex(world, above), face) &&
                world.IsVoxelFaceOpen(grid, above, face, faceVoxels);
        open = open && !HasOverheadCover(grid.ToVector3());
        cells[index].SkyKnown = true;
        cells[index].OpenSky = open;
        return open;
    }

    private bool HasOverheadCover(Vector3 origin)
    {
        if (TerrainOverhead(origin))
            return true;

        int count = Physics.RaycastNonAlloc(origin, Vector3.up, roofHits, RoofCheckHeight,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Collider collider = roofHits[i].collider;
            if (collider && (collider.gameObject.layer == (int)Layers.Terrain ||
                Thing.TryFind(collider, out Thing thing) && thing is Structure cover && cover &&
                !cover.IsBeingDestroyed && !cover.CanAirPass))
                return true;
        }
        return count == roofHits.Length;
    }

    // A vertical ray has no curvature offset. Walk the same live octree
    // leaves and density threshold as OctreeRaycast, but stop at the local
    // roof limit instead of tracing every column through the orbital field.
    internal static bool TerrainOverhead(Vector3 origin)
    {
        var tree = VoxelTerrain.Octree;
        if (tree == null || !VoxelTerrain.Instance) return false;
        var cell = VoxelTerrain.WorldToOctreeSpace(origin, VoxelConstants.OriginOffsetInt);
        int top = cell.y + (int)RoofCheckHeight;
        int depth = tree.MaxDepth;
        while (cell.y <= top && !tree.OutsideBounds(cell))
        {
            var node = VoxelTerrain.Get(cell.x, cell.y, cell.z, (sbyte)depth);
            if (node.Density > 230) return true;
            // Leaf edges are aligned to powers of two in octree space.
            // If a tile is still loading, don't skip an unknown region.
            int shift = depth - node.Depth;
            int size = node.Depth >= 0 && shift is >= 0 and < 30 ? 1 << shift : 1;
            cell.y = (cell.y & -size) + size;
        }
        return false;
    }

    // A 2 m cell has eight 1 m corner voxels. The face samples are exactly
    // half a metre from the centre along each axis, including negative grids.
    private static bool IsSolid(ref CellSample sample, Vector3 center, Vector3 point)
    {
        int bit = 1 << ((point.x >= center.x ? 1 : 0) | (point.y >= center.y ? 2 : 0) | (point.z >= center.z ? 4 : 0));
        if ((sample.Tested & bit) == 0)
        {
            if (VoxelTerrain.GetDensityAtSize(Vector3Int.FloorToInt(point), 1) >= SolidDensity)
                sample.Blocked |= bit;
            sample.Tested |= bit;
        }
        return (sample.Blocked & bit) != 0;
    }

    private static bool IsWetFace(RoomController rooms, ref CellSample sample, float centerY, Vector3 point)
    {
        // Local liquid has one level per atmospheric cell. Below high water the
        // ocean also varies with X, so keep all four individual samples there.
        if (point.y < TideSchedule.SeaLevel) return IsWet(rooms, point);
        // Bits 8–11 hold floor, lower wall, upper wall and ceiling samples
        // at -0.95, -0.5, +0.5 and +0.95 m relative to the cell centre.
        float height = point.y - centerY;
        int bit = height < -0.75f ? 256 : height < 0f ? 512 : height < 0.75f ? 1024 : 2048;
        if ((sample.Tested & bit) == 0)
        {
            if (AtmosphereHelper.IsSubmerged(point)) sample.Blocked |= bit;
            sample.Tested |= bit;
        }
        return (sample.Blocked & bit) != 0;
    }

    private static bool IsWet(RoomController rooms, Vector3 point) =>
        (point.y < TideSchedule.SeaLevelAt(point.x) && !RoomController.IsRoomValid(rooms.GetRoom(point))) ||
        AtmosphereHelper.IsSubmerged(point);
}
