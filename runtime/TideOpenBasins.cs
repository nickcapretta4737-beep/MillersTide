using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Structures;
using Assets.Scripts.Util;
using UnityEngine;

namespace MillersTide;

internal sealed partial class WaveImpact
{
    private static readonly Grid3[] BasinSides = { Grid3.East, -Grid3.East, Grid3.North, -Grid3.North };
    private readonly HashSet<Grid3> _basinExamined = new();
    private readonly HashSet<Grid3> _basinSupported = new();
    private readonly List<WorldGrid> _basinLayer = new();
    private readonly HashSet<Grid3> _basinInLayer = new();

    // Reuse the intact structure snapshot taken for doorless openings. A large
    // open top is outside to the room finder, but can retain water up to its rim.
    private void CollectOpenBasins(GridController world, Vector3 normal, float front, float top, ref bool changed)
    {
        if (world?.RoomController == null || !world.IsWorld || _floodedCells.Count >= MaximumFloodedCells)
            return;

        _basinExamined.Clear();
        _basinSupported.Clear();
        int remaining = ApertureVisitBudgetPerSweep;
        foreach (Grid3 frame in _floodApertures.FrameCenters)
        {
            if (remaining <= 0 || _floodedCells.Count >= MaximumFloodedCells) return;
            CheckBasinFloor(world, frame + Grid3.Up, normal, front, top, ref remaining, ref changed);
        }
        foreach (Grid3 face in _floodApertures.WallFaces)
        {
            if (remaining <= 0 || _floodedCells.Count >= MaximumFloodedCells) return;
            Grid3 above = new WorldGrid(face).Value;
            if (above.y > face.y)
                CheckBasinFloor(world, above, normal, front, top, ref remaining, ref changed);
        }
    }

    private void CheckBasinFloor(GridController world, Grid3 seed, Vector3 normal, float front, float top,
        ref int remaining, ref bool changed)
    {
        Vector3 entry = seed.ToVector3();
        float passed = front - Vector3.Dot(entry, normal);
        if (passed < 0f || passed >= TideSchedule.WaveTailReach || entry.y + 1f > top ||
            _floodApertures.FrameCenters.Contains(seed) || _basinExamined.Contains(seed) ||
            _floodedCells.ContainsKey(new WorldGrid(seed)) || RoomController.IsRoomValid(world.RoomController.GetRoom(seed)))
            return;

        // Start at an inside edge, skipping open flat decks. Check actual sky
        // access only after finding a complete, watertight layer underneath.
        bool edge = false;
        foreach (Grid3 side in BasinSides)
        {
            Grid3 next = seed + side;
            if (!_floodApertures.FrameCenters.Contains(next) && !_floodApertures.WallFaces.Contains(seed.Middle(next)))
                continue;
            edge = true;
            break;
        }
        if (!edge) return;

        bool first = true;
        while (remaining > 0 && seed.ToVector3().y + 1f <= top && TryBasinLayer(world, seed, ref remaining))
        {
            if (first)
            {
                bool exposed = false;
                foreach (WorldGrid tile in _basinLayer)
                {
                    Vector3 point = tile.Value.ToVector3();
                    float age = front - Vector3.Dot(point, normal);
                    if (age < 0f || age >= TideSchedule.WaveTailReach) continue;
                    if (--remaining < 0) return;
                    if (IsSheltered(null, point, Vector3.up) || !_floodEntrances.HasOpenSky(world, tile.Value))
                        continue;
                    exposed = true;
                    seed = tile.Value;
                    entry = point;
                    break;
                }
                if (!exposed) return;
                first = false;
            }

            // The existing host-side flood system fills these cells with real
            // liquid. Releasing the hold at the wake leaves that liquid in place.
            if (!HoldFloodwater(_basinLayer, normal, entry, ref changed)) return;
            foreach (WorldGrid tile in _basinLayer)
            {
                _basinSupported.Add(tile.Value);
                // Only overhead water supplies an open collector. Higher
                // layers in the same hold cannot be exterior sources.
                double arrival = Vector3.Dot(tile.Value.ToVector3(), normal) / TideSchedule.CrestSpeed;
                changed |= _floodInlets.TryAdd(tile.Value.Middle(tile.Value + Grid3.Up), arrival);
            }
            seed += Grid3.Up;
        }
    }

    private bool TryBasinLayer(GridController world, Grid3 seed, ref int remaining)
    {
        _basinLayer.Clear();
        _basinInLayer.Clear();
        _basinInLayer.Add(seed);
        _basinLayer.Add(new WorldGrid(seed));
        for (int i = 0; i < _basinLayer.Count; i++)
        {
            Grid3 here = _basinLayer[i].Value;
            if (--remaining < 0 || !_basinExamined.Add(here)) return false;
            Grid3 below = here - Grid3.Up;
            if (!_basinSupported.Contains(below) && !_floodApertures.FrameCenters.Contains(below) &&
                !_floodApertures.WallFaces.Contains(here.Middle(below)))
                return false;
            Cell cell = world.GetCell(here);
            if (Cell.IsInCrewModule(cell, out _) || cell?.IsOpenAir(allowCrewModules: false) == false ||
                RoomController.IsRoomValid(world.RoomController.GetRoom(here)))
                return false;

            foreach (Grid3 side in BasinSides)
            {
                Grid3 next = here + side;
                if (_basinInLayer.Contains(next) || _floodApertures.FrameCenters.Contains(next)) continue;
                Grid3 face = here.Middle(next);
                if (_floodApertures.WallFaces.Contains(face) || ClosedBasinDoor(world, face)) continue;
                if (_basinLayer.Count >= MaximumFloodedCells || _basinExamined.Contains(next)) return false;
                _basinInLayer.Add(next);
                _basinLayer.Add(new WorldGrid(next));
            }
        }
        return true;
    }

    private static bool ClosedBasinDoor(GridController world, Grid3 face)
    {
        foreach (Structure cover in world.GetFaceStructures(face))
            if (cover is Door && IsIntactSeal(cover))
                return true;
        return false;
    }
}
