using System.IO.Compression;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using UnityEngine;

// Read the same two density samples used by CanDepositOnGround from the authored terrain.
namespace TerrainSystem
{
    internal static class VoxelTerrain
    {
        public static object ReadOnlyOctree => Samples;
        private static readonly Dictionary<Vector3Int, byte> Samples = new();

        public static float GetDensityWorldSpace(Vector3Int point) => Samples[point] / 255f;

        public static void Load(IEnumerable<Vector3> sites, string terrain)
        {
            var wanted = new HashSet<Vector3Int>();
            foreach (Vector3 site in sites)
            {
                var lower = Vector3Int.FloorToInt(site - Vector3.up * 0.4989f);
                wanted.Add(lower);
                wanted.Add(lower + Vector3Int.up);
            }
            foreach (var tile in wanted.Select(p => (X: (p.x + 2048) >> 10, Z: (p.z + 2048) >> 10)).Distinct())
            {
                int number = 8 * ((tile.X >> 1) | ((tile.Z >> 1) << 2)) + (tile.X & 1) + 4 * (tile.Z & 1);
                using var file = File.OpenRead(Path.Combine(terrain, $"Terrain{number}.dat"));
                using var stream = new GZipStream(file, CompressionMode.Decompress);
                using var buffer = new MemoryStream();
                stream.CopyTo(buffer);
                byte[] bytes = buffer.GetBuffer();
                int cursor = 4;
                void ReadNode(int x, int y, int z, int size)
                {
                    if (bytes[cursor++] == 0)
                    {
                        int half = size / 2;
                        for (int child = 0; child < 8; child++)
                            ReadNode(x + (child & 1) * half, y + ((child >> 1) & 1) * half,
                                z + ((child >> 2) & 1) * half, half);
                        return;
                    }
                    // The surface transition is stored at the finest octree level.
                    var point = new Vector3Int(x, y, z);
                    if (size == 1 && wanted.Contains(point))
                        Samples[point] = bytes[cursor];
                    cursor += 2;
                }
                ReadNode(tile.X * 1024 - 2048, 0, tile.Z * 1024 - 2048, 1 << BitConverter.ToInt32(bytes));
                if (cursor != buffer.Length - 4) throw new Exception("Invalid terrain octree.");
            }
            if (Samples.Count != wanted.Count) throw new Exception("Missing surface density samples.");
        }
    }
}

namespace Assets.Scripts
{
    internal static class WorldManager { public static int Seed; }
    internal class GridController
    {
        public static readonly GridController World = new();
        public static readonly GridController AllStructuresPool = World;
        public readonly RoomController RoomController = new();
        public Cell GetCell(WorldGrid cell) => null;
        public Structure[] Decks = [];
        public IEnumerable<Structure> Active() => Decks;
    }
}

namespace Assets.Scripts.GridSystem
{
    internal record struct WorldGrid(Vector3 Position);
    internal class RoomController
    {
        public object GetRoom(WorldGrid grid) => null;
        public static bool IsRoomValid(object room) => false;
    }
    internal class Cell
    {
        public List<object> AllStructures = new();
        public static bool IsInCrewModule(WorldGrid grid, out bool crew) => crew = false;
    }
}

namespace Assets.Scripts.Atmospherics
{
    internal static class AtmosphereHelper
    {
        internal static Vector3? Flooded;
        public static bool IsSubmerged(Vector3 site) => site == Flooded;
    }
}

namespace Assets.Scripts.Objects
{
    internal class Structure
    {
        public long ReferenceId { get; init; }
        public GridController GridController => GridController.World;
        public Vector3 CenterPosition { get; init; }
        public static implicit operator bool(Structure support) => support != null;
    }
    internal static class Prefab
    {
        public static T Find<T>(string name) where T : Stackable, new() => new() { Name = name };
    }
    internal static class OnServer
    {
        public static readonly List<Stackable> Drops = new();
        public static T Create<T>(T item, Vector3 point, Quaternion rotation) where T : Stackable
        {
            item.Position = point;
            Drops.Add(item);
            return item;
        }
        public static void Destroy(Stackable item) => Drops.Remove(item);
    }
}

namespace Assets.Scripts.Objects.Items
{
    internal class Stackable
    {
        public long ReferenceId => 1;
        public bool IsBeingDestroyed => false;
        public int MaxQuantity => 20;
        public string Name;
        public Vector3 Position;
        public int Quantity;
        public void SetQuantity(int count) => Quantity = count;
        public static implicit operator bool(Stackable item) => item != null;
    }
}

namespace MillersTide
{
    internal class TideCoastalSalvage
    {
        public void Deposit(GridController world, long pass, float direction, float from, float to, float sea) { }
    }
    internal static class TideForageDeck
    {
        public static bool IsCandidate(Structure support) => support.ReferenceId > 0;
        public static bool TryGetSurface(GridController world, Structure support, Vector3 center,
            float sea, float crest, out Vector3 surface)
        {
            surface = center;
            return center.y > sea && center.y < crest;
        }
    }
}
