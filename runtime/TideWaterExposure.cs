using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Structures;
using Assets.Scripts.Util;
using Objects.Structures;
using UnityEngine;

namespace MillersTide;

internal sealed partial class WaveImpact
{
    private const double ExposureInterval = 1d;
    private const float IronSecondsToFail = 24000f;
    private double _lastExposure = double.NaN;
    private readonly List<TideRoomWater.Leak> _leaks = new();
    private readonly List<Structure> _corrosionTargets = new();
    private readonly TideSeaAccess _seaAccess = new();

    internal void AdvanceWaterExposure(TideSchedule.Frame frame, bool corrosionEnabled)
    {
        GridController world = GridController.World;
        if (!GameManager.RunSimulation || NetworkManager.IsClient || GameManager.GameState != GameState.Running ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId || world?.RoomController == null)
            return;

        double elapsed = frame.WorldSeconds - _lastExposure;
        if (!(elapsed >= 0d) || elapsed > 5d)
        {
            _lastExposure = frame.WorldSeconds;
            return;
        }
        if (elapsed < ExposureInterval) return;
        _lastExposure = frame.WorldSeconds;
        _leaks.Clear();
        _corrosionTargets.Clear();
        _seaAccess.BeginSample();
        var winter = TideClimate.WinterActive ? _roomWater?.Winter : null;
        int looseIce = 0;
        float maxHeight = TideSchedule.SeaLevel + (frame.Active ? TideSchedule.HeightForPass(frame.Pass) : 0f) + 2f;
        foreach (Thing thing in OcclusionManager.AllThings.Active())
        {
            if (winter != null && thing is PureIce ice && ice.ParentSlot == null && !ice.IsBeingDestroyed &&
                ice.GasType is Chemistry.GasType.Water or Chemistry.GasType.PollutedWater or Chemistry.GasType.Steam)
                looseIce++;
            if (thing is not Structure panel || panel is not (Wall or Frame or Door))
                continue;
            try
            {
                // With corrosion off, an undamaged panel needs no Unity or
                // geometry checks. DamageState is a managed field on Thing.
                if (panel.DamageState is not { MaxDamage: > 0f, Indestructable: false } damage)
                    continue;
                double rate = LeakRate(damage);
                if (!corrosionEnabled && rate <= 0d) continue;
                if (!panel || panel.GridController != world || panel.IsCursor || panel.IsBeingDestroyed ||
                    damage.Total >= damage.MaxDamage || panel.IsBroken || panel.CurrentBuildStateIndex < 0)
                    continue;

                bool porous = panel.CanAirPass;
                if (porous && (!corrosionEnabled || panel is not (Frame or Wall))) continue;
                if (!porous && (_roomWater == null || rate <= 0d || _leaks.Count >= MaximumFloodedCells)) continue;
                Vector3 center = panel.CenterPosition;
                if (center.y > maxHeight) continue;
                if (porous)
                {
                    // Rust samples the panel center. Leak samples below use
                    // individual faces and can reach past that center.
                    // The fixed hit already accounts for wave contact. Ordinary
                    // seawater can still corrode a thin piece between waves.
                    bool inWake = InWake(center, frame, out _);
                    if ((center.y < TideSchedule.SeaLevel || inWake) && CanAffectStructure(panel) &&
                        !(inWake && IsThinSteel(panel)) &&
                        panel.RepairTools?.ToolEntry2?.PrefabName is "ItemIronSheets" or "ItemSteelSheets" &&
                        panel.RepairTools.IsValid() && ExposedMetal(world, panel, center, frame))
                        _corrosionTargets.Add(panel);
                }
                else
                {
                    FindLeak(world, panel, center, frame, rate * elapsed);
                    if (!corrosionEnabled && winter == null && _leaks.Count >= MaximumFloodedCells) break;
                }
            }
            catch (Exception error) { LogImpactTargetFailure(error); }
        }
        winter?.Survey(looseIce);
        _roomWater?.PublishLeaks(world, _leaks);

        // Damage can remove a structure from AllThings. Apply after enumeration.
        foreach (var panel in _corrosionTargets)
        {
            try
            {
                if (!CanAffectStructure(panel) || !panel.CanAirPass) continue;
                var damage = panel.DamageState;
                bool steel = panel.RepairTools.ToolEntry2.PrefabName == "ItemSteelSheets";
                // Same non-default swatch test used by the native save writer.
                bool painted = panel.CustomColor?.Normal != null && panel.CustomColor.Normal != panel.PaintableMaterial;
                float amount = damage.MaxDamage * (float)elapsed / IronSecondsToFail *
                    (steel ? 0.5f : 1f) * (painted ? 0.25f : 1f);
                damage.Damage(ChangeDamageType.Increment, amount, DamageUpdateType.Brute);
            }
            catch (Exception error) { LogImpactTargetFailure(error); }
        }
    }

    internal static double LeakRate(IndestructableDamageState damage)
    {
        if (damage == null || !(damage.MaxDamage > 0f)) return 0d;
        // Litres per second. Fully broken parts use the normal open-breach path.
        return TideLeakSource.Rate(damage.Total / damage.MaxDamage);
    }

    private bool ExposedMetal(GridController world, Structure panel, Vector3 center, TideSchedule.Frame frame)
    {
        if (TideTerrainShelter.IsTerrainLocked(center)) return false;
        if (panel is Frame)
        {
            // Some concrete prefabs inherit metal repair tools. Above the
            // normal tide, only the passing wave could wet this frame.
            if (IsConcreteFrame(panel) && center.y >= TideSchedule.SeaLevelAt(frame, center.x))
                return false;
            var cell = new WorldGrid(center);
            return world.Get<Structure>(cell) == panel && IsExterior(world, cell) &&
                InSeawater(panel, cell, center, frame);
        }
        if (panel.BlockingGrids == null) return false;
        foreach (var face in panel.BlockingGrids)
        {
            if (!TideFloodEntrances.TryGetSides(face, out var a, out var b) || HasOtherSeal(world, face, panel))
                continue;
            var first = new WorldGrid(a);
            var second = new WorldGrid(b);
            if (IsExterior(world, first) && InSeawater(panel, first, center, frame) ||
                IsExterior(world, second) && InSeawater(panel, second, center, frame)) return true;
        }
        return false;
    }

