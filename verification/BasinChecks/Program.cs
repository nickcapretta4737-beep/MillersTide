using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Networking;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Structures;
using Assets.Scripts.Util;
using MillersTide;
using Objects.Structures;
using UnityEngine;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
    Console.WriteLine("PASS " + message);
}

static double WaterKelvin(Atmosphere cell)
{
    var water = cell.GasMixture.Water;
    return water.Energy.Value / (water.Quantity.Value * Mole.SpecificHeat(Chemistry.GasType.Water));
}

foreach (double invalid in new[] { 0d, -1d, double.NaN, double.NegativeInfinity, double.PositiveInfinity })
{
    PlanetaryAtmosphereSimulation.AggregateTemperature = new(invalid);
    Check(TideOceanTemperature.Current.ToDouble() == 283.15d, $"planetary temperature {invalid} falls back to 283.15 K");
}
Check(Math.Abs(TideRoomWater.GasRetention(8000d, 160d, 300d, 283.15d) - .02d) < 1e-9 &&
    Math.Abs(TideRoomWater.GasRetention(8000d, 160d, 300d, 423.15d) - .02d * 300d / 423.15d) < 1e-9,
    "gas retention accounts for the current water temperature when displacing air");

// Shift by hundreds of metres on both axes. The game stores Grid3 in decimetres
// but the travelling front is measured in metres. No player is in this scene.
foreach (int side in new[] { 1, -1 })
{
    var basin = new Basin(x: 289 * side, z: -427 * side);
    var normal = Vector3.right * side;
    float first = basin.Volume.Min(cell => Vector3.Dot(cell.Value.ToVector3(), normal)) - 1;
    float last = basin.Volume.Max(cell => Vector3.Dot(cell.Value.ToVector3(), normal)) + 1;
    float tail = last + TideSchedule.WaveTailReach;
    basin.Sweep(first - 25, normal);
    Check(basin.Dry, $"direction {side} leaves the basin dry before the crest arrives");
    basin.Sweep(last + 6, normal);
    Check(basin.Wave.Held.SetEquals(basin.Volume) && basin.Wave.Held.Count == 70,
        $"direction {side} fills both levels of a remote 5 by 7 frame basin with no players");
    NetworkManager.IsClient = true;
    Basin.Mix();
    NetworkManager.IsClient = false;
    var liquid = AtmosphericsController.World.Atmospheres;
    Check(liquid.Count == 0, "joining clients do not create water");
    Check(!basin.Volume.Any(grid => TideRoomWater.WaveWaterAt(basin.World, grid)),
        "the pressure guard ignores dry cells selected for flooding");
    double initialKelvin = side == 1 ? 423.15d : 283.15d;
    double refillKelvin = side == 1 ? 283.15d : 423.15d;
    PlanetaryAtmosphereSimulation.AggregateTemperature = new(initialKelvin);
    Basin.Mix();
    Check(basin.Volume.SetEquals(liquid.Keys) && liquid.All(pair =>
        Math.Abs(pair.Value.LiquidVolumeRatio - .98f) < 0.00001f && TideRoomWater.IsFlooded(basin.World, pair.Key)),
        "host mixing fills the entire 70-cell basin with real water and leaves gas headroom");
    Check(basin.Volume.All(grid => TideRoomWater.WaveWaterAt(basin.World, grid)),
        "the pressure guard recognizes newly flooded cells");
    var sample = liquid.First();
    var originalPolluted = sample.Value.GasMixture.PollutedWater;
    sample.Value.GasMixture.PollutedWater = default;
    Check(TideRoomWater.WaveWaterAt(basin.World, sample.Key) && !TideRoomWater.IsFlooded(basin.World, sample.Key),
        "a partial surge activates pressure protection before reaching printer flood depth");
    sample.Value.GasMixture.PollutedWater = originalPolluted;
    var cues = TideRoomWater.TakeSurges(basin.World);
    Check(cues is { Length: 70 } && cues.All(c =>
        Math.Abs(c.Delay - (Vector3.Dot(c.Grid.ToVector3(), normal) - first - 1d + (290 - c.Grid.y) * .1d) / 138d) < 1e-6),
        $"direction {side} sweeps across the open top and down into the basin at 138 m/s");
    Check(liquid.Values.All(cell => Math.Abs(WaterKelvin(cell) - initialKelvin) < 1e-8 &&
        cell.Pressure <= 350d * 280d / 8000d + 1e-6d),
        $"all 70 cells receive {initialKelvin} K water without exceeding initial gas pressure");
    var bottom = liquid[new WorldGrid(basin.At(2, 0, 3))];
    Check(liquid.Values.All(cell => Math.Abs(cell.GasMixture.PollutedWater.Quantity.Value -
        99d * cell.GasMixture.Water.Quantity.Value) < 1e-8), "floodwater collects at 1% clean and 99% polluted");
    TerrainSystem.VoxelTerrain.Reads = 0;
    Basin.Mix();
    Check(TerrainSystem.VoxelTerrain.Reads == 35 * 8 && liquid.Values.All(c => c.CacheUpdates == 1),
        "a full outdoor basin checks its exposed upper layer once and skips redundant refills");
    PlanetaryAtmosphereSimulation.AggregateTemperature = new(refillKelvin);
    bottom.GasMixture.Water = bottom.GasMixture.PollutedWater = default;
    Basin.Mix();
    Check(bottom.LiquidVolumeRatio > .97f, "active water replaces liquid pumped out during the wave");
    Check(basin.Volume.All(basin.Water.Winter.Supplied), "active wave water cannot freeze and refill");
    Check(liquid.Values.All(cell => Math.Abs(WaterKelvin(cell) -
        (ReferenceEquals(cell, bottom) ? refillKelvin : initialKelvin)) < 1e-8),
        $"refill follows {refillKelvin} K without reheating or cooling untouched water");
    var selection = basin.Selection;
    basin.Sweep(last + 44, normal);
    Check(ReferenceEquals(selection, basin.Selection), "a second scan of the same basin does not republish unchanged cells");
    TidePersistedWaveState saved = basin.Wave.Save();
    Check(saved.FloodedCells.Length == basin.Volume.Count && saved.FloodedCells.All(c => c.ReleaseFront == tail),
        "all levels share the downstream wake on save");
    basin.Reload(saved);
    basin.Sweep(tail - 0.25f, normal);
    bottom.GasMixture.Water = bottom.GasMixture.PollutedWater = default;
    Basin.Mix();
    Check(basin.Wave.Held.SetEquals(basin.Volume) && bottom.LiquidVolumeRatio > .97f,
        "reloading mid-wave preserves the refill through the local wake");
    basin.Sweep(tail, normal);
    basin.Sweep(tail + 40, normal);
    Basin.Mix();
    Check(basin.Dry && liquid.Values.All(cell => cell.LiquidVolumeRatio > .97f),
        "the wake stops refilling and leaves the collected water behind");
    Check(!basin.Volume.Any(grid => TideRoomWater.WaveWaterAt(basin.World, grid)),
        "water left behind by a crest does not block normal pressure damage");
    Check(!basin.Volume.Any(basin.Water.Winter.Supplied), "a released basin can freeze once the water settles");
    bottom.GasMixture.Water = bottom.GasMixture.PollutedWater = default;
    Basin.Mix();
    Check(bottom.LiquidVolumeRatio == 0f, "a drained cell stays empty after the wake");
}

