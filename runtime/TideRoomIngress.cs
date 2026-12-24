using System;
using System.Collections.Generic;
using System.Threading;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Util;

namespace MillersTide;

internal sealed partial class TideRoomWater
{
    private const double LayerSeconds = TideFlowTiming.SurgeCellSeconds;
    private const double ArrivalDepth = .30d;

    // The active crest can gain or release compartments between mixes.
    // Only the mixing worker touches the two frontier maps. A new crest
    // or world starts with fresh maps and a separate event mailbox.
    private sealed class SurgeState
    {
        internal Dictionary<WorldGrid, double> Crossing = new();
        internal Dictionary<WorldGrid, double> Next = new();
        internal Dictionary<WorldGrid, float> Before = new();
        internal Dictionary<WorldGrid, float> Unreached = new();
        internal HashSet<WorldGrid> Sampled;
        internal double Phase = double.NegativeInfinity;
        private double unreadDuration;
        private double unreadPushAge;
        internal TideSurgeCell[] Events;
        internal Dictionary<Grid3, Grid3> Pushes;

        internal void PublishPushes(Dictionary<Grid3, Grid3> current, double dt)
        {
            // Mixing can run more than once between player updates. Preserve
            // unread contacts through a short hitch, but a closed door, a dry
            // cell or the end of the pass must invalidate the old contact.
            var earlier = Interlocked.Exchange(ref Pushes, null);
            if (earlier == null || (unreadPushAge += dt) > 1d)
                unreadPushAge = 0d;
            else
                foreach (var contact in earlier)
                    if (Crossing.ContainsKey(Center(contact.Key)))
                    {
                        current ??= new Dictionary<Grid3, Grid3>();
                        current.TryAdd(contact.Key, contact.Value);
                    }
            Volatile.Write(ref Pushes, current);
        }

        internal void Publish(List<TideSurgeCell> arrivals, double dt)
        {
            if (arrivals.Count == 0)
            {
                if (Volatile.Read(ref Events) != null) unreadDuration += dt;
                return;
            }
            // Several short mixes can finish between rendered frames.
            // Only the worker writes here. Claim any unread batch before
            // appending, never mutate an array the main thread can see.
            var earlier = Interlocked.Exchange(ref Events, null);
            int keep = Math.Min(earlier?.Length ?? 0, WaveImpact.MaximumFloodedCells - arrivals.Count);
            var batch = new TideSurgeCell[keep + arrivals.Count];
            if (keep > 0) Array.Copy(earlier, earlier.Length - keep, batch, 0, keep);
            // The network allows one second of sub-tick offsets. Retain the
            // spacing of successive quick mixes when a frame misses a tick.
            double offset = keep == 0 ? 0d : Math.Min(unreadDuration, 1d - dt);
            for (int i = 0; i < arrivals.Count; i++)
            {
                var cell = arrivals[i];
                batch[keep + i] = new TideSurgeCell(cell.Grid, cell.Direction, (float)(cell.Delay + offset));
            }
            unreadDuration = offset + dt;
            Interlocked.Exchange(ref Events, batch);
        }
    }

    // The direction follows the last open face crossed by the leading
    // water. A player around a corner feels that turn in the rush.
    private readonly struct Front
    {
        internal readonly WorldGrid Grid;
        internal readonly Grid3 Direction;
        internal readonly int Inlet;
        internal readonly double Delay;

        internal Front(WorldGrid grid, Grid3 direction, int inlet, double delay)
        {
            Grid = grid;
            Direction = direction;
            Inlet = inlet;
            Delay = delay;
        }
    }

    private readonly List<Front> pending = new();
    private readonly Dictionary<WorldGrid, double> earliest = new();
    private readonly List<double> supply = new();
    private readonly List<TideSurgeCell> arrivals = new();

    // Confirmed inlet sides and cardinal links are already grid centres.
    private static WorldGrid Center(Grid3 p) => new(p.x, p.y, p.z);

