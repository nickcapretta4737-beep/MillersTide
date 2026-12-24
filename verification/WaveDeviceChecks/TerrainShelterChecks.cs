using MillersTide;
using TerrainSystem;
using UnityEngine;

namespace UnityEngine
{
    internal readonly record struct Vector3Int(int x, int y, int z)
    {
        public static Vector3Int FloorToInt(Vector3 point) =>
            new((int)MathF.Floor(point.x), (int)MathF.Floor(point.y), (int)MathF.Floor(point.z));
        public static Vector3Int operator +(Vector3Int a, Vector3Int b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
    }
}

namespace TerrainSystem
{
    internal static class VoxelConstants
    {
        public const int Size = 4096, Offset = Size / 2;
        public static readonly Vector3 TerrainMeshOffset = new(0.499f, 0.499f, 0.499f);
    }

    // Neither Physics nor the octree reports a hit. Only live terrain densities can supply cover.
    internal sealed class VoxelTerrain
    {
        public static readonly VoxelTerrain Instance = new();
        public static readonly VoxelOctree Octree = new();
        public static readonly OctTreeCluster ReadOnlyOctree = new();
        public static Vector3Int WorldToOctreeSpace(Vector3Int p) => new(p.x + VoxelConstants.Offset, p.y, p.z + VoxelConstants.Offset);
        public static readonly Dictionary<Vector3Int, byte> Density = [];
        public static byte NaturalDensity(Vector3Int p) => Density.GetValueOrDefault(p);
        public static float GetDensityWorldSpace(Vector3Int p) =>
            Octree.Edits.GetValueOrDefault(p, Density.GetValueOrDefault(p)) / 256f;
        public static implicit operator bool(VoxelTerrain terrain) => terrain != null;
        public bool OctreeRaycast(Vector3 origin, Vector3 direction) => false;
        public bool OctreeRaycast(Vector3 origin, Vector3 direction, out Vector3? hit)
        {
            hit = null;
            return false;
        }
    }
}

internal static class TerrainShelterChecks
{
    // Put the buried device, locker and vessel in real, fully solid lattice cells.
    internal static Vector3 BuriedAt(int x)
    {
        for (int i = x - 1; i <= x; i++)
        for (int j = 2; j <= 3; j++)
        for (int k = 0; k <= 1; k++)
            VoxelTerrain.Density[new(i, j, k)] = 255;
        return new(x, 3, 1);
    }

