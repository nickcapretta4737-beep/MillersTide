using System.Collections.Concurrent;
using Assets.Scripts.GridSystem;
using UnityEngine;
using UnityEngine.Rendering;

namespace Assets.Scripts.GridSystem
{
    public readonly record struct Grid3(int x, int y, int z)
    {
        public Vector3 ToVector3() => new(x * .1f, y * .1f, z * .1f);
    }

    public readonly record struct WorldGrid(Grid3 Value)
    {
        public WorldGrid(Vector3 p) : this(new Grid3(Cell(p.x), Cell(p.y), Cell(p.z))) { }
        // The native grid snaps to odd metre centres, stored in tenths of a metre.
        static int Cell(float n) => 20 * (int)MathF.Round((n - 1f) * .5f) + 10;
    }

    public sealed class Room
    {
        public bool IsDeletionCandidate;
        public List<WorldGrid> Grids = new();
    }
}

namespace Assets.Scripts
{
    public sealed class RoomController
    {
        public static RoomController World = new();
        public ConcurrentDictionary<Grid3, Room> RoomLookup = new();
        public static bool IsRoomValid(Room room) => room != null && !room.IsDeletionCandidate;
    }
}

namespace UnityEngine.Rendering
{
    public enum IndexFormat { UInt16, UInt32 }
}

namespace UnityEngine
{
    public readonly record struct Color32(byte r, byte g, byte b, byte a);
    public readonly record struct Vector2(float x, float y)
    {
        public static Vector2 LerpUnclamped(Vector2 a, Vector2 b, float t) =>
            new(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t);
    }

    public record struct Vector3(float x, float y, float z)
    {
        public static Vector3 zero => default;
        public float this[int axis]
        {
            get => axis switch { 0 => x, 1 => y, 2 => z, _ => throw new IndexOutOfRangeException() };
            set
            {
                if (axis == 0) x = value;
                else if (axis == 1) y = value;
                else if (axis == 2) z = value;
                else throw new IndexOutOfRangeException();
            }
        }
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 operator *(Vector3 a, float n) => new(a.x * n, a.y * n, a.z * n);
        public static Vector3 LerpUnclamped(Vector3 a, Vector3 b, float t) => a + (b - a) * t;
    }

    public record struct Bounds(Vector3 center, Vector3 size)
    {
        public Vector3 min => center - size * .5f;
        public Vector3 max => center + size * .5f;
        public void Expand(float amount) => size += new Vector3(amount, amount, amount);
        public static int Probes;
        public bool Contains(Vector3 p)
        {
            Probes++;
            return p.x >= min.x && p.x <= max.x && p.y >= min.y && p.y <= max.y && p.z >= min.z && p.z <= max.z;
        }
        public void Encapsulate(Vector3 p)
        {
            var lo = min;
            var hi = max;
            for (int i = 0; i < 3; i++)
            {
                lo[i] = Math.Min(lo[i], p[i]);
                hi[i] = Math.Max(hi[i], p[i]);
            }
            center = (lo + hi) * .5f;
            size = hi - lo;
        }
        public void Encapsulate(Bounds b) { Encapsulate(b.min); Encapsulate(b.max); }
    }

    public sealed class Mesh
    {
        public IndexFormat indexFormat;
        public Vector3[] vertices;
        public Vector2[] uv;
        public Color32[] colors32;
        public int[] triangles;
        public void Clear(bool keepVertexLayout) => (vertices, uv, colors32, triangles) =
            (Array.Empty<Vector3>(), Array.Empty<Vector2>(), Array.Empty<Color32>(), Array.Empty<int>());
        public void SetVertices(List<Vector3> points) => vertices = points.ToArray();
        public void SetUVs(int channel, List<Vector2> coords) => uv = coords.ToArray();
        public void SetColors(List<Color32> colors) => colors32 = colors.ToArray();
        public void SetTriangles(List<int> indices, int submesh) => triangles = indices.ToArray();
    }
}
