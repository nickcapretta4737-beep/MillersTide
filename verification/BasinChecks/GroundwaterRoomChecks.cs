using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Util;
using MillersTide;
using Objects.Structures;
using TerrainSystem;
using UnityEngine;

internal static class GroundwaterRoomChecks
{
    private static Atmosphere Cell(WorldGrid grid) => AtmosphericsController.World.Atmospheres[grid];
    private static double Litres(WorldGrid grid) => Cell(grid).TotalVolumeLiquids.Value;
    private static bool Near(double a, double b) => Math.Abs(a - b) < .000001;
    private static void Pump(WorldGrid grid) =>
        Cell(grid).GasMixture.Water = Cell(grid).GasMixture.PollutedWater = default;

    internal static void Run(Action<bool, string> check)
    {
        int coast = VoxelTerrain.CoastX;
        try
        {
            VoxelTerrain.CoastX = int.MaxValue;
            WaterCommandChecks.Run(check);
            foreach (var (y, factor) in new[] { (17, 1), (13, 2), (3, 3), (19, 0) })
            {
                var mine = new Basin(y: y, width: 1, length: 1, depth: 1, roof: true, omit: (0, -1, 0));
                var g = mine.Volume.Single();
                var voxel = new Vector3Int(g.Value.x / 10, y - 2, g.Value.z / 10);
                VoxelTerrain.Live[voxel] = 255;
                try
                {
                    SealedRoomChecks.Seal(mine);
                    check(Near(Litres(g), factor * GameManager.GameTickSpeedSeconds),
                        $"excavated dry room at floor y={y - 1} gets {factor} L/s, no instant fill");
                    if (y != 13) continue;
                    var mix = Cell(g).GasMixture;
                    check(Near(mix.PollutedWater.Quantity.Value, 99d * mix.Water.Quantity.Value) &&
                        Near(mix.Gas.Quantity.Value, 350d), "seep keeps the ocean mixture and retains all room gas");
                    var outlets = TideRoomWater.TakeLeaks(mine.World);
                    check(outlets is [{ IsGroundwater: true, Valid: true, RateLitersPerSecond: 2d }] &&
                        outlets[0].Direction.y == 1f, "finite groundwater emits from the floor into the room");
                    TidePersistence.SetSeepage(false);
                    try
                    {
                        Basin.Mix();
                        check(Near(Litres(g), 1) && TideRoomWater.TakeLeaks(mine.World) is { Length: 0 },
                            "disabling seepage stops drips and leaves standing water in place");
                    }
                    finally { TidePersistence.SetSeepage(true); }
                    Basin.Mix();
                    check(TideRoomWater.TakeLeaks(mine.World) is [{ IsGroundwater: true }],
                        "turning seepage back on resumes the existing inlet without a room rebuild");
                    check(Litres(g) > 1.99 && Litres(g) < 2, "saturated ground retains water while head slows the next dose");
                    Pump(g);
                    Basin.Mix();
                    check(Near(Litres(g), 1), "pumping dry restores the initial seepage rate");
                    var floor = mine.World.AddFrame(g.Value - Grid3.Up, 2);
                    floor.PrefabName = "StructureFrame";
                    Basin.Mix();
                    check(Near(Litres(g), 1) && TideRoomWater.TakeLeaks(mine.World) is { Length: 0 },
                        "welding stops flow and feedback without removing standing water");
                    Pump(g);
                    floor.BuildStage = 1;
                    Basin.Mix();
                    check(Near(Litres(g), .5), "an unfinished frame halves the rate without a room rebuild");
                    Pump(g);
                    floor.BuildStage = 2;
                    floor.DamageState.Total = 50;
                    Basin.Mix();
                    check(Near(Litres(g), 1.05), "a half-damaged sealed frame admits its metered dose against earth");
                    floor.DamageState.Total = 0;
                    Basin.Mix();
                    check(Near(Litres(g), 1.05), "repairing frame damage also stops groundwater");
                    Pump(g);
                    floor.BuildStage = 0;
                    var plate = g.Value.Middle(g.Value - Grid3.Up);
                    mine.World.AssignFace(plate, new Structure());
                    Basin.Mix();
                    check(Near(Litres(g), 0), "an intact covering plate blocks the exposed frame");
                    mine.World.AssignFace(plate, null);
                    NetworkManager.IsClient = true;
                    try { Basin.Mix(); }
                    finally { NetworkManager.IsClient = false; }
                    check(Near(Litres(g), 0), "clients never supply their own groundwater");
                }
                finally { VoxelTerrain.Live.Remove(voxel); }
            }

            var tunnel = new Basin(y: 13, width: 1, length: 1, depth: 1, roof: true, omit: (1, 0, 0));
            var room = tunnel.Volume.Single();
            Grid3 outside = room.Value + Grid3.East;
            SealedRoomChecks.RegisterConnectedRoom(tunnel);
            Cell(room).OpenNeighbors.Add(outside);
            foreach (var side in Grid3.Cardinal)
                if (side != -Grid3.East) tunnel.World.TerrainFaces.Add(outside.Middle(outside + side));
            Basin.Mix();
            check(Near(Litres(room), 0), "an open air link into a dry unregistered mine is not a supply of ocean water");
            var wall = tunnel.World.AddFrame(outside, 1);
            wall.PrefabName = "StructureAAFSteel01";
            Basin.Mix();
            check(Near(Litres(room), .5), "an unfinished wall frame with rock behind it seeps from the back face");
            Pump(room);
            tunnel.World.TerrainFaces.Clear();
            Basin.Mix();
            check(Near(Litres(room), 0), "a free-standing porous frame without earth contact stays dry");
            VoxelTerrain.CoastX = coast;
            TidePersistence.SetSeepage(false);
            try
            {
                Basin.Mix();
                check(Litres(room) > 1000, "a real underwater passage floods rapidly even with seepage off");
            }
            finally { TidePersistence.SetSeepage(true); }

            VoxelTerrain.CoastX = int.MaxValue;
            var shaft = new Basin(y: 9, width: 1, length: 1, depth: 2, roof: true,
                omit: (0, -1, 0));
            var bottom = new WorldGrid(shaft.At(0, 0, 0));
            var upper = new WorldGrid(shaft.At(0, 1, 0));
            shaft.World.RemoveFrame(bottom.Value + Grid3.East);
            shaft.World.TerrainFaces.Add(bottom.Value.Middle(bottom.Value + Grid3.East));
            shaft.World.TerrainFaces.Add(bottom.Value.Middle(bottom.Value - Grid3.Up));
            SealedRoomChecks.RegisterConnectedRoom(shaft);
            Basin.Mix();
            check(Near(Litres(bottom), 1) && Near(Litres(upper), 0),
                "two exposed faces share one grid dose which starts at the bottom");
            Pump(bottom);
            double full = Cell(bottom).Volume.Value - Atmosphere.GetMinimumGasVolume(Cell(bottom).Mode).Value -
                TideRoomWater.HeadspaceRoundingMargin;
            Cell(bottom).GasMixture = TideSeawater.Create(full / (TideSeawater.MolarVolume * TideSeawater.WorldScale));
            Basin.Mix();
            check(Litres(upper) is > .7 and < .9, "a full bottom layer transmits the reduced head to the next open cell");

            var sump = new Basin(y: 9, width: 1, length: 1, depth: 2, roof: true, omit: (1, 1, 0));
            var low = new WorldGrid(sump.At(0, 0, 0));
            var high = new WorldGrid(sump.At(0, 1, 0));
            sump.World.TerrainFaces.Add(high.Value.Middle(high.Value + Grid3.East));
            SealedRoomChecks.RegisterConnectedRoom(sump);
            for (int i = 0; i < 120; i++) Basin.Mix();
            check(Litres(low) > 75 && Litres(high) <= 26 && Litres(low) + Litres(high) <= 120.001,
                "an upper wall seep collects on the lower floor without an unlimited supply");

            var shallow = new Basin(y: 17, width: 1, length: 1, depth: 1, roof: true, omit: (0, -1, 0));
            var floorGrid = shallow.Volume.Single();
            var sample = new Vector3Int(floorGrid.Value.x / 10, 15, floorGrid.Value.z / 10);
            VoxelTerrain.Live[sample] = 255;
            try
            {
                SealedRoomChecks.RegisterConnectedRoom(shallow);
                Basin.Mix();
                var before = Litres(floorGrid);
                var x = floorGrid.Value.ToVector3().x;
                double crossing = (TideSchedule.HalfReach + x) / TideSchedule.CrestSpeed;
                TideSchedule.SetOceanFrame(new TideSchedule.Frame(100, 0, crossing - 20, 1200));
                Basin.Mix();
                check(before > 0 && Near(before, Litres(floorGrid)),
                    "a short tidal withdrawal stops a shallow seep without deleting trapped water");
            }
            finally { TideSchedule.SetOceanFrame(null); VoxelTerrain.Live.Remove(sample); }
        }
        finally { VoxelTerrain.CoastX = coast; }
    }
}

namespace MillersTide
{
    internal static class TidePersistence
    {
        internal static bool SeepageEnabled { get; private set; } = true;
        internal static void SetSeepage(bool enabled) => SeepageEnabled = enabled;
    }
}