    private static bool IsExterior(GridController world, WorldGrid cell) =>
        world.RoomController.GetRoom(cell) == null && IsOutdoorBreachSide(cell);

    private static bool HasOtherSeal(GridController world, Grid3 face, Structure panel)
    {
        foreach (var other in world.GetFaceStructures(face))
            if (other != panel && IsIntactSeal(other)) return true;
        return false;
    }

    private void FindLeak(GridController world, Structure panel, Vector3 center, TideSchedule.Frame frame, double litres)
    {
        Span<Vector3> samples = stackalloc Vector3[4];
        if (panel is Frame)
        {
            var core = new WorldGrid(center);
            Vector3 origin = core.Value.ToVector3();
            // A 2 m frame has only three face coordinates along the direction
            // of travel. Drawdown can lower the still water line, never raise it.
            if (origin.y - 1f >= TideSchedule.SeaLevel && (!frame.Active ||
                !InWake(origin, frame, out _) && !InWake(origin + Vector3.right, frame, out _) &&
                !InWake(origin - Vector3.right, frame, out _))) return;
            if (world.Get<Structure>(core) != panel || TideTerrainShelter.IsTerrainLocked(center)) return;
            WorldGrid? inside = null, outside = null;
            foreach (var direction in FrameFaces)
            {
                var side = new WorldGrid(origin + direction * 2f);
                Grid3 face = core.Value.Middle(side.Value);
                if (HasOtherSeal(world, face, panel) || !world.IsVoxelFaceOpen(core.Value, side.Value, face, samples))
                    continue;
                if (RoomController.IsRoomValid(world.RoomController.GetRoom(side))) inside ??= side;
                else if (outside == null && IsExterior(world, side) && InSeawater(panel, side, face.ToVector3(), frame))
                    outside = side;
            }
            if (inside.HasValue && outside.HasValue)
                _leaks.Add(new TideRoomWater.Leak(inside.Value, outside.Value, panel, litres,
                    core.Value.Middle(inside.Value.Value).ToVector3()));
            return;
        }

        if (panel.BlockingGrids == null) return;
        bool checkedTerrain = false;
        foreach (var face in panel.BlockingGrids)
        {
            // A tall door can have a dry center and a submerged lower face.
            Vector3 point = face.ToVector3();
            if (point.y >= TideSchedule.SeaLevel && !InWake(point, frame, out _)) continue;
            if (!checkedTerrain)
            {
                if (TideTerrainShelter.IsTerrainLocked(center)) return;
                checkedTerrain = true;
            }
            if (!TideFloodEntrances.TryGetSides(face, out var a, out var b) ||
                !world.GetFaceStructures(face).Contains(panel) || HasOtherSeal(world, face, panel) ||
                !world.IsVoxelFaceOpen(a, b, face, samples)) continue;
            bool roomA = RoomController.IsRoomValid(world.RoomController.GetRoom(a));
            bool roomB = RoomController.IsRoomValid(world.RoomController.GetRoom(b));
            var outside = new WorldGrid(roomA ? b : a);
            if (roomA == roomB || !IsExterior(world, outside) || !InSeawater(panel, outside, point, frame))
                continue;
            _leaks.Add(new TideRoomWater.Leak(new WorldGrid(roomA ? a : b), outside, panel, litres, point));
            return; // A multi-cell door has one damage state and one flow allowance.
        }
    }

    private static bool InWake(Vector3 point, TideSchedule.Frame frame, out float behind)
    {
        behind = frame.Front - frame.Direction * point.x;
        return frame.Active && behind >= 0f && behind < TideSchedule.TailReachForPass(frame.Pass) &&
            Math.Abs(point.x) <= TideSchedule.HalfReach;
    }

    private bool InSeawater(Structure panel, WorldGrid outside, Vector3 point, TideSchedule.Frame frame)
    {
        if (point.y < TideSchedule.SeaLevelAt(frame, point.x))
            return _seaAccess.ReachesSea(panel.GridController, outside.Value, frame) ||
                TideSeaAccess.WetFromLocalWater(panel.GridController, outside, point.y, needsSupply: !panel.CanAirPass);
        if (!InWake(point, frame, out float behind)) return false;

        // Sample the falling side of the same wave profile used for rendering.
        // The tall front cannot feed a crack after only the low wake remains.
        var column = TideWaveLook.GetColumn(-frame.Direction * point.z);
        float tailScale = TideSchedule.TailReachForPass(frame.Pass) / TideSchedule.WaveTailReach;
        column.GetPoint(TideWaveLook.HighestRow, out float height, out float depth);
        for (int i = TideWaveLook.HighestRow + 1; i < TideWaveLook.RowCount; i++)
        {
            column.GetPoint(i, out float nextHeight, out float nextDepth);
            nextDepth *= tailScale;
            if (behind <= -nextDepth)
            {
                float t = (behind + depth) / (depth - nextDepth);
                float surface = TideSchedule.SeaLevel + TideSchedule.HeightForPass(frame.Pass) *
                    (height + (nextHeight - height) * t);
                return point.y < surface && !IsSheltered(panel, point, Vector3.right * -frame.Direction);
            }
            height = nextHeight;
            depth = nextDepth;
        }
        return false;
    }
}
