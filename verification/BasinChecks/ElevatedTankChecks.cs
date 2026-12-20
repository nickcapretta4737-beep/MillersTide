using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Util;
using MillersTide;
using Objects.Structures;

internal static partial class ElevatedTankChecks
{
    private const double InitialLitres = 7840d;
    private static Dictionary<WorldGrid, Atmosphere> Cells => AtmosphericsController.World.Atmospheres;
    private static bool Near(double first, double second) => Math.Abs(first - second) < 1e-5;
    private static double Litres(Atmosphere cell) => cell.TotalVolumeLiquids.Value;
    private static double Total() => Cells.Values.Sum(Litres);
    private static double Inside(Basin basin) => basin.Volume.Sum(grid => Litres(Cells[grid]));

    private static Atmosphere AddCell(WorldGrid grid, double litres)
    {
        var cell = new Atmosphere(GridController.World, 8000d, 350d * (1d - litres / 8000d), 280d) { WorldGrid = grid };
        TideSeawater.Add(ref cell.GasMixture, litres / (TideSeawater.MolarVolume * TideSeawater.WorldScale), new(280d));
        Cells.Add(grid, cell);
        return cell;
    }

    private static void RefreshLinks()
    {
        Span<Grid3> closed = stackalloc Grid3[6], open = stackalloc Grid3[6];
        foreach (var cell in Cells.Values)
            if (cell.Mode == AtmosphereHelper.AtmosphereMode.World)
                cell.GetOpenAirNeighbors(closed, open);
    }

    private static Basin Tank()
    {
        // One deep, 5 by 7, open to the sky. The rim sits 10 m above
        // the receiving floor. No room metadata, no active wave or ocean.
        var basin = new Basin(depth: 1, y: 39);
        basin.World.SparseOutdoorGrid = true;
        basin.World.GroundY = 280;
        foreach (var grid in basin.Volume)
            AddCell(grid, InitialLitres);
        RefreshLinks();
        Basin.Mix();
        return basin;
    }

