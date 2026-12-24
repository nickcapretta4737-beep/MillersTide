using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Structures;
using Assets.Scripts.Util;
using UnityEngine;

namespace MillersTide;

internal sealed class TideFloodEntrances
{
    private const int Outside = -1;
    private const int Unavailable = -2;
    private const int MaximumCompartmentCells = 768;
    private const int MaximumFloodCells = 1024;
    private const int MaximumVisitBudget = 4096;
    private const int MaximumRange = 480;
    private const int MaximumDoorFaces = 96;
    private const int MaximumCachedVoxelFaces = 16384;
    private const int MaximumExteriorRouteCells = 24;
    private const int MaximumExteriorRouteRange = 120; // 12 m on the native grid.

    private readonly Dictionary<Grid3, int> classification = new();
    private readonly List<Grid3> search = new();
    private readonly HashSet<Grid3> visited = new();
    private readonly List<Grid3> crossings = new();
    private readonly List<Grid3> interior = new();
    private readonly List<Grid3> adjoining = new();
    private readonly List<Compartment> compartments = new();
    private readonly List<int> floodQueue = new();
    private readonly HashSet<int> added = new();
    private readonly List<WorldGrid> result = new();
    // Only these faces passed the exposure, timing and shelter tests.
    // Contents of a connected room do not identify which opening supplied it.
    private readonly List<Grid3> exposedFaces = new();
    internal IReadOnlyList<Grid3> ExposedFaces => exposedFaces;
    internal float NextDoorFace { get; private set; }
    private readonly Dictionary<Grid3, bool> voxelFaces = new();
    private bool cacheVoxelFaces;
    private int visitsRemaining;
    private ISet<Grid3> apertureCuts;
    private Grid3? entranceAperture;
    private Vector3 sweepNormal;
    private float sweepFront;

    internal int LastVisitCount => MaximumVisitBudget - visitsRemaining;

    // Every door and aperture in one post-impact sweep sees the same voxel terrain.
    private float tailReach = TideSchedule.WaveTailReach;

    internal void BeginSweep(float reach = TideSchedule.WaveTailReach)
    {
        tailReach = reach;
        voxelFaces.Clear();
        cacheVoxelFaces = true;
    }

    internal void EndSweep() => cacheVoxelFaces = false;

    internal bool HasOpenSky(GridController world, Grid3 start)
    {
        // Real face seals still count here. Inferred cuts across a missing roof
        // are only boundaries for the compartment finder, never actual lids.
        visitsRemaining = MaximumVisitBudget;
        Span<Vector3> samples = stackalloc Vector3[4];
        return HasOpenRise(world, start, float.PositiveInfinity, samples, classify: false);
    }

    // Main-thread scratch results are valid until the next call.
    internal IReadOnlyList<WorldGrid> Find(GridController world, Door door, Vector3 normal, float currentFront,
        float crestTop, Func<Structure, Vector3, Vector3, bool> isShielded, Func<WorldGrid, bool> isHeld = null,
        ISet<Grid3> knownApertures = null)
    {
        result.Clear();
        exposedFaces.Clear();
        NextDoorFace = float.PositiveInfinity;
        if (world?.RoomController == null || !world.IsWorld || !door || door.GridController != world ||
            door.IsBeingDestroyed || !door.IsOpen || !door.CanAirPass || door.BlockingGrids == null || isShielded == null)
            return result;

        BeginSearch(knownApertures, null, normal, currentFront);
        Span<Vector3> samples = stackalloc Vector3[4];
        int faceCount = Math.Min(door.BlockingGrids.Length, MaximumDoorFaces);
        for (int i = 0; i < faceCount && visitsRemaining > 0; i++)
        {
            Grid3 face = door.BlockingGrids[i];
            float distance = Vector3.Dot(face.ToVector3(), normal);
            if (distance > currentFront)
            {
                NextDoorFace = Mathf.Min(NextDoorFace, distance);
                continue;
            }
            if (world.GetFaceStructures(face).Contains(door))
                ProbeFace(world, face, door, crestTop, isShielded, isHeld, samples);
        }
        return CollectFloodedCells(world, crestTop, samples);
    }

    // The face is the mouth of the bounded side, including when the missing frame occupied a whole cell.
    internal IReadOnlyList<WorldGrid> FindAperture(GridController world, Grid3 face, Vector3 normal, float currentFront,
        float crestTop, Func<Structure, Vector3, Vector3, bool> isShielded, Func<WorldGrid, bool> isHeld = null,
        ISet<Grid3> knownApertures = null)
    {
        result.Clear();
        exposedFaces.Clear();
        visitsRemaining = MaximumVisitBudget;
        if (world?.RoomController == null || !world.IsWorld || isShielded == null || HasApertureSeal(world, face))
            return result;

        BeginSearch(knownApertures, face, normal, currentFront);
        Span<Vector3> samples = stackalloc Vector3[4];
        ProbeFace(world, face, null, crestTop, isShielded, isHeld, samples);
        return CollectFloodedCells(world, crestTop, samples);
    }

