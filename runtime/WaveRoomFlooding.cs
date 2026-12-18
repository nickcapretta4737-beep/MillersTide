using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Structures;
using Assets.Scripts.Util;
using UnityEngine;

namespace MillersTide;

internal sealed partial class WaveImpact
{
    internal const int MaximumFloodedCells = 2048;
    internal const int MaximumFloodDamagedPrinters = 2048;
    private const float FloodDoorSearchMargin = 12f;
    private const float FloodEntranceRetryDistance = 32f;
    private const float FloodApertureScanInterval = 24f;
    private const float FloodApertureRetryDistance = 96f;
    private const float FloodShellSearchMargin = 64f;
    private const int MaximumApertureProbesPerSweep = 8;
    private const int ApertureVisitBudgetPerSweep = 4096;

    private readonly TideRoomWater _roomWater;
    private readonly TideFloodEntrances _floodEntrances = new();
    private readonly TideFloodApertures _floodApertures = new();
    private readonly Func<Structure, Vector3, Vector3, bool> _isFloodEntranceShielded;
    private readonly Func<WorldGrid, bool> _isFloodCellHeld;
    private readonly List<Door> _floodDoors = new();
    private readonly List<Structure> _floodSupports = new();
    private readonly Dictionary<long, float> _floodDoorProbes = new();
    private readonly Dictionary<Grid3, float> _floodApertureProbes = new();
    private readonly Dictionary<WorldGrid, float> _floodedCells = new();
    private readonly List<WorldGrid> _releasedFloodCells = new();
    private readonly HashSet<long> _floodDamagedPrinterIds = new();
    private float _nextFloodApertureScan = float.NegativeInfinity;
    private float _nextFloodRelease = float.PositiveInfinity;
    private int _nextApertureProbe;

    internal WaveImpact(TideRoomWater roomWater, Action<Human, Vector3, float, long> notifyPlayerHit,
        Action<Human, Vector3, float, long> onStructureHit = null)
    {
        _roomWater = roomWater;
        _notifyPlayerHit = notifyPlayerHit;
        _notifyStructureHit = onStructureHit;
        _isFloodEntranceShielded = IsSheltered;
        _isFloodCellHeld = _floodedCells.ContainsKey;
    }

    private bool BeginFloodSearch(float currentFront)
    {
        _floodDoors.Clear();
        if (_roomWater == null || currentFront < _nextFloodApertureScan)
            return false;
        _nextFloodApertureScan = currentFront + FloodApertureScanInterval;
        return true;
    }

    private void CollectFloodSupport(Structure support, float distance, float currentFront, float height, float crestTop)
    {
        if (height <= crestTop + FloodShellSearchMargin &&
            currentFront >= distance - FloodShellSearchMargin &&
            currentFront < distance + TideSchedule.WaveTailReach + FloodShellSearchMargin &&
            support.GridController == GridController.World && IsFloodShellPart(support))
            _floodSupports.Add(support);
    }

    internal static bool IsFloodShellPart(Structure part) =>
        IsIntactSeal(part) || part && !part.IsBeingDestroyed && !part.IsCursor && IsSteelFrameCell(part) && part.CanAirPass;

    private void CollectFloodEntrance(Door door, float distance, float currentFront, float height, float crestTop)
    {
        if (_roomWater == null || height >= crestTop ||
            distance < -TideSchedule.HalfReach - FloodDoorSearchMargin ||
            distance > TideSchedule.HalfReach + FloodDoorSearchMargin ||
            currentFront < distance - FloodDoorSearchMargin ||
            currentFront >= distance + TideSchedule.WaveTailReach + FloodDoorSearchMargin)
            return;

        long id = door.ReferenceId;
        if (!door.CanAirPass)
        {
            _floodDoorProbes.Remove(id);
            return;
        }

        if (!_floodDoorProbes.TryGetValue(id, out float nextProbe) || currentFront >= nextProbe)
            _floodDoors.Add(door);
    }

