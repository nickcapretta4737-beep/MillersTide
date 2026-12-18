using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Structures;
using MillersTide;
using UnityEngine;

internal static class SurgeChecks
{
    internal static void Run(Action<bool, string> check)
    {
        const float dt = 1f / 60f;
        const float step = 2f / 138f;
        var surface = new TideLiquidSurface();
        var world = new GridController();
        var first = new Grid3(10, 10, 10);
        var east = first + Grid3.East;
        var north = first + Grid3.North;
        var above = first + Grid3.Up;
        var door = new Door { GridController = world };
        world.Faces[new(0, 10, 10)] = [door];
        var foam = new TideLiquidSurface.Breaker[8];
        int frame = 0;
        double current = 0;
        Matrix4x4[] Draw(double time, params Matrix4x4[] cells) =>
            surface.Prepare(world, cells, cells.Length, ++frame, dt, now: current = time);
        float Depth(Vector3 eye, float depth) => surface.LimitSurgeDepth(world, frame, eye, depth, current);
        static bool Near(float a, float b) => MathF.Abs(a - b) < .0002f;
        static Matrix4x4 Cell(Grid3 key, float h = 2f)
        {
            var p = key.ToVector3();
            return new Matrix4x4 { m00 = 2, m11 = h, m22 = 2, m03 = p.x, m13 = p.y - 1 + h / 2, m23 = p.z, m33 = 1 };
        }

        var cues = new TideSurgeCell[]
        {
            new(first, Grid3.East, 0), new(east, Grid3.East, step),
            new(north, Grid3.North, step), new(above, Grid3.Up, step)
        };
        var native = new[] { Cell(first), Cell(east), Cell(north), Cell(above) };
        surface.AcceptSurges(world, cues, 1d);
        var result = Draw(1.0, native);
        check(Near(result[0].m00, .8f) && Near(result[0].m03 - result[0].m00 / 2, 0),
            "Entry needs no native donor outside the open doorway");
        check(result[1].m00 < .001f && result[2].m22 < .001f && result[3].m11 < .001f,
            "Next rank appeared before water crossed the doorway");
        check(Depth(new(1, 1, 1), 3) == 0 && Depth(new(3, 1, 1), 1) == 0 &&
            Near(Depth(new(.5f, 1, 1), 3), 1), "Fog must remain behind the rendered entry and waiting upper rank");
        check(surface.LimitSurgeDepth(world, frame + 1, new(1, 1, 1), 3, current) == 3 &&
            surface.LimitSurgeDepth(new GridController(), frame, new(1, 1, 1), 3, current) == 3,
            "Stale camera clipping on a skipped render or another world");
        check(native.All(m => m.m00 == 2 && m.m11 == 2 && m.m22 == 2), "Wrote to native wave batch");
        check(surface.CollectBreakers(default, foam) == 1 && foam[0].Leading && foam[0].Top,
            "A pending upper layer cannot hide foam on the wet edge");
        result = Draw(1.0 + step, native);
        check(result[0].m00 == 2 && Near(result[1].m00, .8f) &&
            Near(result[1].m03 - .5f * result[1].m00, 2), "Horizontal run speed and continuity");
        check(Near(result[2].m22, .8f) && Near(result[2].m23 - .5f * result[2].m22, 2),
            "Branch turns into next row");
        check(Near(result[3].m11, .8f) && Near(result[3].m13 - .5f * result[3].m11, 2),
            "Stacked surge grows from below");
        check(Near(Depth(new(1, 1, 1), 3), 1 + .8f) && Depth(new(1, 3, 1), 1) == 0 &&
            Depth(new(1, 1, 3), 1) == 0 && Near(Depth(new(1, 1, 2.25f), .4f), .4f),
            "Camera depth must follow the upper layer and turn with the flood without exceeding native depth");
        result = Draw(1.15, native);
        check(Depth(new(1, 1, 1), 3) == 3, "Settling foam still modified immersion");
        check(result.Take(native.Length).SequenceEqual(native), "Wave did not return to native dimensions");
        check(surface.CollectBreakers(default, foam) == 3 && foam[0].Opacity is > 0 and < 1,
            "Foam should linger on open surfaces and fade");
        check(surface.CollectBreakers(new(100, 100, 100), foam) == 0, "Rendered distant foam");
        Draw(1.6, native);
        check(!surface.HasSurges && surface.CollectBreakers(default, foam) == 0, "Remaining foam after expiry");

        surface.Reset();
        surface.AcceptSurges(world, [new(first, Grid3.East, 0)], 2);
        Draw(2.05, Cell(north));
        check(surface.CollectBreakers(default, foam) == 0, "Event created foam over dry ground");
        check(Depth(new(1, 1, 1), 1) == 0 && Depth(new(1, 1, 3), 1) == 1,
            "Only the pending camera cell can hold back fog until native water arrives");
        check(surface.LimitSurgeDepth(world, frame, new(1, 1, 1), 1, 3.1) == 1,
            "Missing native batch held the camera dry after expiry");
        result = Draw(2.4, Cell(first));
        check(Near(result[0].m00, .8f), "Late native batch lost its entry");
        door.IsOpen = false;
        check(Draw(2.405, Cell(first))[0].m00 == 2 && !surface.HasSurges, "Closed door retained moving front");
        door.IsOpen = true;
        surface.AcceptSurges(world, cues, 2.5);
        result = Draw(2.51, Cell(first));
        check(result[0].m00 == 2 && result[0].m11 == 2 && surface.CollectBreakers(default, foam) == 1 &&
            !foam[0].Leading, "Late cue must only add foam to existing water");
        Draw(2.52, Cell(north));
        check(Draw(2.53, Cell(first))[0].m00 == 2 && surface.CollectBreakers(default, foam) == 0,
            "Replayed cue after cell left the native batch");
        surface.Reset();
        world.Buried = true;
        surface.AcceptSurges(world, [new(first, Grid3.East, 0)], 2.6);
        check(Draw(2.6, Cell(first))[0].m00 == 2 && !surface.HasSurges, "Front under solid terrain");
        world.Buried = false;
        world.Cells[first] = new() { InCrew = true };
        surface.AcceptSurges(world, [new(first, Grid3.East, 0)], 2.7);
        check(Draw(2.7, Cell(first))[0].m00 == 2 && !surface.HasSurges, "Front entered a crew module");
        world.Cells.Clear();
        surface.Reset();
        surface.AcceptSurges(world, cues, 3);
        check(Draw(4.2, Cell(first))[0].m00 == 2 && !surface.HasSurges, "Expired cue replayed on standing water");
        surface.AcceptSurges(world, cues, 5);
        world = new GridController();
        check(Draw(5, Cell(first))[0].m00 == 2 && !surface.HasSurges, "Surge crossed between worlds");
        surface.Reset();
        Draw(6, Cell(first, .1f));
        surface.AcceptSurges(world, [new(first, Grid3.East, 0)], 6);
        check(Near(Draw(6.01, Cell(first, .1f))[0].m11, .1f) && surface.CollectBreakers(default, foam) == 0,
            "Small puddle started a pending flood before its update");
        check(Near(Depth(new(1, .05f, 1), .05f), .05f), "A queued flood erased an existing puddle");
        result = Draw(6.2, Cell(first));
        check(result[0].m00 == 2 && result[0].m11 is > .1f and < 2 && Near(result[0].m13, .5f * result[0].m11),
            "Puddle lost its floor footprint during a wave");
        check(Near(Depth(new(1.9f, .05f, 1), 1.95f), result[0].m11 - .05f) &&
            Depth(new(.1f, 1, 1), 1) == 0, "Camera ignored a rising puddle's rendered height");

        foreach (int fps in new[] { 30, 60, 120 })
        {
            surface.Reset();
            var reverse = new Grid3(-20, 0, 0);
            var lane = Enumerable.Range(0, 8).Select(i => new Grid3(10 - 20 * i, 10, 10)).ToArray();
            var wet = lane.Select(g => Cell(g)).ToArray();
            surface.AcceptSurges(world, lane.Select((g, i) => new TideSurgeCell(g, reverse, i * step)).ToArray(), 10);
            for (int i = 0; i <= fps / 30; ++i)
            {
                result = surface.Prepare(world, wet, wet.Length, ++frame, 1f / fps, now: 10d + (double)i / fps);
                float distance = result.Take(wet.Length).Where(m => m.m00 > .001f).Sum(m => m.m00);
                check(Near(distance, .8f + 138f * i / fps), $"Reverse front travels at 138 m/s at {fps} FPS");
            }
            check(Near(result[2].m03 + .5f * result[2].m00, -2f), $"Reverse edge at {fps} FPS");
        }
        surface.Reset();
        var vertical = new TideSurgeCell[] { new(first, new Grid3(0, -20, 0), 0) };
        surface.AcceptSurges(world, vertical, 12);
        var fall = new[] { Cell(first) };
        result = Draw(12, fall);
        check(surface.CollectBreakers(default, foam) == 1 && foam[0].Leading &&
            foam[0].Direction.y < 0, "Falling water has a leading face visible from below");
        check(Near(result[0].m13 + result[0].m11 * .5f, 2) && Near(result[0].m11, .8f), "Ceiling entry");
        check(Depth(new(1, 1, 1), 1) == 0 && Near(Depth(new(1, 1.5f, 1), .5f), .5f),
            "Ceiling surge submerged the camera below the descending water");
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 1; i <= 100; ++i)
        {
            Draw(12d + i * .003, fall);
            Depth(new(1, 1, 1), 1);
            surface.CollectBreakers(default, foam);
        }
        check(GC.GetAllocatedBytesForCurrentThread() == allocated, "Per-frame allocation during an active surge");

