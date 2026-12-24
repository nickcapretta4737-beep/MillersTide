using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Structures;
using Networks;
using Objects;
using Objects.Rockets;
using Objects.Structures;
using UnityEngine;

namespace MillersTide;

internal sealed partial class WaveImpact
{
    // Resistance normalizes the transient wave impulse into one pass's native health loss.
    private const float GlassWallResistancePsi = 350f;
    private const float IronWallResistancePsi = 470f;
    private const float SteelWallResistancePsi = 545f;
    private const float CompositeWallResistancePsi = 1000f;
    private const float ReinforcedWallResistancePsi = 1500f;
    private const float IronFrameResistancePsi = 700f;
    private const float SteelFrameResistancePsi = 1000f;
    private const float IronFrameDamageFraction = 0.50f;
    private const float ThinSteelHit = 20f;
    private const float DoorResistancePsi = 610f;
    private const float ReinforcedPressureRatingKpa = 1000f;
    private const float HighestDamageFraction = 0.60f;
    internal const float KingTideDamageScale = TideSchedule.MaximumPressurePsi / TideSchedule.PressurePsi;
    private const int ShelterDistance = 32;
    private const int MaximumWetCellsPerWave = 24;
    private const int BreachRetrySteps = 16;
    private const double MaximumWashInLitres = 1600d;

    private static readonly Vector3[] FrameFaces =
    {
        Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back
    };

    // Visiting shuttles are MonoBehaviours owned by the trade pad, not Things.
    private readonly List<(MonoBehaviour Target, float FrontPosition, long Id, Vector3 Position)> _sweepTargets = new();
    private readonly List<Structure> _floodedDevices = new();
    private readonly RaycastHit[] _shelterHits = new RaycastHit[32];
    private readonly HashSet<WorldGrid> _wetCells = new();
    private readonly List<(WorldGrid Grid, int StepsLeft)> _pendingBreaches = new();
    private readonly List<(WorldGrid Grid, Room Room)> _breachCandidates = new();
    private readonly Dictionary<Room, float> _breachedRooms = new();
    private readonly TideShoreForage _shoreForage = new();
    private readonly TideWindAirflow _turbineAirflow = new();
    private readonly TideTerrainShelter.Enclosures _buried = new();
    private Vector3 _sweepNormal;
    private double _lastBreachRetry = double.NegativeInfinity;
    private bool _loggedWashInError;
    private bool _loggedTargetError;

    internal void BeginWave()
    {
        _wetCells.Clear();
        _pendingBreaches.Clear();
        _breachedRooms.Clear();
        _playersHit.Clear();
        _lockerDropIds.Clear();
        _playersSawCrest.Clear();
        _playerPositions.Clear();
        _traderPositions.Clear();
        ResetStructureContacts();
        ResetSurgePools();
        StopRoomFlooding();
    }

    internal TidePersistedWaveState CaptureState()
    {
        var breachRecords = new TidePersistedBreach[_pendingBreaches.Count];
        for (int i = 0; i < _pendingBreaches.Count; i++)
        {
            var pending = _pendingBreaches[i];
            breachRecords[i] = new TidePersistedBreach(CaptureCell(pending.Grid), pending.StepsLeft);
        }

        var seenPlayers = new long[_playersSawCrest.Count];
        var hitPlayers = new long[_playersHit.Count];
        var lockerDrops = new long[_lockerDropIds.Count];
        _playersSawCrest.CopyTo(seenPlayers);
        _playersHit.CopyTo(hitPlayers);
        _lockerDropIds.CopyTo(lockerDrops);
        return new TidePersistedWaveState
        {
            PlayerSeenIds = seenPlayers,
            PlayerHitIds = hitPlayers,
            LockerDropIds = lockerDrops,
            WetCells = CaptureCells(_wetCells),
            SurgeCells = CaptureCells(_surgeWaterCells),
            PendingBreaches = breachRecords,
            FloodedCells = CaptureFloodedCells(),
            FloodDamagedPrinterIds = CaptureFloodDamagedPrinterIds()
        };
    }

    internal void RestoreState(TidePersistedWaveState state)
    {
        BeginWave();
        _lastBreachRetry = double.NegativeInfinity;
        if (state == null)
            return;

        _playersSawCrest.UnionWith(state.PlayerSeenIds);
        _playersHit.UnionWith(state.PlayerHitIds);
        _lockerDropIds.UnionWith(state.LockerDropIds);
        foreach (TidePersistedCell cell in state.WetCells)
            _wetCells.Add(RestoreCell(cell));
        foreach (TidePersistedCell cell in state.SurgeCells)
            _surgeWaterCells.Add(RestoreCell(cell));
        foreach (TidePersistedBreach breach in state.PendingBreaches)
        {
            if (breach.AttemptsLeft > 0)
                _pendingBreaches.Add((RestoreCell(breach.Cell), Math.Min(breach.AttemptsLeft, BreachRetrySteps)));
        }
        RestoreRoomFlooding(state);
    }