    internal static void Run(Action<bool, string> check)
    {
        const byte rock = 192;
        var pool = OcclusionManager.AllThings.Items;
        var density = VoxelTerrain.Density;
        foreach (var normal in new[] { Vector3.right, Vector3.left })
        {
            pool.Clear();
            density.Clear();
            VoxelTerrain.Octree.Edits.Clear();
            var wave = new WaveImpact();
            string direction = normal == Vector3.right ? "+X" : "-X";
            // A single lattice layer lies 4.5 m upstream. Both it and the roof are above the
            // terrain mesh threshold but too sparse for a high-density octree hit.
            int face = normal == Vector3.right ? -4 : 5;
            for (int x = -6; x <= 7; x++)
            for (int z = -2; z <= 5; z++)
                density[new(x, 13, z)] = rock;
            for (int y = 9; y <= 12; y++)
            for (int z = -2; z <= 5; z++)
                density[new(face, y, z)] = rock;

            Structure Place(Structure target, string prefab, Vector3 center)
            {
                target.ReferenceId = pool.Count + 1;
                target.PrefabName = prefab;
                target.CenterPosition = target.Position = target.ThingTransform.position = center;
                target.ThingTransform.forward = Vector3.right;
                target.RepairTools = new() { ToolEntry2 = new() { PrefabName = "ItemIronSheets" } };
                pool.Add(target);
                return target;
            }
            var frame = Place(new Frame(), "StructureFrameIron", new(1, 11, 1));
            var wall = Place(new Wall(), "StructureWallIron", new(2, 11, 3));
            var outside = Place(new Frame(), "StructureFrameIron", new(1, 11, 11));
            outside.DamageState.MaxDamage = 250;
            // Ground at the bottom of a surface frame does not enclose it.
            for (int x = -4; x <= 6; x++)
            for (int z = 10; z <= 11; z++)
                density[new(x, 9, z)] = 255;
            var indoor = Place(new Frame(), "StructureFrameIron", new(1, 11, 15));
            var rooms = GridController.World.RoomController.Sealed;
            rooms[new WorldGrid(new Vector3(-1, 11, 15))] = new();
            rooms[new WorldGrid(new Vector3(3, 11, 15))] = new();
            void Crest(int pass)
            {
                wave.BeginWave();
                wave.Apply(normal, -10, 10, 18, 210, 360, pass);
                check(outside.DamageState.Total == Math.Min(pass, 2) * 125,
                    $"{direction} exposed iron frame loses half its maximum per wave until broken, pass {pass}");
                check(indoor.DamageState.Total == 0, $"{direction} iron inside a sealed room stays intact");
            }

            Crest(1);
            check(frame.DamageState.Total == 0 && wall.DamageState.Total == 0,
                $"{direction} thin rock shields all three probes of the underground iron frame and wall");

            void SetTunnel(byte value)
            {
                for (int y = 10; y <= 11; y++)
                for (int z = 0; z <= 3; z++)
                    VoxelTerrain.Octree.Edits[new(face, y, z)] = value;
            }
            SetTunnel(0);
            Crest(2);
            check(frame.DamageState.Total == 50 && wall.DamageState.Total == 100,
                $"{direction} mining a straight opening exposes the iron frame and wall beneath the same roof");

            wall.DamageState.Total = 0; // Replace the broken wall before checking the restored rock.
            SetTunnel(128);
            Crest(3);
            check(frame.DamageState.Total == 50 && wall.DamageState.Total == 0,
                $"{direction} replacing the rock stops further damage immediately");

            // Only the back half of each iron piece is embedded. The incoming side is open.
            density.Clear();
            VoxelTerrain.Octree.Edits.Clear();
            var floor = Place(new Wall(), "StructureWallIron03", new(1, 11, 5));
            floor.ThingTransform.forward = Vector3.up;
            var window = Place(new WallTransparent(), "StructureCompositeWindowIron", new(2, 11, 7));
            window.RepairTools.ToolEntry2.PrefabName = "ItemGlassSheets";
            var steel = Place(new Frame(), "StructureFrame", new(1, 11, 9));
            steel.RepairTools.ToolEntry2.PrefabName = "ItemSteelSheets";
            steel.CanAirPass = true;
            void SetBacking(Structure target, byte value)
            {
                int x = (int)target.CenterPosition.x - (normal.x > 0 ? 0 : 1);
                for (int y = 10; y <= 11; y++)
                for (int z = (int)target.CenterPosition.z - 1; z <= target.CenterPosition.z; z++)
                    VoxelTerrain.Octree.Edits[new(x, y, z)] = value;
            }
            foreach (var part in new[] { frame, wall, floor, window, steel })
                SetBacking(part, rock);
            Crest(4);
            check(frame.DamageState.Total == 50 && wall.DamageState.Total == 0 &&
                    floor.DamageState.Total == 0 && window.DamageState.Total == 0,
                $"{direction} terrain-locked iron takes no additional damage from the open side");
            check(steel.DamageState.Total == 0 && !WaveImpact.IsIntactSeal(steel),
                $"{direction} exposed steel skeleton survives without sealing");
            SetBacking(frame, 0);
            SetBacking(floor, 0);
            Crest(5);
            check(frame.DamageState.Total == 100 && floor.DamageState.Total == 100 &&
                    wall.DamageState.Total == 0 && window.DamageState.Total == 0,
                $"{direction} removing rock re-exposes only the freed iron pieces");
            rooms.Clear();
        }
        pool.Clear();
        density.Clear();
        VoxelTerrain.Octree.Edits.Clear();
        CheckTerrainRays(check);
        CheckSharedStairwell(check);
    }

