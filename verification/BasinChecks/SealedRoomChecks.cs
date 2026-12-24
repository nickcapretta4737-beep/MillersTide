using System.Diagnostics;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Util;
using MillersTide;
using Rooms;

internal static class SealedRoomChecks
{
    private static readonly Action<RoomEvaluator> BeforeRoomChecks = typeof(TideRoomWater)
        .GetMethod("BeforeRoomChecks", BindingFlags.NonPublic | BindingFlags.Static)!
        .CreateDelegate<Action<RoomEvaluator>>();

    private static Atmosphere CellAt(WorldGrid cell) => AtmosphericsController.World.Atmospheres[cell];

    private static bool Full(WorldGrid grid)
    {
        var cell = CellAt(grid);
        double target = cell.Volume.ToDouble() - Atmosphere.GetMinimumGasVolume(cell.Mode).ToDouble() - .01d;
        return Math.Abs(cell.TotalVolumeLiquids.ToDouble() - target) < 1e-6 &&
            cell.GasMixture.Water.Quantity.ToDouble() > 0;
    }

    private static bool Dry(WorldGrid grid) => CellAt(grid).TotalVolumeLiquids.ToDouble() == 0;

    private static void Drain(IEnumerable<WorldGrid> cells)
    {
        foreach (var grid in cells)
            CellAt(grid).GasMixture.Water = CellAt(grid).GasMixture.PollutedWater = default;
    }

    // Native room evaluation creates world atmospheres for new cells and
    // can replace Room objects on every topology check, even without leaks.
    private static void Register(IEnumerable<WorldGrid> cells)
    {
        RoomController.World.NativeRooms.UnionWith(cells.Select(c => c.Value));
        foreach (var grid in cells)
            if (!AtmosphericsController.World.Atmospheres.ContainsKey(grid))
                AtmosphericsController.World.CloneGlobalAtmosphere(grid, allowCrewModules: false);
    }

    internal static void Seal(Basin basin)
    {
        BeforeRoomChecks(new RoomEvaluator());
        Register(basin.Volume);
        Basin.Mix();
    }

    internal static void RegisterConnectedRoom(Basin basin)
    {
        Register(basin.Volume);
        foreach (var grid in basin.Volume)
            foreach (var side in Grid3.Cardinal)
                if (basin.Volume.Contains(new WorldGrid(grid.Value + side)))
                    CellAt(grid).OpenNeighbors.Add(grid.Value + side);
    }

