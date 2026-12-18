using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Structures;
using Assets.Scripts.Util;
using UnityEngine;

namespace MillersTide;

// Runs on the simulation worker after native mixing. Only move existing
// liquid here. The sea and wave supplies are handled by TideRoomWater.
internal sealed partial class TideFloodFlow
{
    private const int WetBudget = 768;
    private const double PuddleLitres = 25d;
    private const double HeadspaceMargin = .01d;
    private readonly List<WorldGrid> wet = new();
    private readonly HashSet<WorldGrid> scheduled = new(WetBudget);
    private readonly HashSet<WorldGrid> received = new();
    private readonly HashSet<WorldGrid> continuing = new();
    private readonly List<(Atmosphere From, Atmosphere To, double Litres)> drops = new();
    private readonly List<(Atmosphere From, Atmosphere To, double Difference, double Rate, bool Door)> flows = new();
    private readonly Dictionary<WorldGrid, int> degree = new();
    private readonly Dictionary<WorldGrid, (Atmosphere Cell, double Litres)> levels = new(WetBudget);
    private int cursor;
    private int allocationBudget;

    internal TideSpillStream[] Step(AtmosphericsController controller, GridController world, HashSet<WorldGrid> wave)
    {
        BeginCurrents();
        double dt = Math.Min(1d, GameManager.GameTickSpeedSeconds);
        double gravity = -WorldManager.WorldGravity;
        if (!(dt > 0d && gravity > 0d)) return Array.Empty<TideSpillStream>();

        // The renderer's liquid list isn't built on dedicated servers. Snapshot
        // positions only, outside any transfers or local atmosphere creation.
        wet.Clear();
        var pool = AtmosphericsManager.AllAtmospheres;
        lock (pool)
        {
            foreach (var cell in pool.Active())
                if (cell != null && cell.Mode == AtmosphereHelper.AtmosphereMode.World &&
                    !cell.BeingDestroyed && cell.ParentGridController == world &&
                    (cell.GasMixture.Water.Quantity > MoleQuantity.Zero ||
                     cell.GasMixture.PollutedWater.Quantity > MoleQuantity.Zero))
                    wet.Add(cell.WorldGrid);
        }
        if (wet.Count == 0)
        {
            continuing.Clear();
            return Array.Empty<TideSpillStream>();
        }

        // A large flood must not turn a continuous waterfall into a
        // periodic drip. Reserve part of the work for last tick's outlets,
        // then advance by a whole batch through the remaining wet cells.
        scheduled.Clear();
        if (wet.Count > WetBudget && continuing.Count != 0)
            foreach (var grid in wet)
                if (continuing.Contains(grid)) scheduled.Add(grid);
        int scanned = 0;
        bool prioritized = scheduled.Count != 0;
        while (scanned < wet.Count && scheduled.Count < WetBudget)
        {
            var grid = wet[(cursor + scanned++) % wet.Count];
            if (!prioritized || !continuing.Contains(grid)) scheduled.Add(grid);
        }
        cursor = (cursor + (wet.Count > WetBudget ? scanned : 31)) % wet.Count;
        continuing.Clear();
        allocationBudget = 32;
        try
        {
            // Run whole transfers again, not one oversized transfer. An
            // equilibrium cap still applies to each pair and newly wet cells
            // can relay one block farther per round. Share the world snapshot,
            // receiver allocation and shaft budgets across the whole tick.
            int traceBudget = 1024;
            for (int round = 0; round < TideFlowTiming.Multiplier; round++)
            {
                StepRound(controller, world, gravity, dt, wave, ref traceBudget);
                if (received.Count == 0) break;
                if (round + 1 < TideFlowTiming.Multiplier)
                    foreach (var grid in received)
                    {
                        if (scheduled.Count >= WetBudget) break;
                        scheduled.Add(grid);
                    }
                received.Clear();
            }
            return streams.ToArray();
        }
        finally
        {
            received.Clear();
            outlets.Clear();
            streams.Clear();
            streamIndex.Clear();
            verticalSources.Clear();
            shaft.Clear();
            drops.Clear();
            flows.Clear();
            degree.Clear();
            levels.Clear();
        }
    }

