using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Util;
using MillersTide;

internal static partial class ElevatedTankChecks
{
    private static readonly WorldGrid WestSill = new(110, 510, -130);
    private static readonly WorldGrid WestDeck = new(90, 230, -130);

    private static bool WestJet(TideSpillStream stream) =>
        stream.Landed && stream.Direction.x < -.99f && stream.Lip.y >= 50f &&
        Math.Abs(stream.Lip.x - 10f) < .15f && Math.Abs(stream.Lip.z + 13f) < .1f;

    // Represent a parcel moved by the game's own liquid mixing before the
    // postfix. Move existing liquid and displace air instead of adding water.
    private static double NativePulse(Atmosphere source, Atmosphere target)
    {
        double litres = Math.Min(.1d * Litres(source), Math.Max(0d, 7989.99d - Litres(target)));
        if (litres == 0d) return 0d;
        var water = source.GasMixture.Remove(new(source.GasMixture.GetTotalMolesLiquids.Value * litres / Litres(source)),
            AtmosphereHelper.MatterState.Liquid);
        var air = target.GasMixture.Remove(new(target.GasMixture.GetTotalMolesGasses.Value * litres / target.GetGasVolume().Value),
            AtmosphereHelper.MatterState.Gas);
        source.GasMixture.Add(air);
        target.GasMixture.Add(water);
        source.UpdateCache();
        target.UpdateCache();
        return litres;
    }

    private static void IntermittentMix(Action<bool, string> check, int y)
    {
        var basin = SavedGeometry();
        var source = Cells[WestSill];
        var exterior = AddCell(new WorldGrid(90, y, -130), 0d);
        RefreshLinks();
        double initial = Total(), largest = 0d;
        bool conserved = true;
        string jets = "";
        int pulses = 0;
        for (int tick = 1; tick <= 20; tick++)
        {
            if (tick % 2 == 0)
            {
                double pulse = NativePulse(source, exterior);
                if (pulse > 25d) pulses++;
                largest = Math.Max(largest, pulse);
            }
            Basin.Mix();
            var spills = TideRoomWater.TakeSpills(basin.World) ?? [];
            jets += spills.Any(s => WestJet(s) && s.Lip.y - s.Distance is >= 21.99f and <= 24.01f)
                ? "+" : spills.Any(WestJet) ? "s" : "-";
            conserved &= Near(initial, Total());
        }
        double received = Cells.Values.Where(c => c.WorldGrid.Value.y == 230).Sum(Litres);
        Console.WriteLine($"Native pulses at {y * .1:F0} m, {pulses} above 25 L, peak {largest:F1} L, " +
            $"jets {jets} (+ deck, s short, - absent), {received:F1} L on deck, {Total() - initial:F6} L delta.");
        check(conserved, $"alternating parcels at {y * .1:F0} m conserve water every tick");
        check(pulses == 10 && jets.All(c => c == '+') && received > InitialLitres * 2d,
            $"a wet unsupported cell at {y * .1:F0} m never interrupts or shortens the 28 m jet");
    }