var pool = new Basin();
pool.Sweep(crestTop: pool.At(0, -1, 0).ToVector3().y);
Check(pool.Dry, "a structure above the crest never catches water");
pool = new Basin(depth: 0);
pool.Sweep();
Check(pool.Dry, "a flat deck has no retaining walls");
pool = new Basin(roof: true);
pool.Sweep();
Check(pool.Dry, "a complete roof keeps the interior dry even without room metadata");
foreach (string body in new[] { "StructureFrame", "StructureAAFSteel26", "StructureAAFLit26", "StructureAAFUnlit26" })
foreach (int stage in new[] { 0, 1, 2 })
{
    pool = new Basin(roof: true);
    var frame = pool.World.Get<Frame>(new WorldGrid(pool.At(-1, 0, 2)));
    frame.PrefabName = body;
    frame.BuildStage = stage;
    pool.Sweep();
    for (int i = 0; i < 12; i++) Basin.Mix();
    Check(!WaveImpact.CanTakeWaveHit(frame) &&
        (stage < 2 ? pool.Volume.All(grid => TideRoomWater.IsFlooded(pool.World, grid)) : pool.Dry),
        $"{body} resists wave damage and admits water until the airtight weld, stage {stage}");
}

// A compact shelter needs no extra blocks along the edges or corners.
foreach (var (width, stage, cover) in new[] { (1, 0, "none"), (1, 1, "none"), (1, 2, "none"),
             (4, 0, "none"), (4, 1, "none"), (4, 2, "none"), (4, 0, "wall"), (4, 1, "terrain") })
{
    pool = new Basin(roof: true);
    var cells = new HashSet<Grid3>();
    for (int x = 0; x < width; x++)
    for (int z = 0; z < width; z++)
        cells.Add(pool.At(x - 8, 0, z));
    var opening = pool.At(-9, 0, width / 2);
    var supports = cells.SelectMany(cell => Grid3.Cardinal.Select(side => cell + side))
        .Except(cells).Select(slot =>
        {
            var panel = pool.World.AddFrame(slot, slot == opening ? stage : 2);
            panel.PrefabName = "StructureFrame";
            return panel;
        }).ToArray();
    var face = opening.Middle(opening + Grid3.East);
    if (cover == "wall") pool.World.AssignFace(face, new Wall { GridController = pool.World });
    if (cover == "terrain") pool.World.TerrainFaces.Add(face);
    pool.Wave.SweepSupports(supports, Vector3.right, 300, 228);
    for (int i = 0; i < 12; i++) Basin.Mix();
    bool flooded = stage < 2 && cover == "none";
    Check(cells.All(cell => TideRoomWater.IsFlooded(pool.World, new WorldGrid(cell)) == flooded),
        $"{width} by {width} shelter, stage {stage}, cover {cover} admits the crest only through an open face");
}
pool = new Basin();
pool.CloseHangars();
pool.Sweep();
Check(pool.Dry, "a lid of closed multi-panel hangar doors keeps the catch basin dry");
pool = new Basin();
pool.World.RoomController.NativeRooms.UnionWith(pool.Volume.Select(cell => cell.Value));
pool.Sweep();
Check(pool.Dry, "native room metadata protects a sealed room");
pool = new Basin();
foreach (var cell in pool.Volume.Where(cell => cell.Value.y == pool.At(0, 1, 0).y))
    pool.World.TerrainFaces.Add(cell.Value.Middle(cell.Value + Grid3.Up));
