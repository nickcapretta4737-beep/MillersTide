using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Structures;
using Objects.Structures;
using UnityEngine;

namespace MillersTide;

internal sealed partial class WaveImpact
{
    private const int SurgeCellSize = 2;
    private const int SurgeSearchRadius = 24;
    private const int BasinRadius = 8;
    private const int MaximumBasinColumns = 24;
    private const int MaximumSurgeProbesPerSweep = 168;
    private const int MaximumSurgeWaterCellsPerWave = 32;
    private const int MaximumDeferredSurgeColumns = 512;
    private const float MaximumDeferredDistance = 110f;
    private const float BasinWaterDepth = 0.48f;
    private const float ShallowBasinWaterDepth = 0.23f;
    private const float BasinSpillClearance = 0.08f;
    private const float MaximumProbeDepthBelowSea = 56f;
    private const double MaximumSurgeLitresPerCell = 5600d;

    // Diagonal escape routes are included so a gap in the rim is treated as a drain.
    private static readonly Vector2Int[] BasinNeighbors =
    {
        new(0, -SurgeCellSize), new(SurgeCellSize, 0), new(0, SurgeCellSize), new(-SurgeCellSize, 0),
        new(-SurgeCellSize, -SurgeCellSize), new(SurgeCellSize, -SurgeCellSize),
        new(-SurgeCellSize, SurgeCellSize), new(SurgeCellSize, SurgeCellSize)
    };

    private readonly Dictionary<Vector2Int, float> _surgeGround = new();
    private readonly Dictionary<Grid3, bool> _surgeFaceSeals = new();
    private readonly Dictionary<Grid3, bool> _surgeSolidSeals = new();
    private readonly HashSet<Vector2Int> _surgeCandidates = new();
    private readonly Queue<Vector2Int> _surgeQueue = new();
    private readonly List<Vector2Int> _surgeParticipants = new();
    private readonly List<int> _surgeCellsPerParticipant = new();
    private readonly List<int> _surgeParticipantsNearFront = new();
    private readonly HashSet<Vector2Int> _basinChecked = new();
    private readonly List<Vector2Int> _basinColumns = new();
    private readonly HashSet<WorldGrid> _surgeWaterCells = new();
    private readonly RaycastHit[] _basinGroundHits = new RaycastHit[48];
    private int _surgeProbesRemaining;
    private int _surgeFirstPlayer;
    private int _surgeParticipantQuota;
    private bool _surgeProbeBudgetExceeded;
    private bool _surgePoolsFaulted;
    private bool _loggedSurgePoolsError;

    private void ResetSurgePools()
    {
        _surgeWaterCells.Clear();
        _surgeQueue.Clear();
        _surgePoolsFaulted = false;
    }

    private void RetainSurgePools(Vector3 normal, float previousFront, float currentFront, float seaLevel, float crestHeight)
    {
        var atmospheres = AtmosphericsController.World;
        var rooms = GridController.World?.RoomController;
        if (_surgePoolsFaulted || _surgeWaterCells.Count >= MaximumSurgeWaterCellsPerWave ||
            atmospheres == null || rooms == null || NetworkManager.IsClient)
            return;

        _surgeGround.Clear();
        _surgeFaceSeals.Clear();
        _surgeSolidSeals.Clear();
        _surgeCandidates.Clear();
        _surgeProbesRemaining = MaximumSurgeProbesPerSweep;
        float surfaceLimit = seaLevel + crestHeight;
        float probeTop = surfaceLimit + 2f;
        float probeBottom = seaLevel - MaximumProbeDepthBelowSea;

        try
        {
            CollectSurgeParticipants(normal, previousFront, currentFront, surfaceLimit);
            if (_surgeParticipants.Count == 0)
                return;

            QueueSurgeColumns(normal, previousFront, currentFront);
            while (_surgeQueue.Count > 0 && !SurgeBudgetSpent())
            {
                Vector2Int column = _surgeQueue.Peek();
                float distance = currentFront - SurgeColumnDistance(column, normal);
                if (distance > MaximumDeferredDistance)
                {
                    _surgeQueue.Dequeue();
                    continue;
                }

                _surgeProbeBudgetExceeded = false;
                CheckSurgeColumn(column, normal, currentFront, seaLevel, probeTop, probeBottom, atmospheres, rooms);
                if (_surgeProbeBudgetExceeded)
                    break;
                _surgeQueue.Dequeue();
            }
        }
        catch (Exception exception)
        {
            _surgePoolsFaulted = true;
            if (!_loggedSurgePoolsError)
            {
                _loggedSurgePoolsError = true;
                Debug.LogWarning($"Miller's Tide skipped terrain puddles: {exception.Message}");
            }
        }
    }

