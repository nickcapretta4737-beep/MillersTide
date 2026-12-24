using System;
using System.Collections.Generic;
using System.Threading;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Structures;
using Assets.Scripts.Util;
using Objects.Structures;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

internal sealed partial class TideRoomWater
{
    private readonly TideSeaAccess oceanAccess = new();
    // Grouped by receiving cell. Cache only topology. Welding, damage, soil,
    // doors, tide and pressure can all change without a new room footprint.
    private readonly List<(WorldGrid Grid, Grid3 Outside)> soilFaces = new();
    private readonly List<TideLeakSource> seeps = new();
    private readonly List<TideLeakSource> visibleLeaks = new();
    private double sinceSeepReport;
    private bool reportedSeep;

    private void SupplyGroundwater(AtmosphericsController air, GridController world,
        HashSet<WorldGrid> wave, bool panelsUpdated, ref GasMixture displacedGas)
    {
        double dt = GameManager.GameTickSpeedSeconds;
        seeps.Clear();
        // Keep publishing the stop and damage feedback below even when the
        // host turns off groundwater. Wave, ocean and panel leaks are separate.
        if (TidePersistence.SeepageEnabled && dt > 0 && VoxelTerrain.Octree?.Root != null && VoxelTerrain.ReadOnlyOctree != null)
        {
            Span<Vector3> samples = stackalloc Vector3[4];
            for (int i = 0; i < soilFaces.Count;)
            {
                var grid = soilFaces[i].Grid;
                int first = i++;
                while (i < soilFaces.Count && soilFaces[i].Grid == grid) i++;
                if (wave?.Contains(grid) == true || flow.SeaFed.Contains(grid)) continue;

                // Multiple exposed faces of one grid share a single inlet.
                // Prefer the strongest, then the deepest (usually the floor).
                double rate = 0d;
                Grid3 face = default;
                float sea = TideSchedule.SeaLevelAt(grid.Value.x * .1f);
                for (int j = first; j < i; j++)
                {
                    Grid3 next = soilFaces[j].Outside;
                    Grid3 boundary = grid.Value.Middle(next);
                    if (boundary.y * .1d >= sea) continue;
                    double candidate = ContactRate(world, grid, next, boundary, samples);
                    if (candidate > rate || candidate == rate && boundary.y < face.y)
                    {
                        face = boundary;
                        rate = candidate;
                    }
                }
                if (rate <= 0 || AtmosphericEventInstance.IsGridAwaiting(grid) ||
                    !RoomController.IsRoomValid(world.RoomController.GetRoom(grid))) continue;
                Seep(air, world, grid, face, sea, rate, dt, wave, ref displacedGas);
            }
        }

        // Damage surveys arrive independently. A repaired floor must send a
        // stop without cancelling an unrelated structural leak (or vice versa).
        sinceSeepReport += dt;
        bool wet = seeps.Count != 0;
        if (!panelsUpdated && wet == reportedSeep && (!wet || sinceSeepReport < .8d)) return;
        reportedSeep = wet;
        sinceSeepReport = 0;
        visibleLeaks.Clear();
        visibleLeaks.AddRange(flowingLeaks);
        visibleLeaks.AddRange(seeps);
        Interlocked.Exchange(ref confirmedLeaks, new LeakSnapshot(world, visibleLeaks));
    }

