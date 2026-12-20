using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Util;
using UnityEngine;

namespace MillersTide;

internal sealed partial class TideFloodFlow
{
    private readonly HashSet<WorldGrid> outlets = new();
    private readonly List<TideSpillStream> streams = new();
    private const int MaxStreams = 64;
    private readonly Dictionary<(WorldGrid Source, Grid3 Direction), (int Index, double Litres)> streamIndex = new(MaxStreams);
    private static readonly Grid3[] Sides = { Grid3.East, -Grid3.East, Grid3.North, -Grid3.North };
    private const int MaxDropCells = 40;
    private readonly List<Atmosphere> verticalSources = new();
    private readonly List<Atmosphere> shaft = new(MaxDropCells);

    // A native drop in midair has volume but no support. A standing
    // second layer needs an almost full cell underneath it.
    private bool SupportedLiquid(AtmosphericsController controller, Grid3 point)
    {
        var (lower, litres) = FloorLevel(controller, point - Grid3.Up);
        return lower != null && lower.Mode == AtmosphereHelper.AtmosphereMode.World &&
            !lower.BeingDestroyed && (float)(litres / lower.Volume.ToDouble()) >= .98f;
    }

    private static bool LinkedAir(Atmosphere cell, GridController world, Grid3 previous, bool sink = false) =>
        (sink ? IsReceiver(cell, world) : Eligible(cell, world)) && RefreshLink(cell, world, previous);

    // Native mixing may have just cloned global air after this tick's
    // neighbour jobs. Populate ONLY empty exterior buffers. Never override
    // a known one-way link, a pending edit or a closed face.
    private static bool RefreshLink(Atmosphere cell, GridController world, Grid3 previous)
    {
        if (cell.OpenNeighbors.Count == 0 && cell.ClosedNeighbors?.Count == 0 &&
            world.RoomController.GetRoom(cell.WorldGrid) == null &&
            !AtmosphericEventInstance.IsGridAwaiting(cell.WorldGrid))
            cell.GetOpenAirNeighbors(stackalloc Grid3[6], stackalloc Grid3[6]);
        return HasLink(cell, previous);
    }

    // A deep pool can wet new ground. A thinning film may only extend
    // through an opening or over the last supported tile at a drop.
    private bool SupportedSill(GridController world, WorldGrid source, Grid3 next, double level)
    {
        Grid3 below = next - Grid3.Up;
        if (Absorbs(world, new WorldGrid(next))) return true;
        if (FlowFace(world, next, below, out _)) return false;
        if (level > .19d || world.RoomController.GetRoom(source) != null) return true;
        Grid3 beyond = next + (next - source.Value);
        return FlowFace(world, next, beyond, out _) && FlowFace(world, beyond, beyond - Grid3.Up, out _);
    }

    private void DrainOutlets(AtmosphericsController controller, GridController world, double gravity,
        double dt, HashSet<WorldGrid> wave, ref int budget)
    {
        foreach (var grid in outlets)
        {
            if (budget <= 0) break;
            Grid3 pos = grid.Value;
            if (wave?.Contains(grid) == true) continue;
            var (from, litres) = Level(controller, world, grid);
            if (!(litres > PuddleLitres) || from.OpenNeighbors.Count == 0 ||
                !WorldManager.HasGravityAtHeight(pos.y * .1f)) continue;
            if (world.RoomController.GetRoom(grid) == null &&
                pos.y * .1f - 1f < TideSchedule.SeaLevelAt(pos.x * .1f)) continue;

            Grid3 bottom = pos - Grid3.Up;
            bool checkFloor = HasLink(from, bottom);
            if (checkFloor)
            {
                var (lower, below) = FloorLevel(controller, bottom);
                if (lower == null || below <= PuddleLitres)
                {
                    if (FlowFace(world, pos, bottom, out _))
                    {
                        verticalSources.Add(from);
                        continue;
                    }
                    checkFloor = false;
                }
            }

            foreach (var side in Sides)
            {
                if (budget <= 0) break;
                Grid3 next = pos + side;
                if (!HasLink(from, next)) continue;
                // A checked neighbour with no downward connection cannot
                // accept a fall. Skip both voxel queries on level floors.
                // A newly cloned cell with both link buffers empty still
                // needs the normal shaft check and neighbour refresh.
                var target = new WorldGrid(next);
                var (adjacent, occupied) = Level(controller, world, target);
                if (occupied < 0d) continue;
                if (adjacent != null && adjacent.OpenNeighbors.Count != 0)
                {
                    if (!HasLink(adjacent, next - Grid3.Up)) continue;
                    if (occupied > PuddleLitres &&
                        (world.RoomController.GetRoom(target) != null || SupportedLiquid(controller, next))) continue;
                }
                // Resolve an occupied floor only when a lateral escape
                // exists. Validate current geometry in case a door closed.
                if (checkFloor)
                {
                    if (FlowFace(world, pos, bottom, out _)) break;
                    checkFloor = false;
                }
                if (Occupied(from) <= PuddleLitres) break;
                if (!FlowFace(world, pos, next, out bool door) ||
                    !FlowFace(world, next, next - Grid3.Up, out _)) continue;
                TryFall(controller, world, from, next, door, gravity, dt, ref budget);
            }
        }
        // Process the horizontal outlet before water in its flight path,
        // independent of the native pool's iteration order.
        foreach (var from in verticalSources)
        {
            if (budget <= 0) break;
            if (Occupied(from) > PuddleLitres)
                TryFall(controller, world, from, from.WorldGrid.Value - Grid3.Up, false, gravity, dt, ref budget);
        }
    }

