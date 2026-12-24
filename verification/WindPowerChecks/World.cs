using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Util;
using UnityEngine;

namespace MillersTide
{
    internal static class TideSchedule
    {
        internal const float SeaLevel = 18f;
        internal static bool Drawdown;
        internal static float SeaLevelAt(float x) => Drawdown && x < 1f ? 15f : SeaLevel;
        internal static bool IsFinite(double value) => double.IsFinite(value);
    }
}

namespace UnityEngine
{
    internal record struct Vector3(float x, float y, float z)
    {
        public float sqrMagnitude => Dot(this, this);
        public float magnitude => MathF.Sqrt(sqrMagnitude);
        public Vector3 normalized => this * (1f / magnitude);
        public void Normalize() { this *= 1f / magnitude; }
        public static Vector3 up => new(0f, 1f, 0f);
        public static Vector3 right => new(1f, 0f, 0f);
        public static Vector3 forward => new(0f, 0f, 1f);
        public static float Dot(Vector3 lhs, Vector3 rhs) => lhs.x * rhs.x + lhs.y * rhs.y + lhs.z * rhs.z;
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 operator -(Vector3 a) => a * -1f;
        public static Vector3 operator *(Vector3 a, float b) => new(a.x * b, a.y * b, a.z * b);
    }
    internal record struct Vector3Int(int x, int y, int z)
    {
        public static Vector3Int FloorToInt(Vector3 p) => new((int)MathF.Floor(p.x), (int)MathF.Floor(p.y), (int)MathF.Floor(p.z));
    }
    internal static class Mathf
    {
        internal static float Abs(float a) => MathF.Abs(a);
        internal static float Min(float a, float b) => MathF.Min(a, b);
        internal static float Max(float a, float b) => MathF.Max(a, b);
        internal static float Sqrt(float a) => MathF.Sqrt(a);
        internal static float Clamp01(float a) => Math.Clamp(a, 0f, 1f);
        internal static float Clamp(float value, float min, float max) => Math.Clamp(value, min, max);
        internal static bool Approximately(float a, float b) => Math.Abs(a - b) < 0.000001f;
        internal static float Lerp(float a, float b, float fraction) => a + (b - a) * Clamp01(fraction);
    }
    internal enum QueryTriggerInteraction { Ignore }
    internal class GameObject { public int layer => 0; }
    internal class Collider { public GameObject gameObject = new(); public static implicit operator bool(Collider c) => c != null; }
    internal struct RaycastHit { public Collider collider; }
    internal static class Physics
    {
        public const int DefaultRaycastLayers = 0;
        public static int RaycastNonAlloc(Vector3 start, Vector3 dir, RaycastHit[] hits, float distance, int layers, QueryTriggerInteraction triggers)
        {
            Grid3 grid = new WorldGrid(start).Value;
            for (int i = 0; i < distance / 2; i++, grid += Grid3.Up)
            {
                if (!GridController.Current.Closed.Contains(grid.Middle(grid + Grid3.Up))) continue;
                hits[0].collider = new Collider();
                return 1;
            }
            return 0;
        }
    }
}