    private static void OceanDoorway(Action<bool, string> check)
    {
        // Opening a built door changes air paths without changing membership
        // or scheduling a room rebuild. There is no active wave here.
        var basin = new Basin(y: 15, panels: true);
        RegisterConnectedRoom(basin);
        var doorway = new WorldGrid(basin.At(0, 1, 0));
        var neighbors = CellAt(doorway).OpenNeighbors;
        Basin.Mix();
        check(basin.Volume.All(Dry), "internal air paths alone leave an existing underwater room dry");

        var aboveWater = doorway.Value + Grid3.Up;
        neighbors.Add(aboveWater);
        Basin.Mix();
        check(aboveWater.y == 190 && basin.Volume.All(Dry),
            "an exterior hatch above sea level cannot supply ocean water");
        neighbors.Remove(aboveWater);

        var ocean = doorway.Value - Grid3.East;
        var door = basin.World.AddDoor(doorway.Value.Middle(ocean));
        double RoomLitres() => basin.Volume.Sum(grid => CellAt(grid).TotalVolumeLiquids.Value);
        int FillRoom()
        {
            int ticks = 0;
            // At a 2 m head this doorway admits about 18,000 L per tick.
            // A 70-cell room holds nearly 560,000 L before gas headroom.
            while (ticks < 140 && !basin.Volume.All(Full))
            {
                Basin.Mix();
                ticks++;
            }
            return ticks;
        }
        neighbors.Add(ocean);
        Basin.Mix();
        double entering = RoomLitres();
        double normal = 1000d * GameManager.GameTickSpeedSeconds * .7d * 1.2d * 2d * Math.Sqrt(4 * Math.Abs(WorldManager.WorldGravity));
        check(Math.Abs(entering - 3d * normal) < .01d, $"submerged doorway admits triple the original volume ({entering:F1} L)");
        check(!Dry(doorway) && Dry(new WorldGrid(basin.At(4, 0, 6))),
            "ocean water starts at the submerged doorway before reaching the far side");
        check(TideRoomWater.TakeSurges(basin.World) == null, "ordinary ocean ingress has no wave front");
        TideRoomWater.RecordInlet(basin.World, doorway, 20d);
        Basin.Mix();
        double retained = RoomLitres();
        check(!TideRoomWater.TakeCurrents(basin.World).Any(c => c.Grid == doorway.Value),
            "the active sea feed is excluded even when an inlet samples it");
        check(basin.Water.Winter.Supplied(doorway), "the open ocean doorway cannot continuously produce ice");
        door.IsOpen = false;
        neighbors.Remove(ocean);
        for (int i = 0; i < 4; i++) Basin.Mix();
        check(!basin.Water.Winter.Supplied(doorway), "a closed ocean doorway restores normal room freezing");
        check(Math.Abs(RoomLitres() - retained) < 1e-6,
            "closing a partially flooded room immediately cuts off the ocean supply");
        door.IsOpen = true;
        neighbors.Add(ocean);
        int elapsed = FillRoom();
        check(basin.Volume.All(Full), "a submerged open doorway eventually floods both levels without a wave or room rebuild");
        Console.WriteLine($"Ocean doorway first tick admitted {entering:F1} L. The 70-cell room filled {elapsed} ticks after reopening.");
        door.IsOpen = false;
        neighbors.Remove(ocean);
        Basin.Mix();
        check(basin.Volume.All(Full), "closing the submerged doorway traps the water");
        Drain(basin.Volume);
        Basin.Mix();
        basin.Reload(basin.Wave.Save());
        Basin.Mix();
        check(basin.Volume.All(Dry), "the closed room stays drained across an underwater reload");
        door.IsOpen = true;
        neighbors.Add(ocean);
        FillRoom();
        check(basin.Volume.All(Full), "reopening the submerged doorway after draining floods the room again");
    }

