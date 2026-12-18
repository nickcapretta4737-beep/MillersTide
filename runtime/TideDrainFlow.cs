using System;
using System.Collections.Generic;
using System.Threading;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using UnityEngine;

namespace MillersTide;

internal sealed partial class TideRoomWater
{
    // Inlet ticks and the world mixing job can be separate jobs. Hand off
    // only measured volumes and immutable snapshots, never atmosphere objects.
    private sealed class DrainSession
    {
        internal GridController World;
        internal readonly Dictionary<WorldGrid, double> Inlets = new();
        internal TideDrainCurrent[] Snapshot;
    }
    private DrainSession drains = new();

    internal static void RecordInlet(GridController world, WorldGrid inlet, double litres)
    {
        var owner = Volatile.Read(ref instance);
        if (owner == null || world == null || world != GridController.World ||
            !(litres > 0d) || !double.IsFinite(litres)) return;
        var session = Volatile.Read(ref owner.drains);
        lock (session)
        {
            if (session.World != world)
            {
                session.Inlets.Clear();
                session.Snapshot = null;
                session.World = world;
            }
            if (session.Inlets.TryGetValue(inlet, out double amount) ||
                session.Inlets.Count < TideDrainCurrent.Capacity)
                session.Inlets[inlet] = amount + litres;
        }
    }

    private void PublishCurrents(AtmosphericsController controller, GridController world,
        HashSet<WorldGrid> wave, DrainSession session)
    {
        TideDrainCurrent[] snapshot = Array.Empty<TideDrainCurrent>();
        try
        {
            lock (session)
            {
                if (session.World == world)
                    foreach (var entry in session.Inlets) flow.AddInlet(entry.Key, entry.Value);
                session.Inlets.Clear();
            }
            snapshot = flow.Currents(controller, world, wave);
        }
        catch (Exception exception)
        {
            LogFailure(exception);
        }
        lock (session)
        {
            session.World = world;
            session.Snapshot = snapshot;
        }
    }

    // A null read means no new mix. An empty read actively stops the last
    // current, including when the final wet cell disappears or a door closes.
    internal static TideDrainCurrent[] TakeCurrents(GridController world)
    {
        var owner = Volatile.Read(ref instance);
        if (owner == null || world == null || world != GridController.World) return null;
        var session = Volatile.Read(ref owner.drains);
        lock (session)
        {
            if (session.World != world) return null;
            var snapshot = session.Snapshot;
            session.Snapshot = null;
            return snapshot;
        }
    }
}

internal sealed partial class TideFloodFlow
{
    private const int CurrentLimit = TideDrainCurrent.Capacity;
    private const int CurrentRadius = 6;
    internal readonly HashSet<WorldGrid> SeaFed = new();
    private readonly Dictionary<WorldGrid, (Vector3 Out, double Intake)> dischargeLitres = new();
    private readonly HashSet<WorldGrid> downstream = new();
    private readonly Dictionary<WorldGrid, int> currentIndex = new(CurrentLimit);
    private readonly List<(WorldGrid Grid, Vector3 Sum, int Count, int Depth)> paths = new(CurrentLimit);

    private void BeginCurrents()
    {
        dischargeLitres.Clear();
        downstream.Clear();
        SeaFed.Clear();
    }

    // Sum the actual volume across all solver substeps. Opposite outlets
    // cancel. A receiving cell must never be pulled back through the opening.
    private void RecordDischarge(WorldGrid grid, Grid3 direction, double litres)
    {
        var entry = dischargeLitres.GetValueOrDefault(grid);
        entry.Out += direction.ToVector3() * (.5f * (float)litres);
        dischargeLitres[grid] = entry;
        downstream.Add(new WorldGrid(grid.Value + direction));
    }

    internal void AddInlet(WorldGrid grid, double litres)
    {
        var entry = dischargeLitres.GetValueOrDefault(grid);
        entry.Intake += litres;
        dischargeLitres[grid] = entry;
    }