    private static void CheckSharedStairwell(Action<bool, string> check)
    {
        var pool = OcclusionManager.AllThings.Items;
        var terrain = VoxelTerrain.Density;
        var digs = VoxelTerrain.Octree.Edits;
        foreach (Vector3 normal in new[] { Vector3.right, Vector3.left })
        {
            var wave = new WaveImpact();
            pool.Clear();
            terrain.Clear();
            digs.Clear();
            GridController.World.RoomController.Sealed.Clear();
            TideRoomWater.Held.Clear();
            TideRoomWater.Surface.Clear();
            long id = 0;
            T Place<T>(T item, string name, int x, int y, int z) where T : Thing
            {
                item.ReferenceId = ++id;
                item.PrefabName = name;
                item.CenterPosition = item.Position = item.ThingTransform.position = new(x, y, z);
                item.ThingTransform.forward = Vector3.right;
                if (item is Frame frame)
                    frame.RepairTools = new() { ToolEntry2 = new() { PrefabName = "ItemIronSheets" } };
                pool.Add(item);
                return item;
            }

            // One 2 m grid, no room membership or collider to help. A vertical access shaft
            // connects two excavated galleries to an exposed surface platform on a low bluff.
            for (int y = 0; y < 22; y++)
            for (int x = -10; x <= 11; x++)
            for (int z = -2; z <= 8; z++)
            {
                var p = new Vector3Int(x, y, z);
                terrain[p] = 255;
                bool shaft = x is 0 or 1 && z is 0 or 1;
                bool gallery = x >= -2 && x <= 5 && z >= 0 && z <= 5 && (y is >= 2 and <= 7 or >= 14 and <= 17);
                if (shaft || gallery) digs[p] = 0;
            }
            var exposed = Place(new Frame(), "StructureFrameIron", 1, 23, 3);
            var turbine = Place(new WindTurbineGenerator(), "StructureWindTurbine", 3, 23, 3);
            var blast = Place(new Door(), "StructureBlastDoor", 5, 23, 3);
            var underground = new List<Frame>();
            foreach (int levels in new[] { 3, 4, 8, 9, 10 })
                underground.Add(Place(new Frame(), "StructureFrameIron", 1, 23 - levels * 2, 3));
            var apc = Place(new AreaPowerControl(), "StructureAreaPowerControl", 3, 3, 3);
            var tool = Place(new Item(), "ItemWrench", 3, 3, 5);
            var surfaceTool = Place(new Item(), "ItemWrench", 3, 23, 5);
            void Pass(int phase)
            {
                wave.BeginWave();
                wave.Apply(normal, -20, 20, TideSchedule.SeaLevel, TideSchedule.HeightForPass(phase),
                    TideSchedule.PressureForPass(phase), phase);
            }
            Pass(0);
            check(exposed.DamageState.Total == 50 && turbine.IsBeingDestroyed && surfaceTool.IsBeingDestroyed &&
                blast.DamageState.Total == 0 && !blast.IsBeingDestroyed, $"surface equipment on shared grid, X={normal.x}");
            check(underground.All(f => f.DamageState.Total == 0) && !apc.IsBeingDestroyed,
                "iron 3, 4, 8, 9 and 10 levels down and a deep APC stay safe under the same surface equipment");
            bool dryToolSurvived = !tool.IsBeingDestroyed;

            void Tunnel(byte value)
            {
                for (int x = normal.x > 0 ? -10 : 6; x <= (normal.x > 0 ? -3 : 11); x++)
                for (int y = 6; y <= 7; y++)
                for (int z = 2; z <= 3; z++)
                    digs[new(x, y, z)] = value;
            }
            Tunnel(0);
            Pass(2);
            check(underground[2].DamageState.Total == 50 && underground.Sum(f => f.DamageState.Total) == 50 &&
                exposed.DamageState.Total == 100, "opening a horizontal path exposes only the eighth level in a neap tide");
            Tunnel(160);
            Pass(4);
            check(underground.Sum(f => f.DamageState.Total) == 50 && exposed.DamageState.Total == 100,
                "closing the eighth-level opening with low-density rock restores shelter");
            check(dryToolSurvived, "a loose tool under solid cover survives a direct sweep without room registration");
            var flooded = new WorldGrid(tool.CenterPosition);
            TideRoomWater.Held[flooded] = 1;
            TideRoomWater.Surface[flooded] = 3.5f;
            wave.Apply(normal, 21, 22, 18, 210, 360, 4);
            check(tool.IsBeingDestroyed, "floodwater actually reaching sheltered cargo still destroys it");
        }
        pool.Clear();
        terrain.Clear();
        digs.Clear();
        TideRoomWater.Held.Clear();
        TideRoomWater.Surface.Clear();
    }