    private void BeginSearch(ISet<Grid3> knownApertures, Grid3? entrance, Vector3 normal, float currentFront)
    {
        classification.Clear();
        interior.Clear();
        adjoining.Clear();
        compartments.Clear();
        added.Clear();
        floodQueue.Clear();
        visitsRemaining = MaximumVisitBudget;
        apertureCuts = knownApertures;
        entranceAperture = entrance;
        sweepNormal = normal;
        sweepFront = currentFront;
    }

    private void ProbeFace(GridController world, Grid3 face, Door door, float crestTop,
        Func<Structure, Vector3, Vector3, bool> isShielded, Func<WorldGrid, bool> isHeld,
        Span<Vector3> samples)
    {
        Vector3 position = face.ToVector3();
        if (!IsUnderSurge(position, crestTop) || !TryGetSides(face, out Grid3 a, out Grid3 b))
            return;

        Cell aCell = world.GetCell(a);
        if (!CanEnter(aCell) || !CanCross(world, a, b, face, aCell, samples))
            return;

        int first = Classify(world, a, crestTop, samples);
        int second = Classify(world, b, crestTop, samples);
        if (first >= 0 && second >= 0)
        {
            if (first == second || isHeld == null)
                return;
            if (ContainsHeldWater(first, isHeld))
                AddCompartment(second);
            if (ContainsHeldWater(second, isHeld))
                AddCompartment(first);
            return;
        }

        int room = first >= 0 && second == Outside ? first : second >= 0 && first == Outside ? second : Unavailable;
        if (room >= 0)
        {
            Grid3 exterior = first == Outside ? a : b;
            if (HasExposedOpening(world, door, position, exterior, -sweepNormal, crestTop, isShielded, samples))
            {
                exposedFaces.Add(face);
                AddCompartment(room);
            }
        }
    }

    private IReadOnlyList<WorldGrid> CollectFloodedCells(GridController world, float crestTop, Span<Vector3> samples)
    {
        for (int index = 0; index < floodQueue.Count && result.Count < MaximumFloodCells; index++)
        {
            Compartment room = compartments[floodQueue[index]];
            if (room.EndCell - room.FirstCell > MaximumFloodCells - result.Count)
                continue;

            for (int i = room.FirstCell; i < room.EndCell; i++)
                result.Add(new WorldGrid(interior[i]));
            for (int i = room.FirstCrossing; i < room.EndCrossing && visitsRemaining > 0; i++)
            {
                int adjoiningRoom = Classify(world, adjoining[i], crestTop, samples);
                if (adjoiningRoom >= 0)
                    AddCompartment(adjoiningRoom);
            }
        }

        return result;
    }

    internal static bool TryGetSides(Grid3 face, out Grid3 positive, out Grid3 negative)
    {
        positive = new WorldGrid(face).Value;
        Grid3 inset = positive - face;
        negative = face - inset;
        // A native face center is 10 decimetres from its cell on a single axis.
        return Math.Abs(inset.x) == 10 && inset.y == 0 && inset.z == 0 ||
            inset.x == 0 && Math.Abs(inset.y) == 10 && inset.z == 0 ||
            inset.x == 0 && inset.y == 0 && Math.Abs(inset.z) == 10;
    }

