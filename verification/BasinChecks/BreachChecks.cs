using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Structures;
using Assets.Scripts.Util;
using MillersTide;
using Objects.Structures;
using UnityEngine;

internal static class BreachChecks
{
    private static double Litres(Grid3 grid) =>
        AtmosphericsController.World.GetAtmosphereLocal(new WorldGrid(grid), false)?.TotalVolumeLiquids.Value ?? 0d;

    private static (Basin, Frame) Open(int sign)
    {
        var basin = new Basin(roof: true);
        var outside = basin.At(sign > 0 ? -1 : 5, 0, 2);
        var frame = basin.World.Get<Frame>(new WorldGrid(outside));
        frame.PrefabName = "StructureFrame";
        frame.BuildStage = 0;
        // Aperture probes are budgeted across sweeps. Let both sides of
        // the shell be considered before the first simulation mix.
        for (int i = 0; i < 8 && basin.Dry; i++)
            basin.Sweep(289 * sign + 32 + i * 24, Vector3.right * sign);
        return (basin, frame);
    }

    private static void ExteriorDoor(Action<bool, string> check)
    {
        var basin = new Basin(roof: true, panels: true);
        SealedRoomChecks.RegisterConnectedRoom(basin);
        var threshold = basin.At(0, 0, 3);
        var porch = threshold - Grid3.East;
        var door = basin.World.AddDoor(threshold.Middle(porch));
        var inside = AtmosphericsController.World.GetAtmosphereLocal(new WorldGrid(threshold), false);
        double RoomLitres() => basin.Volume.Sum(grid => Litres(grid.Value));
        void Sweep(float front) => basin.Wave.SweepSupports([door], Vector3.right, front, 228f);

        door.IsOpen = false;
        Sweep(320f);
        Basin.Mix();
        check(basin.Dry && RoomLitres() == 0d, "a closed exterior door holds the wave out of a dry registered room");
        door.IsOpen = true;
        inside.OpenNeighbors.Add(porch);
        Sweep(325f);
        Basin.Mix();
        double first = RoomLitres();
        check(Litres(threshold) > 0d && Litres(basin.At(4, 0, 3)) == 0d &&
            TideRoomWater.TakeBreachPushes(basin.World)?.GetValueOrDefault(threshold) == Grid3.East,
            "opening mid-crest starts a directed rush at the actual threshold");

        // Deliberately preserve the stale native link for the closure tick.
        door.IsOpen = false;
        Basin.Mix();
        check(Near(first, RoomLitres()) && TideRoomWater.TakeBreachPushes(basin.World) is not { Count: > 0 },
            "closing mid-crest cuts off inflow and impulses immediately");
        door.IsOpen = true;
        Basin.Mix();
        check(RoomLitres() > first, "reopening before the wake restores the exterior supply");
        check(Litres(porch) == 0d, "an active wave inlet cannot discharge onto a dry outdoor step");
        Sweep(325f + TideSchedule.WaveTailReach);
        check(basin.Dry && TideRoomWater.TakeBreachPushes(basin.World) is not { Count: > 0 },
            "the receding wave clears outstanding impulses");
        double retained = RoomLitres(), outside = Litres(porch);
        Basin.Mix();
        check(Litres(porch) > outside && RoomLitres() < retained &&
            Near(RoomLitres() + Litres(porch), retained + outside),
            "the open door reverses from wave intake to finite outflow when the wake leaves");
    }

    private static bool Near(double a, double b) => Math.Abs(a - b) < 1e-6;

    internal static void Run(Action<bool, string> check)
    {
        float saved = GameManager.GameTickSpeedSeconds;
        try
        {
            // At crest speed the whole 10 m fixture would be behind the
            // front in a default half-second tick. Inspect it in transit.
            GameManager.GameTickSpeedSeconds = .16f / 3f;
            ShortRoom(check);
            Corridor(check, .5f);
            Corridor(check, .1f);
            Corridor(check, .01f);
            Bend(check);
            UnreadPushes(check);
            Hangar(check);
            Roof(check);
            NativeMix(check);
            IngressRegressionChecks.Run(check);
        }
        finally { GameManager.GameTickSpeedSeconds = saved; }
    }