    private static TidePersistedCell[] CaptureCells(HashSet<WorldGrid> cells)
    {
        var result = new TidePersistedCell[cells.Count];
        int index = 0;
        foreach (WorldGrid grid in cells)
            result[index++] = CaptureCell(grid);
        return result;
    }

    private static TidePersistedCell CaptureCell(WorldGrid grid) => new(grid.Value.x, grid.Value.y, grid.Value.z);

    private static WorldGrid RestoreCell(TidePersistedCell cell) => new(cell.X, cell.Y, cell.Z);

    // Most structures are far from the crest. Before classifying hardware,
    // keep the full search band for doors and shell apertures. Long cables,
    // visiting traders and moving rocket parts can cross a different stripe
    // from their registered center. Only flood-sensitive devices and printers
    // need the extra check outside this band while a room is filling.
    internal static bool OutsideSweep(Structure part, Vector3 normal, float start, float end,
        float crestTop, bool refreshApertures, bool flooding = false, float tailReach = TideSchedule.WaveTailReach)
    {
        // Ordinary station pipes, cables and transformers implement IRocketInternals too.
        // A detached component uses its own center even if it is dedicated rocket hardware.
        if (part is INetworkedLandingPad or INetworkedRocketPart or IRocketInternals { RocketNetwork: not null })
            return false;
        Vector3 center = part.CenterPosition;
        float distance = Vector3.Dot(center, normal);
        if (distance > start && distance <= end && center.y < crestTop) return false;
        if (part is Cable cable)
            return !cable.IsStraight || cable.StraightUnitLength <= 1 ||
                OutsideCableRun(cable, center, distance, start, end, crestTop);
        if (flooding && (IsDestroyedOnImpact(part) || TideFloodPrinterDamage.IsPrinter(part))) return false;
        float margin;
        if (part is Door) margin = FloodDoorSearchMargin;
        else if (refreshApertures && part is Frame or Wall) margin = FloodShellSearchMargin;
        else return true;
        return center.y > crestTop + margin || end < distance - margin ||
            end >= distance + tailReach + margin;
    }