    private static void WallBreak(Action<bool, string> check, bool damp, bool localAir = false)
    {
        var basin = Tank();
        var sill = basin.At(5, 0, 3);
        var lip = sill + Grid3.East;
        var donor = Cells[new WorldGrid(sill - Grid3.East)];
        var frame = basin.World.Get<Frame>(new WorldGrid(sill));
        check(!frame.CanAirPass && Cells.Count == 35 && Near(Inside(basin), InitialLitres * 35),
            "an open-topped elevated tank stays full behind welded frames");
        basin.World.RemoveFrame(sill);
        if (damp) AddCell(new WorldGrid(sill), 12d);
        if (localAir)
        {
            // Nearby machines can allocate dry exterior atmospheres without
            // providing a shelf under them. Neither should interrupt the fall.
            AddCell(new WorldGrid(lip), 0d);
            AddCell(new WorldGrid(lip - Grid3.Up), 0d);
        }
        RefreshLinks();
        check(basin.World.GetCell(sill) == null && basin.World.GetCell(lip) == null &&
            Cells.ContainsKey(new WorldGrid(lip)) == localAir && donor.OpenNeighbors.Contains(sill),
            "the missing frame is an open 2 m sill facing empty outdoor air");

        double initial = Total();
        double before = Inside(basin);
        double first = 0d, afterFiveSeconds = 0d;
        int crossed = 0, landed = 0;
        bool conserved = true, outward = false, landedAtStreamEnd = false;
        TideSpillStream? stream = null;
        int floor = lip.y - 100;
        for (int tick = 1; tick <= 20; tick++)
        {
            Basin.Mix();
            foreach (var spill in TideRoomWater.TakeSpills(basin.World) ?? [])
            {
                if (!spill.Landed || spill.Direction.x < .99f || stream.HasValue) continue;
                stream = spill;
                float landingX = spill.Lip.x + spill.Reach * spill.Direction.x;
                float landingZ = spill.Lip.z + spill.Reach * spill.Direction.z;
                landedAtStreamEnd = Cells.Values.Any(c => c.WorldGrid.Value.y == floor && Litres(c) > 0d &&
                    Math.Abs(c.WorldGrid.Value.x * .1f - landingX) < 1.01f &&
                    Math.Abs(c.WorldGrid.Value.z * .1f - landingZ) < 1.01f);
            }
            if (tick == 1)
            {
                first = before - Inside(basin);
                outward = donor.LiquidFlow.HasFlag(LiquidFlowDirection.RightFlowOut);
                var currents = TideRoomWater.TakeCurrents(basin.World);
                check(currents.Any(c => c.Grid == donor.WorldGrid.Value && c.Velocity.x > 0f) &&
                    currents.Any(c => c.Grid == basin.At(2, 0, 3) && c.Velocity.x > 0f),
                    "a missing frame pulls water from inside an unregistered tank toward its sill");
            }
            if (tick == 10) afterFiveSeconds = before - Inside(basin);
            if (crossed == 0 && Cells.Values.Any(c => c.WorldGrid.Value.x >= lip.x && Litres(c) >= 1d)) crossed = tick;
            if (landed == 0 && Cells.Values.Any(c => c.WorldGrid.Value.y == floor && Litres(c) >= 1d)) landed = tick;
            conserved &= Near(Total(), initial) && Cells.Values.All(c =>
                c.WorldGrid.Value.y >= floor && Litres(c) >= 0d && Litres(c) <= c.Volume.Value - Atmosphere.GetMinimumGasVolume(c.Mode).Value);
        }
        string opening = localAir ? "two local air cells" : damp ? "12 L on sill" : "dry sill";
        Console.WriteLine($"Elevated tank ({opening}), initial {before:F0} L, " +
            $"released {first:F1} L in 0.5 s and {afterFiveSeconds:F1} L in 5 s, crossed lip on tick {crossed}, " +
            $"reached lower floor on tick {landed}, {Cells.Count - basin.Volume.Count} exterior cells after 10 s.");
        check(first > InitialLitres * .3d && outward, "a missing wall frame starts a visible outward discharge on tick one");
        check(crossed is >= 1 and <= 3 && afterFiveSeconds > InitialLitres,
            "flow carries across the intact sill and drains more than the first cell within five seconds");
        check(landed >= crossed && landed is > 0 and <= 10, "a ten-metre fall reaches lower ground promptly");
        if (localAir)
            check(landed == 1 && stream.HasValue && Litres(Cells[new WorldGrid(lip)]) == 0d &&
                Litres(Cells[new WorldGrid(lip - Grid3.Up)]) == 0d,
                "the first tick arcs through two local air cells without leaving water suspended in them");
        if (stream is { } s)
            Console.WriteLine($"Spill lip {s.Lip}, direction {s.Direction}, depth {s.Depth}, distance {s.Distance}, " +
                $"reach {s.Reach}, width {s.Width}, strength {s.Strength}.");
        check(stream is { } jet && Math.Abs(jet.Direction.z) < .01f && Math.Abs(jet.Lip.z - sill.z * .1f) < .1f &&
            jet.Lip.y is >= 38f and <= 40.01f && jet.Width is > 0f and <= 2.01f && jet.Strength > 0f && jet.Depth > 0f,
            "the falling sheet starts on the correct sill and points out of the tank");
        check(stream is { } sheet && sheet.Reach > 0f && sheet.Lip.y - sheet.Distance is >= 27.99f and <= 30f &&
            landedAtStreamEnd, "the projected end of the sheet is the same lower cell that receives real water");
        check(conserved, "the entire fall conserves water, keeps gas headroom, and never enters the ground");
        double retained = Inside(basin);
        basin.World.AddFrame(sill, 2);
        for (int i = 0; i < 6; i++) Basin.Mix();
        check(Near(Inside(basin), retained), "a newly welded wall stops the outflow even before old neighbor links clear");
    }

    private static void RaisedDoor(Action<bool, string> check)
    {
        var basin = Tank();
        var sill = basin.At(5, 0, 3);
        var air = sill + Grid3.East;
        basin.World.RemoveFrame(sill);
        var door = basin.World.AddDoor(sill.Middle(air));
        RefreshLinks();
        var initial = Total();
        Basin.Mix();
        check(TideRoomWater.TakeSpills(basin.World)?.Any(s => s.Direction.x > .99f &&
            s.Landed && s.Distance > 8f && s.Reach > .1f) == true &&
            (!Cells.TryGetValue(new WorldGrid(air), out var c) || Litres(c) == 0d),
            "an open door over empty air throws a jet clear of the frame without a hanging cube");
        door.IsOpen = false;
        Basin.Mix();
        check(TideRoomWater.TakeSpills(basin.World) is not { Length: > 0 } && Near(initial, Total()),
            "closing a raised door ends the visible stream and keeps all water");
    }

