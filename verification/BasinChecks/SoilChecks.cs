using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Structures;
using Assets.Scripts.Util;
using MillersTide;
using TerrainSystem;
using UnityEngine;
using static Assets.Scripts.Atmospherics.Chemistry.GasType;

internal static partial class FloodFlowChecks
{
    private static void SoilChecks(Action<bool, string> check)
    {
        var dirt = VoxelTerrain.Live;
        var here = new Grid3(-130, 310, 70);
        var below = here - Grid3.Up;
        var grid = new WorldGrid(here);
        var edge = new Vector3Int(-14, 29, 6);
        var basin = new Basin();
        try
        {
            var wet = Cell(here, .004d);
            wet.GasMixture.LiquidOxygen = new(LiquidOxygen, new(13d), new(13d * 90d));
            var before = wet.GasMixture;
            dirt[edge] = 126;
            dirt[new(-13, 28, 7)] = 255;
            Basin.Mix();
            check(before.Equals(wet.GasMixture), "sub-threshold dirt and ground one metre too low leave a falling droplet alone");
            dirt[edge] = 127;
            Basin.Mix();
            check(wet.GasMixture.Water.Quantity.Value == 0d && wet.GasMixture.PollutedWater.Quantity.Value == 0d &&
                wet.GasMixture.Gas == before.Gas && wet.GasMixture.LiquidOxygen == before.LiquidOxygen &&
                wet.CacheUpdates == 1 && Near(wet.CachedLitres, Litres(wet)),
                "a sealed room loses even trace water on a single soil corner, preserving other liquid, air and their energy");
            Basin.Mix();
            check(wet.CacheUpdates == 1, "a dry cell is not published twice");

            var world = basin.World;
            world.RoomController.RoomLookup.Clear();
            try
            {
                TideStillWaterBudget.MiningEnabled = true;
                TideClimate.Update(true, 52, 0, 1200);
                wet.GasMixture.PollutedWater = new(PollutedWater, new(80d), new(80d * 265d));
                Basin.Mix();
                check(wet.GasMixture.PollutedWater.Quantity.Value == 80d,
                    "a settled frozen outdoor patch survives on soil for mining");
                wet.GasMixture.PollutedWater = new(PollutedWater, new(80d), new(80d * 285d));
                Basin.Mix();
                check(wet.GasMixture.PollutedWater.Quantity.Value == 0d, "thawed water soaks into soil again");
            }
            finally
            {
                TideStillWaterBudget.MiningEnabled = false;
                TideClimate.Reset();
            }
            wet.GasMixture = before;
            world.AddFrame(below, 2);
            VoxelTerrain.Reads = 0;
            Basin.Mix();
            check(before.Equals(wet.GasMixture) && VoxelTerrain.Reads == 0,
                "a welded outdoor foundation against soil shields water without any terrain probe");
            world.RemoveFrame(below);
            world.AddFrame(below, 1);
            Basin.Mix();
            check(wet.GasMixture.Water.Quantity.Value == 0d, "unwelding the frame exposes soil on the next mix");
            world.RemoveFrame(below);
            foreach (var slot in new[] { (here, StructureElement.Down), (below, StructureElement.Up) })
            {
                wet.GasMixture = before;
                world.Panels[slot] = new Wall();
                Basin.Mix();
                check(wet.GasMixture.Equals(before), $"a panel on the {slot.Item2} side of the same floor stops absorption");
                world.Panels.Clear();
            }
            var hatch = world.AddDoor(here.Middle(below));
            hatch.IsOpen = false;
            Basin.Mix();
            check(wet.GasMixture.Equals(before), "a closed hatch holds an outdoor spill");
            hatch.IsOpen = true;
            Basin.Mix();
            check(wet.GasMixture.PollutedWater.Quantity.Value == 0d, "opening a hatch exposes the dirt beneath it");

            wet.GasMixture = before;
            world.Crew.Add(here);
            Basin.Mix();
            world.Crew.Clear();
            wet.Mode = AtmosphereHelper.AtmosphereMode.Thing;
            Basin.Mix();
            wet.Mode = AtmosphereHelper.AtmosphereMode.Global;
            Basin.Mix();
            wet.Mode = AtmosphereHelper.AtmosphereMode.World;
            NetworkManager.IsClient = true;
            Basin.Mix();
            NetworkManager.IsClient = false;
            WorldManager.CurrentWorldId = "AnotherWorld";
            Basin.Mix();
            WorldManager.CurrentWorldId = TidePlugin.WorldId;
            AtmosphericEventInstance.Pending.Add(grid);
            Basin.Mix();
            AtmosphericEventInstance.Pending.Remove(grid);
            check(wet.GasMixture.Equals(before), "crew, storage, global air, clients, other maps and pending edits are excluded");
            Basin.Mix();
            check(wet.GasMixture.Water.Quantity.Value == 0d, "an exposed spill drains after the pending edit");
            var orbit = Cell(new(-130, 4710, 70), 3000d);
            dirt[new(-14, 469, 6)] = 255;
            Basin.Mix();
            check(Near(Litres(orbit), 3000d), "space terrain cannot absorb a water supply");

            basin = new Basin();
            var from = Cell(here - Grid3.East, FloodLitres);
            var to = Cell(here, 0d);
            Connect(from, to);
            var receiverAir = to.GasMixture.Gas;
            var senderAir = from.GasMixture.Gas;
            Basin.Mix();
            check(Litres(from) < FloodLitres && Litres(to) == 0d &&
                receiverAir == to.GasMixture.Gas && senderAir == from.GasMixture.Gas,
                "a doorway discharges onto soil during the same mix without forcing gas back into the room");
            dirt.Clear();
            Basin.Mix();
            check(Litres(to) > 0d, "excavation changes soil contact without reloading the map");
            dirt[new(-13, 30, 7)] = 255;
            Basin.Mix();
            check(Litres(to) == 0d, "a raised slope inside the bottom of the cell absorbs the spill");

            basin = new Basin();
            dirt.Clear();
            const int count = 2304;
            for (int i = 0; i < count; i++)
            {
                int x = -601 + 2 * (i % 48), z = 701 + 2 * (i / 48);
                Cell(new Grid3(x * 10, 310, z * 10), i % 2 == 0 ? .1d : 7000d);
                dirt[new(x - 1, 29, z - 1)] = 255;
            }
            VoxelTerrain.Reads = 0;
            for (int i = 0; i < 3; i++) Basin.Mix();
            var cells = AtmosphericsController.World.Atmospheres.Values;
            check(cells.All(c => Litres(c) == 0d && c.CacheUpdates == 1) && VoxelTerrain.Reads == count,
                "2,304 isolated puddles and full cells drain in three bounded batches, one density read and publication each");
            Basin.Mix();
            check(VoxelTerrain.Reads == count, "the next dry tick performs no further terrain sampling");
        }
        finally
        {
            AtmosphericEventInstance.Pending.Remove(grid);
            NetworkManager.IsClient = false;
            WorldManager.CurrentWorldId = TidePlugin.WorldId;
            dirt.Clear();
        }
    }
}