    private void CollectSurgeParticipants(Vector3 normal, float previousFront, float currentFront, float surfaceLimit)
    {
        _surgeParticipants.Clear();
        _surgeCellsPerParticipant.Clear();
        _surgeParticipantsNearFront.Clear();
        foreach (Human player in Human.AllHumans)
        {
            if (!player || player.IsDead || player.IsBeingDestroyed ||
                (!player.IsLocalPlayer && player.OrganBrain?.IsOnline != true))
                continue;

            Vector3 position = player.CenterPosition;
            if (position.y > surfaceLimit + 8f)
                continue;
            Vector2Int origin = SurgeColumn(new WorldGrid(position));
            if (SharesSurgeSite(origin))
                continue;
            float frontPosition = Vector3.Dot(position, normal);
            if (frontPosition + SurgeSearchRadius >= previousFront && frontPosition - SurgeSearchRadius <= currentFront)
                _surgeParticipantsNearFront.Add(_surgeParticipants.Count);
            _surgeParticipants.Add(origin);
            _surgeCellsPerParticipant.Add(0);
        }

        if (_surgeParticipants.Count == 0)
            return;
        _surgeParticipantQuota = Mathf.Max(1, (MaximumSurgeWaterCellsPerWave + _surgeParticipants.Count - 1) /
            _surgeParticipants.Count);
        foreach (WorldGrid grid in _surgeWaterCells)
        {
            int index = FindSurgeParticipant(SurgeColumn(grid));
            _surgeCellsPerParticipant[index]++;
        }
    }

    // Grid3 stores decimetres. Probes, sweep fronts and search radii use whole metres.
    private static Vector2Int SurgeColumn(WorldGrid grid)
    {
        Vector3 center = grid.Value.ToVector3();
        return new Vector2Int(Mathf.RoundToInt(center.x), Mathf.RoundToInt(center.z));
    }

    private bool SharesSurgeSite(Vector2Int origin)
    {
        foreach (Vector2Int site in _surgeParticipants)
        {
            if (PoolDistance(site, origin) <= SurgeSearchRadius)
                return true;
        }
        return false;
    }

    private void QueueSurgeColumns(Vector3 normal, float previousFront, float currentFront)
    {
        int participantCount = _surgeParticipantsNearFront.Count;
        if (participantCount == 0)
            return;
        int first = _surgeFirstPlayer % participantCount;
        _surgeFirstPlayer = (first + 1) % participantCount;

        // The normal tide crosses world X. Keep the ring and player order, visiting only the columns it crossed.
        bool alongX = normal.z == 0f && Mathf.Abs(normal.x) == 1f;
        int firstX = 0;
        int lastX = 0;
        if (alongX)
        {
            int firstFront = Mathf.FloorToInt(previousFront) + 1;
            int lastFront = Mathf.FloorToInt(currentFront);
            if (firstFront > lastFront)
                return;
            firstX = normal.x > 0f ? firstFront : -lastFront;
            lastX = normal.x > 0f ? lastFront : -firstFront;
        }

        for (int ring = 0; ring <= SurgeSearchRadius && _surgeQueue.Count < MaximumDeferredSurgeColumns; ring += SurgeCellSize)
        {
            for (int i = 0; i < participantCount && _surgeQueue.Count < MaximumDeferredSurgeColumns; i++)
            {
                Vector2Int origin = _surgeParticipants[_surgeParticipantsNearFront[(first + i) % participantCount]];
                int start = -ring;
                int end = ring;
                if (alongX)
                {
                    start = Math.Max(start, firstX - origin.x);
                    start += start & (SurgeCellSize - 1);
                    end = Math.Min(end, lastX - origin.x);
                }
                for (int x = start; x <= end && _surgeQueue.Count < MaximumDeferredSurgeColumns; x += SurgeCellSize)
                {
                    int z = ring - Mathf.Abs(x);
                    QueueSurgeColumn(origin + new Vector2Int(x, z), normal, previousFront, currentFront);
                    if (z != 0 && _surgeQueue.Count < MaximumDeferredSurgeColumns)
                        QueueSurgeColumn(origin + new Vector2Int(x, -z), normal, previousFront, currentFront);
                }
            }
        }
    }