    private static void FloorBreak(Action<bool, string> check)
    {
        var basin = Tank();
        var floor = basin.At(4, -1, 3);
        var face = floor.Middle(floor + Grid3.Up);
        basin.World.RemoveFrame(floor);
        RefreshLinks();
        double initial = Total();
        basin.World.TerrainFaces.Add(face);
        Basin.Mix();
        check(Cells.Count == 35 && Near(Inside(basin), initial) &&
            TideRoomWater.TakeSpills(basin.World) is not { Length: > 0 },
            "a voxel plug under the tank stops discharge and visible streams despite stale open links");
        basin.World.TerrainFaces.Remove(face);
        Basin.Mix();
        double first = initial - Inside(basin);
        check(first > InitialLitres * .5d && Near(Total(), initial), "a removed floor frame discharges immediately into empty air");
        var field = TideRoomWater.TakeCurrents(basin.World);
        check(field.All(c => Litres(Cells[new WorldGrid(c.Grid)]) > 25d) &&
            field.Any(c => c.Grid == floor + Grid3.Up - Grid3.East && c.Velocity.x > 0f),
            "a floor breach draws water sideways to the shaft and leaves emptied cells alone");
        for (int i = 0; i < 8; i++) Basin.Mix();
        check(Cells.Values.Any(c => c.WorldGrid.Value.y == 290 && Litres(c) > 1d) && Near(Total(), initial),
            "a floor breach drains through an initially unallocated shaft");
    }

    private static void Boundaries(Action<bool, string> check)
    {
        var basin = Tank();
        var gap = basin.At(5, 0, 3);
        basin.World.RemoveFrame(gap);
        var shared = AddCell(new WorldGrid(gap), 0d);
        shared.Mode = AtmosphereHelper.AtmosphereMode.Global;
        shared.OpenNeighbors.Add(gap - Grid3.East);
        RefreshLinks();
        Basin.Mix();
        check(Litres(shared) == 0d && Near(Inside(basin), InitialLitres * 35),
            "an open link to the shared atmosphere cannot absorb real water");

        // A broad outdoor plain must not turn into an ever-expanding
        // permanent field of tiny local atmospheres after one spill.
        Cells.Clear();
        AddCell(new WorldGrid(basin.At(20, -5, 20)), InitialLitres);
        RefreshLinks();
        for (int i = 0; i < 80; i++) Basin.Mix();
        int settled = Cells.Count;
        for (int i = 0; i < 80; i++) Basin.Mix();
        Console.WriteLine($"Flat-ground spill allocated {settled} local cells at 40 s and {Cells.Count} at 80 s.");
        check(Cells.Count == settled && settled <= 128 && Near(Total(), InitialLitres),
            "a finite outdoor spill stabilizes without unbounded allocation or water loss");
    }

    private static void ConcurrentDrops(Action<bool, string> check)
    {
        // Concurrent one-cell collectors have no player, room or door objects.
        // Force the per-tick work budget to service more than its first group.
        var basin = new Basin(y: 39);
        basin.World.SparseOutdoorGrid = true;
        basin.World.GroundY = 280;
        var tanks = new List<Atmosphere>();
        for (int x = 12; x < 44; x += 4)
        for (int z = 12; z < 44; z += 4)
        {
            var cell = basin.AddBox(x, z, 1, 1, 1, roof: false, omit: (0, -1, 0)).Single();
            tanks.Add(AddCell(cell, InitialLitres));
        }
        RefreshLinks();
        double before = Total();
        int first = 0;
        for (int i = 0; i < 40; i++)
        {
            Basin.Mix();
            if (i == 0) first = tanks.Count(c => Litres(c) < InitialLitres - 1d);
        }
        int served = tanks.Count(c => Litres(c) < InitialLitres - 1d);
        Console.WriteLine($"Simultaneous drops, {first} active on tick one, {served}/{tanks.Count} by tick 40, " +
            $"{Cells.Count} total local cells, liquid delta {Total() - before:F6} L.");
        check(first > 0 && served == tanks.Count, "simultaneous floor breaches all receive simulation time");
        check(Near(Total(), before) && Cells.Values.All(c => c.WorldGrid.Value.y >= 290),
            "concurrent drops preserve the full supply above solid terrain");
    }

