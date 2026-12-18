// dotnet run --project verification/CableEdgeChecks
using Assets.Scripts.GridSystem;
using MillersTide;
using UnityEngine;
using SmallGrid = Assets.Scripts.Objects.SmallGrid;

int checks = 0;
void Check(bool valid, string message)
{
    if (!valid) throw new InvalidOperationException(message);
    checks++;
}

var wave = new WaveImpact();
var world = GridController.World;
var step = SmallGrid.SmallGridSize;
var half = step * 0.5f;
Check(step == 0.5f && SmallGrid.SmallGridOffset == 0.25f, "Native cable dimensions changed.");
foreach (var center in new[] { new Vector3(1, 1, 1), new Vector3(-1, 3, -3), new Vector3(1799, 19, -1797) })
{
    world.Frames.Clear();
    var frame = new WorldGrid(center);
    world.Frames.Add(frame, new Frame(true));
    Check(wave.Survives(new Cable(center)), "Interior cable lost its original protection.");
    // Six faces, twelve edges and eight corners. No shelter, including upstream-facing sides.
    for (int x = -1; x <= 1; x++)
    for (int y = -1; y <= 1; y++)
    for (int z = -1; z <= 1; z++)
    {
        var outward = new Vector3(x, y, z);
        if (outward == Vector3.zero) continue;
        var seam = center + outward;
        Check(new Grid3(seam, step, SmallGrid.SmallGridOffset).ToVector3() == seam, "Unexpected native grid snap.");
        Check(wave.Survives(new Cable(seam)), $"Unprotected boundary at {seam}.");
        Check(wave.Survives(new Cable(seam + outward * half)), $"Outside cable touching {seam} ruptured.");
        for (int axis = 0; axis < 3; axis++)
        {
            if (outward[axis] == 0) continue;
            var forward = Vector3.zero;
            forward[axis] = outward[axis];
            // SmallGrid.CenterPosition adds 0.2 m in the object's forward direction.
            Check(wave.Survives(new Cable(seam + forward * 0.2f)), $"Outside-facing cable on {seam} ruptured.");
            Check(!wave.Survives(new Cable(seam + forward * (half + 0.01f))), "A gap still counted as contact.");
            Check(!wave.Survives(new Cable(seam + forward * (step - 0.2f))), "Next inward-facing cable was shielded.");
        }
    }
}

world.Frames.Clear();
var edge = new Vector3(2, 2, 1);
var support = new WorldGrid(new Vector3(1, 1, 1));
world.Frames[support] = new Frame(false);
Check(!wave.Survives(new Cable(edge)), "A failed seal shielded the exterior wire.");
world.Frames[new WorldGrid(new Vector3(1, 3, 1))] = new Frame(true);
Check(wave.Survives(new Cable(edge)), "A failed first frame hid a second intact frame.");

world.Frames.Clear();
world.Frames[support] = new Frame(true);
var run = new Cable(edge, new Grid3(edge - Vector3.right * step), new Grid3(edge), new Grid3(edge + Vector3.right * step));
Check(wave.Survives(run, 1, 2), "A straight run on the exposed edge broke before its overhang.");
Check(!wave.Survives(run, 2, 3), "The exposed overhang failed to rupture the same run.");

world.Frames.Clear();
Check(!wave.Survives(new Cable(edge)), "Exposed standard cable survived.");
Check(world.Queries.Count == 4, "Edge should check exactly four cells.");
Check(!wave.Survives(new Cable(Vector3.zero)) && world.Queries.Count == 8, "Corner should check exactly eight cells.");
Check(wave.Survives(new Cable(edge) { CableType = Cable.Type.heavy }), "Heavy cable eligibility changed.");
Check(wave.Survives(new Cable(edge) { CableNetwork = null }), "Disconnected cable eligibility changed.");
Check(new WaveImpact { Room = true }.Survives(new Cable(edge)), "Room shelter lost.");
Check(new WaveImpact { Cover = true }.Survives(new Cable(edge)), "Upstream shelter lost.");

var mount = new Vector3(3, 5, 8);
var shifted = mount + Vector3.forward * 0.2f;
TideRollCover.ContainsCable = point => point == mount;
Check(wave.Survives(new Cable(shifted) { ThingTransformPosition = mount }),
    "A single cable on the shutter's mounting plane ruptured.");
Check(wave.Survives(new Cable(shifted, new Grid3(mount)) { ThingTransformPosition = mount }),
    "A one-cell straight cable used its synthetic center instead of its mounting point.");
Check(!wave.Survives(new Cable(mount) { ThingTransformPosition = shifted }),
    "A cable with just its synthetic center under the shutter survived.");

Grid3[] span = [new(mount - Vector3.right * step), new(mount), new(mount + Vector3.right * step)];
Cable CoveredRun() => new(shifted, span) { ThingTransformPosition = mount };
TideRollCover.ContainsCable = point => point.z == mount.z && Math.Abs(point.x - mount.x) <= step;
Check(wave.Survives(CoveredRun()), "A straight run fully under the shutter ruptured.");
TideRollCover.ContainsCable = point => point.x <= mount.x;
var overhang = CoveredRun();
Check(wave.Survives(overhang, 2f, 3f), "A covered segment ruptured before the exposed end was reached.");
Check(!wave.Survives(overhang, 3f, 4f), "The covered pivot protected an exposed end on the same straight run.");
Check(!wave.Survives(CoveredRun()), "An exposed segment was skipped in a single sweep across the run.");
TideRollCover.ContainsCable = _ => true;
Check(!wave.Survives(new Cable(shifted, span) { _gridsSmall = [] }),
    "A fallback center granted cover to a run with no registered cells.");
Console.WriteLine($"PASS {checks} cable checks using installed Stationeers grid math.");
