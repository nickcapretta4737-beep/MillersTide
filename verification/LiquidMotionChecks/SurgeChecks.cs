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
        const float step = (float)(2d / TideSchedule.CrestSpeed);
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
        Matrix4x4[] Draw(double time, params Matrix4x4[] cells) =>
            surface.Prepare(world, cells, cells.Length, ++frame, dt, now: time);
        float Depth(Vector3 eye, float depth) => surface.LimitSurgeDepth(world, frame, eye, depth);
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
        check(Near(result[0].m00, dt * 46) && Near(result[0].m03 - result[0].m00 / 2, 0),
            "Entry needs no native donor outside the open doorway");
        check(result[1].m00 < .001f && result[2].m22 < .001f && result[3].m11 < .001f,
            "Next rank appeared before water crossed the doorway");
        check(Depth(new(1, 1, 1), 3) == 0 && Depth(new(3, 1, 1), 1) == 0 &&
            Near(Depth(new(.5f, 1, 1), 3), 1), "Fog must remain behind the rendered entry and waiting upper rank");
        check(surface.LimitSurgeDepth(world, frame + 1, new(1, 1, 1), 3) == 3 &&
            surface.LimitSurgeDepth(new GridController(), frame, new(1, 1, 1), 3) == 3,
            "Stale camera clipping on a skipped render or another world");
        check(native.All(m => m.m00 == 2 && m.m11 == 2 && m.m22 == 2), "Wrote to native wave batch");
        check(surface.CollectBreakers(default, foam) == 1 && foam[0].Leading && !foam[0].Top,
            "Vertical front needs foam even below another layer");
        result = Draw(1.0 + step, native);
        check(result[0].m00 == 2 && Near(result[1].m00, 46 * dt) &&
            Near(result[1].m03 - .5f * result[1].m00, 2), "Horizontal run speed and continuity");
        check(Near(result[2].m22, 46 * dt) && Near(result[2].m23 - .5f * result[2].m22, 2),
            "Branch turns into next row");
        check(Near(result[3].m11, 46 * dt) && Near(result[3].m13 - .5f * result[3].m11, 2),
            "Stacked surge grows from below");
        check(Near(Depth(new(1, 1, 1), 3), 1 + 46 * dt) && Depth(new(1, 3, 1), 1) == 0 &&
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
        check(Depth(new(1, 1, 1), 1) == 1 && Depth(new(1, 1, 3), 1) == 1,
            "Offscreen cue modified an unrelated water sample");
        result = Draw(2.4, Cell(first));
        check(Near(result[0].m00, 46 * dt), "Late native batch lost its entry");
        door.IsOpen = false;
        check(Draw(2.415, Cell(first))[0].m00 == 2 && !surface.HasSurges, "Closed door retained moving front");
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
            surface.AcceptSurges(world, [new(first, reverse, 0), new(north, reverse, 0)], 10);
            for (int i = 0; i < fps / 30; ++i)
                result = surface.Prepare(world, native, 3, ++frame, 1f / fps, now: 10d + (double)i / fps);
            float distance = 46f / 30f;
            check(Near(result[0].m00, distance) && Near(result[2].m00, distance) &&
                Near(result[0].m03 + .5f * result[0].m00, 2f), $"Broad reverse surge at {fps} FPS");
        }
        surface.Reset();
        var vertical = new TideSurgeCell[] { new(first, new Grid3(0, -20, 0), 0) };
        surface.AcceptSurges(world, vertical, 12);
        var fall = new[] { Cell(first) };
        result = Draw(12, fall);
        check(Near(result[0].m13 + result[0].m11 * .5f, 2) && Near(result[0].m11, 46 * dt), "Ceiling entry");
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
    }
}
