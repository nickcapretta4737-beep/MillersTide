using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using MillersTide;
using static Assets.Scripts.Atmospherics.Chemistry.GasType;
using Mode = Assets.Scripts.Atmospherics.AtmosphereHelper.AtmosphereMode;

internal static class RoomClearChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var basin = new Basin(roof: true);
        var water = basin.Water;
        var air = AtmosphericsController.World;
        var rooms = basin.World.RoomController.RoomLookup;
        var room = new Room();
        Atmosphere Wet(int x, int dy = 0, GridController world = null)
        {
            var grid = new WorldGrid(basin.At(x, dy, 0));
            rooms[grid.Value] = room;
            var cell = new Atmosphere(world ?? basin.World, 8000d, 340d, 280d) { WorldGrid = grid };
            TideSeawater.Add(ref cell.GasMixture, 10d, new(290d));
            return air.Atmospheres[grid] = cell;
        }

        var mixed = Wet(0);
        mixed.GasMixture.Gas = new(Steam, new(3d), new(1100d));
        mixed.GasMixture.LiquidOxygen = new(LiquidOxygen, new(3d), new(260d));
        mixed.GasMixture.LiquidHydrochloricAcid = new(LiquidHydrochloricAcid, new(7d), new(1700d));
        var before = mixed.GasMixture;
        var trace = Wet(1);
        trace.GasMixture.PollutedWater.Clear();
        var nitrogen = trace.GasMixture.Gas;
        var lower = Wet(2, -7);
        lower.GasMixture.Water.Clear();
        rooms[lower.WorldGrid.Value] = new Room();
        var dry = Wet(3);
        TideSoil.ClearWater(ref dry.GasMixture);
        rooms[basin.At(4, 0, 0)] = room; // No local atmosphere.

        Wet(10).Mode = Mode.Thing;
        Wet(11).Mode = Mode.Network;
        Wet(12).Mode = Mode.Global;
        Wet(13).BeingDestroyed = true;
        Wet(14).AtmosLifeState = AtmosLifeState.MarkedForRemoval;
        basin.World.Crew.Add(Wet(15).WorldGrid.Value);
        rooms[Wet(16).WorldGrid.Value] = new Room { IsDeletionCandidate = true };
        var opened = Wet(17);
        Wet(18, world: new());
        var excluded = air.Atmospheres.Values.Except([mixed, trace, lower, dry]).ToArray();
        var samples = excluded.Select(c => c.GasMixture).ToArray();
        int count = air.Atmospheres.Count;
        check(water.QueueRoomClear() && !water.QueueRoomClear() && !water.TryTakeClearReport(out _) &&
            mixed.GasMixture.Equals(before), "a duplicate cleanup is rejected and the command thread leaves room water alone");
        NetworkManager.IsClient = true;
        try { Basin.Mix(); }
        finally { NetworkManager.IsClient = false; }
        WorldManager.CurrentWorldId = "Other";
        try { Basin.Mix(); }
        finally { WorldManager.CurrentWorldId = TidePlugin.WorldId; }
        check(!water.TryTakeClearReport(out _) && mixed.GasMixture.Equals(before),
            "clients and other maps cannot apply a queued room cleanup");

        Basin.Mix(() => rooms.Remove(opened.WorldGrid.Value));
        check(mixed.GasMixture.Water.Quantity == MoleQuantity.Zero && mixed.GasMixture.PollutedWater.Quantity == MoleQuantity.Zero &&
            mixed.GasMixture.Gas == before.Gas && mixed.GasMixture.LiquidOxygen == before.LiquidOxygen &&
            mixed.GasMixture.LiquidHydrochloricAcid == before.LiquidHydrochloricAcid &&
            mixed.CacheUpdates == 1 && mixed.CachedLitres == mixed.TotalVolumeLiquids.Value,
            "room cleanup preserves steam, other liquids and their energy and publishes the new volume");
        check(trace.GasMixture.Gas == nitrogen && trace.CachedLitres == 0 && lower.CachedLitres == 0 &&
            trace.CacheUpdates == 1 && lower.CacheUpdates == 1 && dry.CacheUpdates == 0 && air.Atmospheres.Count == count,
            "clean traces above sea level and polluted water below are cleared without creating or refreshing dry cells");
        check(excluded.All(c => c.CacheUpdates == 0) && samples.SequenceEqual(excluded.Select(c => c.GasMixture)),
            "storage, pipes, global air, invalid cells, vehicles, newly exposed outdoors and other grids stay untouched");
        check(water.TryTakeClearReport(out var report) && report.Contains("2 rooms") && report.Contains("3 cells") &&
            !water.TryTakeClearReport(out _), "cleanup reports only affected rooms and cells once");
        water.QueueRoomClear();
        Basin.Mix();
        check(water.TryTakeClearReport(out report) && report.Contains("No loose water") && mixed.CacheUpdates == 1,
            "a second cleanup reports no loose room water and leaves other liquids alone");

        water.QueueRoomClear();
        var flood = new Basin(width: 1, length: 1, depth: 1);
        SealedRoomChecks.RegisterConnectedRoom(flood);
        var grid = flood.Volume.Single();
        var source = AtmosphericsController.World.Atmospheres[grid];
        TideSeawater.Add(ref source.GasMixture, 10d, new(290d));
        water.ApplyRoomClear(AtmosphericsController.World, flood.World);
        check(source.TotalVolumeLiquids.Value > 0 && water.TryTakeClearReport(out report) && report.Contains("cancelled"),
            "an old request cannot drain another save on the same map");
        source.OpenNeighbors.Add(grid.Value + Grid3.Up);
        flood.Water.Publish(flood.World, flood.Volume);
        flood.Water.QueueRoomClear();
        Basin.Mix();
        check(source.CacheUpdates == 2 && source.CachedLitres == 0, "room cleanup runs after the active wave supplies water");
        Basin.Mix();
        check(source.CachedLitres > 0 && flood.Water.TryTakeClearReport(out report) && report.Contains("1 room (1 cell)"),
            "a live breach refills next tick even before the console reads the cleanup report");
        flood.Water.QueueRoomClear();
        flood.Water.ResetSession();
        Basin.Mix();
        check(source.CachedLitres > 0 && !flood.Water.TryTakeClearReport(out _) && flood.Water.QueueRoomClear(),
            "session reset discards queued work and accepts a new request");
        Basin.Mix();
        flood.Water.ResetSession();
        check(!flood.Water.TryTakeClearReport(out _), "a completed cleanup report cannot leak into the next world");
    }
}