    internal void Apply(Vector3 normal, float previousFront, float currentFront, float seaLevel, float crestHeight,
        float pressurePsi, long pass)
    {
        if (!GameManager.RunSimulation || WorldManager.CurrentWorldId != TidePlugin.WorldId ||
            currentFront <= previousFront || crestHeight <= 0f || pressurePsi <= 0f || GridController.World == null)
            return;

        bool kingTide = TideSchedule.IsKingTide(pass);
        _activeTailReach = TideSchedule.TailReachForPass(pass);
        _sweepTargets.Clear();
        _rocketContacts.Clear();
        _floodedDevices.Clear();
        _hangarExposure.Clear();
        _buried.BeginSweep();
        bool refreshFloodApertures = BeginFloodSearch(currentFront);
        _sweepNormal = normal;
        Vector3 across = Vector3.Cross(Vector3.up, normal);
        ReleaseRoomFlooding(currentFront);
        bool flooding = _floodedCells.Count != 0;
        CollectPlayerContacts(normal, previousFront, currentFront);
        CollectStructureImpactWitnesses(normal, previousFront, currentFront);
        foreach (Thing thing in OcclusionManager.AllThings.Active())
        {
            if (!thing)
                continue;
            try
            {
                if (thing is DynamicThing cargo && StoredCargo(cargo))
                    continue;
                if (thing is Structure fixedPart &&
                    OutsideSweep(fixedPart, normal, previousFront, currentFront, seaLevel + crestHeight,
                        refreshFloodApertures, flooding, _activeTailReach))
                    continue;
                // Check before special vessel contacts and late flood damage, including the starter printer.
                if (TideArrivalProtection.Protects(thing))
                    continue;
                if (thing is DynamicThing item)
                {
                    // Even a loose box or tank must survive the crest that freed it.
                    if (_lockerDropIds.Count != 0 && _lockerDropIds.Contains(item.ReferenceId))
                        continue;
                    if (CollectRocketConsoleContact(item, normal, previousFront, currentFront, seaLevel + crestHeight))
                        continue;
                    // Some portable vessels are installed in a connector's inventory.
                    if (IsWaveVessel(item))
                    {
                        CollectVesselContact(item, normal, previousFront, currentFront, seaLevel + crestHeight);
                        continue;
                    }
                    if (item.ParentSlot != null && !MountedCrate(item))
                        continue;
                }
                // An installed cable or pipe can belong to a moving rocket.
                if (thing is Structure hardware &&
                    CollectRocketContact(hardware, normal, previousFront, currentFront, seaLevel + crestHeight, kingTide))
                    continue;
                if (thing is Cable cable)
                {
                    CollectCableContacts(cable, normal, previousFront, currentFront, seaLevel + crestHeight);
                    continue;
                }
                if (thing is INetworkedLandingPad && thing is Structure pad)
                {
                    CollectTradeContacts(pad, normal, previousFront, currentFront, seaLevel + crestHeight);
                    continue;
                }
                bool destroyOnImpact = IsDestroyedOnImpact(thing);
                if (_floodedCells.Count > 0 && thing is Structure device)
                {
                    if (destroyOnImpact && CanAffectStructure(device) &&
                        TideWaveDevices.IsFlooded(device, GridController.World))
                    {
                        _floodedDevices.Add(device);
                        continue;
                    }
                    if (TideFloodPrinterDamage.IsPrinter(device))
                        TideFloodPrinterDamage.Apply(device, GridController.World, _floodDamagedPrinterIds, kingTide);
                }
                if (!destroyOnImpact && thing is not (Wall or Frame or Cladding or Door or DynamicThing))
                    continue;
                Vector3 center = thing is DynamicThing dynamicItem ? EquipmentCenter(dynamicItem) : thing.CenterPosition;
                float distance = Vector3.Dot(center, normal);
                if (thing is Door door)
                    CollectFloodEntrance(door, distance, currentFront, center.y, seaLevel + crestHeight);
                else if (refreshFloodApertures && thing is Structure support && support is Frame or Wall)
                    CollectFloodSupport(support, distance, currentFront, center.y, seaLevel + crestHeight);
                if (center.y >= seaLevel + crestHeight || !float.IsFinite(distance))
                    continue;
                if (distance <= previousFront || distance > currentFront)
                {
                    if (thing is not DynamicThing gear || !InWaveFlood(gear, center)) continue;
                    distance = currentFront;
                }
                if (thing is DynamicThing candidate && !IsWaveEquipment(candidate))
                    continue;
                _sweepTargets.Add((thing, distance, thing.ReferenceId, center));
            }
            catch (Exception exception)
            {
                LogImpactTargetFailure(exception);
            }
        }

        // Floodwater can reach a device from the side after the direct crest has passed it.
        // Destroy after the pool scan, just like the other sweep targets.
        foreach (Structure device in _floodedDevices)
        {
            try
            {
                if (CanAffectStructure(device) && !TideRollCover.Contains(device, device.CenterPosition))
                    DestroyWaveDevice(device);
            }
            catch (Exception exception)
            {
                LogImpactTargetFailure(exception);
            }
        }
        _floodedDevices.Clear();

        _sweepTargets.Sort(static (first, second) =>
        {
            int compare = first.FrontPosition.CompareTo(second.FrontPosition);
            if (compare != 0) return compare;
            compare = first.Id.CompareTo(second.Id);
            // Clear a visitor before its pad when they occupy the same point.
            return compare != 0 ? compare : (second.Target is TraderShuttle).CompareTo(first.Target is TraderShuttle);
        });

        // Evaluate shelter at contact, after any upstream target has taken its hit.
        foreach (var hit in _sweepTargets)
        {
            ApplyPlayerContactsThrough(hit.FrontPosition, seaLevel, crestHeight, pressurePsi);
            try
            {
                if (hit.Target is TraderShuttle shuttle)
                    ApplyTraderHit(shuttle, hit.Position);
                else if (hit.Target is INetworkedLandingPad && hit.Target is Structure pad)
                    ApplyTradePadHit(pad, hit.Position, seaLevel + crestHeight);
                else if (hit.Target is Structure hardware && _rocketContacts.TryGetValue(hardware, out var network))
                    ApplyRocketHit(hardware, network, hit.Position);
                else if (hit.Target is Cable cable)
                    ApplyCableHit(cable, hit.Position, -normal);
                else if (hit.Target is Structure structure)
                {
                    if (IsDestroyedOnImpact(structure) && TideRollCover.Contains(structure, hit.Position))
                        continue;
                    float exposure = RecordStructureContact(structure, hit.Position, normal, across,
                        seaLevel, crestHeight, pressurePsi);
                    ApplyStructureHit(structure, hit.FrontPosition, normal, across, seaLevel, crestHeight,
                        pressurePsi, exposure, kingTide);
                }
                else if (hit.Target is DynamicThing equipment)
                {
                    // Slotted boards follow the actual computer. Other contacts
                    // use the position of the loose item or docked vessel.
                    bool rocketBoard = IsRocketConsoleBoard(equipment);
                    Thing target = rocketBoard ? equipment.ParentSlot.Parent : equipment;
                    if (TideRollCover.Contains(target, hit.Position))
                        continue;
                    if (rocketBoard)
                        ApplyRocketConsoleHit(equipment, hit.Position);
                    else if (IsWaveVessel(equipment))
                        ApplyVesselContact(equipment, hit.Position, -normal);
                    else
                        ApplyEquipmentHit(equipment, seaLevel, crestHeight, pressurePsi);
                }
            }
            catch (Exception exception)
            {
                LogImpactTargetFailure(exception);
            }
        }

        _sweepTargets.Clear();
        _rocketContacts.Clear();
        ApplyPlayerContactsThrough(float.PositiveInfinity, seaLevel, crestHeight, pressurePsi);
        ApplyRoomFlooding(normal, currentFront, seaLevel + crestHeight, refreshFloodApertures);
        ApplyPlayerHits(normal, pass);
        NotifyStructureImpactWitnesses(pass);
        RetainSurgePools(normal, previousFront, currentFront, seaLevel, crestHeight);
        _shoreForage.Deposit(pass, normal, previousFront, currentFront, seaLevel);
    }