    private static void SubmergedBoundary(Action<bool, string> check)
    {
        var basin = new Basin(x: -289, y: 3, width: 16, length: 16, depth: 8, roof: true);
        RegisterConnectedRoom(basin);
        var rooms = RoomController.World;
        var air = AtmosphericsController.World;
        var evaluator = new RoomEvaluator();
        Basin.Mix();
        if (Environment.GetEnvironmentVariable("TIDE_INGRESS_BENCH") == "1")
        {
            foreach (bool edit in new[] { true, false })
            {
                var samples = new double[61];
                for (int i = -10; i < samples.Length; i++)
                {
                    rooms.RoomReads = air.LocalLookups = 0;
                    long start = Stopwatch.GetTimestamp();
                    if (edit) BeforeRoomChecks(evaluator);
                    Basin.Mix();
                    if (i >= 0) samples[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                }
                Array.Sort(samples);
                Console.WriteLine($"BENCH dry submerged {basin.Volume.Count} cells, edit={edit}, median {samples[30]:F3}ms, " +
                    $"{rooms.RoomReads} room reads, {air.LocalLookups} atmosphere reads");
            }
        }

        BeforeRoomChecks(evaluator);
        rooms.RoomReads = air.LocalLookups = 0;
        Basin.Mix();
        int afterEdit = rooms.RoomReads;
        Basin.Mix();
        rooms.RoomReads = air.LocalLookups = 0;
        Basin.Mix();
        check(basin.Volume.All(Dry) && afterEdit <= basin.Volume.Count &&
            rooms.RoomReads <= 676 && air.LocalLookups <= 676,
            "a dry submerged room looks up at most its 256 floor and seven 60-cell rim layers between edits");

        // Move a hole without changing the number of cells. Its only
        // unobstructed opening is on the top layer, just below sea level.
        var first = basin.At(4, 7, 4);
        var room = rooms.RoomLookup[first];
        BeforeRoomChecks(evaluator);
        rooms.RoomLookup.Remove(first);
        // Use a sealed plug to isolate the doorway test. A rock face would seep.
        foreach (var side in Grid3.Cardinal)
            basin.World.AssignFace(first.Middle(first + side), new Assets.Scripts.Objects.Structure());
        Basin.Mix();
        var hole = basin.At(7, 7, 8);
        var entry = hole + Grid3.East;
        BeforeRoomChecks(evaluator);
        rooms.RoomLookup[first] = room;
        foreach (var side in Grid3.Cardinal) basin.World.AssignFace(first.Middle(first + side), null);
        rooms.RoomLookup.Remove(hole);
        foreach (var side in Grid3.Cardinal)
            if (side != Grid3.East)
                basin.World.AssignFace(hole.Middle(hole + side), new Assets.Scripts.Objects.Structure());
        var door = basin.World.AddDoor(hole.Middle(entry));
        door.IsOpen = false;
        Basin.Mix();
        Basin.Mix();
        check(basin.Volume.All(Dry), "a new hole with a closed inner door leaves the base dry");
        door.IsOpen = true;
        double crossing = (TideSchedule.HalfReach + entry.ToVector3().x) / TideSchedule.CrestSpeed;
        try
        {
            TideSchedule.SetOceanFrame(new TideSchedule.Frame(100, 0, crossing - 20, 1200));
            Basin.Mix();
            check(basin.Volume.All(Dry), "drawdown exposes the new opening without another room edit");
        }
        finally { TideSchedule.SetOceanFrame(null); }
        Basin.Mix();
        check(!Dry(new WorldGrid(entry)) && Dry(new WorldGrid(hole)),
            "the returning sea reaches a moved opening even when the submerged cell count stays the same");
    }

    internal static void Run(Action<bool, string> check)
    {
        SubmergedBoundary(check);
        var dirt = new Basin(y: 15, depth: 1, omit: (0, -1, 0));
        var patch = new WorldGrid(dirt.At(0, 0, 0));
        var voxel = new UnityEngine.Vector3Int(patch.Value.x / 10, 13, patch.Value.z / 10);
        TerrainSystem.VoxelTerrain.Live.Add(voxel, 255);
        try
        {
            Seal(dirt);
            check(dirt.Volume.All(Full),
                "a newly sealed ocean room traps existing water even over saturated soil");
        }
        finally { TerrainSystem.VoxelTerrain.Live.Remove(voxel); }

        var basin = new Basin(y: 15);
        var dryWorkshop = basin.AddBox(6, 0, 5, 7, 2, roof: true);
        Register(dryWorkshop);
        Seal(basin);
        check(basin.Volume.Count == 70 && basin.Volume.All(Full),
            "closing an underwater two-storey room traps water in all 70 cells on the first mix");
        check(basin.Volume.All(g => CellAt(g).LiquidVolumeRatio > .998f &&
            CellAt(g).Pressure <= CellAt(dryWorkshop.First()).Pressure + 1e-6d),
            "full cells leave native gas headroom and displace air without a pressure spike");
        check(dryWorkshop.All(Dry), "a previously sealed underwater workshop beside the new room stays dry");
        var expelled = PlanetaryAtmosphereSimulation.Vented;
        Basin.Mix();
        Seal(basin);
        check(basin.Volume.All(Full) && PlanetaryAtmosphereSimulation.Vented == expelled,
            "unchanged underwater rooms retain their water without expelling more gas");

        var upper = basin.Volume.Where(c => c.Value.y == 170).ToArray();
        Drain(upper);
        Basin.Mix();
        basin.Reload(basin.Wave.Save());
        Basin.Mix();
        Seal(basin);
        check(upper.All(Dry) && basin.Volume.Except(upper).All(Full),
            "reload and room replacement preserve both drained and still flooded cells");
        Drain(basin.Volume);
        Seal(basin);
        check(basin.Volume.All(Dry), "a completely drained underwater room stays dry while sealed");
        BeforeRoomChecks(new RoomEvaluator());
        foreach (var grid in basin.Volume)
            RoomController.World.RoomLookup.Remove(grid.Value);
        Basin.Mix();
        Seal(basin);
        check(basin.Volume.All(Full), "reopening to the ocean and sealing again traps fresh water");

        basin = new Basin(y: 15);
        var frame = new WorldGrid(basin.At(2, 0, 2));
        basin.World.SolidCells.Add(frame.Value);
        Register(basin.Volume.Where(grid => grid != frame));
        Basin.Mix();
        basin.World.SolidCells.Remove(frame.Value);
        Seal(basin);
        check(basin.Volume.All(Dry), "removing an internal frame in a dry underwater room creates no seawater");

        basin = new Basin(y: 17, width: 1, length: 1);
        Register([new WorldGrid(basin.At(0, 1, 0))]);
        BeforeRoomChecks(new RoomEvaluator());
        RoomController.World.RoomLookup.Clear();
        Register(basin.Volume);
        Basin.Mix();
        check(basin.Volume.All(Dry),
            "a newly listed underwater cell stays dry when a later above-water cell belonged to the old room");

        basin = new Basin(y: 17);
        Seal(basin);
        check(basin.Volume.All(grid => grid.Value.y == 170 ? Full(grid) : Dry(grid)),
            "a room crossing the waterline traps water only below sea level");
        basin = new Basin();
        Seal(basin);
        check(basin.Volume.All(Dry), "a new dry room above sea level stays dry");

        basin = new Basin(y: 15);
        var blocked = new WorldGrid(basin.At(0, 0, 0));
        var crew = new WorldGrid(basin.At(0, 1, 0));
        basin.World.SolidCells.Add(blocked.Value);
        basin.World.Crew.Add(crew.Value);
        Seal(basin);
        check(Dry(blocked) && Dry(crew) && basin.Volume.Except([blocked, crew]).All(Full),
            "blocked cells and crew compartments never receive trapped seawater");

        basin = new Basin(y: 15);
        NetworkManager.IsClient = true;
        try { Seal(basin); }
        finally { NetworkManager.IsClient = false; }
        Basin.Mix();
        check(basin.Volume.All(Dry), "clients neither fill sealed rooms nor queue a later fill");

        basin = new Basin(y: 15);
        GameManager.GameState = GameState.Loading;
        try { Seal(basin); }
        finally { GameManager.GameState = GameState.Running; }
        Basin.Mix();
        check(basin.Volume.All(Dry), "initial room registration during loading leaves saved dry rooms alone");

        basin = new Basin(y: 15);
        WorldManager.CurrentWorldId = "Moon";
        try { Seal(basin); }
        finally { WorldManager.CurrentWorldId = TidePlugin.WorldId; }
        Basin.Mix();
        check(basin.Volume.All(Dry), "sealing rooms on another planet never queues ocean water");

        basin = new Basin(y: 15);
        BeforeRoomChecks(new RoomEvaluator());
        RoomController.World.NativeRooms.UnionWith(basin.Volume.Select(grid => grid.Value));
        Basin.Mix();
        check(basin.Volume.All(Full), "a new room can trap water before the game creates its local atmospheres");

        basin = new Basin();
        basin.Sweep();
        Basin.Mix();
        check(basin.Volume.All(c => CellAt(c).LiquidVolumeRatio > .97f), "the wave reaches both levels before sealing");
        basin.CloseHangars();
        Seal(basin);
        check(basin.Volume.All(Full), "closing a lid during the wave traps the full basin above sea level");
        Drain(basin.Volume);
        Basin.Mix();
        check(basin.Volume.All(Dry), "closing the lid stops replenishment before the wake clears");
        basin.Reload(basin.Wave.Save());
        Basin.Mix();
        Seal(basin);
        check(basin.Volume.All(Dry), "a sealed basin drained mid-wave stays drained through a reload");

        // An open door may connect native room cells to the exterior without
        // invalidating the room. The water supply ends when that path closes.
        basin = new Basin();
        basin.Sweep();
        RegisterConnectedRoom(basin);
        var doorway = new WorldGrid(basin.At(0, 1, 0));
        var outside = doorway.Value + Grid3.Up;
        CellAt(doorway).OpenNeighbors.Add(outside);
        for (int i = 0; i < 12; i++) Basin.Mix();
        check(basin.Volume.All(c => CellAt(c).LiquidVolumeRatio > .97f),
            "a held wave reaches the far side of a valid room through an open exterior doorway");
        CellAt(doorway).OpenNeighbors.Remove(outside);
        Basin.Mix();
        Drain(basin.Volume);
        Basin.Mix();
        check(basin.Volume.All(Dry), "internal open neighbors cannot replenish water after the exterior door closes");
        OceanDoorway(check);
    }
}
