using Assets.Scripts.Objects.Electrical;
using MillersTide;
using UnityEngine;

internal static class WaveDamageChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var pool = OcclusionManager.AllThings.Items;
        var world = GridController.World;
        var wave = new WaveImpact();
        var center = new Vector3(1, 17, 1);
        TideSchedule.SetMoonDate(new(0, 0, 0, 1200), 0);
        long king = Enumerable.Range(20, 20).Single(p => TideSchedule.IsKingTide(p));
        long id = 0;

        T Place<T>(T part, string name, Vector3? at = null, string material = "ItemIronSheets") where T : Structure
        {
            part.ReferenceId = ++id;
            part.PrefabName = name;
            part.CenterPosition = part.ThingTransform.position = part.Position = at ?? center;
            part.ThingTransform.forward = Vector3.right;
            part.CurrentBuildState = new() { BlockAir = true };
            part.RepairTools = new() { ToolEntry2 = new() { PrefabName = material } };
            pool.Add(part);
            return part;
        }

        void Sweep(long pass, float start = -5, float end = 5) =>
            wave.Apply(Vector3.right, start, end, TideSchedule.SeaLevel, TideSchedule.HeightForPass(pass),
                TideSchedule.PressureForPass(pass), pass);

        var thin = Place(new Frame(), "StructureAAFLit71");
        thin.DamageState.MaxDamage = 444.41f;
        thin.RepairTools = null;
        var cap = Place(new Frame(), "StructureAAFSteel45");
        wave.BeginWave();
        Sweep(2, -5, 1);
        Sweep(2, 1, 5);
        check(thin.DamageState.Total == 20 && cap.DamageState.Total == 0,
            "thin steel takes 20 once at a shared sweep boundary, no repair entry required, ramp closure immune");
        pool.Clear();
        var stock = Place(new Frame(), "StructureFrameIron");
        stock.DamageState.MaxDamage = 444.41021728515625f;
        var cover = new Collider { layer = 1, Owner = new Wall() };
        Physics.FirstHit = (p, _, _) => p.y > center.y ? cover : null;
        wave.BeginWave();
        Sweep(2, -5, 1);
        Sweep(2, 1, 5);
        check(stock.DamageState.Total == stock.DamageState.MaxDamage / 2 && WaveImpact.IsIntactSeal(stock),
            "a partially exposed iron frame takes exactly half health once across a shared sweep boundary");
        Physics.FirstHit = null;
        wave.BeginWave();
        Sweep(4);
        check(stock.DamageState.Total == stock.DamageState.MaxDamage && !WaveImpact.IsIntactSeal(stock),
            "the second ordinary wave breaks an unmaintained stock frame with native fractional health");

        foreach (long pass in new[] { 2L, king })
        {
            pool.Clear();
            wave.BeginWave();
            float top = TideSchedule.SeaLevel + TideSchedule.HeightForPass(pass);
            var edge = new Vector3(1, top - .01f, 1);
            var frame = Place(new Frame(), "StructureFrameIron", edge);
            var ramp = Place(new Frame(), "StructureAAFIron01", edge);
            var steel = Place(new Frame(), "StructureAAFSteel26");
            var concrete = Place(new Frame(), "StructureAAFConcrete26");
            var reinforced = Place(new WallTransparent(), "StructureReinforcedWallPaddedWindow");
            reinforced.MaxPressureDelta = new(8000);
            var backed = Place(new Wall { BlockingGrids = [new(20, 170, 10)] }, "StructureWallIron04", new(2, 17, 1));
            world.Supports[new WorldGrid(center)] = steel;
            var walls = new List<Structure>();
            foreach (string suffix in new[] { "", "02", "03", "04" })
                walls.Add(Place(new Wall(), "StructureWallIron" + suffix, edge));
            walls.Add(Place(new WallTransparent(), "StructureCompositeWindowIron", edge, "ItemGlassSheets"));
            walls.Add(Place(new Wall(), "StructureAAFIron54", edge));
            foreach (int shape in new[] { 27, 35, 37, 58, 61, 65, 66, 73, 74 })
                walls.Add(Place(new Frame(), $"StructureAAFIron{shape}", edge));
            foreach (var panel in walls) panel.ThingTransform.forward = Vector3.up;
            var above = Place(new Wall(), "StructureWallIron", new(1, top, 1));
            Sweep(pass);
            float expected = pass == king ? 100 : 50;
            check(frame.DamageState.Total == expected && ramp.DamageState.Total == expected &&
                walls.All(w => w.DamageState.Total == 100 && !WaveImpact.IsIntactSeal(w)),
                $"pass {pass} takes {expected}% from frames and breaks all exposed stock and AAF iron wall variants near the crest");
            check(new Structure[] { above, backed, steel, concrete, reinforced }.All(p => p.DamageState.Total == 0),
                $"pass {pass} preserves backing, steel, concrete, reinforced shells and parts above the crest");
            world.Supports.Clear();
        }

        pool.Clear();
        wave.BeginWave();
        var window = Place(new WallTransparent(), "StructureCompositeWindowIron", new(2, 17, 1), "ItemGlassSheets");
        var apc = Place(new AreaPowerControl(), "StructureAreaPowerControl", new(3, 17, 1));
        world.RoomController.Sealed[new WorldGrid(apc.Position)] = new();
        AtmosphericsController.World.Cells[new WorldGrid(center)] = new() { Volume = new(8000) };
        var pane = new Collider { layer = 1, Owner = window };
        Physics.FirstHit = (p, _, _) => p.x > 2 ? pane : null;
        Sweep(1);
        check(apc.IsBeingDestroyed && wave.CaptureState().PendingBreaches.Length == 1,
            "an iron window breaks before the downstream device is evaluated and queues one room breach");
        Physics.FirstHit = null;
        world.RoomController.Sealed.Clear();
        AtmosphericsController.World.Cells.Remove(new WorldGrid(center));
        OnServer.Destroyed.Clear();

        pool.Clear();
        wave.BeginWave();
        var cladding = Place(new Cladding(), "StructureCompositeCladdingPanel");
        var glass = Place(new WallTransparent(), "StructureWallWindow", material: "ItemGlassSheets");
        // All of these AAF face walls can inherit the stock iron wall's repair entry.
        var otherWalls = new[] { "Steel", "Lit", "Unlit", "TintedGlass", "StelliteGlass", "Concrete" }
            .Select(material => Place(new Wall(), "StructureAAF" + material + "54")).ToArray();
        Sweep(king);
        check(Mathf.Approximately(cladding.DamageState.Total, 54f) && Mathf.Approximately(glass.DamageState.Total, 90f) &&
            otherWalls.Take(3).All(w => w.DamageState.Total == 20) &&
            otherWalls.Skip(3).All(w => w.DamageState.Total > 0 && w.DamageState.Total < 100),
            "King Tide scales pressure and damage ceiling once, without mistaking other AAF finishes for iron");
        var door = new Door { CenterPosition = new(-800, 17, 1) };
        check(WaveImpact.OutsideSweep(door, Vector3.right, 0, 2, 228, true) &&
            !WaveImpact.OutsideSweep(door, Vector3.right, 0, 2, 318, true, tailReach: TideSchedule.TailReachForPass(king)),
            "the longer King Tide wake keeps late door openings in the search");

        pool.Clear();
        wave.BeginWave();
        var cell = new WorldGrid(center);
        TideRoomWater.Held[cell] = 16;
        TideRoomWater.Surface[cell] = 18;
        var printer = Place(new Autolathe(), "StructureAutolathe");
        var rocketPrinter = Place(new RocketManufactory(), "StructureRocketManufactory");
        foreach (Structure machine in pool)
        {
            machine.BuildStates = [new()];
            machine.IsStructureCompleted = true;
            machine.GridBounds = new() { _gridsSmall = [default] };
        }
        rocketPrinter.DamageState.Total = 80;
        world.Devices[cell.Value] = new(printer, rocketPrinter);
        Sweep(king, 3, 4);
        Sweep(king, 4, 5);
        check(printer.DamageState.Total == 37.5f && rocketPrinter.DamageState.Total == 95 &&
            ((long[])wave.CaptureState().FloodDamagedPrinterIds).Length == 2,
            "King Tide flood damage applies once per printer and keeps a worn rocket printer repairable");
        world.Devices.Clear();
        TideRoomWater.Held.Clear();
        TideRoomWater.Surface.Clear();
        pool.Clear();
        TideSchedule.SetOceanFrame(null);
    }
}