    private void ReleaseRoomFlooding(float currentFront)
    {
        if (_floodedCells.Count == 0 || currentFront < _nextFloodRelease)
            return;

        _nextFloodRelease = float.PositiveInfinity;
        foreach (var entry in _floodedCells)
        {
            if (currentFront >= entry.Value)
                _releasedFloodCells.Add(entry.Key);
            else
                _nextFloodRelease = Mathf.Min(_nextFloodRelease, entry.Value);
        }

        if (_releasedFloodCells.Count == 0)
            return;
        foreach (WorldGrid grid in _releasedFloodCells)
            _floodedCells.Remove(grid);
        _releasedFloodCells.Clear();
        PublishFloodedCells(GridController.World);
    }

    private void ApplyRoomFlooding(Vector3 normal, float currentFront, float crestTop, bool refreshApertures)
    {
        if (_roomWater == null)
            return;

        var world = GridController.World;
        if (refreshApertures)
        {
            _floodApertures.Clear();
            foreach (Structure support in _floodSupports)
            {
                if (IsFloodShellPart(support))
                    _floodApertures.AddSupport(world, support);
            }
            _floodSupports.Clear();
            _floodApertures.FindOpenings(world);
        }

        _floodEntrances.BeginSweep();
        bool membershipChanged;
        try
        {
            membershipChanged = CollectFloodwater(world, normal, currentFront, crestTop);
            if (refreshApertures)
            {
                try
                {
                    CollectOpenBasins(world, normal, currentFront, crestTop, ref membershipChanged);
                }
                catch (Exception exception)
                {
                    LogImpactTargetFailure(exception);
                }
            }
        }
        finally
        {
            _floodEntrances.EndSweep();
        }
        if (membershipChanged)
            PublishFloodedCells(world);
    }

    private bool CollectFloodwater(GridController world, Vector3 normal, float currentFront, float crestTop)
    {
        bool membershipChanged = false;
        foreach (Door door in _floodDoors)
        {
            if (!door || door.IsBeingDestroyed || door.GridController != world || !door.CanAirPass)
                continue;

            long id = door.ReferenceId;
            try
            {
                Vector3 entrance = door.CenterPosition;
                float entranceFront = Vector3.Dot(entrance, normal);
                _floodDoorProbes[id] = entranceFront > currentFront ? entranceFront : currentFront + FloodEntranceRetryDistance;
                IReadOnlyList<WorldGrid> cells = _floodEntrances.Find(world, door, normal, currentFront, crestTop,
                    _isFloodEntranceShielded, _isFloodCellHeld, _floodApertures.Faces);
                if (cells == null || cells.Count == 0 || !HoldFloodwater(cells, normal, entrance, ref membershipChanged))
                    continue;

                _floodDoorProbes[id] = float.PositiveInfinity;
            }
            catch (Exception exception)
            {
                LogImpactTargetFailure(exception);
            }
        }
        _floodDoors.Clear();

        int apertureProbes = 0;
        int apertureVisits = 0;
        // Resume after the last probe. Repeating the same early retries can
        // otherwise starve openings on the far side for the entire wake.
        var order = _floodApertures.ProbeOrder;
        for (int i = 0; i < order.Count && apertureProbes < MaximumApertureProbesPerSweep &&
            apertureVisits < ApertureVisitBudgetPerSweep; i++)
        {
            if (_nextApertureProbe >= order.Count) _nextApertureProbe = 0;
            Grid3 face = order[_nextApertureProbe++];
            Vector3 entrance = face.ToVector3();
            float entranceFront = Vector3.Dot(entrance, normal);
            float sinceFront = currentFront - entranceFront;
            if (Mathf.Abs(entranceFront) > TideSchedule.HalfReach || sinceFront < 0f ||
                sinceFront >= TideSchedule.WaveTailReach || entrance.y >= crestTop ||
                _floodApertureProbes.TryGetValue(face, out float nextProbe) && currentFront < nextProbe)
                continue;
            apertureProbes++;
            _floodApertureProbes[face] = currentFront + FloodApertureRetryDistance;
            try
            {
                IReadOnlyList<WorldGrid> cells = _floodEntrances.FindAperture(world, face, normal, currentFront, crestTop,
                    _isFloodEntranceShielded, _isFloodCellHeld, _floodApertures.Faces);
                if (cells.Count == 0 || !HoldFloodwater(cells, normal, entrance, ref membershipChanged))
                    continue;
                _floodApertureProbes[face] = float.PositiveInfinity;
            }
            catch (Exception exception)
            {
                LogImpactTargetFailure(exception);
            }
            finally
            {
                apertureVisits += _floodEntrances.LastVisitCount;
            }
        }

        return membershipChanged;
    }