    private static void SetSample(Atmosphere cell, double water, double polluted, double acid)
    {
        const double kelvin = 280d;
        cell.GasMixture.Water = new(Chemistry.GasType.Water, new(water), new(water * kelvin));
        cell.GasMixture.PollutedWater = new(Chemistry.GasType.PollutedWater, new(polluted), new(polluted * kelvin));
        cell.GasMixture.LiquidHydrochloricAcid = new(Chemistry.GasType.LiquidHydrochloricAcid, new(acid), new(acid * kelvin));
    }

    private static void TraceReceiver(Action<bool, string> check)
    {
        var basin = new Basin(y: 39);
        basin.World.SparseOutdoorGrid = true;
        basin.World.GroundY = 280;
        var source = basin.AddBox(14, 10, 1, 1, 1, roof: false, omit: (0, -1, 0)).Single();
        var floor = basin.At(14, -5, 10);
        foreach (var side in Grid3.Cardinal.Where(side => side.y == 0))
            basin.World.AddFrame(floor + side, 2);
        var from = AddCell(source, 7830d);
        var to = AddCell(new WorldGrid(floor), 7974d);
        SetSample(from, 870d, 7830d, .003d);
        SetSample(to, 886d, 7974d, .005d);
        RefreshLinks();
        double initial = Total();
        Basin.Mix();
        // Later rounds can overflow over the surrounding single wall.
        double acid = Cells.Values.Sum(c => c.GasMixture.LiquidHydrochloricAcid.Quantity.Value);
        double energy = Cells.Values.Sum(c => c.GasMixture.LiquidHydrochloricAcid.Energy.Value);
        check(to.GasMixture.LiquidHydrochloricAcid.Quantity.Value > .005d &&
            Math.Abs(acid - .008d) < 1e-10 && Near(energy, 280d * .008d),
            "a nearly full receiver gains trace acid and the overflow conserves all acid and energy");
        check(Near(Total(), initial) && Litres(to) <= to.Volume.Value - Atmosphere.GetMinimumGasVolume(to.Mode).Value,
            "a nearly full landing cell takes only the discharge that fits below its gas reserve");
    }

    private static Basin SavedGeometry(bool bareGround = false)
    {
        // Reproduce the actual elevated collector without a dependency on a
        // player save. Use layer-average water levels away from the opening.
        var basin = new Basin(x: 13, y: 51, z: -21, width: 6, length: 8, depth: 2, omit: (-1, 0, 4));
        basin.World.SparseOutdoorGrid = true;
        if (bareGround) basin.World.GroundY = 220;
        else
        {
            for (int x = 5; x <= 13; x += 2)
            for (int z = -21; z <= -9; z += 2)
                basin.World.AddFrame(new Grid3(x * 10, 210, z * 10), 2);
        }

        foreach (var grid in basin.Volume)
        {
            var cell = AddCell(grid, 0d);
            double moles = (grid.Value.y == 510 ? 8162d : 7393d) / .9d;
            SetSample(cell, moles * .1d, moles * .9d, .0008d);
        }
        // The adjacent donor and the occupied sill already contain trace
        // condensate. Both were excluded by the old pure-water requirement.
        SetSample(Cells[new WorldGrid(basin.At(0, 0, 4))], 893.8523148, 7964.519972, .003074914);
        SetSample(AddCell(new WorldGrid(basin.At(-1, 0, 4)), 0d), 764.2116066, 6808.486059, .000782557);
        RefreshLinks();
        return basin;
    }

