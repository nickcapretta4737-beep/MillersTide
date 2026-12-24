using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Util;
using MillersTide;
using UnityEngine;
using static Assets.Scripts.Atmospherics.Chemistry.GasType;
using static Assets.Scripts.Atmospherics.LiquidFlowDirection;

internal static partial class FloodFlowChecks
{
    private const double FloodLitres = 7800d;
    private const double Kelvin = 280d;
    private static double Litres(Atmosphere cell) => cell.TotalVolumeLiquids.Value;
    private static bool Near(double a, double b) => Math.Abs(a - b) < 1e-6;
    private static TideDrainCurrent[] Currents() => TideRoomWater.TakeCurrents(GridController.World);

    // Two adjacent cells on the upper floor, above the ocean. Use an unusual
    // clean/dirty ratio so replacing the donor with fresh seawater would fail.
    private static Atmosphere Cell(Grid3 position, double litres, GridController owner = null)
    {
        var grid = new WorldGrid(position);
        double air = 350d * (8000d - litres) / 8000d;
        var cell = new Atmosphere(owner ?? GridController.World, 8000d, air, Kelvin) { WorldGrid = grid };
        double moles = litres / (TideSeawater.MolarVolume * TideSeawater.WorldScale);
        cell.GasMixture.Water = new(Water, new(moles * .63d), new(moles * .63d * Kelvin));
        cell.GasMixture.PollutedWater = new(PollutedWater, new(moles * .37d), new(moles * .37d * Kelvin));
        AtmosphericsController.World.Atmospheres.Add(grid, cell);
        RoomController.World.NativeRooms.UnionWith([position]);
        return cell;
    }

    private static void Connect(Atmosphere a, Atmosphere b)
    {
        a.OpenNeighbors.Add(b.WorldGrid.Value);
        b.OpenNeighbors.Add(a.WorldGrid.Value);
    }

    private static (Atmosphere, Atmosphere) Pair(Grid3 direction, double wet = FloodLitres,
        double dry = 0d, int y = 27, GridController targetOwner = null)
    {
        var basin = new Basin(depth: 3, roof: true, y: y);
        var start = basin.At(2, 1, 3);
        var a = Cell(start, wet);
        var b = Cell(start + direction, dry, targetOwner);
        Connect(a, b);
        return (a, b);
    }