    private int Classify(GridController world, Grid3 start, float crestTop, Span<Vector3> samples)
    {
        if (classification.TryGetValue(start, out int known))
            return known;
        if (visitsRemaining <= 0)
            return Unavailable;

        // Native room identity can survive a door opening briefly. It is just a hint
        // against mistaking a large native room for outside when a search hits its cap.
        bool hasNativeRoom = RoomController.IsRoomValid(world.RoomController.GetRoom(start));
        if (!hasNativeRoom && HasOpenRise(world, start, float.PositiveInfinity, samples))
        {
            classification.Add(start, Outside);
            return Outside;
        }

        visited.Clear();
        crossings.Clear();
        search.Clear();
        search.Add(start);
        visited.Add(start);
        Span<Grid3> neighbors = stackalloc Grid3[GridController.CARDINAL_NEIGHBOUR_COUNT];
        for (int index = 0; index < search.Count; index++)
        {
            if (visitsRemaining-- <= 0)
                return MarkSearch(Unavailable);
            Grid3 source = search[index];
            if (!hasNativeRoom && index > 0 && index % 48 == 0 &&
                HasOpenRise(world, source, float.PositiveInfinity, samples))
                return MarkSearch(Outside);

            Cell cell = world.GetCell(source);
            int neighborCount = 0;
            GridController.PopulateGridNeighbours(neighbors, ref neighborCount, source);
            for (int n = 0; n < neighborCount; n++)
            {
                Grid3 target = neighbors[n];
                if (visited.Contains(target) || target.ToVector3().y - 1f >= crestTop)
                    continue;

                Grid3 face = source.Middle(target);
                // Inferred openings bound the search. Once water enters a compartment,
                // it can travel through its open seams like it does through interior doors.
                bool aperture = IsApertureCut(face);
                if (aperture && HasApertureSeal(world, face))
                    continue;
                if (!CanCross(world, source, target, face, cell, samples))
                    continue;
                if (aperture || IsOpenDoorFace(world, face))
                {
                    if (face.ToVector3().y < crestTop)
                        crossings.Add(target);
                    continue;
                }

                if (classification.TryGetValue(target, out int connected))
                    return MarkSearch(connected);
                if (ExceedsRange(start, target) || search.Count >= MaximumCompartmentCells)
                    return MarkSearch(Unavailable);
                visited.Add(target);
                search.Add(target);
            }
        }

        int room = compartments.Count;
        compartments.Add(new Compartment(interior.Count, interior.Count + search.Count,
            adjoining.Count, adjoining.Count + crossings.Count));
        interior.AddRange(search);
        adjoining.AddRange(crossings);
        return MarkSearch(room);
    }

    private bool HasOpenRise(GridController world, Grid3 start, float crestTop, Span<Vector3> samples,
        bool classify = true)
    {
        for (Grid3 from = start, to = from + Grid3.Up; visitsRemaining > 0; from = to, to += Grid3.Up)
        {
            visitsRemaining--;
            if (to.ToVector3().y - 1f >= crestTop)
                return true;
            Grid3 face = from.Middle(to);
            if (classify && (IsApertureCut(face) || IsOpenDoorFace(world, face)) ||
                !CanCross(world, from, to, face, world.GetCell(from), samples))
                return false;
            if (ExceedsRange(start, to))
                return true;
        }
        return false;
    }

    private bool IsApertureCut(Grid3 face) => entranceAperture == face || apertureCuts?.Contains(face) == true;

    private static bool HasApertureSeal(GridController world, Grid3 face)
    {
        foreach (Structure structure in world.GetFaceStructures(face))
        {
            if (structure && !structure.IsBeingDestroyed && !structure.CanAirPass)
                return true;
        }
        return false;
    }

    private bool IsUnderSurge(Vector3 position, float crestTop)
    {
        float sinceFront = sweepFront - Vector3.Dot(position, sweepNormal);
        return sinceFront >= 0f && sinceFront < tailReach && position.y < crestTop;
    }

    private int MarkSearch(int room)
    {
        foreach (Grid3 cell in search)
            classification[cell] = room;
        return room;
    }

    private static bool ExceedsRange(Grid3 start, Grid3 target) =>
        Math.Abs(start.x - target.x) > MaximumRange || Math.Abs(start.y - target.y) > MaximumRange ||
        Math.Abs(start.z - target.z) > MaximumRange;

    private static bool CanEnter(Cell cell) =>
        !Cell.IsInCrewModule(cell, out _) && cell?.IsOpenAir(allowCrewModules: false) != false;

    private bool CanCross(GridController world, Grid3 from, Grid3 to, Grid3 face, Cell fromCell, Span<Vector3> samples)
    {
        Cell toCell = world.GetCell(to);
        return fromCell?.IsOpenAir(face, allowCrewModules: false) != false &&
            toCell?.IsOpenAir(face, allowCrewModules: false) != false && CanEnter(toCell) &&
            IsVoxelFaceOpen(world, from, to, face, samples);
    }

    private bool IsVoxelFaceOpen(GridController world, Grid3 from, Grid3 to, Grid3 face, Span<Vector3> samples)
    {
        if (!cacheVoxelFaces)
            return world.IsVoxelFaceOpen(from, to, face, samples);
        if (voxelFaces.TryGetValue(face, out bool open))
            return open;

        open = world.IsVoxelFaceOpen(from, to, face, samples);
        if (voxelFaces.Count < MaximumCachedVoxelFaces)
            voxelFaces.Add(face, open);
        return open;
    }

    private static bool IsOpenDoorFace(GridController world, Grid3 face)
    {
        foreach (Structure structure in world.GetFaceStructures(face))
        {
            if (structure is Door door && door && !door.IsBeingDestroyed && door.IsOpen && door.CanAirPass)
                return true;
        }
        return false;
    }