    private static void CheckTerrainRays(Action<bool, string> check)
    {
        var live = VoxelTerrain.Octree;
        var original = VoxelTerrain.ReadOnlyOctree;
        var natural = VoxelTerrain.Density;
        var point = new Vector3(0, 11, 1);
        void FillLayer(int y)
        {
            for (int x = -1; x <= 0; x++)
            for (int z = 0; z <= 1; z++)
                live.Edits[new(x, y, z)] = 192;
        }
        FillLayer(10);
        check(!TideTerrainShelter.IsTerrainLocked(point), "a solid bottom face alone gives no iron protection");
        live.Edits[new(0, 11, 0)] = 192;
        check(!TideTerrainShelter.IsTerrainLocked(point), "one buried corner above the foundation is insufficient");
        live.Edits[new(-1, 11, 0)] = 192;
        check(TideTerrainShelter.IsTerrainLocked(point), "a solid side parallel to the wave locks iron in place");
        live.Edits.Clear();
        FillLayer(11);
        check(TideTerrainShelter.IsTerrainLocked(point), "an embedded top face locks iron in place");
        live.Edits.Remove(new(0, 11, 1));
        check(!TideTerrainShelter.IsTerrainLocked(point), "a partial upper face is not enough to lock iron");
        live.Edits.Clear();
        bool Covered(Vector3 direction) => TideTerrainShelter.BlocksWave(point, direction, 32);
        foreach (var direction in new[] { Vector3.right, Vector3.left })
        {
            // In uniform air the reads should scale with octree leaves, not metres.
            live.Depth = original.Depth = _ => 5;
            live.Reads = 0;
            check(!Covered(direction) && live.Reads <= 8, "an empty 32 m path and roof check use at most eight samples");

            int face = direction.x > 0 ? 31 : -32;
            live.Depth = p => p.x >= -16 && p.x < 16 ? 8 : 12;
            void Fill(int x, byte density)
            {
                for (int y = 10; y <= 11; y++)
                for (int z = 0; z <= 1; z++)
                    live.Edits[new(x, y, z)] = density;
            }
            Fill(face, 127);
            check(!Covered(direction), "density 127 stays open");
            Fill(face, 128);
            check(Covered(direction) && !Covered(-direction), "a one-layer edit inside natural air only blocks its own approach");
            live.Edits.Clear();
            live.Depth = original.Depth = _ => VoxelOctree.FullDepth;
            for (int x = -36; x <= 36; x++)
            for (int z = 0; z <= 1; z++)
                natural[new(x, 10, z)] = 255;
            check(!TideTerrainShelter.BlocksWave(new Vector3(0, 11.02f, 1), direction, 32),
                "rock under a surface frame never counts as a wall");
            natural.Clear();

            for (int x = -90; x <= 90; x++)
            for (int z = 0; z <= 1; z++)
                natural[new(x, 12, z)] = 192;
            Fill((int)direction.x * 80, 192);
            check(Covered(direction), "a thin wall at the end of a long covered tunnel shields the frame");
            natural.Clear();
            for (int x = -90; x <= 90; x++)
            for (int z = 0; z <= 1; z++)
                natural[new(x, 24, z)] = 160;
            check(Covered(direction), "a continuous thin roof thirteen metres overhead shields a deep gallery");
            natural.Clear();
            check(!Covered(direction), "a ridge 80 m away cannot shelter open terrain");
            Fill((int)direction.x * 5, 255);
            check(!TideTerrainShelter.BlocksWave(point, direction, 32, requireRoof: true),
                "a ground-level baffle with open sky cannot shelter loose equipment");
            for (int x = -1; x <= 0; x++)
            for (int z = 0; z <= 1; z++)
                natural[new(x, 1200, z)] = 255;
            check(!TideTerrainShelter.BlocksWave(point, direction, 32, requireRoof: true),
                "rock in orbit cannot count as a roof");
            natural.Clear();
            live.Edits.Clear();
        }
    }
}
