using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Structures;
using Assets.Scripts.Util;
using MillersTide;
using TerrainSystem;

internal static class ExposureChecks
{
    private static double Litres(WorldGrid cell) =>
        AtmosphericsController.World.Atmospheres[cell].TotalVolumeLiquids.ToDouble();

    private static WorldGrid RoomCell(Basin basin)
    {
        var cell = new WorldGrid(basin.At(0, 0, 0));
        RoomController.World.NativeRooms.UnionWith([cell.Value]);
        AtmosphericsController.World.CloneGlobalAtmosphere(cell, false);
        Basin.Mix();
        return cell;
    }

    internal static void Run(Action<bool, string> check)
    {
        double now = 0;
        var basin = new Basin(y: 15, panels: true);
        var cell = RoomCell(basin);
        Grid3 outside = cell.Value + Grid3.East;
        Grid3 face = cell.Value.Middle(outside);
        var panel = new Wall
        {
            ReferenceId = 101, GridController = basin.World, CenterPosition = face.ToVector3(), BlockingGrids = [face]
        };
        basin.World.AssignFace(face, panel);
        OcclusionManager.AllThings.Panels = [panel];

        void Tick(bool corrosion = false, bool mix = true, double passage = -200d)
        {
            basin.Wave.AdvanceWaterExposure(new TideSchedule.Frame(now++, 0, passage, 1200d), corrosion);
            if (mix) Basin.Mix();
        }

        Tick();
        Tick(true);
        try
        {
            TideClimate.Update(true, 50, 0, 1200);
            var ice = Enumerable.Range(0, 30)
                .Select(_ => new PureIce { GasType = Assets.Scripts.Atmospherics.Chemistry.GasType.PollutedWater }).ToArray();
            ice[2].GasType = Assets.Scripts.Atmospherics.Chemistry.GasType.Water;
            ice[3].GasType = Assets.Scripts.Atmospherics.Chemistry.GasType.Steam;
            OcclusionManager.AllThings.Panels = ice;
            Tick();
            check(!basin.Water.Winter.TryReserve(), "30 loose stacks across clean, polluted and steam ice stop new outdoor ice");
            ice[0].ParentSlot = new();
            ice[1].GasType = Assets.Scripts.Atmospherics.Chemistry.GasType.LiquidOxygen;
            Tick();
            check(basin.Water.Winter.TryReserve() && basin.Water.Winter.TryReserve(),
                "stored and non-water ice do not consume the loose stack allowance");
        }
        finally
        {
            TideClimate.Reset();
            OcclusionManager.AllThings.Panels = [panel];
        }
        panel.DamageState.Total = 49f;
        Tick(true);
        check(Litres(cell) == 0 && panel.DamageState.Total == 49f,
            "an airtight shell resists corrosion and stays dry below the leak threshold");
        panel.DamageState.Total = 75f;
        Tick();
        Basin.Mix();
        check(Math.Abs(Litres(cell) - 18d) < 1e-6 && basin.Dry,
            "a damaged wall admits one finite dose without enabling corrosion or whole-room wave flooding");
        check(basin.Water.Winter.Supplied(cell), "ice guard protects an active inlet between finite leak doses");
        check(TideRoomWater.TakeSurges(basin.World) == null, "a finite structural leak produces no surge animation");
        check(TideRoomWater.TakeLeaks(basin.World) is [{ Id: 101, Stage: 1, RateLitersPerSecond: 18d } source] &&
            source.Face == face.ToVector3() && source.Direction == -UnityEngine.Vector3.right &&
            TideRoomWater.TakeLeaks(basin.World) == null, "one measured wall leak facing into the room");
        Tick(mix: false);
        panel.DamageState.Total = 0f;
        Basin.Mix();
        check(TideRoomWater.TakeLeaks(basin.World) is { Length: 0 }, "a repair cancels pending feedback");
        check(!basin.Water.Winter.Supplied(cell), "a repaired wall releases the retained liquid for native freezing");
        Tick();
        check(Math.Abs(Litres(cell) - 18d) < 1e-6, "a repair cancels even a pending dose and leaves existing water in place");
        panel.DamageState.Total = 90f;
        TideTerrainShelter.Locked = true;
        Tick(true);
        TideTerrainShelter.Locked = false;
        basin.World.TerrainFaces.Add(face);
        Tick();
        basin.World.TerrainFaces.Clear();
        RoomController.World.NativeRooms.UnionWith([outside]);
        Tick();
        RoomController.World.NativeRooms.Remove(outside);
        basin.World.AssignFace(face, new Wall { GridController = basin.World });
        Tick();
        check(Math.Abs(Litres(cell) - 18d) < 1e-6, "terrain, an interior partition and a backing pane each prevent leaks");

        basin = new Basin(y: 15);
        cell = RoomCell(basin);
        var frame = basin.World.AddFrame(cell.Value + Grid3.East, 2);
        frame.ReferenceId = 102;
        OcclusionManager.AllThings.Panels = [frame];
        frame.DamageState.Total = 50f;
        Tick();
        Tick(true);
        check(Math.Abs(Litres(cell) - 6d) < 1e-6 && frame.DamageState.Total == 50f,
            "a damaged sealed frame leaks only when a room and seawater share its open sides");
        check(TideRoomWater.TakeLeaks(basin.World) is [{ Id: 102, Stage: 0 } frameLeak] &&
            frameLeak.Face == cell.Value.Middle(cell.Value + Grid3.East).ToVector3() &&
            frameLeak.Direction == -UnityEngine.Vector3.right, "frame outlet uses inside face, not exterior inlet");
        frame.BuildStage = 0;
        frame.DamageState.Total = 0;
        Tick();
        TideTerrainShelter.Locked = true;
        Tick(true);
        TideTerrainShelter.Locked = false;
        NetworkManager.IsClient = true;
        Tick(true);
        NetworkManager.IsClient = false;
        RoomController.World.NativeRooms.UnionWith([cell.Value + Grid3.East]);
        Tick(true);
        RoomController.World.NativeRooms.Remove(cell.Value + Grid3.East);
        check(frame.DamageState.Total == 0f, "default-off, terrain lock, remote clients and sealed interiors prevent corrosion");
        Tick(true);
        float iron = frame.DamageState.Total;
        frame.DamageState.Total = 0;
        frame.RepairTools.PrefabName = "ItemSteelSheets";
        Tick(true);
        float steel = frame.DamageState.Total;
        frame.DamageState.Total = 0;
        frame.CustomColor = new Swatch();
        Tick(true);
        check(iron > 0 && steel == iron * 0.5f && frame.DamageState.Total == steel * 0.25f,
            "unsealed submerged iron corrodes twice as fast as steel, paint quarters the rate");
        frame.DamageState.Total = 0;
        frame.RepairTools.PrefabName = "ItemGlassSheets";
        Tick(true);
        check(frame.DamageState.Total == 0, "other repair materials do not corrode");

        basin = new Basin(y: 65, panels: true);
        cell = RoomCell(basin);
        face = cell.Value.Middle(cell.Value - Grid3.East);
        var door = basin.World.AddDoor(face);
        door.IsOpen = false;
        door.DamageState.Total = 75f;
        OcclusionManager.AllThings.Panels = [door];
        Tick();
        Tick();
        double passage = (TideSchedule.HalfReach + face.ToVector3().x + 25d) / 46d;
        basin.Wave.Shielded = (_, _, _) => true;
        Tick(passage: passage);
        basin.Wave.Shielded = null;
        Tick(passage: passage);
        check(TideRoomWater.TakeLeaks(basin.World) is [{ } doorLeak] && doorLeak.Id == door.ReferenceId &&
            doorLeak.Direction == UnityEngine.Vector3.right, "exposed crest starts the door leak");
        Tick(passage: passage + 9d);
        check(TideRoomWater.TakeLeaks(basin.World) is { Length: 0 }, "low wake stops the door leak");
        check(Math.Abs(Litres(cell) - 18d) < 1e-6,
            "above sea level a damaged door leaks only under an exposed crest, never under the low wake");

        basin = new Basin(y: 27, panels: true);
        cell = RoomCell(basin);
        face = cell.Value.Middle(cell.Value - Grid3.East);
        door = basin.World.AddDoor(face);
        door.IsOpen = false;
        door.DamageState.Total = 96f;
        OcclusionManager.AllThings.Panels = [door];
        double late = (TideSchedule.HalfReach + face.ToVector3().x + 600d) / TideSchedule.CrestSpeed;
        Tick();
        Tick(passage: late);
        check(Litres(cell) == 0d, "normal wake no longer reaches a door 600 m behind the crest");
        try
        {
            var lateFrame = new TideSchedule.Frame(now, 0, late, 1200d);
            for (int seed = 0; seed < 64 && !TideSchedule.IsKingTide(0); seed++)
                TideSchedule.SetMoonDate(lateFrame, 21, seed);
            Tick(passage: late);
            check(Litres(cell) > 0d && TideRoomWater.TakeLeaks(basin.World) is [{ Stage: 3 }],
                "King Tide's longer falling profile still feeds the same door at 600 m");
            Tick(passage: late + 10d);
            check(TideRoomWater.TakeLeaks(basin.World) is { Length: 0 },
                "receding King Tide stops the indicator before the tail passes");
        }
        finally { TideSchedule.SetOceanFrame(null); }

        basin = new Basin(y: 65);
        frame = basin.World.AddFrame(basin.At(0, 0, 0), 0);
        OcclusionManager.AllThings.Panels = [frame];
        passage = (TideSchedule.HalfReach + frame.CenterPosition.x + 25d) / 46d;
        Tick();
        frame.DamageState.Total = 10f;
        foreach (int shape in new[] { 1, 25, 26, 62, 63, 64, 74 })
        {
            frame.PrefabName = $"StructureAAFConcrete{shape:D2}";
            for (int stage = 0; stage <= 2; stage++)
            {
                frame.BuildStage = stage;
                check(!WaveImpact.CanTakeWaveHit(frame), $"concrete frame {shape} immune at stage {stage}");
                Tick(true, passage: passage);
            }
        }
        check(frame.DamageState.Total == 10f, "the crest neither corrodes concrete frames nor repairs old damage");
        check(WaveImpact.CanTakeWaveHit(new Wall { PrefabName = "StructureAAFConcrete54" }),
            "the separate concrete wall keeps its own damage rules");
        frame.BuildStage = 0;
        frame.RepairTools.PrefabName = "ItemSteelSheets";
        foreach (string prefab in new[] { "StructureFrame", "StructureAAFSteel26", "StructureAAFLit26", "StructureAAFUnlit62",
                     "StructureAAFSteel01", "StructureAAFLit28", "StructureAAFUnlit70", "StructureAAFSteel51",
                     "StructureAAFSteel39", "StructureAAFSteel40", "StructureAAFLit42", "StructureAAFUnlit43",
                     "StructureAAFSteel44", "StructureAAFSteel45", "StructureAAFSteel47", "StructureAAFLit48",
                     "StructureAAFSteel49", "StructureAAFUnlit50", "StructureAAFSteel56", "StructureAAFLit57" })
        {
            frame.PrefabName = prefab;
            for (int stage = 0; stage < 2; stage++)
            {
                frame.BuildStage = stage;
                check(!WaveImpact.CanTakeWaveHit(frame) && WaveImpact.IsFloodShellPart(frame),
                    $"{prefab} survives the wave and registers an opening at stage {stage}");
                Tick(true, passage: passage);
            }
        }
        check(frame.DamageState.Total == 10f, "optional corrosion preserves existing wear on open steel frames");
        frame.PrefabName = "StructureAAFUnlit71";
        Tick(true, passage: passage);
        check(frame.DamageState.Total == 10f && WaveImpact.CanTakeWaveHit(frame),
            "thin steel remains a wave target without taking extra corrosion damage during the same wave");
        check(WaveImpact.CanTakeWaveHit(new Wall { PrefabName = "StructureAAFSteel54" }),
            "face-mounted steel walls retain their own pressure rules");
        foreach (string prefab in new[] { "StructureAAFIron26", "StructureFrameIron", "StructureAAFTintedGlass26",
                     "StructureAAFStelliteGlass26", "StructureUnknownFrame", null })
        {
            frame.PrefabName = prefab;
            check(WaveImpact.CanTakeWaveHit(frame) && !WaveImpact.IsFloodShellPart(frame),
                $"{prefab ?? "unnamed frame"} gets no steel immunity or steel opening from repair tools");
        }
        frame.PrefabName = "StructureFrameIron";
        frame.RepairTools.PrefabName = "ItemIronSheets";
        Tick(true, passage: passage);
        check(frame.DamageState.Total > 10f, "the same crest still corrodes exposed iron when enabled");

        basin = new Basin(y: 17, panels: true);
        cell = RoomCell(basin);
        basin.World.AddDoor(cell.Value.Middle(cell.Value + Grid3.East));
        AtmosphericsController.World.Atmospheres[cell].OpenNeighbors.Add(cell.Value + Grid3.East);
        double crossing = (TideSchedule.HalfReach + cell.Value.ToVector3().x) / 46d;
        try
        {
            TideSchedule.SetOceanFrame(new TideSchedule.Frame(100, 0, crossing - 20, 1200));
            Basin.Mix();
            check(Litres(cell) == 0, "drawdown exposes an open doorway even without a room rebuild");
            TideSchedule.SetOceanFrame(new TideSchedule.Frame(117.5, 0, crossing - 2.5, 1200));
            Basin.Mix();
            check(Litres(cell) is > 0d and < 900d, "a shallow opening meters incoming water over several ticks");
            for (int i = 0; i < 8; i++) Basin.Mix();
            check(Litres(cell) is > 900d and < 1100d, "the rising ocean supplies only the submerged fraction of a cell");
            TideSchedule.SetOceanFrame(null);
            for (int i = 0; i < 3; i++) Basin.Mix();
            check(Litres(cell) > 7900d, "the same open doorway refills when the sea returns");
        }
        finally { TideSchedule.SetOceanFrame(null); }
        DryFaces(check);
        VentedShaft(check);
    }