    private static void Doorway(Action<bool, string> check)
    {
        var (a, b) = Pair(Grid3.East);
        var door = GridController.World.AddDoor(a.WorldGrid.Value.Middle(b.WorldGrid.Value));
        door.IsOpen = false;
        double vented = PlanetaryAtmosphereSimulation.Vented;
        double pressure = a.Pressure;
        var initial = a.GasMixture;
        initial.Add(b.GasMixture);
        Basin.Mix();
        check(Near(Litres(a), FloodLitres) && Litres(b) == 0d && Currents() is { Length: 0 },
            "a closed door blocks stale reciprocal neighbors");

        // Room membership and wave state do not change when this door opens.
        door.IsOpen = true;
        foreach (var pending in new[] { a, b })
        {
            AtmosphericEventInstance.Pending.Add(pending.WorldGrid);
            try { Basin.Mix(); }
            finally { AtmosphericEventInstance.Pending.Remove(pending.WorldGrid); }
            check(Near(Litres(a), FloodLitres) && Litres(b) == 0d && Currents() is { Length: 0 },
                "a pending doorway edit holds existing water on its original side despite stale links");
        }
        GridController.World.VoxelProbes = 0;
        Basin.Mix();
        double first = Litres(b);
        check(GridController.World.VoxelProbes == 1 && a.CacheUpdates == 1 && b.CacheUpdates == 1 &&
            Near(a.CachedLitres, Litres(a)) && Near(b.CachedLitres, first),
            "doorway substeps probe one face and publish each cell's final liquid volume once");
        check(first > .499d * FloodLitres && first <= .5d * FloodLitres,
            "a full cell nearly equalizes through an open door on the first half-second tick without overshoot");
        check(a.LiquidFlow.HasFlag(RightFlowOut) && b.LiquidFlow.HasFlag(LeftFlowIn),
            "both native flow directions point through the door");
        check(TideRoomWater.TakeCurrents(new GridController()) == null, "a different world cannot consume the current");
        var jet = Currents();
        check(jet.Length == 1 && jet[0].Grid == a.WorldGrid.Value && jet[0].Velocity.x is > 3f and <= 6f &&
            jet[0].Velocity.y == 0f && jet[0].Velocity.z == 0f && Currents() == null,
            "level doorway discharge pulls toward the opening once per mix without pulling the receiver backward");
        check(Near(a.Pressure, pressure) && Near(b.Pressure, pressure),
            "displaced air returns to the wet side without a pressure spike");
        check(Near(b.GasMixture.Water.Quantity.Value, .63d * b.GasMixture.GetTotalMolesLiquids.Value),
            "the receiving cell keeps the actual clean and polluted water ratio");

        door.IsOpen = false;
        Basin.Mix();
        check(Near(Litres(b), first) && a.CacheUpdates == 1 && b.CacheUpdates == 1 &&
            a.LiquidFlow == None && b.LiquidFlow == None && Currents() is { Length: 0 },
            "reclosing the door stops discharge and leaves no stale flow flags");
        door.IsOpen = true;
        Basin.Mix();
        double second = Litres(b) - first;
        check(Near(second, 0d) && Currents() is { Length: 0 },
            "an already balanced pair does not create a second pulse when reopened");
        Console.WriteLine($"Doorway flow per {GameManager.GameTickSpeedSeconds:F2} s open tick: {first:F1} L, then {second:F1} L.");
        for (int i = 0; i < 20; i++) Basin.Mix();
        check(Math.Abs(Litres(a) - Litres(b)) < 100d && Currents() is { Length: 0 },
            "level floors settle near equilibrium and the pull stops");
        var final = a.GasMixture;
        final.Add(b.GasMixture);
        check(Near(Litres(a) + Litres(b), FloodLitres) && Near(initial.Water.Quantity.Value, final.Water.Quantity.Value) &&
            Near(initial.PollutedWater.Quantity.Value, final.PollutedWater.Quantity.Value) &&
            Near(initial.Gas.Quantity.Value, final.Gas.Quantity.Value) && Near(vented, PlanetaryAtmosphereSimulation.Vented),
            "repeated flow conserves each water species and all room gas without venting");
        check(Near(initial.Water.Energy.Value, final.Water.Energy.Value) &&
            Near(initial.PollutedWater.Energy.Value, final.PollutedWater.Energy.Value) &&
            Near(initial.Gas.Energy.Value, final.Gas.Energy.Value),
            "repeated flow conserves liquid and gas energy");

        // A shallower head takes multiple ticks to settle even at the faster pace.
        (a, b) = Pair(Grid3.East, wet: 400d);
        GridController.World.AddDoor(a.WorldGrid.Value.Middle(b.WorldGrid.Value));
        Basin.Mix();
        first = Litres(b);
        var initialPull = Currents().Single().Velocity.x;
        Basin.Mix();
        second = Litres(b) - first;
        check(first is > 130d and < 145d && second > 0d && second < first && Currents().Single().Velocity.x < initialPull,
            "flow and current slow together as a shallow doorway approaches equilibrium");
    }