    private static void ShortRoom(Action<bool, string> check)
    {
        // The native room evaluator has not registered the breached space.
        // Mirror the opening to distinguish a directional jet from a fixed impulse.
        foreach (int sign in new[] { 1, -1 })
        {
            var (basin, _) = Open(sign);
            Grid3 inward = sign > 0 ? Grid3.East : -Grid3.East;
            var path = Enumerable.Range(0, 5).Select(i => basin.At(sign > 0 ? i : 4 - i, 0, 2)).ToArray();
            Basin.Mix();
            int depth = path.TakeWhile(grid => Litres(grid) > 0d).Count();
            check(depth is 3 or 4 && path.Skip(depth).All(grid => Litres(grid) == 0d),
                $"breach {sign} wets the near layers before reaching the opposite wall (depth {depth}, held {basin.Wave.Held.Count})");
            check(Litres(path[depth - 1]) < Litres(path[depth - 2]) && Litres(path[depth - 2]) < Litres(path[0]),
                $"breach {sign} has a falling surface toward its leading edge");
            var pushes = TideRoomWater.TakeBreachPushes(basin.World);
            var firstFront = TideRoomWater.TakeSurges(basin.World);
            check(pushes is { Count: > 0 } && path.Take(depth).All(p => pushes.GetValueOrDefault(p) == inward)
                && pushes.GetValueOrDefault(path[0] + Grid3.North) == Grid3.North
                && pushes.GetValueOrDefault(path[0] - Grid3.North) == -Grid3.North &&
                pushes.All(p => p.Value.y == 0 && Litres(p.Key) > 0d &&
                    firstFront.Any(c => c.Grid == p.Key && c.Direction == p.Value)),
                $"breach {sign} pushes along the advancing front, including both sides of the doorway");
            check(TideRoomWater.TakeBreachPushes(basin.World) is not { Count: > 0 },
                "each breach impulse can only be consumed once");

            for (int i = 0; i < 12; i++) Basin.Mix();
            check(basin.Volume.All(grid => TideRoomWater.IsFlooded(basin.World, grid)),
                "a sustained breach fills both storeys including off-axis cells");
            TideRoomWater.TakeBreachPushes(basin.World);
            Basin.Mix();
            check(TideRoomWater.TakeBreachPushes(basin.World) is not { Count: > 0 },
                "a full room does not keep receiving breach impulses");
        }

        var (partial, frame) = Open(1);
        Basin.Mix();
        double before = partial.Volume.Sum(grid => Litres(grid.Value));
        frame.BuildStage = 2;
        for (int i = 0; i < 8; i++) Basin.Mix();
        check(before > 0d && Near(partial.Volume.Sum(grid => Litres(grid.Value)), before),
            "finishing the weld mid-wave stops the supply and preserves the water already inside");
        ExteriorDoor(check);
    }

    private static Basin RegisteredInlet(int width, int length, int depth = 1)
    {
        var basin = new Basin(width: width, length: length, depth: depth, roof: true, panels: true);
        SealedRoomChecks.RegisterConnectedRoom(basin);
        var first = basin.At(0, 0, 0);
        var porch = first - Grid3.East;
        basin.World.AddDoor(first.Middle(porch)).IsOpen = true;
        AtmosphericsController.World.GetAtmosphereLocal(new WorldGrid(first), false).OpenNeighbors.Add(porch);
        basin.Water.Publish(basin.World, basin.Volume);
        return basin;
    }

    private static Door OpenPanel(Basin basin, Grid3 cell, Grid3 outward)
    {
        var outside = cell + outward;
        AtmosphericsController.World.GetAtmosphereLocal(new WorldGrid(cell), false).OpenNeighbors.Add(outside);
        return basin.World.AddDoor(cell.Middle(outside));
    }

