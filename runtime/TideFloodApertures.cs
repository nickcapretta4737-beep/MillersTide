using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Util;
using Objects.Structures;

namespace MillersTide;

internal sealed class TideFloodApertures
{
    private const int MaximumGapWidth = 3;
    private static readonly Grid3[] Axes = { Grid3.East, Grid3.Up, Grid3.North };

    private readonly HashSet<Grid3> frameCenters = new();
    private readonly HashSet<Grid3> openSteelFrameCenters = new();
    private readonly HashSet<Grid3> wallFaces = new();
    private readonly HashSet<Grid3> faces = new();
    private readonly List<Grid3> probeOrder = new();
    internal IReadOnlyList<Grid3> ProbeOrder => probeOrder;

    internal ISet<Grid3> Faces => faces;
    internal HashSet<Grid3> FrameCenters => frameCenters;
    internal HashSet<Grid3> WallFaces => wallFaces;

    internal void Clear()
    {
        frameCenters.Clear();
        openSteelFrameCenters.Clear();
        wallFaces.Clear();
        faces.Clear();
        probeOrder.Clear();
    }

    internal void AddSupport(GridController world, Structure support)
    {
        if (support is Frame)
        {
            var center = new WorldGrid(support.CenterPosition);
            if (world.Get<Structure>(center) == support)
                (support.CanAirPass ? openSteelFrameCenters : frameCenters).Add(center.Value);
            return;
        }

        if (support.BlockingGrids == null)
            return;
        foreach (Grid3 face in support.BlockingGrids)
        {
            if (NormalAxis(face) >= 0 && world.GetFaceStructures(face).Contains(support))
                wallFaces.Add(face);
        }
    }

    internal void FindOpenings(GridController world)
    {
        // A run of missing or unwelded tiles can be a hole in a built shell. Require
        // supports on both ends of the run and on a second axis in the same plane.
        FindGaps(world, frameCenters, inFrames: true);
        FindGaps(world, wallFaces, inFrames: false);
        // Test known porous frame slots before inferred gaps in large shells.
        probeOrder.Clear();
        foreach (var face in faces)
            if (AtOpenFrame(face)) probeOrder.Add(face);
        foreach (var face in faces)
            if (!AtOpenFrame(face)) probeOrder.Add(face);
    }

    private bool AtOpenFrame(Grid3 face) =>
        openSteelFrameCenters.Count != 0 && TideFloodEntrances.TryGetSides(face, out var a, out var b) &&
        (openSteelFrameCenters.Contains(a) || openSteelFrameCenters.Contains(b));

    private void FindGaps(GridController world, HashSet<Grid3> supports, bool inFrames)
    {
        foreach (Grid3 support in supports)
        {
            int wallNormal = inFrames ? -1 : NormalAxis(support);
            for (int axis = 0; axis < Axes.Length; axis++)
            {
                if (axis == wallNormal)
                    continue;
                Grid3 firstGap = support + Axes[axis];
                if (supports.Contains(firstGap))
                    continue;
                Grid3 end = firstGap + Axes[axis];
                int width = 1;
                while (width < MaximumGapWidth && !supports.Contains(end))
                {
                    end += Axes[axis];
                    width++;
                }
                if (!supports.Contains(end))
                    continue;

                for (Grid3 gap = firstGap; gap != end; gap += Axes[axis])
                    AddPlanarOpenings(world, supports, gap, axis, wallNormal);
            }
        }
    }

    private void AddPlanarOpenings(GridController world, HashSet<Grid3> supports, Grid3 gap, int span, int wallNormal)
    {
        for (int cross = 0; cross < Axes.Length; cross++)
        {
            if (cross == span || cross == wallNormal)
                continue;

            // A shell without extra edge blocks can have an open frame beside
            // the space between its floor and roof. Check that shared face even
            // when the frame itself has no supports above and below it.
            if (wallNormal < 0 && openSteelFrameCenters.Count != 0)
            {
                Grid3 a = gap + Axes[cross], b = gap - Axes[cross];
                if (openSteelFrameCenters.Contains(a)) AddOpenFace(world, gap.Middle(a));
                if (openSteelFrameCenters.Contains(b)) AddOpenFace(world, gap.Middle(b));
            }

            if (!HasCrossSupport(supports, gap, Axes[cross]))
                continue;

            if (wallNormal >= 0)
            {
                AddOpenFace(world, gap);
                return;
            }

            // Cut the two faces of the open frame slot. Water can pass through
            // the slot even though treating it as a boundary makes the bay countable.
            Grid3 normal = Axes[3 - span - cross];
            AddOpenFace(world, gap.Middle(gap + normal));
            AddOpenFace(world, gap.Middle(gap - normal));
        }
    }

    private static bool HasCrossSupport(HashSet<Grid3> supports, Grid3 gap, Grid3 step) =>
        supports.Contains(gap + step) || supports.Contains(gap - step);

    private void AddOpenFace(GridController world, Grid3 face)
    {
        if (faces.Contains(face))
            return;
        Grid3 a = new WorldGrid(face).Value;
        Grid3 b = face - (a - face);
        if (IsOpen(world.GetCell(a), face) && IsOpen(world.GetCell(b), face))
            faces.Add(face);
    }

    private static bool IsOpen(Cell cell, Grid3 face) =>
        !Cell.IsInCrewModule(cell, out _) && cell?.IsOpenAir(allowCrewModules: false) != false &&
        cell?.IsOpenAir(face, allowCrewModules: false) != false;

    private static int NormalAxis(Grid3 face)
    {
        Grid3 inset = new WorldGrid(face).Value - face;
        Grid3 diameter = inset + inset;
        for (int axis = 0; axis < Axes.Length; axis++)
        {
            if (diameter == Axes[axis] || diameter + Axes[axis] == default)
                return axis;
        }
        return -1;
    }
}