    private void StepRound(AtmosphericsController controller, GridController world, double gravity,
        double dt, HashSet<WorldGrid> wave, ref int traceBudget)
    {
        drops.Clear();
        outlets.Clear();
        verticalSources.Clear();
        // Resolve drops first. Plan each pass before writing so a water
        // front can't race down an entire corridor in iteration order.
        foreach (var grid in scheduled)
            Plan(controller, world, grid, true, gravity, dt, wave);
        foreach (var drop in drops)
            Move(drop.From, drop.To, drop.Litres, -Grid3.Up);

        // Resolve the reservoir several times over the same interval.
        // A newly wet flat tile still waits until the next round to relay.
        const int steps = 3;
        for (int pass = 0; pass < steps; pass++)
        {
            foreach (var grid in scheduled)
                Plan(controller, world, grid, false, gravity, dt, wave);
            if (flows.Count == 0) break;
            foreach (var flow in flows)
            {
                // Share the level change among all open faces at BOTH ends.
                double inverse = degree[flow.From.WorldGrid] / flow.From.Volume.ToDouble() +
                    degree[flow.To.WorldGrid] / flow.To.Volume.ToDouble();
                double litres = Math.Min(.9d * flow.Difference / inverse, flow.Rate * dt / steps);
                // A missing wall can remove the entire native room. Keep
                // steep free surfaces as well as doors and room boundaries.
                Grid3 direction = flow.Door || flow.Difference > .10d ||
                    world.RoomController.GetRoom(flow.From.WorldGrid) != world.RoomController.GetRoom(flow.To.WorldGrid)
                    ? flow.To.WorldGrid.Value - flow.From.WorldGrid.Value : default;
                if (!Move(flow.From, flow.To, litres, direction)) continue;
                MarkFlow(flow.From, flow.To);
                outlets.Add(flow.To.WorldGrid);
            }
            degree.Clear();
            flows.Clear();
        }
        foreach (var grid in scheduled) outlets.Add(grid);
        DrainOutlets(controller, world, gravity, dt, wave, ref traceBudget);
    }

    // On the mixing worker TotalVolumeLiquids recalculates the weighted
    // mixture. Reuse the result until Move changes either end of a flow.
    // Skip missing air since this pass may create a receiver. Distinguish
    // an ineligible cell (-1) from an empty cell (0) or missing air.
    private (Atmosphere Cell, double Litres) Level(AtmosphericsController controller,
        GridController world, WorldGrid grid)
    {
        if (levels.TryGetValue(grid, out var level)) return level;
        var cell = controller.GetAtmosphereLocal(grid, false);
        if (cell == null) return default;
        level = (cell, Eligible(cell, world) ? cell.TotalVolumeLiquids.ToDouble() : -1d);
        levels.Add(grid, level);
        return level;
    }