    private static void CheckSaved(Basin basin, Action<bool, string> check)
    {
        double Water() => Cells.Values.Sum(c => c.GasMixture.Water.Quantity.Value);
        double Polluted() => Cells.Values.Sum(c => c.GasMixture.PollutedWater.Quantity.Value);
        double Acid() => Cells.Values.Sum(c => c.GasMixture.LiquidHydrochloricAcid.Quantity.Value);
        double Energy() => Cells.Values.Sum(c => c.GasMixture.Water.Energy.Value +
            c.GasMixture.PollutedWater.Energy.Value + c.GasMixture.LiquidHydrochloricAcid.Energy.Value);
        double Deck() => Cells.Values.Where(c => c.WorldGrid.Value.y == 230).Sum(Litres);
        double water = Water(), polluted = Polluted(), acid = Acid(), energy = Energy(), initial = Total();
        var donor = Cells[new WorldGrid(basin.At(0, 0, 4))];
        double before = Inside(basin);
        Basin.Mix();
        var spills = TideRoomWater.TakeSpills(basin.World);
        double first = Deck();
        check(donor.LiquidFlow.HasFlag(LiquidFlowDirection.LeftFlowOut) && Inside(basin) < before,
            "trace condensate on donor and sill permits westward discharge");
        check(first > 0d && spills?.Count(s => s.Landed && s.Direction.x < -.99f && s.Distance > 26f &&
            Math.Abs(s.Lip.z + 13f) < .1f && s.Lip.y - s.Distance is >= 21.99f and <= 24f) == 1,
            "three rounds at one opening publish a single 28 m jet landing on the steel deck");
        for (int i = 1; i < 10; i++) Basin.Mix();
        Console.WriteLine($"6×8 elevated tank, {initial:F1} L, deck received {first:F1} L on the first tick " +
            $"and holds {Deck():F1} L at 5 s. Liquid delta {Total() - initial:F6} L.");
        check(Deck() > first && Cells.Values.Any(c => c.WorldGrid.Value.y == 230 &&
            c.GasMixture.LiquidHydrochloricAcid.Quantity.Value > 0d),
            "the stream continues and carries trace condensate to the receiving surface");
        check(Near(initial, Total()) && Near(water, Water()) && Near(polluted, Polluted()) &&
            Math.Abs(acid - Acid()) < 1e-10 && Near(energy, Energy()),
            "water, polluted water, trace acid and liquid energy survive a long fall");
    }

    private static void SustainedFall(Action<bool, string> check, bool bareGround)
    {
        var basin = SavedGeometry(bareGround);
        // The solid plane blocks links without providing density samples.
        // Use that as the non-absorbing control for the live soil test.
        string surface = bareGround ? "Solid plane (control)" : "Wide deck";
        // Extend the steel support in all directions. Even a fast stream
        // has plenty of floor to spread over without reaching the edge.
        if (!bareGround)
        {
            for (int x = -55; x <= 73; x += 2)
            for (int z = -77; z <= 51; z += 2)
            {
                var pos = new Grid3(x * 10, 210, z * 10);
                if (basin.World.Get<Frame>(new WorldGrid(pos)) == null)
                    basin.World.AddFrame(pos, 2);
            }
        }
        int active = 0, startCount = Cells.Count;
        double initial = Total(), lastVolume = 0d, previousTime = 0d, highest = 22d;
        for (int tick = 1; tick <= 120; tick++)
        {
            Basin.Mix();
            if (TideRoomWater.TakeSpills(basin.World)?.Any(s => s.Landed && s.Lip.y >= 50f &&
                s.Direction.x < -.99f && Math.Abs(s.Lip.z + 13f) < .1f) == true) active++;
            double volume = 0d;
            foreach (var c in Cells.Values)
            {
                if (c.WorldGrid.Value.y >= 510 || Litres(c) < 1e-6) continue;
                volume += Litres(c);
                highest = Math.Max(highest, c.WorldGrid.Value.y * .1d - 1d + 2d * c.LiquidVolumeRatio);
            }
            if (tick is not (10 or 20 or 60 or 120)) continue;
            double time = tick * GameManager.GameTickSpeedSeconds;
            // At the former pace this exact collector released 153,326 L in 30 seconds.
            if (tick == 20)
                check(volume is > 150000d and < 157000d, $"{surface} receives 30 seconds of previous flow in 10 seconds");
            double rate = (volume - lastVolume) / (time - previousTime);
            Console.WriteLine($"{surface} {time:F0} s, {rate:F1} L/s interval, {initial - volume:F1} L left, " +
                $"{active}/{tick} active, {Cells.Count - startCount} outdoor cells, highest pool surface {highest:F3} m.");
            lastVolume = volume;
            previousTime = time;
        }
        check(Near(Total(), initial), $"{surface} conserves the total liquid supply over a minute");
        check(active >= 110 && lastVolume > InitialLitres * 10d,
            $"{surface} receives a steady stream throughout a minute");
        check(highest <= 24.01d, $"{surface} spreads the impact pool within a single layer");
        check(Cells.Count - startCount <= 450, $"{surface} keeps the exterior footprint within 450 cells");
    }