    private void ApplyStructureHit(Structure structure, float frontPosition, Vector3 normal, Vector3 across,
        float seaLevel, float crestHeight, float pressurePsi, float knownExposure, bool kingTide)
    {
        if (!CanTakeWaveHit(structure))
            return;

        Vector3 center = structure.CenterPosition;
        bool destroyOnImpact = IsDestroyedOnImpact(structure);
        bool horizontal = (structure is Wall or Door) && IsHorizontalWall(structure);
        float resistancePsi = 0f;
        bool thinSteel = !destroyOnImpact && IsThinSteel(structure);
        if (!destroyOnImpact)
        {
            if (structure.IsBroken || structure is Door && structure.CanAirPass)
                return;
            if (!thinSteel)
            {
                resistancePsi = GetPressureResistance(structure, horizontal);
                if (resistancePsi <= 0f) return;
            }
            if (structure is Wall wall && wall is not Floor && HasWallSupport(wall) ||
                structure is Cladding cladding && HasCladdingSupport(cladding) ||
                structure is Frame panel && HasPanelSupport(panel))
                return;
        }

        float exposure = knownExposure >= 0f ? knownExposure : GetExposure(structure, center, -normal, across, horizontal);
        if (exposure <= 0f)
            return;
        if (destroyOnImpact)
        {
            DestroyWaveDevice(structure);
            return;
        }

        IndestructableDamageState damage = structure.DamageState;
        if (!(damage.Total < damage.MaxDamage) || !float.IsFinite(damage.MaxDamage))
            return;
        // A thin steel panel loses health points, independent of max health,
        // pressure and tide strength. Support and exposure were checked above.
        float amount = ThinSteelHit;
        if (!thinSteel)
        {
            float fraction = FixedIronLoss(structure, kingTide);
            if (fraction == 0f)
            {
                float faceLoad = GetStructureFaceLoad(structure, normal, horizontal);
                float effectivePressurePsi = pressurePsi * GetDepthFraction(center.y, seaLevel, crestHeight) * exposure * faceLoad;
                // The schedule already scales the pressure. Raise only the per-hit ceiling here.
                float cap = kingTide ? HighestDamageFraction * KingTideDamageScale : HighestDamageFraction;
                fraction = Mathf.Min(cap, effectivePressurePsi / resistancePsi);
            }
            amount = damage.MaxDamage * fraction;
        }
        _breachCandidates.Clear();
        if (damage.Total + amount >= damage.MaxDamage && structure is not Cladding && !structure.CanAirPass)
            FindBreachCells(structure, center, horizontal);

        // Native brute damage is saved and replicated and uses the stock repair and destruction paths.
        damage.Damage(ChangeDamageType.Increment, amount, DamageUpdateType.Brute);
        if (damage.Total >= damage.MaxDamage)
        {
            // A panel or frame can open the last route out of a pocket
            // before the sweep reaches equipment farther downstream.
            _buried.Invalidate();
            QueueBreaches(frontPosition);
        }
    }

    private void LogImpactTargetFailure(Exception exception)
    {
        if (_loggedTargetError)
            return;
        _loggedTargetError = true;
        Debug.LogWarning($"Miller's Tide skipped an impact target: {exception}");
    }

    private static bool CanAffectStructure(Structure structure) => structure && !structure.IsCursor && !structure.IsBeingDestroyed &&
        structure.GridController == GridController.World && !structure.Indestructable &&
        structure.PrefabName is not ("StructureWeatherStation" or "StructureTidalWeatherStation" or "StructureNaniteMiningHub" or
            "StructureAirlock" or "StructureAirlockWide" or "StructureBlastDoor" or
            "StructureAirlockGate" or "StructureMediumHangerDoor" or "StructureLargeHangerDoor" or
            "StructureManualHatch" or "StructureManualFloorHatch") &&
        !TideRollCover.IsClosed(structure) && !IsSteelFrame(structure) && !IsReinforcedShell(structure) &&
        structure.DamageState is { Indestructable: false, Defend: false };

