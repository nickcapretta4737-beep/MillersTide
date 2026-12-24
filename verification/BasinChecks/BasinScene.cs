using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Structures;
using Assets.Scripts.Util;
using UnityEngine;

namespace UnityEngine
{
    public readonly record struct Vector3(float x, float y, float z)
    {
        public static Vector3 up => new(0, 1, 0);
        public static Vector3 right => new(1, 0, 0);
        public static Vector3 forward => new(0, 0, 1);
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => a + -b;
        public static Vector3 operator -(Vector3 a) => new(-a.x, -a.y, -a.z);
        public static Vector3 operator *(Vector3 a, float b) => new(a.x * b, a.y * b, a.z * b);
        public static float Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
        public static Vector3 Cross(Vector3 a, Vector3 b) =>
            new(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
    }

    public static class Mathf
    {
        public static float Abs(float value) => MathF.Abs(value);
        public static float Min(float first, float second) => MathF.Min(first, second);
        public static float Max(float first, float second) => MathF.Max(first, second);
    }
}

namespace Assets.Scripts.GridSystem
{
    public enum GameState { Loading, Running, Paused }
    public enum StructureElement { Center, Down, Up }

    public sealed class Room
    {
        public readonly List<WorldGrid> Grids = new();
        public bool IsDeletionCandidate;
    }

    public readonly record struct Grid3(int x, int y, int z)
    {
        public static readonly Grid3 Up = new(0, 20, 0);
        public static readonly Grid3 East = new(20, 0, 0);
        public static readonly Grid3 North = new(0, 0, 20);
        public static readonly Grid3[] Cardinal = { North, East, -North, -East, Up, -Up };
        public static Grid3 operator -(Grid3 a) => new(-a.x, -a.y, -a.z);
        public static Grid3 operator -(Grid3 a, Grid3 b) => a + -b;
        public static Grid3 operator +(Grid3 a, Grid3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
        public Vector3 ToVector3() => new(x / 10f, y / 10f, z / 10f);
    }

    public readonly record struct WorldGrid
    {
        public Grid3 Value { get; }
        public WorldGrid(Grid3 position) => Value = new(Snap(position.x), Snap(position.y), Snap(position.z));
        public WorldGrid(Vector3 position) : this(new Grid3((int)MathF.Round(position.x * 10f),
            (int)MathF.Round(position.y * 10f), (int)MathF.Round(position.z * 10f))) { }
        public WorldGrid(int x, int y, int z) : this(new Grid3(x, y, z)) { }
        private static int Snap(int tenths) => (int)Math.Floor(tenths / 20d) * 20 + 10;
    }

    public sealed class Cell
    {
        private readonly Assets.Scripts.GridController world;
        private readonly Grid3 grid;
        public Cell(Assets.Scripts.GridController world, Grid3 grid) { this.world = world; this.grid = grid; }
        public static bool IsInCrewModule(Cell cell, out object cabin)
        {
            cabin = cell != null && cell.world.Crew.Contains(cell.grid) ? cell : null;
            return cabin != null;
        }
        public static bool IsInCrewModule(WorldGrid grid, out object cabin) =>
            IsInCrewModule(Assets.Scripts.GridController.World.GetCell(grid), out cabin);
        public bool IsOpenAir(bool allowCrewModules) => !world.SolidCells.Contains(grid) &&
            world.Get<Structure>(new WorldGrid(grid))?.CanAirPass != false;
        public bool IsOpenAir(Grid3 face, bool allowCrewModules)
            => world.GetFaceStructures(face).All(structure => structure.CanAirPass);
    }
}

namespace Rooms
{
    public sealed class RoomEvaluator
    {
        public bool Pause;
        public int PendingCount { get; set; } = 1;
        public void ThreadedWork() { }
    }
}

namespace Assets.Scripts.Util
{
    public static class GridExtensions
    {
        public static Grid3 Middle(this Grid3 a, Grid3 b) => new((a.x + b.x) / 2, (a.y + b.y) / 2, (a.z + b.z) / 2);
    }
}

namespace Assets.Scripts.Objects
{
    public class Structure : Thing
    {
        public string PrefabName;
        public bool IsCursor, IsBroken;
        public int CurrentBuildStateIndex;
        public IndestructableDamageState DamageState = new();
        public RepairTool RepairTools = new();
        public object PaintableMaterial = new();
        public Swatch CustomColor;
        public bool IsBeingDestroyed;
        public Assets.Scripts.GridController GridController;
        public Grid3[] BlockingGrids;
        public Vector3 CenterPosition;
        public long ReferenceId;
        public virtual bool CanAirPass => false;
        public static implicit operator bool(Structure structure) => structure != null;
    }
}

namespace Assets.Scripts.Objects.Entities
{
    public sealed class Human { }
}

namespace Assets.Scripts.Objects.Structures
{
    public sealed class Door : Structure
    {
        public bool IsOpen = true;
        public bool OpensToAir = true;
        public override bool CanAirPass => IsOpen && OpensToAir;
    }
}

namespace Objects.Structures
{
    public sealed class Frame : Structure
    {
        public int BuildStage;
        public override bool CanAirPass => BuildStage < 2;
    }
}

namespace Assets.Scripts
{
    public sealed class RoomController
    {
        public sealed class Membership : Dictionary<Grid3, Room>
        {
            public void UnionWith(IEnumerable<Grid3> grids)
            {
                var room = new Room();
                foreach (var grid in grids)
                {
                    room.Grids.Add(new WorldGrid(grid));
                    this[grid] = room;
                }
            }
        }