    private bool HasExposedOpening(GridController world, Door door, Vector3 face, Grid3 exterior, Vector3 upstream,
        float crestTop, Func<Structure, Vector3, Vector3, bool> isShielded, Span<Vector3> samples)
    {
        Vector3 outward = exterior.ToVector3() - face;
        Vector3 center = face + outward * 0.1f;
        if (!door && outward.y > 0f)
            return HasOpenRise(world, exterior, crestTop, samples, classify: false) &&
                !isShielded(null, center, Vector3.up);

        Vector3 across = outward.y == 0f ? Vector3.Cross(Vector3.up, outward) : Vector3.forward;
        Vector3 secondary = outward.y == 0f ? Vector3.up : Vector3.right;
        Vector3 left = center - across * 0.45f + secondary * 0.37f;
        Vector3 right = center + across * 0.45f + secondary * 0.37f;
        bool direct = center.y < crestTop && !isShielded(door, center, upstream) ||
            left.y < crestTop && !isShielded(door, left, upstream) ||
            right.y < crestTop && !isShielded(door, right, upstream);
        if (direct)
            return true;

        // The crest can pour down around a lee wall or into a roof hatch. Require
        // an open exterior column as well as a rock/collider probe from that side.
        if (outward.y < 0f || Vector3.Dot(outward, upstream) > 0f)
            return false;
        if (HasOpenRise(world, exterior, crestTop, samples) && !isShielded(door, center, Vector3.up))
            return true;

        // A nearby exterior edge can supply a recessed or covered side door.
        return door && outward.y == 0f && HasExteriorWaveRoute(world, door, exterior, face, outward, upstream,
            crestTop, isShielded, samples);
    }

    private bool HasExteriorWaveRoute(GridController world, Door door, Grid3 exterior, Vector3 face, Vector3 outward,
        Vector3 upstream, float crestTop, Func<Structure, Vector3, Vector3, bool> isShielded, Span<Vector3> samples)
    {
        // Classify has finished using these buffers. Stay on the exterior side and keep the detour local.
        search.Clear();
        visited.Clear();
        search.Add(exterior);
        visited.Add(exterior);
        Span<Grid3> neighbors = stackalloc Grid3[GridController.CARDINAL_NEIGHBOUR_COUNT];
        for (int index = 0; index < search.Count && visitsRemaining > 0; index++)
        {
            visitsRemaining--;
            Grid3 from = search[index];
            Vector3 center = from.ToVector3();
            if (IsUnderSurge(center, crestTop) && (!isShielded(door, center, upstream) ||
                (!isShielded(door, center, Vector3.up) && HasOpenRise(world, from, crestTop, samples, classify: false))))
                return true;

            Cell cell = world.GetCell(from);
            int neighborCount = 0;
            GridController.PopulateGridNeighbours(neighbors, ref neighborCount, from);
            for (int n = 0; n < neighborCount && search.Count < MaximumExteriorRouteCells; n++)
            {
                Grid3 to = neighbors[n];
                if (to.y != exterior.y || Math.Abs(to.x - exterior.x) > MaximumExteriorRouteRange ||
                    Math.Abs(to.z - exterior.z) > MaximumExteriorRouteRange || visited.Contains(to) ||
                    (classification.TryGetValue(to, out int known) && known != Outside))
                    continue;

                Vector3 position = to.ToVector3();
                Grid3 boundary = from.Middle(to);
                if (Vector3.Dot(position - face, outward) <= 0f || !IsUnderSurge(position, crestTop) ||
                    IsApertureCut(boundary) || IsOpenDoorFace(world, boundary) || !CanCross(world, from, to, boundary, cell, samples))
                    continue;

                visited.Add(to);
                search.Add(to);
            }
        }

        return false;
    }

    private bool ContainsHeldWater(int id, Func<WorldGrid, bool> isHeld)
    {
        Compartment room = compartments[id];
        for (int i = room.FirstCell; i < room.EndCell; i++)
        {
            if (isHeld(new WorldGrid(interior[i])))
                return true;
        }
        return false;
    }

    private void AddCompartment(int room)
    {
        if (added.Add(room))
            floodQueue.Add(room);
    }

    private readonly struct Compartment
    {
        internal readonly int FirstCell, EndCell, FirstCrossing, EndCrossing;

        internal Compartment(int firstCell, int endCell, int firstCrossing, int endCrossing)
        {
            FirstCell = firstCell;
            EndCell = endCell;
            FirstCrossing = firstCrossing;
            EndCrossing = endCrossing;
        }
    }
}