    private static void Hangar(Action<bool, string> check)
    {
        // Two open three-panel stacks at X10 and X32, offset by 4 m.
        // Admitting one does not make the opposite wall a second inlet yet.
        foreach (int sign in new[] { 1, -1 })
        {
            var basin = new Basin(x: 11, y: 23, z: 7, width: 11, length: 4, depth: 3, roof: true, panels: true);
            SealedRoomChecks.RegisterConnectedRoom(basin);
            var doors = new List<Door>();
            for (int y = 0; y < 3; y++)
            {
                doors.Add(OpenPanel(basin, basin.At(10, y, 0), Grid3.East));
                doors.Add(OpenPanel(basin, basin.At(0, y, 2), -Grid3.East));
            }
            Grid3 near = sign > 0 ? basin.At(0, 0, 2) : basin.At(10, 0, 0);
            Grid3 far = sign > 0 ? basin.At(10, 0, 0) : basin.At(0, 0, 2);
            GameManager.GameTickSpeedSeconds = .1f;
            basin.Wave.SweepSupports(doors, Vector3.right * sign, sign > 0 ? 10.1f : -31.9f, 228f);
            Basin.Mix();
            var cells = TideRoomWater.TakeSurges(basin.World);
            check(cells?.Count(c => c.Delay == 0f) == 3 && Litres(near) > 0d && Litres(far) == 0d,
                $"hangar {sign} starts only at the stack struck by the crest");
            GameManager.GameTickSpeedSeconds = .5f;
            basin.Wave.SweepSupports(doors, Vector3.right * sign, sign > 0 ? 32.1f : -9.9f, 228f);
            Basin.Mix();
            cells = TideRoomWater.TakeSurges(basin.World);
            check(cells?.Any(c => c.Grid == far && Near(.1d + c.Delay, 24d / 138d)) == true &&
                cells.Any(c => c.Grid.x == far.x && c.Grid.z == near.z && Near(.1d + c.Delay, 20d / 138d)),
                $"hangar {sign} keeps earlier interior arrivals ahead of the far doorway");
        }
    }

    private static void Roof(Action<bool, string> check)
    {
        GameManager.GameTickSpeedSeconds = .5f;
        var basin = new Basin(x: 11, y: 23, z: -13, width: 11, length: 10, depth: 3, roof: true, panels: true);
        SealedRoomChecks.RegisterConnectedRoom(basin);
        var row = Enumerable.Range(1, 9).Select(x => basin.At(x, 2, 5)).ToArray();
        var doors = row.Reverse().Select(cell => OpenPanel(basin, cell, Grid3.Up)).ToArray();
        basin.Wave.SweepSupports(doors, Vector3.right, 29.1f, 228f);
        Basin.Mix();
        var cells = TideRoomWater.TakeSurges(basin.World);
        check(cells != null && row.Select((grid, i) => cells.Any(c => c.Grid == grid &&
            c.Direction == (i == 0 ? -Grid3.Up : Grid3.East) && Near(c.Delay, 2d * i / 138d))).All(ok => ok),
            "the inner rush reaches later roof panels before the slower exterior crest");
        var pushes = TideRoomWater.TakeBreachPushes(basin.World);
        check(cells?.Any(c => c.Grid == row[0] - Grid3.Up && Near(c.Delay, 2d / 138d)) == true &&
            pushes is { Count: > 0 } && pushes.All(p => p.Value.y == 0) &&
            cells.Where(c => c.Direction.y != 0).All(c => !pushes.ContainsKey(c.Grid)),
            "roof inflow can shove a player as it fans out, without a vertical launch");

        basin = new Basin(x: 11, y: 23, z: -13, width: 11, length: 10, depth: 3, roof: true, panels: true);
        SealedRoomChecks.RegisterConnectedRoom(basin);
        foreach (var grid in row)
            AtmosphericsController.World.GetAtmosphereLocal(new WorldGrid(grid), false).OpenNeighbors.Add(grid + Grid3.Up);
        var hatch = basin.World.AddDoor(row.Select(g => g.Middle(g + Grid3.Up)).ToArray());
        basin.Wave.SweepSupports([hatch], Vector3.right, 13.1f, 228f);
        basin.Wave.SweepSupports([hatch], Vector3.right, 29.1f, 228f);
        Basin.Mix();
        cells = TideRoomWater.TakeSurges(basin.World);
        check(cells?.Any(c => c.Grid == row[^1] && c.Direction == Grid3.East && Near(c.Delay, 16d / 138d)) == true,
            "an internal rush across a wide roof opening outruns the outside crest");
    }