    private bool HoldFloodwater(IReadOnlyList<WorldGrid> cells, Vector3 normal, Vector3 entrance, ref bool membershipChanged)
    {
        float farthest = Vector3.Dot(entrance, normal);
        int addedCells = 0;
        for (int i = 0; i < cells.Count; i++)
        {
            WorldGrid grid = cells[i];
            farthest = Mathf.Max(farthest, Vector3.Dot(grid.Value.ToVector3(), normal) + 1f);
            if (!_floodedCells.ContainsKey(grid))
                addedCells++;
        }
        if (addedCells > MaximumFloodedCells - _floodedCells.Count)
            return false;

        // Hold the whole connected space until the wake clears its downstream edge.
        float releaseFront = Mathf.Min(farthest, TideSchedule.HalfReach) + TideSchedule.WaveTailReach;
        for (int i = 0; i < cells.Count; i++)
        {
            WorldGrid grid = cells[i];
            if (!_floodedCells.TryGetValue(grid, out float previousRelease) || releaseFront > previousRelease)
            {
                _floodedCells[grid] = releaseFront;
                _nextFloodRelease = Mathf.Min(_nextFloodRelease, releaseFront);
            }
        }
        membershipChanged |= addedCells > 0;
        return true;
    }

    private bool InsideBreach(Vector3 point)
    {
        var grid = new WorldGrid(point);
        return _floodedCells.ContainsKey(grid) && !_floodEntrances.HasOpenSky(GridController.World, grid.Value);
    }

    private void PublishFloodedCells(GridController world)
    {
        if (_floodedCells.Count == 0)
        {
            _roomWater?.Clear();
            return;
        }

        _roomWater?.Publish(world, _floodedCells.Keys);
    }

    internal void StopRoomFlooding()
    {
        _floodDoors.Clear();
        _floodSupports.Clear();
        _floodApertures.Clear();
        _floodDoorProbes.Clear();
        _floodApertureProbes.Clear();
        _nextApertureProbe = 0;
        _nextFloodApertureScan = float.NegativeInfinity;
        _floodedCells.Clear();
        _nextFloodRelease = float.PositiveInfinity;
        _releasedFloodCells.Clear();
        _floodDamagedPrinterIds.Clear();
        _roomWater?.Clear();
    }

    private TidePersistedFloodCell[] CaptureFloodedCells()
    {
        var cells = new TidePersistedFloodCell[_floodedCells.Count];
        int index = 0;
        foreach (var entry in _floodedCells)
            cells[index++] = new TidePersistedFloodCell(CaptureCell(entry.Key), entry.Value);
        return cells;
    }

    private long[] CaptureFloodDamagedPrinterIds()
    {
        var ids = new long[_floodDamagedPrinterIds.Count];
        _floodDamagedPrinterIds.CopyTo(ids);
        return ids;
    }

    private void RestoreRoomFlooding(TidePersistedWaveState state)
    {
        foreach (var held in state.FloodedCells)
        {
            _floodedCells[RestoreCell(held.Cell)] = held.ReleaseFront;
            _nextFloodRelease = Mathf.Min(_nextFloodRelease, held.ReleaseFront);
        }
        _floodDamagedPrinterIds.UnionWith(state.FloodDamagedPrinterIds);
        PublishFloodedCells(GridController.World);
    }
}
