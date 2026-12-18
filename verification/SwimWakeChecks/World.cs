using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Structures;
using UnityEngine;

namespace UnityEngine
{
    internal record struct Vector4(float x, float y, float z, float w);
    internal struct Matrix4x4
    {
        internal float m00, m01, m02, m03, m10, m11, m12, m13, m20, m21, m22, m23, m33;
        internal Matrix4x4(float x, float y, float z, float h)
        {
            m03 = x; m13 = y + h / 2; m23 = z;
            m00 = m22 = 2; m11 = h; m33 = 1;
            m10 = m20 = m01 = m02 = m12 = m21 = 0;
        }
    }
}

namespace Assets.Scripts.GridSystem
{
    internal readonly record struct Grid3(int x, int y, int z)
    {
        internal static readonly Grid3 East = new(20, 0, 0), North = new(0, 0, 20), Up = new(0, 20, 0);
        public static Grid3 operator +(Grid3 a, Grid3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Grid3 operator -(Grid3 a, Grid3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
        internal Vector3 ToVector3() => new(x * .1f, y * .1f, z * .1f);
    }
    internal readonly struct WorldGrid(Vector3 p)
    {
        internal readonly Grid3 Value = new(Snap(p.x), Snap(p.y), Snap(p.z));
        private static int Snap(float v) => 10 + 20 * (int)MathF.Floor(v * .5f);
    }
    internal class Cell
    {
        internal static bool IsInCrewModule(Cell cell, out object module) { module = null; return false; }
        internal bool IsOpenAir(Grid3 face, bool allowCrewModules) => true;
    }
}

namespace Assets.Scripts.Util
{
    internal static class GridExtensions
    {
        internal static Grid3 Middle(this Grid3 a, Grid3 b) =>
            new((a.x + b.x) / 2, (a.y + b.y) / 2, (a.z + b.z) / 2);
    }
}

namespace Assets.Scripts.Objects.Structures
{
    internal class Structure
    {
        internal bool CanAirPass { get; init; }
        internal bool IsBeingDestroyed => false;
    }
    internal class Door : Structure
    {
        internal GridController GridController { get; init; }
        internal bool IsOpen { get; set; }
        public static bool operator !(Door door) => door == null;
    }
}

namespace Assets.Scripts
{
    internal class GridController
    {
        internal readonly RoomController RoomController = new();
        internal readonly Dictionary<Grid3, HashSet<Structure>> Barriers = new();
        internal int Calls;
        private readonly HashSet<Structure> empty = new();
        internal HashSet<Structure> GetFaceStructures(Grid3 key)
        {
            Calls++;
            return Barriers.GetValueOrDefault(key, empty);
        }
        internal Cell GetCell(Grid3 key) => null;
        internal bool IsVoxelFaceOpen(Grid3 a, Grid3 b, Grid3 face, Span<Vector3> samples) => true;
    }
    internal class RoomController
    {
        internal readonly HashSet<Grid3> Rooms = new();
        internal bool GetRoom(Grid3 key) => Rooms.Contains(key);
        internal static bool IsRoomValid(bool room) => room;
    }
}

namespace MillersTide
{
    internal class TideVisuals
    {
        internal float Level, Slope, DryAt = 100f;
        internal bool TryRainSurface(float x, float z, out float y, out bool calm)
        {
            calm = false;
            y = Level + x * Slope;
            return x < DryAt;
        }
    }
}
