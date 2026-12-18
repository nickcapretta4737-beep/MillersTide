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

        // Fixture from AAF 1.5.4 COMPATIBILITY.json. All 71 steel IDs still load,
        // but only the 53 visible profiles have lit and unlit variants.
        int profiles = 0, immuneProfiles = 0, stages = 0;
        foreach (string stock in new[] { "StructureFrame", "StructureFrameSide", "StructureFrameCorner", "StructureFrameCornerCut" })
            CheckSteel(stock, shape: 0, stock == "StructureFrame" ? 4 : 1);
        for (int shape = 1; shape <= 74; shape++)
        {
            if (shape is 17 or 20 or 22) continue;
            int bodyStages = shape == 54 ? 2 : 4;
            CheckSteel($"StructureAAFSteel{shape:D2}", shape, bodyStages);
            if (shape is >= 2 and <= 6 or 16 or 18 or 19 or 23 or 31 or 33 or 34 or >= 37 and <= 40 or 47 or 49)
                continue;
            CheckSteel($"StructureAAFLit{shape:D2}", shape, bodyStages + 2);
            CheckSteel($"StructureAAFUnlit{shape:D2}", shape, bodyStages + 2);
        }
        Check(profiles == 181 && immuneProfiles == 33 && stages == 921, "steel profile fixture coverage");
        Reset();
        OnServer.Destroyed.Clear();
        Console.WriteLine($"PASS {profiles} steel profiles over {stages} construction stages, including open and sealed APC cover");

        void CheckSteel(string name, int shape, int stageCount)
        {
            // Shape zero denotes stock frames. AAF's Frames & Supports and metal
            // stairs/landings resist the crest. Test other profiles without backing.
            bool immune = shape is 0 or 25 or 26 or 62 or 63 or 64 or 23 or 33 or 46 or 51 or 52 or 59;
            profiles++;
            if (immune) immuneProfiles++;
            for (int stage = 0; stage < stageCount; stage++)
            {
                Reset();
                stages++;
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
                part.RepairTools = new() { ToolEntry2 = new() { PrefabName = "ItemSteelSheets" } };
                if (shape is not (0 or 26)) part.MaxPressureDelta = new(10000);
                part.CurrentBuildStateIndex = stage;
                part.CurrentBuildState = new() { BlockAir = stage >= (shape == 54 ? 1 : 2) };
                // These AAF pieces seal individual faces but leave an open cell.
                part.CanAirPass = !part.CurrentBuildState.BlockAir ||
                    shape is 1 or 2 or 5 or 6 or 7 or 23 or 24 or 28 or 32 or 33 or 51 or 52 or 53 or 62 or 68;
                float wear = immune ? 99f : 17f;
                part.DamageState.Total = wear;

                AreaPowerControl apc = null;
                if (name is "StructureFrame" or "StructureAAFSteel26" or "StructureAAFLit26" or
                    "StructureAAFUnlit62" or "StructureAAFSteel51")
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
                Check(immune ? !part.IsBeingDestroyed && part.DamageState.Total == wear : part.DamageState.Total > wear,
                    $"{name} stage {stage} expected immunity={immune}, damage {wear} to {part.DamageState.Total}");
                if (apc != null)
                    Check(apc.IsBeingDestroyed == part.CanAirPass, $"{name} stage {stage} APC requires an airtight seal");
            }
        }
    }
}
