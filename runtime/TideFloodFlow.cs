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
    private readonly List<WorldGrid> possibleOutlets = new(WetBudget);
    private readonly List<(Atmosphere From, Atmosphere To, double Litres)> drops = new();
    private readonly List<(int From, int To, double Difference, double Rate, bool Door)> flows = new();
    private readonly Dictionary<WorldGrid, int> endpointIndex = new();
    private readonly List<(Atmosphere Cell, int Degree)> endpoints = new();
    private readonly Dictionary<WorldGrid, (Atmosphere Cell, double Litres)> levels = new(WetBudget);
    private readonly Dictionary<Grid3, (bool Open, bool Door)> faces = new();
    private readonly Dictionary<WorldGrid, bool> soil = new(WetBudget);
    private readonly HashSet<Atmosphere> changed = new();
    private bool missingAir;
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
        while (scanned < wet.Count && scheduled.Count < WetBudget)
        {
            var grid = wet[(cursor + scanned++) % wet.Count];
            // Prioritized outlets are already in this set. A second lookup
            // against the continuing list cannot change insertion order.
            scheduled.Add(grid);
        }
        cursor = (cursor + (wet.Count > WetBudget ? scanned : 31)) % wet.Count;
        continuing.Clear();
        allocationBudget = 32;
        missingAir = false;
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
            endpointIndex.Clear();
            endpoints.Clear();
            levels.Clear();
            faces.Clear();
            soil.Clear();
            PublishChanges();
        }
    }

    // The host mixing worker reads live mole quantities, energy and
    // volumes. Refresh the read-only and replication caches once per
    // changed cell after all transfers, including on partial failure.
    private void PublishChanges()
    {
        Exception failure = null;
        foreach (var cell in changed)
        {
            try { cell.UpdateCache(); }
            catch (Exception error) { failure ??= error; }
        }
        changed.Clear();
        if (failure != null) throw failure;
    }

    private void StepRound(AtmosphericsController controller, GridController world, double gravity,
        double dt, HashSet<WorldGrid> wave, ref int traceBudget)
    {
        drops.Clear();
        outlets.Clear();
        possibleOutlets.Clear();
        verticalSources.Clear();
        // Resolve drops first. Plan each pass before writing so a water
        // front can't race down an entire corridor in iteration order.
        bool hasSource = false;
        foreach (var grid in scheduled)
            hasSource |= Plan(controller, world, grid, true, gravity, dt, wave);
        // Level has still handled soil, including isolated droplets. With
        // no mobile source there can be no receivers, jets or lateral flow.
        if (!hasSource) return;
        foreach (var drop in drops)
            Move(drop.From, drop.To, drop.Litres, -Grid3.Up);

        // Resolve the reservoir several times over the same interval.
        // A newly wet flat tile still waits until the next round to relay.
        const int steps = 3;
        for (int pass = 0; pass < steps; pass++)
        {
            foreach (var grid in scheduled)
                Plan(controller, world, grid, false, gravity, dt, wave, checkOutlet: pass == 0);
            if (flows.Count == 0) break;
            bool moved = false;
            foreach (var flow in flows)
            {
                // Share the level change among all open faces at BOTH ends.
                var (from, fromDegree) = endpoints[flow.From];
                var (to, toDegree) = endpoints[flow.To];
                double inverse = fromDegree / from.Volume.ToDouble() + toDegree / to.Volume.ToDouble();
                double litres = Math.Min(.9d * flow.Difference / inverse, flow.Rate * dt / steps);
                // A missing wall can remove the entire native room. Keep
                // steep free surfaces as well as doors and room boundaries.
                Grid3 direction = flow.Door || flow.Difference > .10d ||
                    world.RoomController.GetRoom(from.WorldGrid) != world.RoomController.GetRoom(to.WorldGrid)
                    ? to.WorldGrid.Value - from.WorldGrid.Value : default;
                if (!Move(from, to, litres, direction)) continue;
                moved = true;
                MarkFlow(from, to);
                outlets.Add(to.WorldGrid);
            }
            endpointIndex.Clear();
            endpoints.Clear();
            flows.Clear();
            if (!moved) break;
        }
        // Every downward or lateral exit of the wet cells was just sampled.
        // In an undisturbed, water-filled room there is no empty shaft for
        // DrainOutlets to find. Recheck on the next mix, including door edits.
        if (possibleOutlets.Count == 0)
        {
            // The first lateral pass also checked each scheduled recipient's
            // floor. Only a newly reached cell outside the batch can still
            // lead to an untested drop on this otherwise continuous deck.
            if (outlets.Count == 0 || outlets.IsSubsetOf(scheduled)) return;
        }
        else if (outlets.Count == 0 && !missingAir && changed.Count == 0 && AllTargetsWetInside(world)) return;
        // Keep flow recipients first and the remaining cells in scan order.
        foreach (var grid in possibleOutlets) outlets.Add(grid);
        DrainOutlets(controller, world, gravity, dt, wave, ref traceBudget);
    }

    private bool AllTargetsWetInside(GridController world)
    {
        foreach (var level in levels.Values)
            if (!(level.Litres > PuddleLitres) || level.Cell.OpenNeighbors.Count == 0 ||
                world.RoomController.GetRoom(level.Cell.WorldGrid) == null) return false;
        return true;
    }

    // The solver receives cell centres from the game's cardinal neighbour
    // lists. Construct these directly, avoiding a metres-to-grid round trip.
    private static WorldGrid Center(Grid3 p) => new(p.x, p.y, p.z);

    // Count incoming and outgoing faces while planning. Each transfer
    // then reads its endpoints directly without two more grid lookups.
    private int Endpoint(Atmosphere cell)
    {
        if (!endpointIndex.TryGetValue(cell.WorldGrid, out int index))
        {
            index = endpoints.Count;
            endpointIndex.Add(cell.WorldGrid, index);
            endpoints.Add((cell, 1));
        }
        else endpoints[index] = (cell, endpoints[index].Degree + 1);
        return index;
    }

    // Resolve contact once per wet position across all flow substeps. Never
    // keep the answer across mixing ticks (digging, doors and construction).
    private bool Absorbs(GridController world, WorldGrid grid)
    {
        if (soil.TryGetValue(grid, out bool absorbs)) return absorbs;
        absorbs = TideSoil.Absorbs(world, grid) &&
            !AtmosphericEventInstance.IsGridAwaiting(grid);
        soil.Add(grid, absorbs);
        return absorbs;
    }

    // On the mixing worker TotalVolumeLiquids recalculates the weighted
    // mixture. Reuse the result until Move changes either end of a flow.
    // Skip missing air since this pass may create a receiver. Distinguish
    // an ineligible cell (-1) from an empty cell (0) or missing air.
    private (Atmosphere Cell, double Litres) Level(AtmosphericsController controller,
        GridController world, WorldGrid grid)
    {
        // Moving liquid invalidates the source mixture, not its location.
        if (levels.TryGetValue(grid, out var level) && !double.IsNaN(level.Litres)) return level;
        var cell = level.Cell ?? controller.GetAtmosphereLocal(grid, false);
        if (cell == null)
        {
            missingAir = true;
            return default;
        }
        // A settled frost crust can sit on bare soil. Keep it out of the
        // downhill solver until thaw, when normal absorption resumes. Streams
        // hitting the ground in Move still soak in as before.
        if (TideStillWaterBudget.MiningEnabled && TideClimate.WinterActive && !cell.BeingDestroyed &&
            cell.Mode == AtmosphereHelper.AtmosphereMode.World && cell.ParentGridController == world &&
            cell.LiquidFlow == LiquidFlowDirection.None && cell.GasMixture.PollutedWater.WillFreeze() &&
            cell.GasMixture.PollutedWater.Quantity.ToDouble() * TideSeawater.MolarVolume > LiquidSolver.LiquidRenderThresholdLitres &&
            cell.LiquidVolumeRatio is > 0f and <= .25f && !HasLink(cell, grid.Value - Grid3.Up) &&
            world.RoomController?.GetRoom(grid) == null && !Cell.IsInCrewModule(grid, out _) &&
            !PlanetaryAtmosphereSimulation.IsInSpaceAtmosphere(grid))
        {
            levels[grid] = (cell, -1d);
            return (cell, -1d);
        }
        // Before the flow threshold or mixture eligibility check. Even a
        // droplet, or water mixed with another liquid, can soak into dirt.
        if (!cell.BeingDestroyed && cell.Mode == AtmosphereHelper.AtmosphereMode.World &&
            cell.ParentGridController == world &&
            (cell.GasMixture.Water.Quantity > MoleQuantity.Zero ||
             cell.GasMixture.PollutedWater.Quantity > MoleQuantity.Zero) && Absorbs(world, grid))
        {
            TideSoil.ClearWater(ref cell.GasMixture);
            changed.Add(cell);
        }
        level = (cell, Eligible(cell, world) ? cell.TotalVolumeLiquids.ToDouble() : -1d);
        levels[grid] = level;
        return level;
    }

    private bool Plan(AtmosphericsController controller, GridController world, WorldGrid grid,
        bool falling, double gravity, double dt, HashSet<WorldGrid> wave, bool checkOutlet = false)
    {
        var (from, litres) = Level(controller, world, grid);
        if (checkOutlet && wave?.Contains(grid) == true) checkOutlet = false;
        if (!(litres > PuddleLitres) || from.OpenNeighbors.Count == 0 ||
            !WorldManager.HasGravityAtHeight(grid.Value.y * .1f))
        {
            if (checkOutlet) possibleOutlets.Add(grid);
            return false;
        }
        // A fall has one possible target. Most floor cells have none.
        Grid3 below = grid.Value - Grid3.Up;
        if (falling && !HasLink(from, below)) return true;
        double level = litres / from.Volume.ToDouble();
        var neighbors = from.OpenNeighbors;
        // Reuse the first lateral scan to rule out a waterfall on a
        // continuous floor. Only nonempty link buffers stay fixed. Missing
        // air or empty links can be populated before the outlet pass.
        bool possible = !checkOutlet;
        int count = falling ? 1 : neighbors.Count;
        for (int j = 0; j < count; j++)
        {
            Grid3 next = falling ? below : neighbors[j];
            if (!falling)
            {
                if (!possible && next.Equals(below)) possible = true;
                if (next.y != grid.Value.y) continue;
                int x = next.x - grid.Value.x, z = next.z - grid.Value.z;
                if (!(Math.Abs(x) == 20 && z == 0 || Math.Abs(z) == 20 && x == 0)) continue;
            }

            var target = Center(next);
            var (to, occupied) = Level(controller, world, target);
            if (!possible && (to?.OpenNeighbors == null || to.OpenNeighbors.Count == 0 ||
                HasLink(to, next - Grid3.Up))) possible = true;
            if (occupied < 0d)
            {
                // A trace of non-water condensate can accumulate where
                // water drains. It can receive a spill, never supply one.
                if (!IsReceiver(to, world) || !Absorbs(world, target)) continue;
                occupied = to.TotalVolumeLiquids.ToDouble();
            }
            // A level or full neighbour cannot take water. For established
            // links this also avoids room and reverse-link lookups across
            // a settled pool. Empty link buffers still need RefreshLink.
            bool blocked = to != null && (!falling && level - (float)(occupied / to.Volume.ToDouble()) < .001d ||
                Space(to, occupied) < 1d);
            if (blocked && to.OpenNeighbors.Count != 0) continue;
            // A submerged exterior is already feeding the room. Don't
            // manufacture a dry destination on the other side of that door.
            bool outdoors = world.RoomController.GetRoom(target) == null;
            if (outdoors &&
                ((wave != null && wave.Contains(grid) && !wave.Contains(target)) ||
                 (world.RoomController.GetRoom(grid) != null && next.y * .1f - 1f < TideSchedule.SeaLevelAt(next.x * .1f))))
                continue;
            if (to != null && (!RefreshLink(to, world, grid.Value) || blocked)) continue;
            if (!FlowFace(world, grid.Value, next, out bool door)) continue;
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
                FlowFace(world, next, next - Grid3.Up, out _) &&
                !SupportedLiquid(controller, next) && !Absorbs(world, target)) continue;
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
            flows.Add((Endpoint(from), Endpoint(to), head, rate, door));
        }
        if (checkOutlet && possible) possibleOutlets.Add(grid);
        return true;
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

    private static bool IsReceiver(Atmosphere cell, GridController world) =>
        cell != null && !cell.BeingDestroyed && cell.ParentGridController == world &&
        cell.Mode == AtmosphereHelper.AtmosphereMode.World && cell.OpenNeighbors != null &&
        cell.Volume.ToDouble() >= 100d;

    private static bool Eligible(Atmosphere cell, GridController world)
    {
        if (!IsReceiver(cell, world)) return false;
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

    // Each cardinal face has one midpoint, even when flow reverses.
    // A solver step moves liquid, never walls or terrain. Reuse those
    // geometry checks across substeps, but always read live air links
    // and clear the results before the next mix or world change.
    private bool FlowFace(GridController world, Grid3 a, Grid3 b, out bool door)
    {
        Grid3 face = a.Middle(b);
        if (faces.TryGetValue(face, out var known))
        {
            door = known.Door;
            return known.Open;
        }
        bool open = OpenFace(world, a, b, out door);
        faces.Add(face, (open, door));
        return open;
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
        // Both native links may still exist during a door rebuild. Wait
        // until both sides commit before moving water or its displaced air.
        if (door && (AtmosphericEventInstance.IsGridAwaiting(Center(a)) ||
            AtmosphericEventInstance.IsGridAwaiting(Center(b)))) return false;
        return world.IsVoxelFaceOpen(a, b, face, stackalloc Vector3[4]);
    }

    private double Space(Atmosphere cell) => Space(cell, Occupied(cell));
    private static double Space(Atmosphere cell, double occupied) => cell.Volume.ToDouble() -
        Atmosphere.GetMinimumGasVolume(cell.Mode).ToDouble() - HeadspaceMargin - occupied;

    private double Occupied(Atmosphere cell) =>
        levels.TryGetValue(cell.WorldGrid, out var level) && level.Cell == cell && level.Litres >= 0d
            ? level.Litres : cell.TotalVolumeLiquids.ToDouble();

    // Floor support is a passive query. Reuse checked volumes without
    // running absorption on a cell the solver hasn't reached yet.
    private (Atmosphere Cell, double Litres) FloorLevel(AtmosphericsController controller, Grid3 bottom)
    {
        var grid = Center(bottom);
        if (levels.TryGetValue(grid, out var level))
            return level.Litres >= 0d ? level : (level.Cell, level.Cell.TotalVolumeLiquids.ToDouble());
        var cell = controller.GetAtmosphereLocal(grid, false);
        return cell == null ? default : (cell, cell.TotalVolumeLiquids.ToDouble());
    }

    private bool Move(Atmosphere from, Atmosphere to, double request, Grid3 discharge = default)
    {
        if (!(request >= 1d)) return false;
        double available = Occupied(from);
        double occupied = Occupied(to);
        double litres = Math.Min(request, Math.Min(available, Space(to, occupied)));
        if (!(litres >= 1d) || !double.IsFinite(litres)) return false;
        // Work on value copies. Mole.Remove/Add carry the energy and species
        // with the water and return displaced air through the same opening.
        var source = from.GasMixture;
        var target = to.GasMixture;
        var water = source.Remove(source.GetTotalMolesLiquids * (litres / available), AtmosphereHelper.MatterState.Liquid);
        // Let a stream leave its source and reach the actual ground. Water
        // taken by soil must not drive the receiving cell's air back uphill.
        bool absorbed = Absorbs(to.ParentGridController, to.WorldGrid);
        if (absorbed)
        {
            TideSoil.ClearWater(ref water);
            TideSoil.ClearWater(ref target);
        }
        else if (target.GetTotalMolesGasses > MoleQuantity.Zero)
        {
            double fraction = Math.Min(1d, litres / (to.Volume.ToDouble() - occupied));
            source.Add(target.Remove(target.GetTotalMolesGasses * fraction, AtmosphereHelper.MatterState.Gas));
        }
        target.Add(water);
        double filled = target.VolumeLiquids.ToDouble() * target.InWorldLiquidVolumeMultiplier();
        if (!(filled <= to.Volume.ToDouble() - Atmosphere.GetMinimumGasVolume(to.Mode).ToDouble())) return false;
        // Removal is proportional, so an eligible donor stays eligible.
        // Keep the precise post-transfer level for the next face or substep.
        // A shaft cell outside the normal sweep still needs its first soil
        // and eligibility check, so leave that path invalidated as before.
        double remaining = levels.TryGetValue(from.WorldGrid, out var prior) && prior.Litres >= 0d
            ? source.VolumeLiquids.ToDouble() * source.InWorldLiquidVolumeMultiplier() : double.NaN;
        levels[from.WorldGrid] = (from, remaining);
        changed.Add(from);
        changed.Add(to);
        from.GasMixture = source;
        to.GasMixture = target;
        to.AtmosLifeState = AtmosLifeState.Active;
        // filled is the exact weighted volume of the committed mixture.
        // Recheck eligibility because traces can accumulate in a sink.
        levels[to.WorldGrid] = (to, Eligible(to, to.ParentGridController) ? filled : -1d);
        if (!absorbed) received.Add(to.WorldGrid);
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