    private void Plan(AtmosphericsController controller, GridController world, WorldGrid grid,
        bool falling, double gravity, double dt, HashSet<WorldGrid> wave)
    {
        var (from, litres) = Level(controller, world, grid);
        if (!(litres > PuddleLitres) || from.OpenNeighbors.Count == 0 ||
            !WorldManager.HasGravityAtHeight(grid.Value.y * .1f)) return;
        double level = litres / from.Volume.ToDouble();
        var neighbors = from.OpenNeighbors;
        for (int j = 0; j < neighbors.Count; j++)
        {
            Grid3 next = neighbors[j];
            Grid3 delta = next - grid.Value;
            if (falling ? !delta.Equals(-Grid3.Up) : delta.y != 0 ||
                !(Math.Abs(delta.x) == 20 && delta.z == 0 || Math.Abs(delta.z) == 20 && delta.x == 0))
                continue;

            var target = new WorldGrid(next);
            // A submerged exterior is already feeding the room. Don't
            // manufacture a dry destination on the other side of that door.
            bool outdoors = world.RoomController.GetRoom(target) == null;
            if (outdoors &&
                ((wave != null && wave.Contains(grid) && !wave.Contains(target)) ||
                 (world.RoomController.GetRoom(grid) != null && next.y * .1f - 1f < TideSchedule.SeaLevelAt(next.x * .1f))))
                continue;
            var (to, occupied) = Level(controller, world, target);
            if (occupied < 0d || to != null && (!RefreshLink(to, world, grid.Value) ||
                !falling && level - (float)(occupied / to.Volume.ToDouble()) < .001d ||
                Space(to, occupied) < 1d)) continue;
            if (!OpenFace(world, grid.Value, next, out bool door)) continue;
            if (to == null)
            {
                // Missing frames can leave a supported dry sill, with no Door
                // object or local atmosphere. Free air is traced separately.
                if (falling || next.y * .1f - 1f < TideSchedule.SeaLevelAt(next.x * .1f) ||
                    !door && !SupportedSill(world, grid, next, level)) continue;
                to = OpenReceiver(world, target);
                if (!Eligible(to, world) || !HasLink(to, grid.Value)) continue;
                occupied = to.TotalVolumeLiquids.ToDouble();
            }
            // Liquid solver particles may have already wet a free shaft.
            // Reserve that path for the fall even on those ticks.
            if (outdoors && HasLink(to, next - Grid3.Up) &&
                OpenFace(world, next, next - Grid3.Up, out _) &&
                !SupportedLiquid(controller, next)) continue;
            if (falling)
            {
                double fraction = Math.Min(1d, dt * Math.Sqrt(gravity / 4d));
                drops.Add((from, to, Math.Min(Space(to, occupied), litres * fraction)));
                continue;
            }
            double low = occupied / to.Volume.ToDouble();
            double head = level - low;
            if (!(head > .001d)) continue;
            // Two-metre cells. Integrate sqrt(2 g h) over the submerged
            // opening and the triangular free discharge above the low side.
            // Model an open panel nearly the full width of the 2 m grid,
            // allowing for the jambs. The transfer is still level-limited.
            double width = door ? 1.85d : 2d;
            double rate = 1000d * .62d * width * 2d * (low + 2d * head / 3d) * Math.Sqrt(4d * gravity * head);
            flows.Add((from, to, head, rate, door));
            degree[grid] = degree.GetValueOrDefault(grid) + 1;
            degree[target] = degree.GetValueOrDefault(target) + 1;
        }
    }

    private Atmosphere OpenReceiver(GridController world, WorldGrid target)
    {
        if (allocationBudget <= 0 || world.RoomController.GetRoom(target) != null ||
            AtmosphericsManager.WorldAtmospheresCount >= 20000 || AtmosphericEventInstance.IsGridAwaiting(target) ||
            AtmosphereHelper.GetWorldVolume(target.Value.ToVector3()).ToDouble() < 100d) return null;
        allocationBudget--;
        var cell = AtmosphericsManager.CloneGlobalAtmosphereThreadSafe(target, false);
        if (cell != null && cell.Mode == AtmosphereHelper.AtmosphereMode.World && !cell.BeingDestroyed)
            cell.GetOpenAirNeighbors(stackalloc Grid3[6], stackalloc Grid3[6]);
        return cell;
    }

    private static bool Eligible(Atmosphere cell, GridController world)
    {
        if (cell == null || cell.BeingDestroyed || cell.ParentGridController != world ||
            cell.Mode != AtmosphereHelper.AtmosphereMode.World || cell.OpenNeighbors == null ||
            !(cell.Volume.ToDouble() >= 100d)) return false;
        double water = cell.GasMixture.Water.Quantity.ToDouble() + cell.GasMixture.PollutedWater.Quantity.ToDouble();
        // An outdoor tank can contain millimoles of condensed acid. Keep
        // these with the original mixture, including their thermal energy.
        return cell.GasMixture.GetTotalMolesLiquids.ToDouble() <= water + Math.Max(.01d, water * 1e-5d);
    }

    internal static bool HasLink(Atmosphere cell, Grid3 target)
    {
        var neighbors = cell.OpenNeighbors;
        if (neighbors != null)
            for (int i = 0; i < neighbors.Count; i++)
                if (neighbors[i].Equals(target)) return true;
        return false;
    }