    private static void FreshAirCell(Action<bool, string> check, int y)
    {
        // The native neighbor job runs before the game creates a local copy
        // of global air. Replacing that dry copy every second emulates the
        // passive atmosphere being pruned and then allocated again.
        var basin = SavedGeometry(bareGround: true);
        var door = basin.World.AddDoor(new Grid3(100, 510, -130));
        var grid = new WorldGrid(90, y, -130);
        double initial = Total();
        bool conserved = true, stopped = true, dry = true;
        string pattern = "";
        for (int tick = 1; tick <= 16; tick++)
        {
            bool closed = tick is 7 or 8;
            door.IsOpen = true;
            RefreshLinks();
            if (tick % 2 == 1)
            {
                if (Cells.TryGetValue(grid, out var previous) && Litres(previous) > 0d)
                    dry = false;
                else
                {
                    Cells.Remove(grid);
                    AddCell(grid, 0d);
                }
            }
            // Switch after refresh so a stale open face must be rejected.
            door.IsOpen = !closed;
            double remained = Inside(basin) + Litres(Cells[WestSill]);
            Basin.Mix();
            var jets = TideRoomWater.TakeSpills(basin.World) ?? [];
            pattern += jets.Any(s => WestJet(s) && s.Lip.y - s.Distance is >= 21.99f and <= 24.01f) ? "+" : "-";
            if (closed) stopped &= !jets.Any(WestJet) && Near(Inside(basin) + Litres(Cells[WestSill]), remained);
            dry &= Litres(Cells[grid]) == 0d;
            conserved &= Near(initial, Total());
        }
        Console.WriteLine($"Fresh dry clone at {y * .1:F0} m, jets {pattern} (door closed ticks 7–8).");
        check(stopped && conserved && dry, $"a closing door stops on the same tick despite fresh air at {y * .1:F0} m");
        check(pattern == "++++++--++++++++", $"the jet survives alternating fresh air at {y * .1:F0} m and restarts immediately");
    }

    private static void FreshEndpoints(Action<bool, string> check)
    {
        var basin = SavedGeometry();
        var sill = Cells[WestSill];
        var landing = AddCell(WestDeck, 0d);
        double initial = Total();
        string pattern = "";
        bool conserved = true;
        for (int tick = 1; tick <= 16; tick++)
        {
            RefreshLinks();
            // The very first landing starts empty and becomes wet. Keep its
            // water intact when emulating a late neighbor refresh thereafter.
            if (tick % 2 == 1)
            {
                sill.OpenNeighbors.Clear();
                landing.OpenNeighbors.Clear();
                sill.ClosedNeighbors.Clear();
                landing.ClosedNeighbors.Clear();
            }
            Basin.Mix();
            var jets = TideRoomWater.TakeSpills(basin.World) ?? [];
            pattern += jets.Any(s => WestJet(s) && s.Lip.y - s.Distance is >= 21.99f and <= 24.01f) ? "+" : "-";
            conserved &= Near(initial, Total());
        }
        Console.WriteLine($"Alternating empty neighbor lists at the wet sill and landing, jets {pattern}.");
        check(pattern == "++++++++++++++++" && Litres(landing) > 25d,
            "a wet exterior sill and landing with empty neighbor buffers keep flowing every tick");
        check(conserved, "refreshing missing endpoint links conserves the tank supply");
    }

    private static void PendingShaft(Action<bool, string> check)
    {
        var basin = SavedGeometry();
        var pending = new WorldGrid(90, 370, -130);
        var air = AddCell(pending, 0d);
        var deck = AddCell(WestDeck, 0d);
        double initial = Total();
        AtmosphericEventInstance.Pending.Add(pending);
        try
        {
            Basin.Mix();
            check(air.OpenNeighbors.Count == 0 && Litres(deck) == 0d &&
                Near(Inside(basin) + Litres(Cells[WestSill]), initial) &&
                !(TideRoomWater.TakeSpills(basin.World) ?? []).Any(WestJet),
                "a pending atmosphere change in the shaft blocks both the jet and liquid transfer");
        }
        finally { AtmosphericEventInstance.Pending.Remove(pending); }
        Basin.Mix();
        check((TideRoomWater.TakeSpills(basin.World) ?? []).Any(WestJet) && Litres(deck) > 25d && Near(Total(), initial),
            "the first tick after the shaft event clears restores discharge into the empty landing");
    }