    private static double ContactRate(GridController world, WorldGrid grid, Grid3 next,
        Grid3 face, Span<Vector3> samples)
    {
        Grid3 here = grid.Value;
        var adjacent = world.Get<Structure>(next, StructureElement.Center);
        var core = world.Get<Structure>(here, StructureElement.Center);
        // A porous frame may itself belong to the air cell or occupy the
        // excluded neighbor. Never bypass a second solid layer.
        var frame = adjacent as Frame ?? core as Frame;
        if (BlocksSoil(adjacent, frame) || BlocksSoil(core, frame)) return 0d;
        double damage = frame?.DamageState is { MaxDamage: > 0f } state ? state.Total / state.MaxDamage : 0d;
        double rate = TideGroundwater.Rate(frame != null, frame != null && !frame.CanAirPass, damage);
        if (rate <= 0 || frame != null && (frame.IsCursor || frame.IsBeingDestroyed)) return 0d;

        foreach (var panel in world.GetFaceStructures(face))
            if (BlocksSoil(panel, frame)) return 0d;

        Grid3 side = next - here;
        bool floor = side == -Grid3.Up;
        if (floor && (BlocksSoil(world.Get<Structure>(here, StructureElement.Down), frame) ||
                      BlocksSoil(world.Get<Structure>(next, StructureElement.Up), frame))) return 0d;
        if (next.y >= 0 && !world.IsVoxelFaceOpen(here, next, face, samples) ||
            floor && TideSoil.GroundAtFloor(grid)) return rate;
        if (frame == null || frame != adjacent) return 0d;

        // A frame may be built on the rock instead of embedded in it.
        Grid3 behind = next + side;
        if (behind.y < 0) return floor && TideSoil.Touches(world, Center(next)) ? rate : 0d;
        Grid3 back = next.Middle(behind);
        if (BlocksSoil(world.Get<Structure>(behind, StructureElement.Center), frame)) return 0d;
        foreach (var panel in world.GetFaceStructures(back))
            if (BlocksSoil(panel, frame)) return 0d;
        return !world.IsVoxelFaceOpen(next, behind, back, samples) ||
               floor && TideSoil.Touches(world, Center(next)) ? rate : 0d;
    }

    private static bool BlocksSoil(Structure part, Frame except) =>
        part != null && part != except && !part.IsCursor && !part.IsBeingDestroyed &&
        (!part.CanAirPass || part is Door { IsOpen: false });

    private void Seep(AtmosphericsController air, GridController world, WorldGrid grid, Grid3 face,
        float sea, double rate, double dt, HashSet<WorldGrid> wave, ref GasMixture displacedGas)
    {
        var target = grid;
        var cell = air.GetAtmosphereLocal(target, false);
        if (!Usable(cell, world, true) || !CanFillCell(world, grid)) return;

        // Measure the head to the free surface. Only climb through full,
        // connected liquid cells, with the native gas headspace left intact.
        double volume;
        while (true)
        {
            volume = cell.TotalVolumeLiquids.ToDouble();
            double capacity = Capacity(cell.Volume.ToDouble(), Atmosphere.GetMinimumGasVolume(cell.Mode).ToDouble());
            if (volume < capacity - 1e-5d) break;
            var above = Center(target.Value + Grid3.Up);
            if (above.Value.y * .1d - 1d >= sea || !submerged.Contains(above) ||
                flow.SeaFed.Contains(above) || wave?.Contains(above) == true ||
                !TideFloodFlow.HasLink(cell, above.Value) ||
                !TideFloodFlow.OpenFace(world, target.Value, above.Value, out _)) return;
            cell = air.GetAtmosphereLocal(above, false);
            if (!Usable(cell, world, true) || !TideFloodFlow.HasLink(cell, target.Value) ||
                AtmosphericEventInstance.IsGridAwaiting(above)) return;
            target = above;
        }

        double y = face.y * .1d;
        double surface = target.Value.y * .1d - 1d + 2d * cell.LiquidVolumeRatio;
        var outside = PlanetaryAtmosphereSimulation.ReadOnlyGlobal(grid);
        if (outside == null) return;
        double dose = TideGroundwater.Litres(rate, sea - y, Math.Max(0d, surface - y),
            cell.PressureGasses.ToDouble(), outside.PressureGasses.ToDouble(), WorldManager.WorldGravity, dt);
        if (dose <= 0d || !TryFill(air, world, target, ref displacedGas, full: true,
            limitLitres: dose, knownCell: cell, groundwater: true)) return;
        Winter.Groundwater.Add(target);
        if (surface > y + .04d) return;
        Vector3 point = face.ToVector3();
        seeps.Add(TideLeakSource.Groundwater(point, grid.Value.ToVector3() - point,
            (float)(Math.Min(dose, cell.TotalVolumeLiquids.ToDouble() - volume) / dt)));
    }
}