pool.Sweep();
Check(pool.Dry, "a voxel ceiling closes the path to the sky even without a physics collider");
pool = new Basin();
pool.Wave.Shielded = (_, _, direction) => direction.y > 0;
pool.Sweep();
Check(pool.Dry, "an underground chamber under intact terrain cannot collect surface wave water");
pool = new Basin();
pool.World.Crew.UnionWith(pool.Volume.Select(cell => cell.Value));
pool.Sweep();
Check(pool.Dry, "a crew compartment is not a reservoir");

// The ordinary breach finder may admit water into the gap itself as the wave passes.
// None of the surrounding interior cells should be held as a reservoir in that case.
pool = new Basin(omit: (2, -1, 3));
pool.Sweep();
Check(!pool.Volume.Overlaps(pool.Wave.Held), "a missing floor beneath the center drains both levels");
pool = new Basin(omit: (-1, 0, 3));
pool.Sweep();
Check(!pool.Volume.Overlaps(pool.Wave.Held), "a missing lower wall prevents retaining water above it");
pool = new Basin(unwelded: (5, 0, 2));
pool.Sweep();
Check(!pool.Volume.Overlaps(pool.Wave.Held), "an unwelded lower wall counts as a leak");
pool = new Basin(unwelded: (5, 1, 2));
pool.Sweep();
Check(pool.Wave.Held.SetEquals(pool.Volume.Where(cell => cell.Value.y == pool.At(0, 0, 0).y)),
    "a spillway in the upper wall leaves the full bottom layer available to drain");

pool = new Basin();
pool.AddBox(6, 0, 5, 7, 2, roof: true);
pool.Sweep();
Check(pool.Wave.Held.SetEquals(pool.Volume), "a sealed workshop sharing the basin wall stays dry");
pool = new Basin();
var second = pool.AddBox(9, 0, 5, 7, 2, roof: false);
pool.Sweep();
Check(pool.Wave.Held.SetEquals(pool.Volume.Concat(second)), "independent basins fill in the same sweep");
pool = new Basin(panels: true);
pool.Sweep();
Check(pool.Wave.Held.SetEquals(pool.Volume), "an open collector built from face panels can hold two layers of water");