    private static void BusyWorld(Action<bool, string> check)
    {
        var basin = SavedGeometry(bareGround: true);
        // Put the breach behind several complete wet-cell budgets. The other
        // cells hold water but have no connections to a neighbor or the tank.
        var tank = Cells.ToArray();
        Cells.Clear();
        for (int x = 0; x < 48; x++)
        for (int z = 0; z < 48; z++)
            AddCell(new WorldGrid(1010 + x * 20, 390, 1010 + z * 20), 4000d);
        foreach (var entry in tank)
            Cells.Add(entry.Key, entry.Value);

        double initial = Total();
        int first = 0, active = 0, idle = 0, longestIdle = 0;
        for (int tick = 1; tick <= 45; tick++)
        {
            Basin.Mix();
            bool flowing = TideRoomWater.TakeSpills(basin.World)?.Any(s => s.Landed && s.Lip.y >= 50f &&
                s.Direction.x < -.99f && Math.Abs(s.Lip.z + 13f) < .1f) == true;
            if (flowing && first == 0) first = tick;
            if (tick <= 5) continue;
            if (flowing) active++;
            idle = flowing ? 0 : idle + 1;
            longestIdle = Math.Max(longestIdle, idle);
        }
        double received = Cells.Values.Where(c => c.WorldGrid.Value.y == 230).Sum(Litres);
        Console.WriteLine($"Busy world with 2,304 isolated wet cells, started tick {first}, {active}/40 active, " +
            $"longest gap {longestIdle} ticks, received {received:F1} L, liquid delta {Total() - initial:F6} L.");
        check(first is > 0 and <= 5, "a tank beyond several wet-cell budgets starts spilling within five ticks");
        check(active >= 36 && longestIdle <= 2 && received > InitialLitres * 3d,
            "an active spill keeps flowing for twenty seconds in a world with thousands of other wet cells");
        check(Near(Total(), initial), "busy-world scheduling preserves the total water supply");
    }

    private static void SettledRoom(Action<bool, string> check, int depth)
    {
        var basin = new Basin(width: 24, length: 32 / depth, depth: depth, y: 39, roof: true);
        basin.World.SparseOutdoorGrid = true;
        basin.World.GroundY = 280;
        basin.World.RoomController.NativeRooms.UnionWith(basin.Volume.Select(grid => grid.Value));
        foreach (var grid in basin.Volume) AddCell(grid, 7989.99d);
        RefreshLinks();
        var flow = new TideFloodFlow();
        double initial = Total();
        basin.World.VoxelProbes = 0;
        AtmosphericsController.World.LocalLookups = 0;
        foreach (var cell in Cells.Values) cell.VolumeReads = 0;
        var streams = flow.Step(AtmosphericsController.World, basin.World, null);
        check(AtmosphericsController.World.LocalLookups == Cells.Count && Cells.Values.All(c => c.VolumeReads == 1),
            $"a settled {depth}-layer room uses one lookup and weighted liquid calculation per cell");
        check(streams.Length == 0 && basin.World.VoxelProbes == 0 && Near(Inside(basin), initial),
            $"a settled {depth}-layer room of 768 cells needs no outlet voxel probes");

        basin.World.RemoveFrame(basin.At(4, -1, 3));
        RefreshLinks();
        streams = flow.Step(AtmosphericsController.World, basin.World, null);
        check(streams.Length > 0 && Inside(basin) < initial && Near(Total(), initial),
            $"a new floor opening drains the settled {depth}-layer room on the next tick");
    }

    internal static void Run(Action<bool, string> check)
    {
        SoilLanding(check);
        SettledRoom(check, 1);
        SettledRoom(check, 2);
        WallBreak(check, false);
        WallBreak(check, true);
        WallBreak(check, false, localAir: true);
        RaisedDoor(check);
        FloorBreak(check);
        Boundaries(check);
        ConcurrentDrops(check);
        TraceReceiver(check);
        CheckSaved(SavedGeometry(), check);
        SustainedFall(check, bareGround: false);
        SustainedFall(check, bareGround: true);
        FlatSoil(check);
        BusyWorld(check);
        StreamContinuity(check);
    }
}