    private static bool HasWallSupport(Wall wall)
    {
        // Opposing panes share a build face but have different mesh centers.
        // Check the live grid at impact, including after repairs or dismantling.
        if (wall.BlockingGrids is not { Length: > 0 } faces)
            return false;

        Vector3 normal = wall.ThingTransform.forward;
        bool padded = IsFinishedPaddedWindow(wall);
        foreach (Grid3 face in faces)
        {
            Vector3 anchor = face.ToVector3();
            if (HasFrameAt(anchor + normal) || HasFrameAt(anchor - normal))
                continue;
            if (!padded || !HasOppositePane(wall, face, normal))
                return false;
        }
        return true;
    }

    private static bool HasCladdingSupport(Cladding part)
    {
        Transform pose = part.ThingTransform;
        if (part.PlacementType is PlacementSnap.Face or PlacementSnap.FaceMount)
            return HasFrameAt(pose.position + pose.forward) || HasFrameAt(pose.position - pose.forward);

        // Long and corner cladding can occupy more than one cell. A brace
        // against any occupied cell carries the single connected piece.
        if (part.GridBounds?._grids is not { Length: > 0 } offsets)
            return HasAdjacentFrame(pose.position);
        foreach (Grid3 offset in offsets)
            if (HasAdjacentFrame(pose.position + pose.rotation * offset.ToVector3())) return true;
        return false;
    }

    private static bool HasAdjacentFrame(Vector3 center)
    {
        foreach (Vector3 direction in FrameFaces)
            if (HasFrameAt(center + direction * 2f)) return true;
        return false;
    }

    private static bool HasPanelSupport(Frame panel)
    {
        // These AAF panels occupy a cell of their own. Only check neighbors
        // where the rotated panel actually reaches the edge of its 2 m cell.
        if (AirtightShape(panel.PrefabName) is not (24 or 27 or 29 or 35 or 37 or 58 or 61 or
            65 or 66 or 67 or 68 or 71 or 72 or 73 or 74) && !IsThinSteel(panel)) return false;
        Transform pose = panel.ThingTransform;
        Vector3 offset = panel.Bounds.center;
        Vector3 radius = panel.Bounds.extents;
        return BracedAxis(pose.position, pose.right, offset.x, radius.x) ||
            BracedAxis(pose.position, pose.up, offset.y, radius.y) ||
            BracedAxis(pose.position, pose.forward, offset.z, radius.z);
    }

    private static bool BracedAxis(Vector3 center, Vector3 axis, float offset, float radius) =>
        offset + radius >= 0.999f && HasFrameAt(center + axis * 2f) ||
        offset - radius <= -0.999f && HasFrameAt(center - axis * 2f);

    private static bool HasFrameAt(Vector3 center)
    {
        var cell = new WorldGrid(center);
        // Reject edge and corner contacts. A 2 m frame's center is 1 m from the wall.
        if ((cell.Value.ToVector3() - center).sqrMagnitude > 0.0001f)
            return false;
        Frame frame = GridController.World.Get<Frame>(cell);
        // A placed skeleton can bear a load before it seals. AAF panels and
        // stairs occupy a Frame slot too, but cannot brace a second panel.
        return frame && frame.PrefabName is ("StructureFrame" or "StructureFrameIron" or
            "StructureAAFSteel26" or "StructureAAFLit26" or "StructureAAFUnlit26" or
            "StructureAAFIron26" or "StructureAAFConcrete26") && IsLiveSupport(frame);
    }

    private static bool HasOppositePane(Wall wall, Grid3 face, Vector3 normal)
    {
        foreach (Structure other in GridController.World.GetFaceStructures(face))
        {
            if (other is Wall pane && pane && pane != wall && IsFinishedPaddedWindow(pane) &&
                Vector3.Dot(normal, pane.ThingTransform.forward) < -0.999f)
                return true;
        }
        return false;
    }

    private static bool IsFinishedPaddedWindow(Wall wall) =>
        wall.PrefabName is ("StructureWallPaddedWindow" or "StructureWallPaddedWindowThin" or
            "StructureReinforcedWallPaddedWindow" or "StructureReinforcedWallPaddedWindowThin") &&
        IsLiveSupport(wall) && !wall.CanAirPass;

    private static bool IsLiveSupport(Structure support) =>
        support.GridController == GridController.World && !support.IsCursor && !support.IsBeingDestroyed &&
        !support.IsBroken && support.CurrentBuildStateIndex >= 0 &&
        !(support.DamageState is { MaxDamage: > 0f } damage && damage.Total >= damage.MaxDamage);