internal static partial class ElevatedTankChecks
{
    private static void FlatSoil(Action<bool, string> check)
    {
        var basin = SavedGeometry(bareGround: true);
        VoxelTerrain.SolidThrough = 21;
        try
        {
            int start = Cells.Count, active = 0;
            double supply = Total();
            for (int tick = 0; tick < 120; tick++)
            {
                Basin.Mix();
                if (TideRoomWater.TakeSpills(basin.World)?.Any(s => s.Landed) == true) active++;
            }
            Console.WriteLine($"Flat soil 60 s, {active}/120 active, {Cells.Count - start} outdoor cells, " +
                $"{supply - Total():F1} L absorbed.");
            check(active >= 110 && supply - Total() > 500000d && Cells.Count - start <= 2 &&
                Cells.Values.Where(c => c.WorldGrid.Value.y < 510).All(c =>
                    c.GasMixture.Water.Quantity.Value == 0d && c.GasMixture.PollutedWater.Quantity.Value == 0d),
                "a minute of discharge over live flat soil leaves no spreading pool and keeps the jet flowing");
        }
        finally { VoxelTerrain.SolidThrough = -1; }
    }

    private static void SoilLanding(Action<bool, string> check)
    {
        var basin = SavedGeometry();
        var dirt = VoxelTerrain.Live;
        double supply = Total();
        double acid = Cells.Values.Sum(c => c.GasMixture.LiquidHydrochloricAcid.Quantity.Value);
        // A partly exposed slope in the flight path, above the welded deck.
        // The native face is still permeable to air.
        dirt[new(9, 33, -13)] = 255;
        try
        {
            Basin.Mix();
            var spills = TideRoomWater.TakeSpills(basin.World);
            check(spills?.Any(s => s.Landed && Math.Abs(s.Lip.y - s.Distance - 34f) < .01f) == true &&
                Total() < supply && Cells.Values.All(c => c.WorldGrid.Value.y >= 350),
                "a waterfall stops on partial soil instead of reaching the deck below");
            var first = Total();
            for (int i = 0; i < 40; i++) Basin.Mix();
            Console.WriteLine($"Soil waterfall after 41 ticks: {supply - Total():F1} L removed, " +
                $"{Cells.Count} local cells, {Cells.Values.Sum(c => c.GasMixture.LiquidHydrochloricAcid.Quantity.Value):F6} of {acid:F6} mol acid.");
            check(Total() < first - 100000d && Cells.Values.All(c => c.WorldGrid.Value.y >= 510 ||
                (c.GasMixture.Water.Quantity.Value == 0d && c.GasMixture.PollutedWater.Quantity.Value == 0d)) &&
                Near(acid, Cells.Values.Sum(c => c.GasMixture.LiquidHydrochloricAcid.Quantity.Value)),
                "a sustained fall keeps draining onto dirt without water buildup or lost trace acid");
        }
        finally { dirt.Clear(); }
    }
}