    private static void DryFaces(Action<bool, string> check)
    {
        var basin = new Basin(y: 17, panels: true);
        var room = RoomCell(basin);
        const int count = 2048;
        var parts = new Structure[count];
        for (int i = 0; i < count; i += 2)
        {
            Grid3 center = basin.At(i % 64 + 10, 1, i / 64);
            parts[i] = basin.World.AddFrame(center, 2);
            var door = basin.World.AddDoor(center.Middle(center + Grid3.East));
            door.IsOpen = false;
            parts[i + 1] = door;
            door.DamageState.Total = parts[i].DamageState.Total = 75f;
        }
        OcclusionManager.AllThings.Panels = parts;
        void Tick(double now, double passage) =>
            basin.Wave.AdvanceWaterExposure(new TideSchedule.Frame(now, 0, passage, 1200), false);
        TideTerrainShelter.Probes = 0;
        Tick(0, -200);
        Tick(1, -199);
        Tick(2, 1);
        check(TideTerrainShelter.Probes == 0,
            $"no terrain tests for {count} damaged dry frames and doors between waves or ahead of the front ({TideTerrainShelter.Probes} probes)");

        Grid3 face = room.Value.Middle(room.Value + Grid3.East);
        var tall = basin.World.AddDoor(face + Grid3.Up + Grid3.Up, face + Grid3.Up, face);
        tall.IsOpen = false;
        tall.DamageState.Total = 75f;
        OcclusionManager.AllThings.Panels = [tall];
        Tick(3, -200);
        Basin.Mix();
        check(TideTerrainShelter.Probes == 1 && Math.Abs(Litres(room) - 18d) < 1e-6,
            "a multi-cell door above sea level still leaks through its lower submerged face");
        check(TideRoomWater.TakeLeaks(basin.World) is [{ } leak] && leak.Face == face.ToVector3(),
            "multi-cell door effect comes from the actual submerged aperture");
        basin.World.SolidCells.Add(room.Value);
        Tick(4, -200);
        Basin.Mix();
        check(TideRoomWater.TakeLeaks(basin.World) is { Length: 0 },
            "blocked receiving cells produce no phantom water or sound");

        basin = new Basin(y: 19, panels: true);
        room = RoomCell(basin);
        Grid3 core = room.Value - Grid3.East;
        basin.World.AssignFace(room.Value.Middle(core), null);
        var frame = basin.World.AddFrame(core, 2);
        frame.DamageState.Total = 75f;
        OcclusionManager.AllThings.Panels = [frame];
        Tick(4, -200);
        Tick(5, (TideSchedule.HalfReach + core.ToVector3().x - 0.5d) / TideSchedule.CrestSpeed);
        Basin.Mix();
        check(Math.Abs(Litres(room) - 18d) < 1e-6,
            "a frame leaks when the crest reaches its outer face before its center");
    }