    // AAF gives ordinary steel and tinted panels a 10 MPa gas rating. It does
    // not identify a reinforced shell the way the stock window rating does.
    private static bool HasReinforcedRating(Structure part) =>
        part.MaxPressureDelta.ToFloat() >= ReinforcedPressureRatingKpa &&
        (part.PrefabName?.StartsWith("StructureAAF", StringComparison.Ordinal) != true ||
         part.PrefabName.StartsWith("StructureAAFConcrete", StringComparison.Ordinal));

    private static bool IsReinforcedShell(Structure structure) =>
        structure is (Wall or Frame or Door) && structure.PrefabName != "StructureFrameIron" &&
        structure.CurrentBuildStateIndex >= 0 && structure.CurrentBuildState is { BlockAir: true } &&
        HasReinforcedRating(structure);

    private static bool IsDestroyedOnImpact(Thing thing) =>
        thing is SolarPanel or WindTurbineGenerator || TideWaveDevices.IsUtility(thing);

    private static float GetDepthFraction(float height, float seaLevel, float crestHeight) =>
        TideSchedule.CrestDepthFraction(height, seaLevel, crestHeight);

    private static float GetStructureFaceLoad(Structure structure, Vector3 normal, bool horizontal) =>
        structure is Frame ? 1f : horizontal ? 0.65f :
            Mathf.Lerp(0.45f, 1f, Mathf.Abs(Vector3.Dot(normal, structure.ThingTransform.forward)));

    private static bool IsHorizontalWall(Structure structure) => structure is Floor ||
        Mathf.Abs(structure.ThingTransform.forward.y) > 0.70f ||
        structure.PrefabName?.IndexOf("Floor", StringComparison.OrdinalIgnoreCase) >= 0;

    private static float GetPressureResistance(Structure structure, bool horizontalWall)
    {
        // Native cladding has health but no repair tool entry or air seal.
        if (structure is Cladding)
            return CompositeWallResistancePsi;

        if (structure is Door)
            return structure.MaxPressureDelta.ToFloat() >= ReinforcedPressureRatingKpa
                ? ReinforcedWallResistancePsi
                : DoorResistancePsi;

        // Stock ornamental pieces also inherit these classes. Damage only parts with a native repair path.
        ToolBasic repair = structure.RepairTools;
        if (repair == null || !repair.IsValid())
            return 0f;

        string repairMaterial = repair.ToolEntry2 != null ? repair.ToolEntry2.PrefabName : string.Empty;
        if (structure is Frame)
            return repairMaterial == "ItemIronSheets" ? IronFrameResistancePsi : SteelFrameResistancePsi;

        var wall = (Wall)structure;
        if (HasReinforcedRating(wall))
            return ReinforcedWallResistancePsi;
        if (wall.WallMaterialType == Wall.WallMaterial.Glass || (wall is WallTransparent && !horizontalWall))
            return GlassWallResistancePsi;
        if (wall.WallMaterialType == Wall.WallMaterial.Composite || repairMaterial == "ItemPlasticSheets")
            return CompositeWallResistancePsi;
        return repairMaterial == "ItemIronSheets" ? IronWallResistancePsi : SteelWallResistancePsi;
    }

    private static bool IsIronConstruction(Structure structure)
    {
        if (structure is not (Frame or Wall) || structure.PrefabName == "StructureCrewUmbilicalDoor")
            return false;
        string name = structure.PrefabName;
        // AAF clones its face walls from the same iron donor, even in its other material kits.
        if (name?.StartsWith("StructureAAF", StringComparison.Ordinal) == true)
            return name.StartsWith("StructureAAFIron", StringComparison.Ordinal);
        // The stock iron window takes glass for repairs.
        return name is "StructureFrameIron" or "StructureWallIron" or "StructureWallIron02" or
            "StructureWallIron03" or "StructureWallIron04" or "StructureCompositeWindowIron" ||
            structure.RepairTools?.ToolEntry2?.PrefabName == "ItemIronSheets";
    }

    private static float FixedIronLoss(Structure structure, bool kingTide)
    {
        if (!IsIronConstruction(structure)) return 0f;
        // The AAF Walls & Windows kit uses a native Wall for 54 and Frame for
        // the other panels. Older saves can also contain the half-cylinder wall (37).
        int shape = AirtightShape(structure.PrefabName);
        if (structure is Wall || shape is 27 or 35 or 37 or 54 or 58 or 61 or 65 or 66 or 73 or 74)
            return 1f;
        if (shape == 0 || IsStructuralBody(shape))
            return kingTide ? 1f : IronFrameDamageFraction;
        return 0f;
    }