        surface.Reset();
        Draw(13, Cell(first));
        surface.AcceptSurges(world, cues, 13);
        Draw(13.01, Cell(first));
        result = Draw(13.51, native);
        check(result[0].m00 == 2 && result[1].m00 < .001f,
            "Standing water started the clock for a dry adjoining room");
        result = Draw(13.51 + step, native);
        check(Near(result[1].m00, .8f), "No visible edge after a late room update");

        surface.Reset();
        surface.AcceptSurges(world, [..cues, new(east + Grid3.East, Grid3.East, 2 * step)], 14);
        Draw(14, Cell(first));
        var late = native.Append(Cell(east + Grid3.East)).ToArray();
        result = Draw(14.5, late);
        check(Near(result[1].m00, .8f) && Near(result[2].m22, .8f) && result[4].m00 < .001f,
            "Split arrival lost the propagation speed or branch timing");
        result = Draw(14.5 + step, late);
        check(result[1].m00 == 2 && Near(result[4].m00, .8f),
            "A second wet batch missed its turn after the first tick");
        surface.Reset();
        surface.AcceptSurges(world, cues, 15);
        result = surface.Prepare(world, native, native.Length, ++frame, .5f, now: 15);
        check(result[0].m00 is > 0f and < 2f && result[1].m00 < .001f,
            "Single slow frame consumed the whole entrance");