    private void QueueSurgeColumn(Vector2Int column, Vector3 normal, float previousFront, float currentFront)
    {
        float position = SurgeColumnDistance(column, normal);
        if (position > previousFront && position <= currentFront && _surgeCandidates.Add(column))
            _surgeQueue.Enqueue(column);
    }

    private bool SurgeBudgetSpent() => _surgeProbesRemaining <= 0 || _surgeWaterCells.Count >= MaximumSurgeWaterCellsPerWave;

    private void CheckSurgeColumn(Vector2Int column, Vector3 normal, float currentFront,
        float seaLevel, float probeTop, float probeBottom, AtmosphericsController atmospheres, RoomController rooms)
    {
        if (_surgeCellsPerParticipant[FindSurgeParticipant(column)] >= _surgeParticipantQuota ||
            !TrySurgeGround(column, probeTop, probeBottom, out float floor))
            return;

        // Keep terrain heights for the rim search, but never spend the
        // search budget trying to retain water in a dirt-bottomed pit.
        if (!TideSoil.HasFloor(GridController.World, BasinBottom(column, floor).Value)) return;
        float waterline = floor + BasinWaterDepth;
        if (waterline <= seaLevel || waterline > probeTop - 2f)
            return;
        if (!FindClosedBasin(column, waterline, probeTop, probeBottom))
        {
            waterline = floor + ShallowBasinWaterDepth;
            if (_surgeProbeBudgetExceeded || waterline <= seaLevel ||
                !FindClosedBasin(column, waterline, probeTop, probeBottom))
                return;
        }

        foreach (Vector2Int basinColumn in _basinColumns)
        {
            if (_surgeWaterCells.Count >= MaximumSurgeWaterCellsPerWave)
                break;
            float distance = currentFront - SurgeColumnDistance(basinColumn, normal);
            if (distance < 0f || distance > MaximumDeferredDistance)
                continue;

            float bottom = _surgeGround[basinColumn];
            if (waterline - bottom < 0.12f)
                continue;
            int participant = FindSurgeParticipant(basinColumn);
            PourIntoBasinColumn(basinColumn, bottom, waterline, participant, atmospheres, rooms);
        }
    }

    private int FindSurgeParticipant(Vector2Int column)
    {
        int nearest = 0;
        int nearestDistance = PoolDistance(_surgeParticipants[0], column);
        for (int i = 1; i < _surgeParticipants.Count; i++)
        {
            int distance = PoolDistance(_surgeParticipants[i], column);
            if (distance < nearestDistance)
            {
                nearest = i;
                nearestDistance = distance;
            }
        }
        return nearest;
    }

    private static int PoolDistance(Vector2Int first, Vector2Int second) =>
        Mathf.Abs(first.x - second.x) + Mathf.Abs(first.y - second.y);

    private static float SurgeColumnDistance(Vector2Int column, Vector3 normal) =>
        column.x * normal.x + column.y * normal.z;