    internal TideDrainCurrent[] Currents(AtmosphericsController controller, GridController world,
        HashSet<WorldGrid> wave)
    {
        double dt = Math.Min(1d, GameManager.GameTickSpeedSeconds);
        if (!(dt > 0d && WorldManager.WorldGravity < 0f) || dischargeLitres.Count == 0)
            return Array.Empty<TideDrainCurrent>();

        Atmosphere Wet(WorldGrid grid)
        {
            Grid3 point = grid.Value;
            if (wave?.Contains(grid) == true || SeaFed.Contains(grid) ||
                !WorldManager.HasGravityAtHeight(point.y * .1f) || AtmosphericEventInstance.IsGridAwaiting(grid) ||
                (point.y * .1f - 1f < TideSchedule.SeaLevelAt(point.x * .1f) && world.RoomController.GetRoom(grid) == null))
                return null;
            var cell = controller.GetAtmosphereLocal(grid, false);
            return Eligible(cell, world) && cell.TotalVolumeLiquids.ToDouble() > PuddleLitres ? cell : null;
        }

        paths.Clear();
        currentIndex.Clear();
        foreach (var entry in dischargeLitres)
        {
            // Scale like the visible waterfall strength. A passive inlet
            // concentrates a smaller flow near the grate, capped at 2 m/s.
            var (flow, intake) = entry.Value;
            double volume = Math.Sqrt(Vector3.Dot(flow, flow));
            Vector3 v = volume > 0d ? flow * (float)(.065d * Math.Sqrt(volume / dt) / volume) : default;
            if (intake > 0d) v -= Vector3.up * (float)Math.Min(2d, .2d * Math.Sqrt(intake / dt));
            float speed = MathF.Sqrt(Vector3.Dot(v, v));
            if (!(speed > .12f) || !float.IsFinite(speed) || Wet(entry.Key) == null) continue;
            if (speed > 6f) v *= 6f / speed;
            currentIndex.Add(entry.Key, paths.Count);
            paths.Add((entry.Key, v, 1, 0));
            if (paths.Count == CurrentLimit) break;
        }

        // Traverse upstream along short, wet paths. Blending equally short
        // routes steers diagonally in open water and around solid corners.
        for (int i = 0; i < paths.Count && paths.Count < CurrentLimit; i++)
        {
            var (grid, sum, count, depth) = paths[i];
            float speed = .7f * MathF.Sqrt(Vector3.Dot(sum, sum)) / count;
            if (depth >= CurrentRadius || speed < .12f) continue;
            var from = controller.GetAtmosphereLocal(grid, false);
            var neighbors = from.OpenNeighbors;
            for (int j = 0; j < neighbors.Count && paths.Count < CurrentLimit; j++)
            {
                Grid3 next = neighbors[j], delta = grid.Value - next;
                if (delta != -Grid3.Up && delta != Grid3.East && delta != -Grid3.East &&
                    delta != Grid3.North && delta != -Grid3.North) continue;
                var other = new WorldGrid(next);
                bool known = currentIndex.TryGetValue(other, out int index);
                if (known && paths[index].Depth != depth + 1 || downstream.Contains(other)) continue;
                var to = Wet(other);
                if (to == null || !HasLink(to, grid.Value) || !OpenFace(world, grid.Value, next, out _)) continue;
                var velocity = delta.ToVector3() * (.5f * speed);
                if (known)
                {
                    var path = paths[index];
                    paths[index] = (other, path.Sum + velocity, path.Count + 1, path.Depth);
                }
                else
                {
                    currentIndex.Add(other, paths.Count);
                    paths.Add((other, velocity, 1, depth + 1));
                }
            }
        }
        if (paths.Count == 0) return Array.Empty<TideDrainCurrent>();
        var currents = new TideDrainCurrent[paths.Count];
        for (int i = 0; i < paths.Count; i++)
        {
            var (grid, sum, count, _) = paths[i];
            currents[i] = new TideDrainCurrent(grid.Value, sum * (1f / count));
        }
        return currents;
    }
}