        // A 22 m hangar with stacked doors at opposite ends. The local
        // renderer receives all 132 liquid matrices before the host's cue.
        surface.Reset();
        world = new GridController();
        door = new Door { GridController = world };
        for (int y = 230; y <= 270; y += 20)
        {
            world.Faces[new(100, y, 110)] = [door];
            world.Faces[new(320, y, 70)] = [door];
        }
        var grids = world.RoomController.Indoors;
        for (int x = 110; x <= 310; x += 20)
        for (int y = 230; y <= 270; y += 20)
        for (int z = 70; z <= 130; z += 20)
            grids.Add(new Grid3(x, y, z));
        var hangar = grids.Select(g => Cell(g)).ToArray();
        int entry = Array.FindIndex(hangar, m => m.m03 == 11 && m.m23 == 11 && m.m13 == 23);
        int far = Array.FindIndex(hangar, m => m.m03 == 31 && m.m23 == 7 && m.m13 == 23);
        try
        {
            TideSchedule.SetOceanFrame(new TideSchedule.Frame(51, 0, 50d + 33d / 46d, 1200d));
            Draw(16, Cell(first));
            result = Draw(16.01, hangar);
            check(Near(result[entry].m00, .8f) && result[far].m00 < .001f &&
                result.Take(hangar.Length).Count(m => m.m00 > .001f) == 3,
                "A native update filled the hangar before the near doors opened onto the crest");
            check(Depth(new(31, 23, 7), 1) == 0, "Camera submerged ahead of the incoming front");
            surface.AcceptSurges(world, [new(new(110, 230, 110), Grid3.East, 0)], 16.02);
            result = Draw(16.01 + step, hangar);
            var one = new TideLiquidSurface.Breaker[1];
            check(result[entry].m00 == 2 && surface.CollectBreakers(new(11, 23, 11), one) == 1 &&
                one[0].Leading, "Settling wake or late packet displaced the leading edge");
            result = Draw(16.01 + 12 * step, hangar);
            check(Near(result[far].m22, .8f) && Near(result[far].m23 + result[far].m22 / 2, 8),
                "The indoor front must reach the far doors before the exterior crest");
            result = Draw(17.2, hangar);
            check(!surface.HasSurges && result.Take(hangar.Length).SequenceEqual(hangar),
                "Standing hangar water replayed an old wave");
            world.Queries = 0;
            allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 1; i <= 100; i++) Draw(17.2 + i * .005, hangar);
            check(GC.GetAllocatedBytesForCurrentThread() == allocated && world.Queries == 0,
                "Settled flood continued allocating or probing gates");
            surface.Reset();
            door.IsOpen = false;
            Draw(18, Cell(first));
            result = Draw(18.01, hangar);
            check(!surface.HasSurges && result[entry].m00 == 2, "A closed gate seeded a false entry");