    // An inlet on the far side of a room can meet the crest later than
    // water arriving from another opening. Process the earliest route first.
    // Equal-time fronts keep their order and ordinary flow remains FIFO.
    private void QueueFront(Front front, int start)
    {
        earliest[front.Grid] = front.Delay;
        if (start >= pending.Count || pending[pending.Count - 1].Delay <= front.Delay)
        {
            pending.Add(front);
            return;
        }
        int end = pending.Count;
        while (start < end)
        {
            int mid = (start + end) / 2;
            if (pending[mid].Delay <= front.Delay) start = mid + 1;
            else end = mid;
        }
        pending.Insert(start, front);
    }

    private static SurgeState ActiveSurge(GridController world)
    {
        var owner = Volatile.Read(ref instance);
        if (owner == null || world == null || world != GridController.World ||
            GameManager.GameState != GameState.Running || !GameManager.RunSimulation) return null;
        var active = Volatile.Read(ref owner.selection);
        return active?.World == world ? active.Surge : null;
    }

    internal static TideSurgeCell[] TakeSurges(GridController world)
    {
        var surge = ActiveSurge(world);
        return surge == null ? null : Interlocked.Exchange(ref surge.Events, null);
    }

    // Only the main thread reads players and applies impulses. Don't replay a
    // stopped wave or carry a push into another save.
    internal static IReadOnlyDictionary<Grid3, Grid3> TakeBreachPushes(GridController world)
    {
        var surge = ActiveSurge(world);
        return surge == null ? null : Interlocked.Exchange(ref surge.Pushes, null);
    }

    private static int Neighbors(Grid3 grid, Atmosphere cell, bool room, Span<Grid3> buffer)
    {
        // A breach can de-register the whole room, including dry tiles that
        // have no local atmosphere yet. In that case test the live geometry.
        int count = 0;
        if (!room)
            GridController.PopulateGridNeighbours(buffer, ref count, grid);
        else if (cell?.OpenNeighbors != null)
        {
            var links = cell.OpenNeighbors;
            for (int i = 0; i < links.Count && count < buffer.Length; i++)
            {
                Grid3 d = links[i] - grid;
                if (Math.Abs(d.x) + Math.Abs(d.y) + Math.Abs(d.z) == 20 &&
                    (d.x == 0 ? d.y == 0 || d.z == 0 : d.y == 0 && d.z == 0))
                    buffer[count++] = links[i];
            }
        }
        return count;
    }