FloodFlowChecks.Run(Check);
SealedRoomChecks.Run(Check);
GroundwaterRoomChecks.Run(Check);
RoomClearChecks.Run(Check);
BreachChecks.Run(Check);
ExposureChecks.Run(Check);
ElevatedTankChecks.Run(Check);

internal sealed class Basin
{
    private readonly int x, y, z;
    private readonly List<Structure> supports = new();
    internal readonly GridController World = new();
    internal readonly HashSet<WorldGrid> Volume;
    private TideRoomWater water = new();
    internal TideRoomWater Water => water;
    internal WaveImpact Wave;
    internal object Selection => typeof(TideRoomWater).GetField("selection", BindingFlags.NonPublic | BindingFlags.Instance)!
        .GetValue(water);
    internal bool Dry => Wave.Held.Count == 0 && Selection == null;

    // Drive the production post-mix hook against the in-memory atmosphere cells.
    internal static void Mix(Action duringMix = null)
    {
        typeof(TideRoomWater).GetMethod("BeforeMixing", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { AtmosphericsController.World });
        duringMix?.Invoke();
        // Native DoAtmosphereMixJobs resets flow flags before it invokes the postfix.
        foreach (var cell in AtmosphericsController.World.Atmospheres.Values)
            cell.LiquidFlow = LiquidFlowDirection.None;
        typeof(TideRoomWater).GetMethod("RefillAfterMixing", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { AtmosphericsController.World });
    }

    internal Basin(int x = 289, int z = -427, int depth = 2, bool roof = false, bool panels = false,
        (int, int, int)? omit = null, (int, int, int)? unwelded = null, int y = 27, int width = 5, int length = 7)
    {
        this.x = x;
        this.y = y;
        this.z = z;
        GridController.World = World;
        AtmosphericsController.World = new();
        Wave = new WaveImpact(water, null);
        Volume = AddBox(0, 0, width, length, depth, roof, omit, unwelded, panels);
    }

    internal Grid3 At(int dx, int dy, int dz) => new(x * 10 + 20 * dx, y * 10 + 20 * dy, z * 10 + 20 * dz);

    internal HashSet<WorldGrid> AddBox(int startX, int startZ, int width, int length, int depth, bool roof,
        (int, int, int)? omit = null, (int, int, int)? unwelded = null, bool panels = false)
    {
        var inside = new HashSet<WorldGrid>();
        for (int dy = -1; dy < depth + (roof ? 1 : 0); dy++)
        for (int dx = -1; dx <= width; dx++)
        for (int dz = -1; dz <= length; dz++)
        {
            Grid3 center = At(startX + dx, dy, startZ + dz);
            var grid = new WorldGrid(center);
            if (dy >= 0 && dy < depth && dx >= 0 && dx < width && dz >= 0 && dz < length)
                inside.Add(grid);
            else if (!panels && (dx, dy, dz) != omit && World.Get<Structure>(grid) == null)
                supports.Add(World.AddFrame(center, (dx, dy, dz) == unwelded ? 1 : 2));
        }
        if (panels)
        {
            foreach (WorldGrid cell in inside)
            foreach (Grid3 side in Grid3.Cardinal)
            {
                Grid3 next = cell.Value + side;
                if ((!roof && side == Grid3.Up) || inside.Contains(new WorldGrid(next))) continue;
                Grid3 face = cell.Value.Middle(next);
                var panel = new Structure { GridController = World, BlockingGrids = [face], CenterPosition = face.ToVector3() };
                World.AssignFace(face, panel);
                supports.Add(panel);
            }
        }
        return inside;
    }

    internal void CloseHangars()
    {
        foreach (var strip in Volume.Where(cell => cell.Value.y == At(0, 1, 0).y).GroupBy(cell => cell.Value.z))
        {
            var hatch = World.AddDoor(strip.Select(cell => cell.Value.Middle(cell.Value + Grid3.Up)).ToArray());
            hatch.IsOpen = false;
            supports.Add(hatch);
        }
    }

    internal void Sweep(float? front = null, Vector3? normal = null, float crestTop = 228) =>
        Wave.SweepSupports(supports, normal ?? Vector3.right, front ?? x + 32, crestTop);

    internal void Reload(TidePersistedWaveState saved)
    {
        water.Dispose();
        water = new TideRoomWater();
        Wave = new WaveImpact(water, null);
        Wave.Load(saved);
    }
}