        public static RoomController World => GridController.World.RoomController;
        public readonly Membership RoomLookup = new();
        public Membership NativeRooms => RoomLookup;
        public int RoomReads;
        public Room GetRoom(Grid3 grid)
        {
            RoomReads++;
            return RoomLookup.GetValueOrDefault(grid);
        }
        public Room GetRoom(WorldGrid grid) => GetRoom(grid.Value);
        public static bool IsRoomValid(Room room) => room != null && !room.IsDeletionCandidate;
    }

    public sealed class GridController
    {
        public const int CARDINAL_NEIGHBOUR_COUNT = 6;
        public static GridController World;
        public bool IsWorld = true;
        public RoomController RoomController = new();
        public readonly HashSet<Grid3> TerrainFaces = new();
        public readonly HashSet<Grid3> SolidCells = new();
        public readonly HashSet<Grid3> Crew = new();
        // Optional outdoor fixture. Air may have no Cell or local atmosphere.
        public bool SparseOutdoorGrid;
        public int GroundY = int.MinValue;
        private readonly Dictionary<Grid3, Cell> cells = new();
        private readonly Dictionary<Grid3, HashSet<Structure>> faces = new();
        private readonly Dictionary<Grid3, Structure> centers = new();
        private static readonly HashSet<Structure> Empty = new();
        private long nextReferenceId = 1;
        public int VoxelProbes;

        public Cell GetCell(WorldGrid grid) => GetCell(grid.Value);

        public Cell GetCell(Grid3 grid)
        {
            if (SparseOutdoorGrid && !centers.ContainsKey(grid) && !SolidCells.Contains(grid) && !Crew.Contains(grid))
                return null;
            if (!cells.TryGetValue(grid, out Cell cell))
                cells.Add(grid, cell = new Cell(this, grid));
            return cell;
        }

        public bool IsVoxelFaceOpen(Grid3 gridA, Grid3 gridB, Grid3 face, Span<Vector3> samples)
        {
            VoxelProbes++;
            return gridA.y > GroundY && gridB.y > GroundY && !TerrainFaces.Contains(face);
        }

        public HashSet<Structure> GetFaceStructures(Grid3 face) => faces.TryGetValue(face, out var set) ? set : Empty;

        public T Get<T>(WorldGrid grid) where T : Structure => centers.GetValueOrDefault(grid.Value) as T;
        public readonly Dictionary<(Grid3, StructureElement), Structure> Panels = new();
        public T Get<T>(Grid3 grid, StructureElement element) where T : Structure
        {
            if (element == StructureElement.Center) return centers.GetValueOrDefault(grid) as T;
            if (Panels.TryGetValue((grid, element), out var panel)) return panel as T;
            var offset = element == StructureElement.Up ? Grid3.Up : -Grid3.Up;
            return GetFaceStructures(grid.Middle(grid + offset)).FirstOrDefault() as T;
        }
        public void RemoveFrame(Grid3 position) => centers.Remove(position);

        public global::Objects.Structures.Frame AddFrame(Grid3 grid, int stage)
        {
            var frame = new global::Objects.Structures.Frame
                { GridController = this, CenterPosition = grid.ToVector3(), BuildStage = stage };
            centers.Add(grid, frame);
            return frame;
        }

        public void AssignFace(Grid3 face, Structure structure)
        {
            if (structure == null)
            {
                faces.Remove(face);
                return;
            }
            if (!faces.TryGetValue(face, out var set))
                faces.Add(face, set = new HashSet<Structure>());
            set.Add(structure);
        }

        public Door AddDoor(params Grid3[] openings)
        {
            Vector3 center = openings.Aggregate(default(Vector3), (sum, face) => sum + face.ToVector3()) * (1f / openings.Length);
            var door = new Door { GridController = this, BlockingGrids = openings, CenterPosition = center, ReferenceId = nextReferenceId++ };
            foreach (Grid3 opening in openings)
            {
                AssignFace(opening, null);
                AssignFace(opening, door);
            }
            return door;
        }

        public static void PopulateGridNeighbours(Span<Grid3> buf, ref int count, Grid3 localGrid,
            bool horizontalOnly = false, bool includeCorners = false)
        {
            foreach (Grid3 direction in Grid3.Cardinal)
                buf[count++] = localGrid + direction;
        }
    }
}
