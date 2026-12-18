using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Util;
using MillersTide;
using static Assets.Scripts.Atmospherics.Chemistry.GasType;
using static Assets.Scripts.Atmospherics.LiquidFlowDirection;

internal static class FloodFlowChecks
{
    private const double FloodLitres = 7800d;
    private const double Kelvin = 280d;
    private static double Litres(Atmosphere cell) => cell.TotalVolumeLiquids.Value;
    private static bool Near(double a, double b) => Math.Abs(a - b) < 1e-6;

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
        check(Near(Litres(a), FloodLitres) && Litres(b) == 0d,
            "a closed door blocks stale reciprocal neighbors");

        // Room membership and wave state do not change when this door opens.
        door.IsOpen = true;
        Basin.Mix();
        double first = Litres(b);
        check(first > .2d * FloodLitres && first <= .5d * FloodLitres,
            "a full cell rushes through the open door on the first dry-floor tick without overshoot");
        check(a.LiquidFlow.HasFlag(RightFlowOut) && b.LiquidFlow.HasFlag(LeftFlowIn),
            "both native flow directions point through the door");
        check(Near(a.Pressure, pressure) && Near(b.Pressure, pressure),
            "displaced air returns to the wet side without a pressure spike");
        check(Near(b.GasMixture.Water.Quantity.Value, .63d * b.GasMixture.GetTotalMolesLiquids.Value),
            "the receiving cell keeps the actual clean and polluted water ratio");

        door.IsOpen = false;
        Basin.Mix();
        check(Near(Litres(b), first) && a.LiquidFlow == None && b.LiquidFlow == None,
            "reclosing the door stops discharge and leaves no stale flow flags");
        door.IsOpen = true;
        Basin.Mix();
        double second = Litres(b) - first;
        check(second > 0d && second < first, "the flow slows as the two water levels approach each other");
        Console.WriteLine($"Doorway flow per {GameManager.GameTickSpeedSeconds:F2} s open tick: {first:F1} L, then {second:F1} L.");
        for (int i = 0; i < 20; i++) Basin.Mix();
        check(Math.Abs(Litres(a) - Litres(b)) < 100d, "level floors settle near equilibrium");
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
        check(Litres(path[1]) > 0d && path.Skip(2).All(c => Litres(c) == 0d),
            "a newly wet floor cannot transmit liquid the entire length of a corridor in one tick");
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
        Doorway(check);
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