    private float GetExposure(Structure structure, Vector3 center, Vector3 upstream, Vector3 across, bool horizontalWall)
    {
        if (TideWaveDevices.IsUtility(structure))
        {
            // The wider wall probes can cross a sealed corner beside a small device.
            return InsideEquipmentShelter(center) || IsSheltered(structure, center, upstream) ? 0f : 1f;
        }
        if (structure is SolarPanel or WindTurbineGenerator)
        {
            if (IsShelteredRoom(center) && (structure is not WindTurbineGenerator ||
                !_turbineAirflow.HasOutdoorAir(GridController.World, center)))
                return 0f;
        }
        else
        {
            // A wall's center can snap into its room even when its other face is outdoors.
            Vector3 faceOffset = structure is Frame
                ? upstream * 1.10f
                : (horizontalWall ? Vector3.up : structure.ThingTransform.forward) * 0.90f;
            if (IsShelteredRoom(center + faceOffset) && IsShelteredRoom(center - faceOffset))
                return 0f;
            // Rock anchoring iron on the far side still supports it against the incoming crest.
            if (IsIronConstruction(structure) && TideTerrainShelter.IsTerrainLocked(center))
                return 0f;
        }

        Vector3 sideOffset = across * 0.44f;
        Vector3 upOffset = Vector3.up * 0.36f;
        return SampleExposure(structure, center, upstream, sideOffset, upOffset);
    }

    private float SampleExposure(Structure target, Vector3 center, Vector3 upstream, Vector3 sideOffset, Vector3 upOffset)
    {
        int openSamples = IsSheltered(target, center, upstream) ? 0 : 1;
        if (!IsSheltered(target, center + sideOffset + upOffset, upstream))
            openSamples++;
        if (!IsSheltered(target, center - sideOffset + upOffset, upstream))
            openSamples++;
        return openSamples / 3f;
    }

    private bool IsShelteredRoom(Vector3 position) => ShelteringRoom(position) != null;

    private Room ShelteringRoom(Vector3 position)
    {
        var room = GridController.World.RoomController?.GetRoom(position);
        return RoomController.IsRoomValid(room) && (!_breachedRooms.TryGetValue(room, out float front) ||
            front > Vector3.Dot(position, _sweepNormal)) ? room : null;
    }