    private static void CurrentPaths(Action<bool, string> check)
    {
        var (a, b) = Pair(Grid3.East);
        var world = GridController.World;
        var center = a.WorldGrid.Value;
        var side = Cell(center + Grid3.North, FloodLitres);
        var corner = Cell(side.WorldGrid.Value - Grid3.East, FloodLitres);
        var behind = Cell(center - Grid3.East, FloodLitres);
        Connect(a, side);
        Connect(side, corner);
        Connect(a, behind);
        world.AddDoor(center.Middle(b.WorldGrid.Value));
        world.AddDoor(center.Middle(behind.WorldGrid.Value)).IsOpen = false;
        Basin.Mix();
        var field = Currents().ToDictionary(c => c.Grid, c => c.Velocity);
        check(field[center].x > 0f && field[side.WorldGrid.Value].z < 0f && field[corner.WorldGrid.Value].x > 0f &&
            field[corner.WorldGrid.Value].x < -field[side.WorldGrid.Value].z &&
            !field.ContainsKey(behind.WorldGrid.Value), "a door draws around a wet bend but not through a closed panel");

        var (drain, pool) = Pair(Grid3.East, 7989.99d, 7989.99d);
        world = GridController.World;
        var grid = drain.WorldGrid;
        var upper = Cell(grid.Value + Grid3.Up, FloodLitres);
        Connect(drain, upper);
        RoomController.World.RoomLookup.Clear();
        TideRoomWater.RecordInlet(world, grid, 8d);
        TideRoomWater.RecordInlet(world, grid, 12d);
        Basin.Mix();
        field = Currents().ToDictionary(c => c.Grid, c => c.Velocity);
        check(field[grid.Value].y is < -1.2f and > -1.3f && field[pool.WorldGrid.Value].x < 0f &&
            field[upper.WorldGrid.Value].y < 0f,
            "an unsealed passive inlet sums shell transfers at the grate and draws neighboring and upper water toward it");
        Basin.Mix();
        check(Currents() is { Length: 0 }, "a passive inlet with no new transfer loses suction");
        pool.OpenNeighbors.Clear();
        pool.ClosedNeighbors.Add(grid.Value);
        TideRoomWater.RecordInlet(world, grid, 20d);
        Basin.Mix();
        check(!Currents().Any(c => c.Grid == pool.WorldGrid.Value), "suction does not cross one-way links");
        drain.GasMixture.Water = drain.GasMixture.PollutedWater = default;
        drain.OpenNeighbors.Clear();
        drain.ClosedNeighbors.Add(upper.WorldGrid.Value);
        TideRoomWater.RecordInlet(world, grid, 20d);
        Basin.Mix();
        check(Currents() is { Length: 0 }, "an empty inlet cell cannot keep pulling");

        var basin = new Basin(width: 14, length: 14, depth: 1, roof: true);
        SealedRoomChecks.RegisterConnectedRoom(basin);
        foreach (var cell in AtmosphericsController.World.Atmospheres.Values)
        {
            TideSeawater.Add(ref cell.GasMixture, 4000d / (TideSeawater.WorldScale * TideSeawater.MolarVolume), new(280d));
            TideRoomWater.RecordInlet(basin.World, cell.WorldGrid, 10000d);
        }
        Basin.Mix();
        var sampled = Currents();
        check(sampled.Length == 128 && sampled.Select(c => c.Grid).Distinct().Count() == 128 &&
            sampled.All(c => c.Velocity.y <= 0f && Vector3.Dot(c.Velocity, c.Velocity) <= 36f),
            "many concurrent inlets publish at most 128 unique, bounded cell velocities");
        TideRoomWater.RecordInlet(basin.World, basin.Volume.First(), 20d);
        basin.Water.ResetSession();
        Basin.Mix();
        check(Currents() is { Length: 0 }, "unread inlet samples do not survive a session reset");
    }

    private static void SplitFlow(Action<bool, string> check)
    {
        var (source, east) = Pair(Grid3.East);
        var west = Cell(source.WorldGrid.Value - Grid3.East, 0d);
        Connect(source, west);
        Basin.Mix();
        check(Litres(east) > 0d && Litres(west) > 0d && Litres(source) >= 0d &&
            Near(Litres(source) + Litres(east) + Litres(west), FloodLitres),
            "two exits share the available water without overdrawing their source");
        check(source.LiquidFlow.HasFlag(RightFlowOut | LeftFlowOut) && west.LiquidFlow.HasFlag(RightFlowIn),
            "multiple exits retain their individual native flow directions");

        var spill = Cell(west.WorldGrid.Value - Grid3.Up, 0d);
        Connect(west, spill);
        for (int i = 0; i < 4; i++) Basin.Mix();
        check(Litres(spill) > 0d && Near(Litres(source) + Litres(east) + Litres(west) + Litres(spill), FloodLitres),
            "water reaches a step down beyond a doorway and stays accounted for");
    }

    private static void Corridor(Action<bool, string> check)
    {
        var basin = new Basin(roof: true);
        var path = Enumerable.Range(0, 5).Select(x => Cell(basin.At(x, 0, 3), x == 0 ? FloodLitres : 0d)).ToArray();
        for (int i = 1; i < path.Length; i++) Connect(path[i - 1], path[i]);
        basin.World.AddDoor(path[0].WorldGrid.Value.Middle(path[1].WorldGrid.Value));
        Basin.Mix();
        check(path.Take(4).All(c => Litres(c) > 0d) && Litres(path[4]) == 0d && Near(path.Sum(Litres), FloodLitres),
            "the front advances three blocks through a door in one tick and cannot skip to a fourth");
        for (int i = 0; i < 6; i++) Basin.Mix();
        check(Litres(path[^1]) > 0d && Near(path.Sum(Litres), FloodLitres),
            "the finite front keeps advancing across the dry floor beyond a doorway");
    }

    private static void OutdoorStep(Action<bool, string> check)
    {
        var basin = new Basin(panels: true, roof: true);
        var edge = basin.At(4, 0, 3);
        var from = Cell(edge, FloodLitres);
        var step = new WorldGrid(edge + Grid3.East);
        from.OpenNeighbors.Add(step.Value);
        Basin.Mix();
        check(AtmosphericsManager.WorldAtmospheresCount == 1 && Near(Litres(from), FloodLitres),
            "a solid exterior panel cannot create an outdoor receiver");
        basin.World.AddDoor(edge.Middle(step.Value));
        AtmosphericEventInstance.Pending.Add(step);
        try { Basin.Mix(); }
        finally { AtmosphericEventInstance.Pending.Remove(step); }
        check(AtmosphericsManager.WorldAtmospheresCount == 1,
            "the doorstep waits for outstanding atmosphere changes");
        Basin.Mix();
        var to = AtmosphericsController.World.GetAtmosphereLocal(step, false);
        check(AtmosphericsManager.WorldAtmospheresCount == 2 && to != null && Litres(to) > 0d &&
            Near(Litres(from) + Litres(to), FloodLitres),
            "an exterior door wets one previously unallocated doorstep without creating water");
    }

