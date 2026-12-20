using UnityEngine;
using UnityEngine.Rendering;

namespace UnityEngine.Rendering
{
    internal enum MeshUpdateFlags { DontRecalculateBounds }
    internal enum IndexFormat { UInt16, UInt32 }
}

namespace UnityEngine
{
    internal readonly record struct Bounds(Vector3 center, Vector3 size)
    {
        internal Vector3 extents => size * 0.5f;
        internal Vector3 min => center - extents;
        internal Vector3 max => center + extents;
    }
    internal readonly record struct Vector2Int(int x, int y);
    internal record struct Vector2(float x, float y)
    {
        internal static Vector2 zero => default;
        internal static Vector2 one => new(1, 1);
        internal static Vector2 up => new(0, 1);
        internal static Vector2 right => new(1, 0);
        internal float sqrMagnitude => x * x + y * y;
        internal Vector2 normalized => sqrMagnitude > 0f ? this / MathF.Sqrt(sqrMagnitude) : default;
        internal static float Dot(Vector2 a, Vector2 b) => a.x * b.x + a.y * b.y;
        public static Vector2 operator /(Vector2 a, float b) => a * (1f / b);
        public static Vector2 operator +(Vector2 a, Vector2 b) => new(a.x + b.x, a.y + b.y);
        public static Vector2 operator -(Vector2 a, Vector2 b) => new(a.x - b.x, a.y - b.y);
        public static Vector2 operator *(Vector2 a, float b) => new(a.x * b, a.y * b);
    }
    internal record struct Color32(byte r, byte g, byte b, byte a)
    {
        public static implicit operator Color(Color32 c) => new(c.r / 255f, c.g / 255f, c.b / 255f, c.a / 255f);
        internal static Color32 Lerp(Color32 first, Color32 second, float t)
        {
            Color c = Color.Lerp(first, second, t) * 255f;
            return new((byte)c.r, (byte)c.g, (byte)c.b, (byte)c.a);
        }
    }
    internal sealed class Mesh
    {
        // Keep LINQ and array cloning in the test double out of animation measurements.
        internal bool SkipUpload;
        internal Vector3[] Vertices = [];
        internal Vector2[] Uvs = [];
        internal int[] Triangles = [];
        internal Color[] Colors = [];
        internal Bounds bounds;
        internal IndexFormat indexFormat;
        internal int subMeshCount;
        internal int vertexCount => Vertices.Length;
        internal void SetVertices(IReadOnlyList<Vector3> vertices) => Vertices = vertices.ToArray();
        internal void SetVertices(Vector3[] vertices, int start, int count, MeshUpdateFlags flags)
        {
            if (!SkipUpload) Vertices = vertices.AsSpan(start, count).ToArray();
        }
        internal void SetTriangles(IReadOnlyList<int> indices, int layer, bool calculateBounds)
        {
            if (!SkipUpload && layer == 0) Triangles = indices.ToArray();
        }
        internal void SetColors(Color[] colors) { if (!SkipUpload) Colors = colors.ToArray(); }
        internal void SetTriangles(int[] indices, int start, int count, int layer, bool calculateBounds)
        {
            if (SkipUpload) return;
            Triangles = indices.AsSpan(start, count).ToArray();
            if (Triangles.Any(i => i < 0 || i >= vertexCount))
                throw new InvalidOperationException("Out-of-range mesh index");
        }
        internal void Clear(bool keepVertexLayout) { }
        internal void SetColors(IReadOnlyList<Color32> colors, int start = 0, int count = 0)
        {
            if (!SkipUpload) Colors = colors.Skip(start).Take(count).Select(c => (Color)c).ToArray();
        }
        internal void SetUVs(int channel, IReadOnlyList<Vector2> uvs, int start = 0, int count = 0)
        {
            if (!SkipUpload) Uvs = uvs.Skip(start).Take(count == 0 ? uvs.Count : count).ToArray();
        }
    }
}

namespace MillersTide
{
    internal sealed class TideOceanCoast
    {
        internal int Revision = 1;
        internal bool Beach, Disconnected;
        internal float Depth = 3f;
        internal static bool IsAuthoredWater(float x, float z, float seaLevel) => true;
        internal void Sample(float x, float z, out float distance, out float depth) =>
            (distance, depth) = Beach ? (x, x * 0.12f) : (80f, Depth);
        internal void Sample(float x, float z, out float distance, out float depth, out bool swell)
        {
            Sample(x, z, out distance, out depth);
            swell = !Disconnected;
        }
    }
    internal readonly record struct TideOceanReflection(float Strength)
    {
        internal float Daylight => 1f;
        internal Vector2 Bearing => new(1f, 0f);
        internal Color SurfaceGain() => Color.white * Strength;
    }
    internal sealed class TideOceanDryGround
    {
        internal int Revision => 0;
        internal bool HasCuts => false;
        internal bool Covers(float minX, float maxX, float minZ, float maxZ) => false;
    }
}
