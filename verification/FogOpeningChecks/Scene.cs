using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using UnityEngine;

namespace Assets.Scripts.GridSystem
{
    // World grid coordinates are decimeters. Cell centers are at odd meters.
    internal readonly record struct Grid3(int x, int y, int z)
    {
        internal Vector3 ToVector3() => new(x / 10f, y / 10f, z / 10f);
        public static Grid3 operator -(Grid3 a, Grid3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Grid3 operator +(Grid3 a, Grid3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
    }
    internal readonly record struct WorldGrid
    {
        internal Grid3 Value { get; }
        internal WorldGrid(Grid3 grid) : this(grid.ToVector3()) { }
        internal static int Conversions;
        internal WorldGrid(Vector3 p)
        {
            Conversions++;
            Value = new(Center(p.x), Center(p.y), Center(p.z));
        }
        private static int Center(float coordinate) => (int)MathF.Floor(coordinate / 2f) * 20 + 10;
    }
    internal class Room { public bool IsDeletionCandidate { get; set; } }
}

namespace Assets.Scripts
{
    internal sealed class RoomController
    {
        internal readonly Dictionary<Grid3, Room> Rooms = [];
        internal Room GetRoom(WorldGrid grid) => Rooms.GetValueOrDefault(grid.Value);
        internal static bool IsRoomValid(Room room) => room is { IsDeletionCandidate: false };
    }
    internal sealed class GridController
    {
        internal static readonly GridController World = new();
        internal readonly RoomController RoomController = new();
        internal Dictionary<Grid3, HashSet<Structure>> FaceLookup =>
            Parts.SelectMany(part => (part.BlockingGrids ?? []).Select(face => (face, part)))
                .GroupBy(pair => pair.face).ToDictionary(group => group.Key, group => group.Select(pair => pair.part).ToHashSet());
        internal readonly List<Structure> Parts = [];
        internal readonly HashSet<Grid3> Solid = [];
        internal List<Structure> GetFaceStructures(Grid3 face) =>
            Parts.Where(part => part.BlockingGrids?.Contains(face) == true).ToList();
        internal bool CanContainAtmos(WorldGrid cell, bool allowCrewModules) => !Solid.Contains(cell.Value);
    }
}

namespace Assets.Scripts.Objects
{
    internal class Structure : UnityEngine.Object
    {
        internal GridController GridController = GridController.World;
        internal Grid3[] BlockingGrids;
        internal string PrefabName = "StructureWindowPadded";
        internal bool IsCursor, IsBeingDestroyed, CanAirPass, CanLightPass;
        internal bool IsBroken { get; set; }
    }
    namespace Structures
    {
        internal class Wall : Structure;
        internal class WallTransparent : Wall;
        internal class Door : Structure { internal bool IsOpen; }
    }
}
namespace Objects { namespace Structures { } }