    private static void NativeMix(Action<bool, string> check)
    {
        GameManager.GameTickSpeedSeconds = .1f;
        var basin = RegisteredInlet(5, 1);
        Basin.Mix(() =>
        {
            foreach (var grid in basin.Volume)
            {
                var cell = AtmosphericsController.World.GetAtmosphereLocal(grid, false);
                double litres = grid.Value == basin.At(0, 0, 0) ? 7999d : 4200d;
                TideSeawater.Add(ref cell.GasMixture, litres / (TideSeawater.MolarVolume * TideSeawater.WorldScale), new(280d));
            }
        });
        Basin.Mix();
        var cues = TideRoomWater.TakeSurges(basin.World);
        check(cues is { Length: 5 } && cues.Select((c, i) => Near(c.Delay, 2d * i / 138d)).All(ok => ok),
            "native water redistribution before the postfix preserves the arrival of every layer");
        TideRoomWater.TakeBreachPushes(basin.World);
        var threshold = AtmosphericsController.World.GetAtmosphereLocal(new WorldGrid(basin.At(0, 0, 0)), false);
        threshold.GasMixture.Water = threshold.GasMixture.PollutedWater = default;
        Basin.Mix();
        check(threshold.LiquidVolumeRatio > .97f && TideRoomWater.TakeSurges(basin.World) == null &&
            TideRoomWater.TakeBreachPushes(basin.World) is not { Count: > 0 },
            "briefly emptying a connected inlet cannot restart the surge or throw another player");
    }

    private static void Corridor(Action<bool, string> check, float dt)
    {
        GameManager.GameTickSpeedSeconds = dt;
        var basin = RegisteredInlet(75, 1);
        var events = new List<(TideSurgeCell Cell, double Time)>();
        bool exact = true;
        for (int tick = 0; tick * (double)dt < 1.2d; tick++)
        {
            // Different distant openings can change the held grid set
            // without interrupting this corridor's advancing front.
            if (tick == 1) basin.Water.Publish(basin.World, basin.Volume);
            Basin.Mix();
            var batch = TideRoomWater.TakeSurges(basin.World);
            if (batch != null)
                foreach (var cell in batch)
                {
                    exact &= cell.Delay >= 0f && cell.Delay < dt && cell.Direction == Grid3.East;
                    events.Add((cell, tick * (double)dt + cell.Delay));
                }
            exact &= TideRoomWater.TakeSurges(basin.World) == null;
            if (dt == .5f && tick == 0)
                check(events.Count == 35 && TideRoomWater.IsFlooded(basin.World, new WorldGrid(basin.At(33, 0, 0))) &&
                    !TideRoomWater.IsFlooded(basin.World, new WorldGrid(basin.At(34, 0, 0))) &&
                    Litres(basin.At(34, 0, 0)) > 0 && Litres(basin.At(35, 0, 0)) == 0d,
                    "a half-second rush covers 69 m with a shallow tip below the equipment damage threshold");
        }
        Console.WriteLine($"Inlet {dt:F2}s, {events.Count} arrivals. Last cell entry at {events.LastOrDefault().Time:F6}s.");
        check(exact && events.Count == 75 && events.Select((e, i) => e.Cell.Grid == basin.At(i, 0, 0) &&
            Math.Abs(e.Time - 2d * i / 138d) < 1e-6).All(ok => ok),
            $"a 150 m hallway advances at 138 m/s across {dt:F2} s ticks without repeating or skipping cells");
        Basin.Mix();
        check(TideRoomWater.TakeSurges(basin.World) == null && basin.Volume.All(g => TideRoomWater.IsFlooded(basin.World, g)),
            "deep, continuously supplied cells do not restart the leading edge");
    }

