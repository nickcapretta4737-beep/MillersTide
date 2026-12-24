using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Motherboards;
using MillersTide;
using Objects.Electrical;
using Objects.Structures;
using Objects.Rockets;
using TerrainSystem;
using UnityEngine;

internal static class BuriedEquipmentChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var pool = OcclusionManager.AllThings.Items;
        var terrain = VoxelTerrain.Density;
        var edits = VoxelTerrain.Octree.Edits;
        void Clear()
        {
            pool.Clear();
            OnServer.Destroyed.Clear();
            GridController.World.RoomController.Sealed.Clear();
            TideRoomWater.Held.Clear();
            TideRoomWater.Surface.Clear();
            terrain.Clear();
            edits.Clear();
        }

        // Two metres of rock on all six sides. No registered room or
        // collider can supply shelter. All coordinates are lattice indices.
        void Chamber()
        {
            for (int x = -14; x < 14; x++)
            for (int y = 0; y < 8; y++)
            for (int z = -16; z < -2; z++)
                if (x < -12 || x >= 12 || y < 2 || y >= 6 || z < -14 || z >= -4)
                    terrain[new(x, y, z)] = 255;
        }

        T Place<T>(T part, string name, Vector3 point) where T : Thing
        {
            part.ReferenceId = 1000 + pool.Count;
            part.PrefabName = name;
            part.CenterPosition = part.Position = part.ThingTransform.position = point;
            pool.Add(part);
            return part;
        }

        Thing[] Equipment(Func<int, Vector3> at, Vector3 boardPosition)
        {
            var console = Place(new Computer(), "StructureConsole", at(-5));
            // A slotted board has a stale transform. Only the computer's
            // coordinates determine which side of the rock the board is on.
            var board = Place(new RocketMotherboard(), "MotherboardRockets", boardPosition);
            new Slot(console).Insert(board);
            return
            [
                Place(new RocketTower(), "StructureRocketTower", at(-9)),
                board,
                Place(new Transformer(), "StructureTransformerSmall", at(-1)),
                Place(new LandingPadTile(), "Landingpad_StraightPiece01", at(1)),
                Place(new Item(), "ItemKitPipe", at(3)),
                Place(new RocketPayload(), "DynamicOrbitalLaunchMountPayload", at(7))
            ];
        }

        void CheckGroup(Thing[] group, bool exposed, string message)
        {
            var mismatches = group.Where(t => t.IsBeingDestroyed != exposed ||
                t is RocketMotherboard board && (board.ParentSlot == null) != exposed)
                .Select(t => t.PrefabName).ToArray();
            check(mismatches.Length == 0, mismatches.Length == 0
                ? message : $"{message} (unexpected state for {string.Join(", ", mismatches)})");
        }

        foreach (Vector3 normal in new[] { Vector3.left, Vector3.right })
        {
            Clear();
            var wave = new WaveImpact();
            void Pass(int pass)
            {
                wave.BeginWave();
                wave.Apply(normal, -16, 16, 18, 210, 360, pass);
            }

            Chamber();
            var packed = Equipment(TerrainShelterChecks.BuriedAt, new(-5, 3, 15));
            var enclosed = Equipment(x => new(x, 3, -9), new(-5, 3, 15));
            var exposed = Equipment(x => new(x, 3, 15), new(-5, 3, -9));
            // The bottom two metres of the chamber are empty below this
            // mount. Only the enclosing rock, not its foundation, can save it.
            var suspended = Place(new LaunchMount(), "StructureLaunchMount", new(1, 5, -9));
            suspended.CenterPosition += new Vector3(0, .67113f, 0);
            Pass(1);
            string direction = normal == Vector3.right ? "+X" : "-X";
            CheckGroup(exposed, true,
                $"{direction} exposed tower, slotted rocket board, transformer, trader pad, kit and orbital payload are lost");
            CheckGroup(packed, false,
                $"{direction} packed rock shelters hardware, slotted electronics and loose objects");
            CheckGroup(enclosed, false,
                $"{direction} a sealed unregistered rock chamber protects all six targets");
            check(!suspended.IsBeingDestroyed && !TideSoil.GroundAtFloor(new WorldGrid(suspended.Position)),
                $"{direction} an unsupported launch mount inside the chamber survives too");

            // Clear the upstream face at the targets' elevation, keeping
            // the roof and foundation intact. The very next crest gets in.
            int start = normal == Vector3.right ? -14 : 12;
            for (int x = start; x < start + 2; x++)
            for (int y = 2; y < 4; y++)
            for (int z = -12; z < -6; z++)
                edits[new(x, y, z)] = 0;
            Pass(2);
            check(suspended.IsBeingDestroyed,
                $"{direction} a mined outlet exposes the ungrounded launch mount above the opening");
            CheckGroup(enclosed, true, $"{direction} excavating the upstream wall exposes the chamber");
            CheckGroup(packed, false, $"{direction} opening a separate chamber keeps packed objects safe");

            Clear();
            Chamber();
            // Carve a side passage which turns east before it reaches open
            // air. The roof and the tower's upstream rock face stay solid.
            for (int x = 4; x < 12; x++)
            for (int y = 0; y < 6; y++)
            for (int z = -20; z < -16; z++)
                terrain[new(x, y, z)] = 255;
            wave = new WaveImpact();
            var tower = Place(new RocketTower(), "StructureRocketTower", new(-9, 3, -9));
            Pass(3);
            check(!tower.IsBeingDestroyed, $"{direction} an intact rock wall keeps the tower dry");
            for (int y = 2; y < 4; y++)
            {
                for (int x = 6; x < 8; x++)
                for (int z = -18; z < -14; z++)
                    edits[new(x, y, z)] = 0;
                for (int x = 8; x < 12; x++)
                for (int z = -18; z < -16; z++)
                    edits[new(x, y, z)] = 0;
            }
            var end = new Grid3(120, 30, -170);
            var hatch = new Door();
            GridController.World.Faces[end] = [hatch];
            Pass(4);
            check(!tower.IsBeingDestroyed, $"{direction} a shut door at the far end seals the passage");
            hatch.IsOpen = true;
            Pass(5);
            GridController.World.Faces.Remove(end);
            check(tower.IsBeingDestroyed, $"{direction} a dogleg outlet exposes the tower despite overhead and upstream rock");
        }
        Clear();
    }
}