    // Follow one exterior column. No local air blocks are spawned along
    // the flight. A solid, closed or voxel face ends the trace ABOVE it.
    private void TryFall(AtmosphericsController controller, GridController world, Atmosphere from,
        Grid3 entry, bool door, double gravity, double dt, ref int budget)
    {
        Grid3 pos = from.WorldGrid.Value;
        bool vertical = entry.y != pos.y;
        if (streams.Count == MaxStreams && !streamIndex.ContainsKey((from.WorldGrid, vertical ? default : entry - pos)))
            return;
        Grid3 previous = pos;
        Grid3 point = entry;
        shaft.Clear();
        for (int n = 0; n < MaxDropCells && budget-- > 0; n++)
        {
            var grid = new WorldGrid(point);
            if (AtmosphericEventInstance.IsGridAwaiting(grid)) return;
            var local = controller.GetAtmosphereLocal(grid, false);
            bool sink = Absorbs(world, grid);
            if (local != null && !LinkedAir(local, world, previous, sink)) return;
            bool outside = world.RoomController.GetRoom(grid) == null;
            if (local == null && !outside) return;
            Grid3 below = point - Grid3.Up;
            bool ocean = outside && point.y * .1f - 1f < TideSchedule.SeaLevelAt(point.x * .1f);
            bool pool = local != null && Occupied(local) > PuddleLitres &&
                (!outside || SupportedLiquid(controller, point));
            // Air can pass a partially exposed slope. A water jet ends at
            // that soil rather than falling through to the next deck.
            if (sink || ocean || pool ||
                !FlowFace(world, point, below, out _))
            {
                if (point.y >= pos.y) return;
                var landing = local ?? OpenReceiver(world, grid);
                if (local == null && !LinkedAir(landing, world, previous, sink)) return;
                if (sink && local != null) Level(controller, world, grid);
                // Give even a completely full receiving cell a chance to
                // spread before creating a new layer at the impact point.
                if (!sink && Occupied(landing) > 500d)
                    SpreadImpact(controller, world, landing);
                // A full landing pool backs up the column, never the next
                // floor below it. Check the upper face again before writing.
                if (Space(landing) < 1d && previous.y < pos.y)
                {
                    var upper = new WorldGrid(previous);
                    landing = controller.GetAtmosphereLocal(upper, false) ?? OpenReceiver(world, upper);
                    if (!LinkedAir(landing, world, previous + Grid3.Up)) return;
                }
                // Collect airborne residue only after checking the entire
                // path. Leave room for the jet if the receiver is filling.
                foreach (var cell in shaft)
                {
                    if (cell == landing) continue;
                    double amount = Math.Min(Occupied(cell), Space(landing) * .5d);
                    if (amount >= 1d) Move(cell, landing, amount);
                    cell.AtmosLifeState = AtmosLifeState.Active;
                }
                DischargeInto(from, landing, vertical ? default : entry - pos, door, ocean, gravity, dt);
                return;
            }
            if (local != null)
            {
                if (!HasLink(local, below)) return;
                shaft.Add(local);
            }
            previous = point;
            point = below;
        }
    }

