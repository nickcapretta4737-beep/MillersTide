using Assets.Scripts.GridSystem;
using UnityEngine;

namespace UnityEngine
{
    internal readonly record struct Vector3Int(int x, int y, int z)
    {
        public static Vector3Int zero => default;
        public static Vector3Int FloorToInt(Vector3 p) => new((int)MathF.Floor(p.x), (int)MathF.Floor(p.y), (int)MathF.Floor(p.z));
        public static implicit operator Vector3(Vector3Int p) => new(p.x, p.y, p.z);
        public static Vector3Int operator +(Vector3Int a, Vector3Int b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3Int operator -(Vector3Int a, Vector3Int b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
    }

    internal readonly record struct Vector3(float x, float y, float z)
    {
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 Min(Vector3 a, Vector3 b) => new(Math.Min(a.x,b.x), Math.Min(a.y,b.y), Math.Min(a.z,b.z));
        public static Vector3 Max(Vector3 a, Vector3 b) => new(Math.Max(a.x,b.x), Math.Max(a.y,b.y), Math.Max(a.z,b.z));
    }
}

namespace TerrainSystem.Lods
{
    internal sealed class LodManager
    {
        public static readonly LodManager Instance = new();
        public void DirtyLods(Vector3 point, bool refresh) =>
            VoxelTerrain.ClientEffects.Add((refresh ? "mesh" : "no refresh", Vector3Int.FloorToInt(point)));
        public static bool IsAtOrUnderBedrock(Vector3 p) => p.y < 2;
    }
}

namespace Assets.Scripts.GridSystem
{
    internal readonly record struct Grid3(int x, int y, int z)
    {
        public Vector3 ToVector3() => new(x * 0.1f, y * 0.1f, z * 0.1f);
    }

    // Native raw grid coordinates are decimetres. Large-cell centers are odd metres.
    internal readonly record struct WorldGrid(int x, int y, int z)
    {
        public Grid3 Value => new(x,y,z);
        private static int Center(float meters) => (int)MathF.Round((meters - 1f) / 2f) * 20 + 10;
        public WorldGrid(Vector3 p) : this(Center(p.x), Center(p.y), Center(p.z)) { }
        public WorldGrid(Grid3 p) : this(p.ToVector3()) { }
    }

    internal sealed class Cell
    {
        public readonly List<object> AllStructures = new();
        public static readonly HashSet<WorldGrid> Crew = new();
        public static bool IsInCrewModule(WorldGrid grid, out object module)
        {
            module = null;
            return Crew.Contains(grid);
        }
    }
}

namespace Assets.Scripts
{
    internal enum RoomChangeSource { Structure, VoxelRemove, VoxelAdd }
    internal sealed class RoomController
    {
        public static bool IsRoomValid(object room) => room != null;
        public readonly Dictionary<WorldGrid, object> Rooms = new();
        public object GetRoom(WorldGrid grid) => Rooms.GetValueOrDefault(grid);
    }

    internal sealed class GridController
    {
        public static GridController World;
        public readonly Dictionary<WorldGrid, Cell> Cells = new();
        public readonly Dictionary<Grid3, object> SmallGridCells = new();
        public RoomController RoomController = new();
        public Cell GetCell(WorldGrid grid) => Cells.GetValueOrDefault(grid);
    }
}

namespace Assets.Scripts.Objects.Entities
{
    internal sealed class Human(Vector3 center)
    {
        public static readonly List<Human> AllHumans = new();
        public Vector3 CenterPosition = center;
        public static implicit operator bool(Human value) => value != null;
    }
}