namespace Assets.Scripts.GridSystem
{
    // Match native Grid3 coordinates in decimetres. Use metres for fixtures.
    internal readonly record struct Grid3(int x, int y, int z)
    {
        internal int X => x / 10;
        internal int Y => y / 10;
        internal int Z => z / 10;
        internal static Grid3 Metres(int x, int y, int z) => new(10*x, 10*y, 10*z);
        internal static Grid3 East => new(20, 0, 0);
        internal static Grid3 West => new(-20, 0, 0);
        internal static Grid3 North => new(0, 0, 20);
        internal static Grid3 South => new(0, 0, -20);
        internal static Grid3 Up => new(0, 20, 0);
        internal static Grid3 Down => new(0, -20, 0);
        public static Grid3 operator +(Grid3 a, Grid3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Grid3 operator -(Grid3 a, Grid3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
        public Vector3 ToVector3() => new(x*.1f, y*.1f, z*.1f);
    }
    internal readonly struct WorldGrid(Vector3 position)
    {
        public Grid3 Value => Grid3.Metres(Snap(position.x), Snap(position.y), Snap(position.z));
        private static int Snap(float axis) => 1 + 2 * (int)MathF.Floor(axis * 0.5f);
    }
    internal sealed class Cell
    {
        internal bool IsOpenAir(Grid3 face, bool allowCrewModules) => !GridController.Current.Closed.Contains(face);
        internal static bool IsInCrewModule(Cell cell, out object module) { module = null; return false; }
        internal static bool IsInCrewModule(WorldGrid grid, out Cell cabin) { cabin = null; return false; }
        internal bool IsOpen => false;
    }
}

namespace Assets.Scripts
{
    using Objects;
    using Objects.Structures;
    internal enum Layers { Terrain = 1 }
    internal static class WorldManager
    {
        public static bool HasGravityAtHeight(float height) => height < 1000f;
        public static string CurrentWorldId = MillersTide.TidePlugin.WorldId;
        public static int Seed => 42;
        public static bool IsGamePaused => false;
    }
    internal sealed class RoomController
    {
        public object GetRoom(Vector3 position) => null;
        public static bool IsRoomValid(object room) => room != null;
    }
    internal sealed class GridController
    {
        public const int CARDINAL_NEIGHBOUR_COUNT = 6;
        private static readonly Grid3[] Offsets = [Grid3.North, Grid3.East, Grid3.South, Grid3.West, Grid3.Up, Grid3.Down];
        private static readonly Cell AnyCell = new();
        private static readonly Structure[] Doorway = [new Door { BlockingGrids = new Grid3[1] }];
        private static readonly Structure[] LargeDoorway = [new Door { BlockingGrids = new Grid3[4] }];
        public static GridController Current;
        public static GridController World => Current;
        public readonly HashSet<Grid3> Closed = new();
        public readonly HashSet<Grid3> Doors = new();
        public readonly HashSet<Grid3> Occupied = new();
        public int NeighborQueries, FaceQueries;
        public bool LargeDoors;
        public GridController() { Current = this; }
        public bool IsWorld => true;
        public RoomController RoomController { get; } = new();
        public Cell GetCell(Grid3 grid) => AnyCell;
        public bool CanContainAtmos(Grid3 grid, bool allowCrewModules) => !Occupied.Contains(grid);
        public bool IsVoxelFaceOpen(Grid3 from, Grid3 to, Grid3 face, Span<Vector3> voxels) { FaceQueries++; return true; }
        public IEnumerable<Structure> GetFaceStructures(Grid3 face) => Doors.Contains(face)
            ? (LargeDoors ? LargeDoorway : Doorway) : Array.Empty<Structure>();
        public void GetNeighborCells(Grid3 grid, Span<Grid3> output, ref int count)
        {
            NeighborQueries++;
            foreach (Grid3 offset in Offsets) output[count++] = grid + offset;
        }
        public void Enclose(HashSet<Grid3> cells)
        {
            foreach (Grid3 cell in cells)
                foreach (Grid3 offset in Offsets)
                    if (!cells.Contains(cell + offset)) Closed.Add(cell.Middle(cell + offset));
        }
        public void Open(Grid3 from, Grid3 to, bool door = false)
        {
            Grid3 face = from.Middle(to);
            Closed.Remove(face);
            if (door) Doors.Add(face);
        }
    }
}

namespace Assets.Scripts.Atmospherics
{
    internal static class AtmosphereHelper
    {
        public static readonly Dictionary<Grid3, float> Water = new();
        public static Grid3? ChangingCell;
        public static bool CanContainAtmos(Grid3 grid) => ChangingCell == grid
            ? throw new InvalidOperationException("Atmosphere cell is being rebuilt") : true;
        public static int WaterQueries;
        public static bool IsSubmerged(Vector3 point)
        {
            WaterQueries++;
            return Water.TryGetValue(new WorldGrid(point).Value, out float y) && point.y < y;
        }
    }
}

namespace Assets.Scripts.Objects
{
    internal class Thing
    {
        public bool IsCursor { get; set; }
        public bool IsBeingDestroyed { get; set; }
        private long referenceId;
        internal static int IdReads;
        public long ReferenceId { get { IdReads++; return referenceId; } set => referenceId = value; }
        public Vector3 CenterPosition { get; set; }
        public GridController GridController => GridController.World;
        public static bool TryFind(Collider collider, out Thing thing) { thing = new Structure(); return true; }
        public static implicit operator bool(Thing thing) => thing != null;
    }
    internal class Structure : Thing { public bool CanAirPass => false; public Grid3[] BlockingGrids; }
}

namespace Assets.Scripts.Objects.Structures { internal class Door : Structure { } }
namespace Assets.Scripts.Util
{
    internal static class GridExtensions
    {
        internal static Grid3 Middle(this Grid3 a, Grid3 b) => new((a.x + b.x) / 2, (a.y + b.y) / 2, (a.z + b.z) / 2);
    }
}

namespace TerrainSystem
{
    internal static class VoxelConstants
    {
        public static readonly Vector3Int OriginOffsetInt = new(4096, 4096, 4096);
    }
    internal sealed class VoxelOctree
    {
        public int MaxDepth => 13;
        public bool OutsideBounds(Vector3Int cell) => (uint)cell.y >= 8192;
    }
    internal sealed class VoxelTerrain
    {
        public static readonly HashSet<Vector3Int> Solid = new();
        public static VoxelTerrain Instance { get; } = new();
        public static VoxelOctree Octree { get; } = new();
        public static implicit operator bool(VoxelTerrain terrain) => terrain != null;
        public static int? RoofY;
        public static int ColumnReads, HighestRead;
        public static Vector3Int WorldToOctreeSpace(Vector3 p, Vector3Int offset) =>
            Vector3Int.FloorToInt(p + new Vector3(offset.x, offset.y, offset.z));
        public static (byte Density, sbyte Depth) Get(int x, int y, int z, sbyte depth)
        {
            ColumnReads++;
            y -= VoxelConstants.OriginOffsetInt.y;
            HighestRead = Math.Max(HighestRead, y);
            // One solid voxel layer. Empty leaves are up to 64 m high.
            int shift = 6;
            while (shift > 0 && RoofY.HasValue && (y >> shift) == (RoofY.Value >> shift)) shift--;
            return ((byte)(y == RoofY ? 255 : 0), (sbyte)(depth - shift));
        }
        public static int DensityQueries;
        public static float GetDensityAtSize(Vector3Int point, int size)
        {
            DensityQueries++;
            return Solid.Contains(point) ? 1f : 0f;
        }
    }
}