    private void DischargeInto(Atmosphere from, Atmosphere landing, Grid3 horizontal,
        bool door, bool ocean, double gravity, double dt)
    {
        bool vertical = horizontal.x == 0 && horizontal.z == 0;
        double volume = Occupied(from);
        double depth = Math.Min(2d, 2d * volume / from.Volume.ToDouble());
        double width = door ? 1.05d : 1.8d;
        // Integrate the speed sqrt(2gh) over the exposed depth. A floor
        // opening instead drains over its area at the full pressure head.
        double speed = Math.Sqrt(2d * gravity * depth);
        double rate = 1000d * .64d * width * (vertical ? width : 2d * depth / 3d) * speed;
        double request = Math.Min(rate * dt, volume * (vertical ? .95d : .86d));
        if (!(request >= 1d)) return;
        if (!Move(from, landing, request)) return;

        double left = from.TotalVolumeLiquids.ToDouble();
        double moved = volume - left;
        if (!(moved > 0d)) return;
        RecordDischarge(from.WorldGrid, vertical ? -Grid3.Up : horizontal, moved);
        if (!vertical)
            from.LiquidFlow |= horizontal.x > 0 ? LiquidFlowDirection.RightFlowOut :
                horizontal.x < 0 ? LiquidFlowDirection.LeftFlowOut :
                horizontal.z > 0 ? LiquidFlowDirection.ForwardFlowOut : LiquidFlowDirection.BackFlowOut;
        Vector3 dir = horizontal.ToVector3() * .5f;
        float inset = door ? .1f : 0f;
        float remaining = (float)Math.Min(2d, 2d * (float)(left / from.Volume.ToDouble()));
        Vector3 lip = from.WorldGrid.Value.ToVector3() + dir * (1f - inset) +
            Vector3.up * (vertical ? -1f : remaining - 1f);
        float surface = landing.WorldGrid.Value.y * .1f - 1f + 2f * (float)(Occupied(landing) / landing.Volume.ToDouble());
        if (ocean) surface = Math.Max(surface, TideSchedule.SeaLevelAt(landing.WorldGrid.Value.x * .1f));
        float distance = lip.y - surface;
        if (distance <= .025f) return;
        // Keep the arc and the splash inside the verified two-metre shaft.
        float reach = vertical ? 0f : inset + (float)Math.Min(1.68d, speed * .55d * Math.Sqrt(2d * distance / gravity));
        // Publish one sheet per opening, with its latest endpoints and the
        // measured volume from all rounds of this atmosphere tick.
        var key = (from.WorldGrid, horizontal);
        if (!streamIndex.TryGetValue(key, out var stream))
        {
            stream.Index = streams.Count;
            streams.Add(default);
        }
        stream.Litres += moved;
        streamIndex[key] = stream;
        float strength = (float)Math.Min(1d, Math.Sqrt(stream.Litres / (dt * 6500d)));
        float thickness = (float)Math.Min(.72d, depth * .72d);
        if (!vertical) thickness = Math.Min(thickness, Math.Max(.035f, remaining));
        streams[stream.Index] = new TideSpillStream(lip, dir, thickness, distance,
            reach, (float)width * (.32f + .68f * strength), strength, true);
        if (continuing.Count < WetBudget / 4)
        {
            continuing.Add(from.WorldGrid);
            continuing.Add(landing.WorldGrid);
            continuing.Add(new WorldGrid(from.WorldGrid.Value + Grid3.Up));
            foreach (var side in Sides)
            {
                continuing.Add(new WorldGrid(from.WorldGrid.Value + side));
                continuing.Add(new WorldGrid(landing.WorldGrid.Value + side));
            }
        }
    }

    // Give a continuing jet space to spread over its impact apron. Only
    // the landing, never its neighbours, may allocate these four cells.
    private void SpreadImpact(AtmosphericsController controller, GridController world, Atmosphere landing)
    {
        Grid3 point = landing.WorldGrid.Value;
        foreach (var side in Sides)
        {
            Grid3 next = point + side;
            var grid = new WorldGrid(next);
            if (!HasLink(landing, next) || AtmosphericEventInstance.IsGridAwaiting(grid) ||
                !FlowFace(world, point, next, out _) || FlowFace(world, next, next - Grid3.Up, out _)) continue;
            var to = controller.GetAtmosphereLocal(grid, false) ?? OpenReceiver(world, grid);
            if (!Eligible(to, world) || !HasLink(to, point)) continue;
            double head = landing.LiquidVolumeRatio - to.LiquidVolumeRatio;
            if (head > .001d && Move(landing, to, head * .35d * Math.Min(landing.Volume.ToDouble(), to.Volume.ToDouble())))
                MarkFlow(landing, to);
        }
    }
}