    private static void VentedShaft(Action<bool, string> check)
    {
        var basin = new Basin(y: 15, panels: true);
        WorldGrid room = RoomCell(basin);
        Grid3 shaft = room.Value + Grid3.East;
        Grid3 partition = room.Value.Middle(shaft);
        var panel = new Wall
        {
            GridController = basin.World, CenterPosition = partition.ToVector3(), BlockingGrids = [partition]
        };
        panel.DamageState.Total = 75f;
        basin.World.AssignFace(partition, panel);
        var underground = basin.World.AddFrame(room.Value, 0);
        var stair = basin.World.AddFrame(shaft, 0);
        var surface = basin.World.AddFrame(new Grid3(shaft.x, 310, shaft.z), 0);
        var plateFace = shaft.Middle(shaft + Grid3.North);
        var plate = new Wall
        {
            GridController = basin.World, CenterPosition = plateFace.ToVector3(), BlockingGrids = [plateFace],
            Unsealed = true
        };
        basin.World.AssignFace(plateFace, plate);
        OcclusionManager.AllThings.Panels = [surface, underground, stair, panel, plate];

        // The stairwell is open straight up through excavated land. Its only
        // route to the natural sea below 18 m crosses a gate on the upper level.
        VoxelTerrain.CoastX = 294;
        Grid3 gateFace = basin.At(2, 1, 0).Middle(basin.At(3, 1, 0));
        for (int y = 0; y <= 1; y++)
        for (int z = 0; z < 7; z++)
        {
            Grid3 face = basin.At(2, y, z).Middle(basin.At(3, y, z));
            if (face != gateFace) basin.World.TerrainFaces.Add(face);
        }
        var gate = basin.World.AddDoor(gateFace);
        gate.IsOpen = false;
        double crossing = (TideSchedule.HalfReach + shaft.ToVector3().x) / 46d;
        int now = 0;
        void Tick(double passage = -200)
        {
            basin.Wave.AdvanceWaterExposure(new TideSchedule.Frame(now++, 0, passage, 1200d), true);
            Basin.Mix();
        }

        try
        {
            Tick();
            Tick();
            Tick(crossing + 0.5);
            check(surface.DamageState.Total > 0f && underground.DamageState.Total == 0f &&
                stair.DamageState.Total == 0f && plate.DamageState.Total == 0f && Litres(room) == 0d,
                "exposed surface equipment on the same grid leaves a dry, vented mine and neighboring room protected");
            gate.IsOpen = true;
            Tick(crossing - 3.5d);
            check(stair.DamageState.Total == 0f && Litres(room) == 0d,
                "a tunnel whose sill rises above the withdrawn sea cannot supply the lower shaft");
            VoxelTerrain.RoofHeight = 1900f;
            Tick();
            float loss = stair.DamageState.Total;
            check(loss > 0f && plate.DamageState.Total > 0f && underground.DamageState.Total == 0f &&
                Math.Abs(Litres(room) - 18d) < 1e-6,
                "an underwater route around a corner reaches open sea even under an orbital asteroid");
            VoxelTerrain.RoofHeight = 32f;
            Tick();
            VoxelTerrain.RoofHeight = null;
            gate.IsOpen = false;
            Tick();
            check(stair.DamageState.Total == loss && Math.Abs(Litres(room) - 18d) < 1e-6,
                "an overhead terrain barrier or a newly closed gate cuts off the exterior route on the next sample");
            var outside = new WorldGrid(shaft);
            var local = AtmosphericsController.World.CloneGlobalAtmosphere(outside, false);
            double litresPerMole = TideSeawater.MolarVolume * TideSeawater.WorldScale;
            local.GasMixture = TideSeawater.Create(100d / litresPerMole);
            Tick();
            check(stair.DamageState.Total == loss, "saltwater below the contact point does not wet the frame");
            local.GasMixture = TideSeawater.Create(6000d / litresPerMole);
            Tick();
            check(stair.DamageState.Total > loss && Math.Abs(Litres(room) - 18d) < 1e-6,
                "actual residual seawater can corrode the frame without acting as an unlimited leak source");
            basin.Wave.PublishFloodForTest(outside);
            Tick();
            check(Math.Abs(Litres(room) - 36d) < 1e-6,
                "actual wave floodwater reaching the damaged partition supplies a leak in the shaft");
        }
        finally
        {
            VoxelTerrain.RoofHeight = null;
            VoxelTerrain.CoastX = int.MinValue;
        }
    }
}