    private static void Bend(Action<bool, string> check)
    {
        GameManager.GameTickSpeedSeconds = .5f;
        var basin = RegisteredInlet(3, 2);
        for (int x = 0; x < 2; x++)
            basin.World.AddDoor(basin.At(x, 0, 0).Middle(basin.At(x, 0, 1))).IsOpen = false;
        Basin.Mix();
        var cells = TideRoomWater.TakeSurges(basin.World);
        var rear = basin.At(0, 0, 1);
        check(cells is { Length: 6 } && cells.Any(c => c.Grid == rear && c.Direction == -Grid3.East &&
            Near(c.Delay, 10d / 138d)) && TideRoomWater.TakeBreachPushes(basin.World)[rear] == -Grid3.East,
            "a U-turn around closed doors shoves a player along the final open face");

        basin = RegisteredInlet(2, 1, 2);
        Basin.Mix();
        cells = TideRoomWater.TakeSurges(basin.World);
        check(cells is { Length: 4 } && cells.Any(c => c.Direction == Grid3.Up && Near(c.Delay, 2d / 138d)),
            "the arrival snapshot includes vertical branches");
        GameManager.GameTickSpeedSeconds = .1f;
        basin = RegisteredInlet(16, 1);
        Basin.Mix();
        GameManager.GameState = GameState.Paused;
        try
        {
            Basin.Mix();
            check(TideRoomWater.TakeSurges(basin.World) == null && Litres(basin.At(7, 0, 0)) == 0d,
                "a paused host neither advances nor consumes the wave");
        }
        finally { GameManager.GameState = GameState.Running; }
        basin.Water.Publish(basin.World, basin.Volume);
        Basin.Mix();
        check(TideRoomWater.TakeSurges(new GridController()) == null &&
            TideRoomWater.TakeSurges(basin.World) is { Length: 14 } combined && Near(combined[13].Delay, 26d / 138d) && cells.Length == 4,
            "two short mixes survive a selection refresh and leave earlier snapshots unchanged");
        var combinedPushes = TideRoomWater.TakeBreachPushes(basin.World);
        check(combinedPushes is { Count: 14 } && Enumerable.Range(0,14)
            .All(i => combinedPushes.GetValueOrDefault(basin.At(i, 0, 0)) == Grid3.East),
            "the main thread sees arrivals from both short mixes after a selection refresh");
        basin = RegisteredInlet(2, 1);
        Basin.Mix();
        basin.Water.Clear();
        basin.Water.Publish(basin.World, basin.Volume);
        check(TideRoomWater.TakeSurges(basin.World) == null && TideRoomWater.TakeBreachPushes(basin.World) == null,
            "a cleared crest cannot replay into a later wave");
    }

    private static void UnreadPushes(Action<bool, string> check)
    {
        GameManager.GameTickSpeedSeconds = .5f;
        var basin = RegisteredInlet(2, 1);
        var first = basin.At(0, 0, 0);
        var back = basin.At(1, 0, 0);
        var bulkhead = basin.World.AddDoor(first.Middle(back));
        var wet = AtmosphericsController.World.GetAtmosphereLocal(new WorldGrid(first), false);
        TideSeawater.Add(ref wet.GasMixture, 4000d / (TideSeawater.MolarVolume * TideSeawater.WorldScale), new(280d));
        wet.UpdateCache();
        check(wet.LiquidVolumeRatio is > .4f and < .6f, "a half-full room precedes the first hit");
        Basin.Mix();
        bulkhead.IsOpen = false;
        Basin.Mix();
        var pushes = TideRoomWater.TakeBreachPushes(basin.World);
        check(pushes is { Count: 1 } && pushes.GetValueOrDefault(first) == Grid3.East && !pushes.ContainsKey(back),
            "a missed render retains the connected hit on a swimmer and drops the one behind a closed door");
        Basin.Mix();
        check(TideRoomWater.TakeBreachPushes(basin.World) == null, "standing water cannot replay a consumed hit");

        basin = RegisteredInlet(2, 1);
        for (int i = 0; i < 5; i++) Basin.Mix();
        check(TideRoomWater.TakeBreachPushes(basin.World) == null, "a stale unread impulse expires while the room stays open");
    }
}