    internal static bool OpenFace(GridController world, Grid3 a, Grid3 b, out bool door)
    {
        door = false;
        Grid3 face = a.Middle(b);
        var first = world.GetCell(a);
        var second = world.GetCell(b);
        if ((first != null && Cell.IsInCrewModule(first, out _)) ||
            (second != null && Cell.IsInCrewModule(second, out _)) ||
            first?.IsOpenAir(allowCrewModules: false) == false || second?.IsOpenAir(allowCrewModules: false) == false ||
            first?.IsOpenAir(face, allowCrewModules: false) == false || second?.IsOpenAir(face, allowCrewModules: false) == false)
            return false;
        foreach (var part in world.GetFaceStructures(face))
        {
            if (part == null || part.IsBeingDestroyed) continue;
            if (!part.CanAirPass) return false;
            if (part is Door panel)
            {
                if (!panel.IsOpen) return false;
                door = true;
            }
        }
        return world.IsVoxelFaceOpen(a, b, face, stackalloc Vector3[4]);
    }

    private static double Space(Atmosphere cell) => Space(cell, cell.TotalVolumeLiquids.ToDouble());
    private static double Space(Atmosphere cell, double occupied) => cell.Volume.ToDouble() -
        Atmosphere.GetMinimumGasVolume(cell.Mode).ToDouble() - HeadspaceMargin - occupied;

    private bool Move(Atmosphere from, Atmosphere to, double request, Grid3 discharge = default)
    {
        double available = from.TotalVolumeLiquids.ToDouble();
        double litres = Math.Min(request, Math.Min(available, Space(to)));
        if (!(litres >= 1d) || !double.IsFinite(litres)) return false;
        // Work on value copies. Mole.Remove/Add carry the energy and species
        // with the water and return displaced air through the same opening.
        var source = from.GasMixture;
        var target = to.GasMixture;
        var water = source.Remove(source.GetTotalMolesLiquids * (litres / available), AtmosphereHelper.MatterState.Liquid);
        double fraction = Math.Min(1d, litres / to.GetGasVolume().ToDouble());
        if (target.GetTotalMolesGasses > MoleQuantity.Zero)
            source.Add(target.Remove(target.GetTotalMolesGasses * fraction, AtmosphereHelper.MatterState.Gas));
        target.Add(water);
        double filled = target.VolumeLiquids.ToDouble() * target.InWorldLiquidVolumeMultiplier();
        if (!(filled <= to.Volume.ToDouble() - Atmosphere.GetMinimumGasVolume(to.Mode).ToDouble())) return false;
        levels.Remove(from.WorldGrid);
        levels.Remove(to.WorldGrid);
        from.GasMixture = source;
        to.GasMixture = target;
        to.AtmosLifeState = AtmosLifeState.Active;
        from.UpdateCache();
        to.UpdateCache();
        received.Add(to.WorldGrid);
        if (discharge != default)
            RecordDischarge(from.WorldGrid, discharge, litres);
        return true;
    }

    internal static void MarkFlow(Atmosphere from, Atmosphere to)
    {
        var delta = to.WorldGrid.Value - from.WorldGrid.Value;
        MarkFlow(from, to, delta);
    }

    internal static void MarkFlow(Atmosphere from, Atmosphere to, Grid3 delta)
    {
        if (delta.y != 0) return;
        if (from != null)
            from.LiquidFlow |= delta.x > 0 ? LiquidFlowDirection.RightFlowOut : delta.x < 0 ? LiquidFlowDirection.LeftFlowOut :
                delta.z > 0 ? LiquidFlowDirection.ForwardFlowOut : LiquidFlowDirection.BackFlowOut;
        to.LiquidFlow |= delta.x > 0 ? LiquidFlowDirection.LeftFlowIn : delta.x < 0 ? LiquidFlowDirection.RightFlowIn :
            delta.z > 0 ? LiquidFlowDirection.BackFlowIn : LiquidFlowDirection.ForwardFlowIn;
    }
}