    private static void CheckedShaft(Action<bool, string> check)
    {
        var basin = SavedGeometry();
        var air = AddCell(new WorldGrid(90, 370, -130), 0d);
        double initial = Total();
        // The worker has already classified the entire cell as closed. Its
        // result must be respected even before the grid reflects that edit.
        foreach (var direction in Grid3.Cardinal)
            air.ClosedNeighbors.Add(air.WorldGrid.Value + direction);
        Basin.Mix();
        check(air.OpenNeighbors.Count == 0 && Near(Inside(basin) + Litres(Cells[WestSill]), initial) &&
            !(TideRoomWater.TakeSpills(basin.World) ?? []).Any(WestJet),
            "an evaluated, fully closed shaft cell is never mistaken for an uninitialized neighbor buffer");
    }

    private static void FullReceiver(Action<bool, string> check)
    {
        var basin = SavedGeometry();
        var pool = AddCell(WestDeck, 7989.99d);
        // Keep the raised pool contained for all three rounds. A lone
        // ring at deck height now overflows the sides within one tick.
        foreach (var side in Grid3.Cardinal.Where(d => d.y == 0))
        {
            basin.World.AddFrame(WestDeck.Value + side, 2);
            basin.World.AddFrame(WestDeck.Value + side + Grid3.Up, 2);
            basin.World.AddFrame(WestDeck.Value + side + Grid3.Up + Grid3.Up, 2);
        }
        RefreshLinks();
        double initial = Total();
        Basin.Mix();
        var jets = TideRoomWater.TakeSpills(basin.World) ?? [];
        check(jets.Any(s => WestJet(s) && s.Lip.y - s.Distance is >= 24f and <= 26f) &&
            Cells.TryGetValue(new WorldGrid(WestDeck.Value + Grid3.Up), out var above) && Litres(above) > 25d,
            "a full walled-in receiving cell backs the jet up onto the real pool surface");
        check(Near(initial, Total()) && Near(7989.99d, Litres(pool)) &&
            Cells.Values.All(c => c.WorldGrid.Value.y >= 230),
            "the backed-up jet neither overfills the pool nor crosses the deck");
    }

    private static void ClosedHatch(Action<bool, string> check)
    {
        var basin = SavedGeometry();
        var top = new Grid3(90, 370, -130);
        var hatch = basin.World.AddDoor(top.Middle(top - Grid3.Up));
        // A hatch in open air allows the water to fall AROUND the panel.
        // Isolate the shaft so a downward leak has no alternate path.
        foreach (var side in Grid3.Cardinal.Where(d => d.y == 0))
        {
            basin.World.AddFrame(top + side, 2);
            basin.World.AddFrame(top + side + Grid3.Up, 2);
        }
        var residue = AddCell(new WorldGrid(90, 430, -130), 0d);
        AddCell(new WorldGrid(top), 0d);
        RefreshLinks();
        double initial = Total();
        hatch.IsOpen = false;
        NativePulse(Cells[WestSill], residue);
        Basin.Mix();
        var jets = TideRoomWater.TakeSpills(basin.World) ?? [];
        check(Near(initial, Total()) && Cells.Values.All(c => c.WorldGrid.Value.y >= top.y || Litres(c) == 0d),
            "no water crosses a closed hatch with stale open links");
        var onHatch = Cells[new WorldGrid(top)];
        double surface = 36d + 2d * onHatch.LiquidVolumeRatio;
        if (Cells.TryGetValue(new WorldGrid(top + Grid3.Up), out var raised))
            surface = 38d + 2d * raised.LiquidVolumeRatio;
        check(jets.Any(s => WestJet(s) && Math.Abs(s.Lip.y - s.Distance - surface) < .01d) &&
            Litres(onHatch) > 25d,
            "a wet shaft terminates the jet at the water level above the actual shut hatch");
    }

    private static void StreamContinuity(Action<bool, string> check)
    {
        IntermittentMix(check, 510);
        IntermittentMix(check, 370);
        FreshAirCell(check, 510);
        FreshAirCell(check, 370);
        FreshEndpoints(check);
        PendingShaft(check);
        CheckedShaft(check);
        FullReceiver(check);
        ClosedHatch(check);
    }
}
