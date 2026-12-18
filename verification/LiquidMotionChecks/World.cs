using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Structures;
using UnityEngine;

namespace UnityEngine
{
    public readonly record struct Vector3(float x, float y, float z);
    public readonly record struct Vector4(float x, float y, float z, float w);
    public struct Matrix4x4
    {
        public float m00, m01, m02, m03, m10, m11, m12, m13, m20, m21, m22, m23, m33;
    }
    public static class Mathf
    {
        public static float Abs(float value) => MathF.Abs(value);
        public static float Exp(float value) => MathF.Exp(value);
    }
}

namespace Assets.Scripts.GridSystem
{
    public readonly record struct Grid3(int x, int y, int z)
    {
        public static readonly Grid3 East = new(20, 0, 0), North = new(0, 0, 20), Up = new(0, 20, 0);
        public static Grid3 operator +(Grid3 a, Grid3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Grid3 operator -(Grid3 a, Grid3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
        public Vector3 ToVector3() => new(x * 0.1f, y * 0.1f, z * 0.1f);
    }
    public readonly struct WorldGrid(Vector3 position)
    {
        public readonly Grid3 Value = new(Snap(position.x), Snap(position.y), Snap(position.z));
        private static int Snap(float v) => 10 + 20 * (int)MathF.Round((v - 1) * 0.5f);
    }
    public class Cell
    {
        public bool Blocked, InCrew;
        public static bool IsInCrewModule(Cell cell, out object module)
        {
            module = null;
            return cell.InCrew;
        }
        public bool IsOpenAir(Grid3 face, bool allowCrewModules) => !Blocked && !allowCrewModules;
    }
}

namespace Assets.Scripts.Util
{
    public static class GridExtensions
    {
        public static Grid3 Middle(this Grid3 a, Grid3 b) =>
            new((a.x + b.x) / 2, (a.y + b.y) / 2, (a.z + b.z) / 2);
    }
}

namespace Assets.Scripts.Objects.Structures
{
    public class Structure
    {
        public bool CanAirPass, IsBeingDestroyed;
    }
    public class Door : Structure
    {
        public GridController GridController;
        public bool IsOpen = true;
        public Door() { CanAirPass = true; }
        public static bool operator !(Door door) => door == null;
    }
}

namespace Assets.Scripts
{
    public class RoomController
    {
        public readonly HashSet<Grid3> Indoors = new();
        public bool GetRoom(Grid3 position) => Indoors.Contains(position);
        public static bool IsRoomValid(bool room) => room;
    }
    public class GridController
    {
        public RoomController RoomController = new();
        public readonly Dictionary<Grid3, HashSet<Structure>> Faces = new();
        public readonly Dictionary<Grid3, Cell> Cells = new();
        private static readonly HashSet<Structure> Empty = new();
        public bool Buried;
        public int Queries;
        public Cell GetCell(Grid3 key) => Cells.GetValueOrDefault(key);
        public HashSet<Structure> GetFaceStructures(Grid3 face)
        {
            ++Queries;
            return Faces.GetValueOrDefault(face, Empty);
        }
        public bool IsVoxelFaceOpen(Grid3 a, Grid3 b, Grid3 face, Span<Vector3> samples) =>
            !Buried && samples.Length == 4;
    }
}