    internal static void Run(Action<bool, string> check)
    {
        SoilChecks(check);
        Doorway(check);
        CurrentPaths(check);
        SplitFlow(check);
        Corridor(check);
        OutdoorStep(check);
        var (a, b) = Pair(Grid3.North);
        Basin.Mix();
        double flat = Litres(b);
        check(a.LiquidFlow.HasFlag(ForwardFlowOut) && b.LiquidFlow.HasFlag(BackFlowIn),
            "northward flow marks the opposing native faces");
        (a, b) = Pair(-Grid3.Up);
        Basin.Mix();
        check(Litres(b) > flat && Near(Litres(a) + Litres(b), FloodLitres),
            "an open drop drains faster than a level opening");
        check(Litres(a) < 25d && Currents() is { Length: 0 },
            "a hatch drains down to a puddle in one tick and releases its pull");
        (a, b) = Pair(-Grid3.Up, dry: 2300d);
        Basin.Mix();
        check(Currents().Any(c => c.Grid == a.WorldGrid.Value && c.Velocity.y is >= -6f and < -3f),
            "a still-wet hatch cell pulls down through the opening at a bounded speed");
        (a, b) = Pair(-Grid3.Up, dry: 7700d);
        Basin.Mix();
        check(Litres(b) > 7700d && Litres(b) <= b.Volume.Value - Atmosphere.GetMinimumGasVolume(b.Mode).Value &&
            Near(Litres(a) + Litres(b), FloodLitres + 7700d), "a nearly full lower cell keeps gas headroom");

        void Blocked(string why)
        {
            double start = Litres(a), end = Litres(b);
            Basin.Mix();
            check(Near(Litres(a), start) && Near(Litres(b), end), "no extra transfer " + why);
        }

        (a, b) = Pair(Grid3.Up);
        Blocked("up through an overhead hatch");
        (a, b) = Pair(Grid3.East + Grid3.North);
        Blocked("through a diagonal corner");
        (a, b) = Pair(Grid3.East, wet: 2400d, dry: 2400d);
        Blocked("between matching water levels");
        (a, b) = Pair(Grid3.East);
        b.OpenNeighbors.Clear();
        Blocked("over a one-way neighbor link");
        (a, b) = Pair(Grid3.East);
        GridController.World.SolidCells.Add(b.WorldGrid.Value);
        Blocked("into a solid cell");
        (a, b) = Pair(Grid3.East);
        GridController.World.TerrainFaces.Add(a.WorldGrid.Value.Middle(b.WorldGrid.Value));
        Blocked("through a voxel plug with stale open links");
        (a, b) = Pair(Grid3.East, wet: 22d);
        Blocked("from a shallow evaporating puddle");
        (a, b) = Pair(Grid3.East);
        GridController.World.Crew.Add(b.WorldGrid.Value);
        Blocked("into a crew module");
        (a, b) = Pair(Grid3.East, targetOwner: new GridController());
        Blocked("into a foreign grid");
        (a, b) = Pair(Grid3.East);
        b.Mode = AtmosphereHelper.AtmosphereMode.Thing;
        Blocked("into a tank or device");
        (a, b) = Pair(Grid3.East);
        a.GasMixture.LiquidOxygen = new(LiquidOxygen, new(12d), new(12d * Kelvin));
        Blocked("out of a mixed cryogenic spill");
        (a, b) = Pair(Grid3.East);
        b.GasMixture.LiquidOxygen = new(LiquidOxygen, new(12d), new(12d * Kelvin));
        Blocked("into a cryogenic spill");
        (a, b) = Pair(Grid3.East, y: 601);
        Blocked("in zero gravity");
        (a, b) = Pair(Grid3.East);
        NetworkManager.IsClient = true;
        try { Blocked("on a joining client"); }
        finally { NetworkManager.IsClient = false; }
        WorldManager.CurrentWorldId = "Moon";
        try { Blocked("on other worlds"); }
        finally { WorldManager.CurrentWorldId = TidePlugin.WorldId; }
    }
}