            TideSchedule.SetOceanFrame(new TideSchedule.Frame(200, 0, 250, 1200));
            surface.Reset();
            world = new GridController();
            world.RoomController.Indoors.UnionWith([first, east]);
            world.Faces[new(0, 10, 10)] = [new Door { GridController = world }, new Structure { CanAirPass = true }];
            Draw(19, Cell(north));
            result = Draw(19.01, Cell(first, 1.1f), Cell(east, .6f));
            check(Near(result[0].m00, dt * 2 / .06f) && result[1].m00 < .001f,
                "Submerged door with cable needs slower visible inflow without an outside liquid matrix");
            result = Draw(19.07, Cell(first, 1.1f), Cell(east, .6f));
            check(Near(result[1].m00, dt * 2 / .06f), "Ocean inflow did not follow the first cell");
            surface.Reset();
            var fresh = new[] { Cell(first) };
            result = surface.Prepare(world, fresh, 1, ++frame, dt, [default], 20);
            check(!surface.HasSurges && result[0].m00 == 2, "Loading a save started a false flood");
            surface.Reset();
            result = surface.Prepare(world, fresh, 1, ++frame, dt, [new Vector4(0, .5f, 0, 0)], 21);
            check(Near(result[0].m00, dt * 2 / .06f), "First liquid draw missed confirmed doorway inflow");
            surface.Reset();
            var donor = first - Grid3.East;
            world.RoomController.Indoors.Add(donor);
            Draw(22, Cell(donor, 1.8f));
            result = Draw(22.01, Cell(donor, 1.2f), Cell(first, .6f));
            check(Near(result[1].m00, dt * 2 / .06f) && Near(result[1].m11, .6f),
                "Draining room failed to animate inflow through the connecting door");
            surface.Reset();
            Draw(23, Cell(donor, 1.8f));
            Draw(23.01, Cell(donor, 1.8f), Cell(first, .6f));
            check(!surface.HasSurges, "An interior source with no liquid loss seeded a false flood");
            surface.Reset();
            world.Faces.Clear();
            var tip = east + Grid3.East;
            world.RoomController.Indoors.Add(tip);
            Draw(24, Cell(donor, 1.8f));
            var floor = new[] { Cell(donor, 1.06f), Cell(first, .6f), Cell(east, .12f), Cell(tip, .02f) };
            for (int i = 1; i <= 3; i++)
            {
                result = Draw(24.01 + (i - 1) * .06, floor);
                check(Near(result[i].m00, dt * 2 / .06f) && (i == 3 || result[i + 1].m00 < .001f),
                    $"Open floor front lost its shallow leading edge on tile {i}");
            }
        }
        finally { TideSchedule.SetOceanFrame(null); }
    }
}