    private bool FindClosedBasin(Vector2Int origin, float waterline, float probeTop, float probeBottom)
    {
        float rim = waterline + BasinSpillClearance;
        bool hasBank = false;
        foreach (Vector2Int offset in BasinNeighbors)
        {
            Vector2Int neighbor = origin + offset;
            if ((_surgeGround.TryGetValue(neighbor, out float neighborHeight) && neighborHeight >= rim) ||
                HasWatertightRim(origin, neighbor, rim))
            {
                hasBank = true;
                continue;
            }
            if (!TrySurgeGround(neighbor, probeTop, probeBottom, out neighborHeight))
                return false;
            hasBank |= neighborHeight >= rim;
        }
        if (!hasBank)
            return false;

        _basinChecked.Clear();
        _basinColumns.Clear();
        _basinChecked.Add(origin);
        _basinColumns.Add(origin);
        for (int index = 0; index < _basinColumns.Count; index++)
        {
            Vector2Int from = _basinColumns[index];
            foreach (Vector2Int offset in BasinNeighbors)
            {
                Vector2Int neighbor = from + offset;
                if (_basinChecked.Contains(neighbor))
                    continue;
                if (_surgeGround.TryGetValue(neighbor, out float neighborHeight) && neighborHeight >= rim)
                {
                    _basinChecked.Add(neighbor);
                    continue;
                }
                if (HasWatertightRim(from, neighbor, rim))
                    continue;
                _basinChecked.Add(neighbor);
                if (!TrySurgeGround(neighbor, probeTop, probeBottom, out neighborHeight))
                    return false;
                if (neighborHeight >= rim)
                    continue;
                if (Math.Max(Math.Abs(neighbor.x - origin.x), Math.Abs(neighbor.y - origin.y)) >= BasinRadius ||
                    _basinColumns.Count >= MaximumBasinColumns)
                    return false;
                _basinColumns.Add(neighbor);
            }
        }
        return true;
    }

    private bool HasWatertightRim(Vector2Int column, Vector2Int neighbor, float height)
    {
        if (column.x == neighbor.x || column.y == neighbor.y)
            return IsSealedBasinEdge(column, neighbor, height);

        // A diagonal gap drains the pool if either route around that corner is open.
        var eastWest = new Vector2Int(neighbor.x, column.y);
        var northSouth = new Vector2Int(column.x, neighbor.y);
        return (IsSealedBasinEdge(column, eastWest, height) || IsSealedBasinEdge(eastWest, neighbor, height)) &&
            (IsSealedBasinEdge(column, northSouth, height) || IsSealedBasinEdge(northSouth, neighbor, height));
    }

    private bool IsSealedBasinEdge(Vector2Int column, Vector2Int neighbor, float height)
    {
        var current = new WorldGrid(new Vector3(column.x, height, column.y));
        var next = new WorldGrid(new Vector3(neighbor.x, height, neighbor.y));
        var direction = new Vector3((neighbor.x - column.x) * 0.5f, 0f, (neighbor.y - column.y) * 0.5f);
        Grid3 faceGrid = current.Value + new Grid3(direction);
        if (_surgeFaceSeals.TryGetValue(faceGrid, out bool sealedFace))
            return sealedFace;
        GridController world = GridController.World;
        sealedFace = HasSolidSeal(world, next) || HasSolidSeal(world, current) ||
            HasCoverOnBasinFace(world, current, next, direction, faceGrid);
        _surgeFaceSeals.Add(faceGrid, sealedFace);
        return sealedFace;
    }

    private bool HasSolidSeal(GridController world, WorldGrid cell)
    {
        if (!_surgeSolidSeals.TryGetValue(cell.Value, out bool seal))
        {
            seal = IsIntactSeal(world.Get<Structure>(cell));
            _surgeSolidSeals.Add(cell.Value, seal);
        }
        return seal;
    }

    private static bool HasCoverOnBasinFace(GridController world, WorldGrid current, WorldGrid next, Vector3 direction,
        Grid3 faceGrid)
    {
        if (IsIntactSeal(world.GetFaceStructure(current.Value, direction)) ||
            IsIntactSeal(world.GetFaceStructure(next.Value, -direction)))
            return true;
        foreach (Structure face in world.GetFaceStructures(faceGrid))
        {
            if (IsIntactSeal(face))
                return true;
        }
        return false;
    }