    private void RefillConnected(AtmosphericsController atmospheres, GridController world,
        HashSet<WorldGrid> candidates, FloodSelection wave, ref GasMixture displacedGas)
    {
        var rooms = world.RoomController;
        bool surge = wave != null;
        double dt = Math.Clamp(GameManager.GameTickSpeedSeconds, .01f, 1f);
        var state = wave?.Surge;
        state?.Next.Clear();
        arrivals.Clear();
        Dictionary<Grid3, Grid3> pushes = null;
        Span<Grid3> neighbors = stackalloc Grid3[GridController.CARDINAL_NEIGHBOUR_COUNT];
        if (surge && double.IsFinite(wave.FirstInlet))
            state.Phase = Math.Max(state.Phase, wave.FirstInlet);
        earliest.Clear();
        pending.Clear();
        supply.Clear();

        // Seed only real exterior openings. A held compartment is a search
        // boundary, not a license to create water behind every internal wall.
        bool confirmed = surge && wave.Inlets != null && double.IsFinite(wave.FirstInlet);
        var entries = surge ? wave.InletCells ?? candidates : seaBoundary;
        foreach (WorldGrid grid in entries)
        {
            bool room = RoomController.IsRoomValid(rooms.GetRoom(grid));
            if (!surge && (!room || !BelowSea(grid.Value))) continue;
            var cell = atmospheres.GetAtmosphereLocal(grid, allowCrewModules: false);
            if (!Usable(cell, world, room)) continue;
            int count = Neighbors(grid.Value, cell, room && !confirmed, neighbors);
            for (int j = 0; j < count; j++)
            {
                Grid3 outside = neighbors[j];
                double entryTime = double.NegativeInfinity;
                if (wave?.Inlets != null && !wave.Inlets.TryGetValue(grid.Value.Middle(outside), out entryTime) ||
                    candidates.Contains(Center(outside)) || RoomController.IsRoomValid(rooms.GetRoom(outside)) ||
                    (!surge && !BelowSea(outside)) ||
                    !TideFloodFlow.OpenFace(world, grid.Value, outside, out bool door) ||
                    (!surge && !oceanAccess.ReachesSea(world, outside))) continue;
                // The main thread can open a door before native links refresh.
                // Only bridge a missing link at a live, confirmed exterior
                // door after both cells have finished their pending edits.
                if (room && confirmed && !TideFloodFlow.HasLink(cell, outside) &&
                    (!door || !double.IsFinite(entryTime) || AtmosphericEventInstance.IsGridAwaiting(grid) ||
                     AtmosphericEventInstance.IsGridAwaiting(Center(outside)))) continue;
                double onset = double.IsFinite(entryTime) ? Math.Max(0d, entryTime - state.Phase) : 0d;
                if (onset >= dt - 1e-8d || earliest.TryGetValue(grid, out double best) && best <= onset + 1e-8d)
                    continue;
                Grid3 direction = grid.Value - outside;
                QueueFront(new Front(grid, direction, supply.Count, onset), 0);
                if (surge)
                {
                    supply.Add(double.PositiveInfinity);
                    if (onset == 0d) break;
                    continue;
                }
                // Normal tidal inflow shares one finite discharge budget per
                // opening. Two open doors admit more water than one.
                double head = Math.Max(0d, TideSchedule.SeaLevelAt(outside.x * .1f) - outside.y * .1d + 1d);
                double speed = Math.Sqrt(2d * Math.Abs(WorldManager.WorldGravity) * head);
                supply.Add(1000d * dt * TideFlowTiming.Multiplier * .7d * (door ? 1.2d : 2d) * Math.Min(2d, head) * speed);
                break;
            }
        }

        for (int i = 0; i < pending.Count; i++)
        {
            if (surge && !ReferenceEquals(state, Volatile.Read(ref selection)?.Surge)) break;
            Front front = pending[i];
            if (supply[front.Inlet] < MinimumRefillLitres || earliest[front.Grid] < front.Delay - 1e-8d) continue;
            var grid = front.Grid;
            if (!surge) flow.SeaFed.Add(grid);
            bool room = RoomController.IsRoomValid(rooms.GetRoom(grid));
            var cell = atmospheres.GetAtmosphereLocal(grid, allowCrewModules: false);
            double before = cell?.TotalVolumeLiquids.ToDouble() ?? 0d;
            // LiquidVolumeRatio reads TotalVolumeLiquids again on the
            // simulation worker. Keep the native float precision and use
            // just one mixture evaluation for an already full cell.
            double depth = cell == null ? 0d : (float)(before / cell.Volume.ToDouble());
            double crossing = 0d;
            bool firstContact = surge && !state.Crossing.TryGetValue(grid, out crossing);
            double prior = firstContact && state.Before.TryGetValue(grid, out float sampled) ? sampled : depth;
            bool advancing = firstContact && prior < .97d;
            if (advancing) crossing = LayerSeconds;
            // Lower the leading edge of a horizontal surge. The following
            // water catches up on the next mix, feeding a visible cascade.
            double fraction = !surge ? SeaFraction(grid.Value) :
                front.Direction.y != 0 || !advancing || front.Delay == 0d ? 1d :
                dt - front.Delay <= LayerSeconds ? .34d : dt - front.Delay <= 2d * LayerSeconds ? .76d : 1d;
            double after = before;
            // Open basins settle below maximum capacity. Skip the extra
            // terrain probe and mixture reads once the actual head is met.
            if (cell == null || FillTarget(cell.Volume.ToDouble(), Atmosphere.GetMinimumGasVolume(cell.Mode).ToDouble(),
                room, fraction) - before >= MinimumFillIncrement)
            {
                TryFill(atmospheres, world, grid, ref displacedGas, full: room,
                    fraction: fraction, limitLitres: supply[front.Inlet], knownCell: cell);
                cell ??= atmospheres.GetAtmosphereLocal(grid, allowCrewModules: false);
                if (cell == null) continue;
                after = cell.TotalVolumeLiquids.ToDouble();
            }
            float filledDepth = (float)(after / cell.Volume.ToDouble());
            if (cell.BeingDestroyed || !(filledDepth > 0f) || !float.IsFinite(filledDepth)) continue;
            double gained = after - before;
            if (gained >= MinimumRefillLitres)
            {
                supply[front.Inlet] -= gained;
                TideFloodFlow.MarkFlow(null, cell, front.Direction);
            }
            // Native mixing can deliver part or all of the rise before our
            // refill. The first crossing still needs a visible, timed front.
            if (advancing && filledDepth > prior + .0001d)
                arrivals.Add(new TideSurgeCell(grid.Value, front.Direction, (float)front.Delay));

            // A wave can also hit a swimmer in an already wet compartment.
            // Only the first connected horizontal wave front imparts momentum.
            // Finite drainage, ordinary tidal fill and vertical drops do not.
            if (firstContact && front.Direction.y == 0 && filledDepth >= ArrivalDepth)
            {
                pushes ??= new Dictionary<Grid3, Grid3>();
                pushes[grid.Value] = front.Direction;
            }

            if (supply[front.Inlet] < MinimumRefillLitres) continue;
            // Normal sea feed can advance through three newly wet layers
            // per mix. Charge only those layers, leaving a wet path open.
            // The same finite inlet budget is shared by every branch.
            if (!surge && depth < .65d * fraction)
            {
                if (filledDepth < .65d * fraction) continue;
                crossing = 1d;
            }
            // A 0.5 s mix advances 69 m, or 34.5 two-metre cells. Carry
            // the unfinished distance on each branch, including turns.
            // Filled cells transmit pressure, but closed faces stop it.
            double delay = front.Delay + crossing;
            if (surge)
            {
                // Keep zero as a completed crossing while the inlet stays
                // connected. Pumping or native redistribution cannot retrigger it.
                state.Next[grid] = Math.Max(0d, delay - dt);
                if (firstContact) state.Before.Remove(grid);
                if (delay >= dt - 1e-8d) continue;
            }
            else if (delay >= TideFlowTiming.Multiplier) continue;
            int count = Neighbors(grid.Value, cell, room, neighbors);
            for (int j = 0; j < count; j++)
            {
                var next = Center(neighbors[j]);
                if (!candidates.Contains(next) || earliest.TryGetValue(next, out double best) && best <= delay + 1e-8d ||
                    (!surge && !BelowSea(next.Value))) continue;
                bool nextRoom = RoomController.IsRoomValid(rooms.GetRoom(next));
                if (!surge && !nextRoom) continue;
                var other = atmospheres.GetAtmosphereLocal(next, allowCrewModules: false);
                if (!Usable(other, world, nextRoom) || (nextRoom && !TideFloodFlow.HasLink(other, grid.Value)) ||
                    !TideFloodFlow.OpenFace(world, grid.Value, next.Value, out _)) continue;
                Grid3 direction = next.Value - grid.Value;
                QueueFront(new Front(next, direction, front.Inlet, delay), i + 1);
            }
        }
        if (surge && ReferenceEquals(state, Volatile.Read(ref selection)?.Surge))
        {
            (state.Crossing, state.Next) = (state.Next, state.Crossing);
            state.Phase += dt;
            state.Publish(arrivals, dt);
            state.PublishPushes(pushes, dt);
        }
    }

    private static bool Usable(Atmosphere cell, GridController world, bool room) =>
        cell == null ? !room : !cell.BeingDestroyed && cell.ParentGridController == world &&
            cell.Mode == AtmosphereHelper.AtmosphereMode.World;
}
