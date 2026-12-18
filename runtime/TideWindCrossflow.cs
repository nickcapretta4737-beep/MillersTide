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
        int Length, int Turns, float Aperture, int Parent);
    private readonly record struct Opening(Grid3 FirstStep, Grid3 FaceDirection, Grid3 Outside, float Quality, int Parent);
    private readonly PathNode[] queue = new PathNode[MaximumNodes];
    private readonly HashSet<Grid3> visited = new(MaximumNodes);
    private readonly Dictionary<Grid3, bool> airCells = new();
    private readonly Dictionary<Grid3, bool> skyCells = new();
    private readonly Dictionary<Grid3, float> faceAreas = new();
    private readonly RaycastHit[] roofHits = new RaycastHit[12];

    internal void BeginSample()
    {
        airCells.Clear();
        skyCells.Clear();
        faceAreas.Clear();
    }

    // Native room membership can disappear as soon as a door opens. Read actual cell faces on the main thread.
    internal float Measure(GridController world, Vector3 rotor, Vector3 downwind, out bool covered)
    {
        covered = false;
        RoomController rooms = world?.RoomController;
        if (rooms == null || !world.IsWorld || !WorldManager.HasGravityAtHeight(rotor.y) || IsWet(rooms, rotor))
            return 0f;

        Grid3 start = new WorldGrid(rotor).Value;
        if (!IsAirCell(world, start))
            return 0f;

        downwind.y = 0f;
        if (!TideSchedule.IsFinite(downwind.sqrMagnitude) || downwind.sqrMagnitude < 0.0001f)
            return 0f;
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

    private float MeasureOpenings(GridController world, RoomController rooms, Grid3 start, Vector3 downwind,
        bool rotorHasOpenSky, float best, Opening? reserved = null, ReadOnlySpan<Grid3> blocked = default)
    {
        // Grow one tree from the rotor. Branches with different first steps cannot
        // share a choke point. Keep the best route per first step and exterior wall.
        visited.Clear();
        visited.Add(start);
        int count = 1;
        Span<Opening> openings = stackalloc Opening[GridController.CARDINAL_NEIGHBOUR_COUNT * 4];
        int openingCount = 0;
        if (reserved is Opening route)
        {
            openings[openingCount++] = route;
            foreach (Grid3 grid in blocked)
                visited.Add(grid);
        }
        queue[0] = new PathNode(start, default, default, 0, 0, 1f, -1);
        Span<Grid3> neighbors = stackalloc Grid3[GridController.CARDINAL_NEIGHBOUR_COUNT];
        for (int index = 0; index < count; index++)
        {
            PathNode node = queue[index];
            if (node.Length >= MaximumPathLength)
                continue;
            int neighborCount = 0;
            world.GetNeighborCells(node.Grid, neighbors, ref neighborCount);
            for (int n = 0; n < neighborCount; n++)
            {
                Grid3 next = neighbors[n];
                if (visited.Contains(next))
                    continue;
                Grid3 step = next - node.Grid;
                bool vertical = step == Grid3.Up || step == Grid3.Down;
                if (vertical && rotorHasOpenSky)
                    continue;
                float aperture = Mathf.Min(node.Aperture, FaceArea(world, rooms, node.Grid, next));
                if (aperture <= 0f)
                    continue;

                Grid3 first = node.Length == 0 ? step : node.FirstStep;
                int length = node.Length + 1;
                int turns = node.Turns + (node.Length != 0 && step != node.LastStep ? 1 : 0);
                float quality = Mathf.Sqrt(aperture) / (1f + LossPerExtraCell * (length - 1) + LossPerTurn * turns);
                if (quality * CoveredSpeed <= best)
                    continue;

                if (HasOpenSky(world, next) && (!rotorHasOpenSky || HasOpenRun(world, rooms, next, step)))
                {
                    // Stop at outside air. A skylight or the far edge of one hangar door isn't another side.
                    if (vertical)
                        continue;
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
                    visited.Add(next);
                    queue[count++] = new PathNode(next, first, step, length, turns, aperture, index);
                }
            }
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

    private int TraceRoute(Opening opening, Span<Grid3> path)
    {
        int length = 0;
        for (int i = opening.Parent; i > 0; i = queue[i].Parent)
            path[length++] = queue[i].Grid;
        return length;
    }

    private float FaceArea(GridController world, RoomController rooms, Grid3 from, Grid3 to)
    {
        Grid3 face = from.Middle(to);
        if (faceAreas.TryGetValue(face, out float area))
            return area;

        if (!IsOpenFace(world, from, to, face))
        {
            faceAreas.Add(face, 0f);
            return 0f;
        }

        Vector3 center = face.ToVector3();
        Vector3 normal = (to.ToVector3() - from.ToVector3()) * 0.5f;
        Vector3 right = normal.x != 0f ? Vector3.forward : Vector3.right;
        Vector3 up = normal.y != 0f ? Vector3.forward : Vector3.up;
        int open = 0;
        for (int a = -1; a <= 1; a += 2)
        {
            for (int b = -1; b <= 1; b += 2)
            {
                Vector3 sample = center + (right * a + up * b) * 0.5f;
                if (!IsWet(rooms, sample - normal * FaceInset) && !IsWet(rooms, sample + normal * FaceInset) &&
                    !IsSolid(sample - normal * 0.5f) && !IsSolid(sample + normal * 0.5f))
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

    private bool IsOpenFace(GridController world, Grid3 from, Grid3 to, Grid3 face)
    {
        if (!IsAirCell(world, from) || !IsAirCell(world, to) ||
            world.GetCell(from)?.IsOpenAir(face, allowCrewModules: false) == false ||
            world.GetCell(to)?.IsOpenAir(face, allowCrewModules: false) == false)
            return false;

        Span<Vector3> faceVoxels = stackalloc Vector3[4];
        return world.IsVoxelFaceOpen(from, to, face, faceVoxels);
    }

    private bool IsAirCell(GridController world, Grid3 grid)
    {
        if (!airCells.TryGetValue(grid, out bool open))
        {
            Cell cell = world.GetCell(grid);
            open = !Cell.IsInCrewModule(cell, out _) && world.CanContainAtmos(grid, allowCrewModules: false) &&
                AtmosphereHelper.CanContainAtmos(grid);
            airCells.Add(grid, open);
        }
        return open;
    }

    private bool HasOpenSky(GridController world, Grid3 grid)
    {
        if (skyCells.TryGetValue(grid, out bool open))
            return open;

        Grid3 above = grid + Grid3.Up;
        open = IsOpenFace(world, grid, above, grid.Middle(above)) && !HasOverheadCover(grid.ToVector3());
        skyCells.Add(grid, open);
        return open;
    }

    private bool HasOverheadCover(Vector3 origin)
    {
        var terrain = VoxelTerrain.Instance;
        // The unbounded voxel ray can hit an asteroid or the Moon kilometres
        // above an outdoor rotor. Use the same local range as the collider ray.
        if (terrain && VoxelTerrain.Octree != null &&
            terrain.OctreeRaycast(origin, Vector3.up, out Vector3? hit) &&
            (!hit.HasValue || hit.Value.y - origin.y <= RoofCheckHeight))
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

    private static bool IsSolid(Vector3 point) =>
        VoxelTerrain.GetDensityAtSize(Vector3Int.FloorToInt(point), 1) >= SolidDensity;

    private static bool IsWet(RoomController rooms, Vector3 point) =>
        (point.y < TideSchedule.SeaLevelAt(point.x) && !RoomController.IsRoomValid(rooms.GetRoom(point))) ||
        AtmosphereHelper.IsSubmerged(point);
}