    private bool TrySurgeGround(Vector2Int column, float probeTop, float probeBottom, out float height)
    {
        if (_surgeGround.TryGetValue(column, out height))
            return !float.IsNaN(height);
        if (_surgeProbesRemaining <= 0)
        {
            _surgeProbeBudgetExceeded = true;
            return false;
        }

        _surgeProbesRemaining--;
        Vector3 origin = new Vector3(column.x, probeTop, column.y);
        int hits = Physics.RaycastNonAlloc(origin, Vector3.down, _basinGroundHits, probeTop - probeBottom,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        height = float.NaN;
        // A crowded ray can omit the true highest surface. Let that column drain rather than flood it.
        if (hits < _basinGroundHits.Length)
        {
            for (int i = 0; i < hits; i++)
            {
                RaycastHit hit = _basinGroundHits[i];
                if (hit.normal.y >= 0.55f && (!float.IsFinite(height) || hit.point.y > height) &&
                    SupportsBasin(hit.collider))
                    height = hit.point.y;
            }
        }
        _surgeGround.Add(column, height);
        return !float.IsNaN(height);
    }

    private static bool SupportsBasin(Collider collider) => collider &&
        (collider.gameObject.layer == (int)Layers.Terrain ||
            (Thing.TryFind(collider, out Thing thing) && thing is Structure structure && IsIntactSeal(structure) &&
                (structure is Frame || (structure is Wall or Door && IsHorizontalWall(structure)))));

    private static WorldGrid BasinBottom(Vector2Int column, float height) =>
        new(new Vector3(column.x, height + 0.16f, column.y));

    private void PourIntoBasinColumn(Vector2Int column, float terrainFloor, float waterline, int participant,
        AtmosphericsController atmospheres, RoomController rooms)
    {
        var grid = BasinBottom(column, terrainFloor);
        // A porous bottom drains the entire column, including the upper layer.
        if (!TideSoil.HasFloor(GridController.World, grid.Value)) return;
        Vector3 center = grid.Value.ToVector3();
        for (int height = 0; height < 2 && _surgeWaterCells.Count < MaximumSurgeWaterCellsPerWave &&
            _surgeCellsPerParticipant[participant] < _surgeParticipantQuota; height++)
        {
            float cellBottom = center.y - SurgeCellSize * 0.5f;
            float ratio = Mathf.Clamp01((waterline - cellBottom) / SurgeCellSize);
            if (ratio < 0.06f || IsProtectedSurgeCell(grid, rooms))
                return;

            if (AddSurgeWater(grid, ratio, atmospheres))
                _surgeCellsPerParticipant[participant]++;
            center += Vector3.up * SurgeCellSize;
            grid = new WorldGrid(center);
        }
    }

    private static bool IsProtectedSurgeCell(WorldGrid grid, RoomController rooms) =>
        RoomController.IsRoomValid(rooms.GetRoom(grid)) || Cell.IsInCrewModule(grid, out _);

    private bool AddSurgeWater(WorldGrid grid, float fillRatio, AtmosphericsController atmospheres)
    {
        // The stock clone creates a world atmosphere even in solid terrain. Check both the
        // structure grid and the voxel volume, including locations with no instantiated Cell.
        if (_surgeWaterCells.Contains(grid) || _wetCells.Contains(grid) || _floodedCells.ContainsKey(grid) ||
            !GridController.World.CanContainAtmos(grid, allowCrewModules: false) ||
            AtmosphereHelper.GetWorldVolume(grid.Value.ToVector3()).ToDouble() * fillRatio < 100d)
            return false;

        Atmosphere atmosphere = atmospheres.GetAtmosphereLocal(grid, allowCrewModules: false) ??
            atmospheres.CloneGlobalAtmosphere(grid, allowCrewModules: false);
        if (atmosphere == null || atmosphere.BeingDestroyed || atmosphere.Mode != AtmosphereHelper.AtmosphereMode.World ||
            RoomController.IsRoomValid(atmosphere.Room))
            return false;

        double targetLitres = atmosphere.Volume.ToDouble() * fillRatio;
        double litres = Math.Min(MaximumSurgeLitresPerCell, targetLitres - atmosphere.TotalVolumeLiquids.ToDouble());
        double litresPerMole = TideSeawater.MolarVolume * TideSeawater.WorldScale;
        if (litres < 100d || litresPerMole <= 0d)
            return false;

        GasMixture pool = TideSeawater.Create(litres / litresPerMole);
        AtmosphericEventInstance.CreateAdd(atmosphere, pool);
        _surgeWaterCells.Add(grid);
        return true;
    }
}
