using MillersTide;
using UnityEngine;

internal static class WallSupportChecks
{
    private const string Thin = "StructureWallPaddedWindowThin";
    private const string Padded = "StructureWallPaddedWindow";
    private const string Solid = "StructureWall";
    private const string CompositeShutter = "StructureCompositeWindowShutter";
    private const string StandaloneShutter = "StructureWindowShutter";
    private const string Connector = "StructureCompositeWindowShutterConnector";
    private const string Controller = "StructureCompositeWindowShutterController";

    internal static void Run()
    {
        var world = GridController.World;
        var pool = OcclusionManager.AllThings.Items;
        var wave = new WaveImpact();
        long id = 0;
        void Reset()
        {
            pool.Clear();
            world.Faces.Clear();
            world.Supports.Clear();
            world.RoomController.Sealed.Clear();
            wave.BeginWave();
        }
        void Crest(bool reverse = false)
        {
            wave.BeginWave();
            wave.Apply(reverse ? Vector3.left : Vector3.right, -200, 200, 18, 210, 360, reverse ? 2 : 1);
        }
        void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        // A saved pair at (-152, 183, -507) has the same anchor but distinct bounds centers.
        var face = new Grid3(-1520, 1830, -5070);
        Structure Panel(Grid3 grid, Vector3 normal, string prefab, bool sealedPane = true)
        {
            Structure panel = prefab switch
            {
                Solid or Connector => new Wall(),
                StandaloneShutter => new Door(),
                _ => new WallTransparent()
            };
            panel.PrefabName = prefab;
            panel.ReferenceId = ++id;
            panel.BlockingGrids = [grid];
            panel.ThingTransform.forward = normal;
            panel.ThingTransform.position = panel.Position = grid.ToVector3();
            panel.CenterPosition = panel.Position + normal * (prefab == Thin ? 0.09910429f : 0.12324957f);
            panel.CurrentBuildStateIndex = sealedPane ? 2 : 1;
            panel.CanAirPass = !sealedPane;
            panel.CurrentBuildState = new() { BlockAir = sealedPane };
            panel.MaxPressureDelta = new(300);
            panel.RepairTools = new();
            if (!world.Faces.TryGetValue(grid, out var structures))
                world.Faces.Add(grid, structures = []);
            structures.Add(panel);
            pool.Add(panel);
            return panel;
        }

        foreach (string outer in new[] { Thin, Padded })
        foreach (string inner in new[] { Thin, Padded, "StructureReinforcedWallPaddedWindowThin", "StructureReinforcedWallPaddedWindow" })
        {
            Reset();
            var a = Panel(face, Vector3.right, outer);
            var b = Panel(face, new(-1, 0, 0.00002f), inner);
            a.DamageState.Total = 17;
            Crest();
            Crest(reverse: true);
            Check(a.DamageState.Total == 17 && b.DamageState.Total == 0, $"paired {outer} and {inner}");
            world.Faces[face].Remove(b);
            pool.Remove(b);
            Crest();
            Check(a.DamageState.Total > 17, "a removed pane must immediately stop supporting the other");
        }

        foreach (string kind in new[] { "ordinary glass", "unfinished", "same side", "other face", "broken", "cursor", "destroying", "lethal damage" })
        {
            Reset();
            var a = Panel(face, Vector3.right, Thin);
            var b = Panel(kind == "other face" ? new Grid3(-1520, 1830, -5050) : face,
                kind == "same side" ? Vector3.right : Vector3.left,
                kind == "ordinary glass" ? "StructureWallWindow" : Padded, kind != "unfinished");
            b.IsBroken = kind == "broken";
            b.IsCursor = kind == "cursor";
            b.IsBeingDestroyed = kind == "destroying";
            if (kind == "lethal damage") b.DamageState.Total = b.DamageState.MaxDamage;
            Crest(reverse: true);
            Check(a.DamageState.Total > 0, $"no paired protection from {kind}");
        }
        Console.WriteLine("PASS double padded glass in both directions, removal and invalid second panes");

        // An inward iron window does not give an outward shutter the paired padded-pane exemption.
        // The synthetic scene has no raycast colliders, so only assert damage on the exposed side.
        var windowFace = new Grid3(20, 210, 10);
        foreach (bool reverse in new[] { false, true })
        foreach (string prefab in new[] { CompositeShutter, StandaloneShutter })
        {
            Reset();
            Vector3 outward = reverse ? Vector3.right : Vector3.left;
            var shutter = Panel(windowFace, outward, prefab);
            Panel(windowFace, -outward, "StructureCompositeWindowIron");
            world.RoomController.Sealed[new WorldGrid(windowFace.ToVector3() - outward)] = new();
            Crest(reverse);
            Check(shutter.DamageState.Total > 0, $"exposed closed {prefab}, reverse={reverse}");
        }

        Reset();
        var door = Panel(windowFace, Vector3.left, StandaloneShutter);
        door.CanAirPass = true;
        Crest();
        Check(door.DamageState.Total == 0, "open standalone shutter follows the open-door rule");
        door.CanAirPass = false;
        Crest();
        Check(door.DamageState.Total > 0, "closing the same standalone shutter restores pressure damage");

        Reset();
        var connector = Panel(windowFace, Vector3.left, Connector);
        // The controller is a device outside the set of utilities targeted by a crest.
        var controller = new Structure { PrefabName = Controller, ReferenceId = ++id, CenterPosition = new(1, 21, 3) };
        pool.Add(controller);
        Crest();
        Check(connector.DamageState.Total > 0, "exposed shutter connector takes wall damage");
        Check(pool.Contains(controller) && !controller.IsBeingDestroyed && controller.DamageState.Total == 0,
            "exposed shutter controller survives the direct crest");

        foreach (string prefab in new[] { CompositeShutter, StandaloneShutter, Connector })
        {
            Reset();
            var panel = Panel(windowFace, Vector3.left, prefab);
            var inside = new WorldGrid(windowFace.ToVector3() + Vector3.right);
            var outside = new WorldGrid(windowFace.ToVector3() + Vector3.left);
            world.RoomController.Sealed[inside] = new();
            world.RoomController.Sealed[outside] = new();
            Crest();
            Check(panel.DamageState.Total == 0, $"sealed rooms on both sides protect {prefab}");
            world.RoomController.Sealed.Remove(outside);
            if (panel is Wall)
            {
                world.Supports.Add(inside, new Frame { PrefabName = "StructureFrame" });
                Crest();
                Check(panel.DamageState.Total == 0, $"direct steel backing protects {prefab}");
                world.Supports.Remove(inside);
            }
            Crest();
            Check(panel.DamageState.Total > 0, $"removing cover exposes {prefab}");
        }
        Console.WriteLine("PASS closed outward shutters, open standalone shutter, connector, controller, rooms and steel backing");

        foreach (var (grid, normal) in new[] { (face, Vector3.right), (new Grid3(170, 150, -160), Vector3.back),
                     (new Grid3(10, 200, 10), Vector3.up) })
        foreach (int sign in new[] { -1, 1 })
        foreach (string name in new[] { "StructureFrame", "StructureFrameIron", "StructureAAFSteel26",
                     "StructureAAFLit26", "StructureAAFUnlit26", "StructureAAFIron26", "StructureAAFConcrete26" })
        {
            Reset();
            var wall = Panel(grid, normal, Solid);
            var frame = new Frame { PrefabName = name, CanAirPass = true };
            world.Supports.Add(new WorldGrid(grid.ToVector3() + normal * sign), frame);
            Crest();
            frame.CanAirPass = false;
            Crest(reverse: true);
            Check(wall.DamageState.Total == 0, $"intact backing {name} {normal} {sign}");
            frame.IsBroken = true;
            Crest();
            Check(wall.DamageState.Total > 0, $"a broken {name} must stop protecting its wall");
        }
        foreach (string kind in new[] { "edge", "gap", "partial", "cursor", "destroying", "lethal damage" })
        {
            Reset();
            var wall = Panel(face, Vector3.right, Solid);
            var frame = new Frame
            {
                PrefabName = kind == "partial" ? "StructureAAFSteel02" : "StructureFrame",
                IsCursor = kind == "cursor", IsBeingDestroyed = kind == "destroying"
            };
            if (kind == "lethal damage") frame.DamageState.Total = frame.DamageState.MaxDamage;
            var center = face.ToVector3() + Vector3.right;
            if (kind == "edge") center += Vector3.up * 2;
            if (kind == "gap") center += Vector3.right * 2;
            world.Supports.Add(new WorldGrid(center), frame);
            Crest();
            Check(wall.DamageState.Total > 0, $"no support from {kind}");
        }
        Reset();
        Console.WriteLine("PASS direct steel, iron and concrete backing on six faces, frame failure, seams and gaps");

        // Fixture from AAF 1.5.5 COMPATIBILITY.json. All 71 steel IDs still load,
        // but only the 53 visible profiles have lit and unlit variants.
        int profiles = 0, immuneProfiles = 0, stages = 0, immuneStages = 0;
        TideSchedule.SetMoonDate(new(0, 0, 0, 1200), 0);
        long king = Enumerable.Range(20, 20).Single(p => TideSchedule.IsKingTide(p));
        foreach (string stock in new[] { "StructureFrame", "StructureFrameSide", "StructureFrameCorner", "StructureFrameCornerCut" })
            CheckProfile(stock, shape: 0, stock == "StructureFrame" ? 4 : 1);
        for (int shape = 1; shape <= 74; shape++)
        {
            if (shape is 17 or 20 or 22) continue;
            int bodyStages = shape == 54 ? 2 : 4;
            CheckProfile($"StructureAAFSteel{shape:D2}", shape, bodyStages);
            if (shape is >= 2 and <= 6 or 16 or 18 or 19 or 23 or 31 or 33 or 34 or >= 37 and <= 40 or 47 or 49)
                continue;
            CheckProfile($"StructureAAFLit{shape:D2}", shape, bodyStages + 2);
            CheckProfile($"StructureAAFUnlit{shape:D2}", shape, bodyStages + 2);
        }
        Check(profiles == 181 && immuneProfiles == 121 && stages == 921 && immuneStages == 607, "steel profile fixture coverage");
        Console.WriteLine($"PASS {immuneProfiles} protected steel profiles ({immuneStages} stages), {profiles - immuneProfiles} thin profiles at 20 points, {stages} stages in ordinary and reverse King Tides");
        TideSchedule.SetOceanFrame(null);
        foreach (int shape in Enumerable.Range(1, 74).Where(IsStructuralBody))
            CheckProfile($"StructureAAFIron{shape:D2}", shape, 4, iron: true);
        Check(profiles == 209 && immuneProfiles == 121, "iron counterparts must take exposed wave damage");
        Reset();
        OnServer.Destroyed.Clear();
        Console.WriteLine("PASS all 28 exposed iron counterparts, including open and sealed APC cover checks");

        static bool IsStructuralBody(int shape) => shape is
            26 or 62 or 63 or 25 or 64 or 51 or 52 or 46 or 59 or  // supports and stairs
            1 or 53 or 28 or 69 or 70 or 9 or 30 or 60 or          // stairs & ramps kit, excluding end cap
            7 or 11 or 10 or 32 or                                 // curved ramps
            2 or 3 or 4 or 5 or 6 or 23 or 33;                     // legacy models

        void CheckProfile(string name, int shape, int stageCount, bool iron = false)
        {
            // List the thin catalogue independently from the production body list.
            bool thin = shape is 12 or 13 or 14 or 24 or 27 or 29 or 35 or 36 or 54 or
                55 or 58 or 61 or 65 or 66 or 67 or 68 or 71 or 72 or 73 or 74;
            bool immune = !iron && !thin;
            profiles++;
            if (immune) immuneProfiles++;
            for (int stage = 0; stage < stageCount; stage++)
            {
                Reset();
                stages++;
                if (immune) immuneStages++;
                Structure part;
                if (shape == 54)
                {
                    part = Panel(windowFace, Vector3.left, Solid);
                    ((Wall)part).WallMaterialType = Wall.WallMaterial.Metal;
                }
                else
                {
                    part = new Frame { ReferenceId = ++id, CenterPosition = new(1, 21, 1) };
                    part.ThingTransform.position = part.Position = part.CenterPosition;
                    pool.Add(part);
                }
                part.PrefabName = name;
                part.RepairTools = new() { ToolEntry2 = new() { PrefabName = iron ? "ItemIronSheets" : "ItemSteelSheets" } };
                if (shape is not (0 or 26)) part.MaxPressureDelta = new(10000);
                part.CurrentBuildStateIndex = stage;
                part.CurrentBuildState = new() { BlockAir = stage >= (shape == 54 ? 1 : 2) };
                // These AAF pieces seal individual faces but leave an open cell.
                part.CanAirPass = !part.CurrentBuildState.BlockAir ||
                    shape is 1 or 2 or 5 or 6 or 7 or 23 or 24 or 28 or 32 or 33 or 51 or 52 or 53 or 62 or 68;
                if (!iron) part.DamageState.MaxDamage = 237f;
                float wear = immune ? 236f : 17f;
                part.DamageState.Total = wear;
                if (immune && stage < 2)
                {
                    // The protection must work on a bare skeleton, without a
                    // repair material or an airtight build state to identify it.
                    if (stage == 0) part.RepairTools = null;
                    Check(!WaveImpact.CanTakeWaveHit(part) && !WaveImpact.IsIntactSeal(part),
                        $"{name} stage {stage} must be immune but permeable");
                }

                AreaPowerControl apc = null;
                if (name is "StructureFrame" or "StructureAAFSteel26" or "StructureAAFLit26" or
                    "StructureAAFUnlit62" or "StructureAAFSteel51" or "StructureAAFSteel01" or
                    "StructureAAFLit28" or "StructureAAFUnlit70")
                {
                    var collider = new Collider { layer = 1, Owner = part };
                    Physics.FirstHit = (p, ray, _) => p.x > 2 && ray == Vector3.left ? collider : null;
                    apc = new AreaPowerControl
                    {
                        ReferenceId = ++id, PrefabName = "StructureAreaPowerControl", CenterPosition = new(3, 21, 1)
                    };
                    pool.Add(apc);
                }
                Crest();
                Physics.FirstHit = null;
                Check(immune ? !part.IsBeingDestroyed && part.DamageState.Total == wear :
                    iron ? part.DamageState.Total == wear + 50f : part.DamageState.Total == wear + 20f,
                    $"{name} stage {stage} expected immunity={immune}, damage {wear} to {part.DamageState.Total}");
                if (apc != null)
                    Check(apc.IsBeingDestroyed == part.CanAirPass, $"{name} stage {stage} APC requires an airtight seal");
                if (iron) continue;
                Check(WaveImpact.HasSteelWaveRule(part), $"Missing pressure rule for {name}");
                wave.BeginWave();
                wave.Apply(Vector3.left, -200, 200, TideSchedule.SeaLevel, TideSchedule.HeightForPass(king),
                    TideSchedule.PressureForPass(king), king);
                Check(!part.IsBeingDestroyed && part.DamageState.Total == wear + (thin ? 40f : 0f),
                    $"Reverse King Tide on {name} stage {stage} damage {part.DamageState.Total}");
            }
        }
    }
}