    private bool IsSheltered(Structure target, Vector3 point, Vector3 upstream)
    {
        // Cast toward open water. Each sample can ignore the target's own set of colliders.
        point += upstream * 0.03f;
        int count = Physics.RaycastNonAlloc(point, upstream, _shelterHits, ShelterDistance,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int index = 0; index < count; index++)
        {
            if (BlocksWave(_shelterHits[index].collider, target))
                return true;
        }

        if (count == _shelterHits.Length)
        {
            foreach (RaycastHit hit in Physics.RaycastAll(point, upstream, ShelterDistance,
                         Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (BlocksWave(hit.collider, target))
                    return true;
            }
        }

        return TideTerrainShelter.BlocksWave(point, upstream, ShelterDistance);
    }

    private static bool BlocksWave(Collider collider, Structure target)
    {
        if (!collider)
            return false;

        if (collider.gameObject.layer == (int)Layers.Terrain)
            return true;

        return Thing.TryFind(collider, out Thing thing) && thing is Structure cover && cover != target &&
            IsIntactSeal(cover);
    }

    internal static bool IsIntactSeal(Structure structure)
    {
        if (!structure || structure.IsBeingDestroyed || structure.CanAirPass)
            return false;
        if (structure.Indestructable || structure.DamageState is { Indestructable: true })
            return true;
        if (structure.IsBroken)
            return false;
        // Damage is recorded immediately even if the native build-state change is deferred.
        return !(structure.DamageState is { MaxDamage: > 0f } damage && damage.Total >= damage.MaxDamage);
    }

    private void FindBreachCells(Structure structure, Vector3 center, bool horizontal)
    {
        RoomController rooms = GridController.World.RoomController;
        if (rooms == null)
            return;

        // Capture the room side before native destruction updates its topology.
        if (structure is Frame)
        {
            center = new WorldGrid(center).Value.ToVector3();
            bool hasOutdoorNeighbor = false;
            foreach (Vector3 face in FrameFaces)
            {
                var grid = new WorldGrid(center + face * 2f);
                if (IsIntactSeal(GridController.World.GetFaceStructure(center, face)) ||
                    IsIntactSeal(GridController.World.GetFaceStructure(grid.Value, -face)))
                    continue;
                Room room = rooms.GetRoom(grid);
                if (RoomController.IsRoomValid(room))
                    _breachCandidates.Add((grid, room));
                else if (IsOutdoorBreachSide(grid))
                    hasOutdoorNeighbor = true;
            }

            if (!hasOutdoorNeighbor)
                _breachCandidates.Clear();
            return;
        }

        Vector3 offset = (horizontal ? Vector3.up : structure.ThingTransform.forward) * 1.05f;
        FindBreachRoom(rooms, center, offset);
        if (structure is Door && structure.BlockingGrids is { Length: > 1 } blockingGrids)
        {
            foreach (Grid3 face in blockingGrids)
                FindBreachRoom(rooms, face.ToVector3(), offset);
        }
    }

    private void FindBreachRoom(RoomController rooms, Vector3 face, Vector3 offset)
    {
        var frontGrid = new WorldGrid(face + offset);
        var backGrid = new WorldGrid(face - offset);
        Room frontRoom = rooms.GetRoom(frontGrid);
        Room backRoom = rooms.GetRoom(backGrid);
        bool frontInside = RoomController.IsRoomValid(frontRoom);
        bool backInside = RoomController.IsRoomValid(backRoom);
        if (frontInside != backInside && IsOutdoorBreachSide(frontInside ? backGrid : frontGrid))
            _breachCandidates.Add(frontInside ? (frontGrid, frontRoom) : (backGrid, backRoom));
    }

    private static bool IsOutdoorBreachSide(WorldGrid grid) =>
        !Cell.IsInCrewModule(grid, out _) && GridController.World.CanContainAtmos(grid, allowCrewModules: false) &&
        AtmosphereHelper.GetWorldVolume(grid.Value.ToVector3()).ToDouble() > 100d;

    private void QueueBreaches(float frontPosition)
    {
        foreach (var breach in _breachCandidates)
        {
            if (!_breachedRooms.ContainsKey(breach.Room))
                _breachedRooms.Add(breach.Room, frontPosition);
            if (_wetCells.Count + _pendingBreaches.Count < MaximumWetCellsPerWave &&
                !_wetCells.Contains(breach.Grid) && !HasPendingBreach(breach.Grid))
                _pendingBreaches.Add((breach.Grid, BreachRetrySteps));
        }
    }

    private bool HasPendingBreach(WorldGrid grid)
    {
        foreach (var pending in _pendingBreaches)
        {
            if (pending.Grid.Equals(grid))
                return true;
        }
        return false;
    }

    internal void ContinuePendingBreaches()
    {
        if (_pendingBreaches.Count == 0)
            return;
        double now = OrbitalSimulation.System.TotalRealTimeSeconds;
        if (now >= _lastBreachRetry && now < _lastBreachRetry + 0.25d)
            return;
        _lastBreachRetry = now;

        var rooms = GridController.World?.RoomController;
        if (rooms == null)
            return;

        for (int index = _pendingBreaches.Count - 1; index >= 0; index--)
        {
            var pending = _pendingBreaches[index];
            if ((!RoomController.IsRoomValid(rooms.GetRoom(pending.Grid)) && TryWashIn(pending.Grid)) ||
                pending.StepsLeft <= 1)
                _pendingBreaches.RemoveAt(index);
            else
                _pendingBreaches[index] = (pending.Grid, pending.StepsLeft - 1);
        }
    }

    private bool TryWashIn(WorldGrid grid)
    {
        if (_wetCells.Count >= MaximumWetCellsPerWave || _wetCells.Contains(grid) ||
            _surgeWaterCells.Contains(grid) || _floodedCells.ContainsKey(grid))
            return true;

        try
        {
            var world = GridController.World;
            var atmospheres = AtmosphericsController.World;
            if (atmospheres == null || Cell.IsInCrewModule(grid, out _) ||
                !world.CanContainAtmos(grid, allowCrewModules: false) ||
                AtmosphereHelper.GetWorldVolume(grid.Value.ToVector3()).ToDouble() < 100d)
                return false;

            if (TideSoil.Absorbs(world, grid)) return true;
            Atmosphere atmosphere = atmospheres.GetAtmosphereLocal(grid, allowCrewModules: false) ??
                atmospheres.CloneGlobalAtmosphere(grid, allowCrewModules: false);
            if (atmosphere == null || atmosphere.BeingDestroyed || atmosphere.Mode != AtmosphereHelper.AtmosphereMode.World ||
                RoomController.IsRoomValid(atmosphere.Room))
                return false;

            double availableLitres = (atmosphere.Volume - atmosphere.TotalVolumeLiquids).ToDouble();
            double litres = Math.Min(MaximumWashInLitres, availableLitres * 0.22d);
            double litresPerMole = TideSeawater.MolarVolume * TideSeawater.WorldScale;
            if (litres < 100d || litresPerMole <= 0d)
                return true;

            GasMixture washIn = TideSeawater.Create(litres / litresPerMole);
            AtmosphericEventInstance.CreateAdd(atmosphere, washIn);
            _wetCells.Add(grid);
            return true;
        }
        catch (Exception exception)
        {
            if (!_loggedWashInError)
            {
                _loggedWashInError = true;
                Debug.LogWarning($"Miller's Tide skipped local wash-in: {exception.Message}");
            }
            return false;
        }
    }
}
