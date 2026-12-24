using Assets.Scripts;
using Assets.Scripts.GridSystem;
using UnityEngine;

namespace UnityEngine
{
    internal readonly record struct Vector3(float x, float y, float z)
    {
        internal float sqrMagnitude => x * x + y * y + z * z;
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
        internal static Vector3 Lerp(Vector3 a, Vector3 b, float t) =>
            new(float.Lerp(a.x, b.x, t), float.Lerp(a.y, b.y, t), float.Lerp(a.z, b.z, t));
    }
    internal static class Mathf
    {
        internal static float Max(float a, float b) => MathF.Max(a, b);
        internal static float Min(float a, float b) => MathF.Min(a, b);
        internal static int FloorToInt(float value) => (int)MathF.Floor(value);
        internal static float Sqrt(float value) => MathF.Sqrt(value);
        internal static float Clamp01(float value) => Math.Clamp(value, 0f, 1f);
        internal static float InverseLerp(float a, float b, float value) => Clamp01((value - a) / (b - a));
    }
}

namespace Assets.Scripts
{
    internal sealed class GridController { internal static readonly GridController World = new(); }
    internal static class GameManager { internal static int FixedUpdateFrame; }
    internal sealed class RoomController
    {
        internal static RoomController World = new();
        internal readonly Dictionary<WorldGrid, Room> Cells = new();
        internal Room GetRoom(WorldGrid grid) => Cells.GetValueOrDefault(grid);
        internal Room GetRoom(Vector3 point) => GetRoom(new WorldGrid(point));
        internal static bool IsRoomValid(Room room) => room is { IsDeletionCandidate: false };
    }
    internal sealed class AtmosphericsController
    {
        internal static readonly AtmosphericsController World = new();
        internal readonly Dictionary<Grid3, float> Surfaces = new();
    }
    internal static class CameraController { internal static bool IsThirdPerson; }
}

namespace Assets.Scripts.GridSystem
{
    internal readonly record struct Grid3(int x, int y, int z)
    {
        internal static Grid3 Up => new(0, 20, 0);
        internal Vector3 ToVector3() => new(x * 0.1f, y * 0.1f, z * 0.1f);
        public static Grid3 operator +(Grid3 a, Grid3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
    }
    internal readonly record struct WorldGrid(Grid3 Value)
    {
        internal WorldGrid(Vector3 p) : this(new Grid3(Axis(p.x), Axis(p.y), Axis(p.z))) { }
        private static int Axis(float value) => 10 + 20 * (int)MathF.Round((value - 1f) / 2f);
    }
    internal sealed class Room { internal bool IsDeletionCandidate; }
    internal sealed class Cabin { internal bool IsOpen; }
    internal static class Cell
    {
        internal static readonly Dictionary<WorldGrid, Cabin> Modules = new();
        internal static bool IsInCrewModule(WorldGrid grid, out Cabin cabin) => Modules.TryGetValue(grid, out cabin);
    }
}

namespace Assets.Scripts.Objects.Entities
{
    internal sealed class Human
    {
        internal static Human LocalHuman;
        internal Vector3 CenterPosition;
        internal WorldGrid WorldGrid;
        internal Room Room;
        internal GridController GridController = GridController.World;
        public static implicit operator bool(Human player) => player != null;
    }
}

namespace MillersTide
{
    internal static class TideWaterMotion
    {
        internal static float LiquidSurface(AtmosphericsController atmosphere, Grid3 grid) =>
            atmosphere.Surfaces.GetValueOrDefault(grid, float.NegativeInfinity);
    }
    internal static class TideSurfProfile { internal const float MaximumCrest = 0.8f; }
    internal sealed class TideVisuals
    {
        private const int Columns = 3;
        private readonly Vector3[] vertices = new Vector3[Columns * TideWaveLook.RenderRows];
        internal bool WaveVisible;
        internal float Swell;

        internal TideVisuals()
        {
            for (int i = 0; i < Columns; i++)
            {
                float x = (i - 1) * 16;
                var shape = TideWaveLook.GetColumn(x);
                for (int row = 0; row < TideWaveLook.RenderRows; row++)
                {
                    shape.GetRenderPoint(row, TideSchedule.CrestHeight, new TideWaveLook.Shoulder(0f), out float y, out float z, out _);
                    vertices[Columns * row + i] = new(x, y, z);
                }
            }
        }
        internal float SurfaceHeightAt(Vector3 point) => Swell;
        internal float WaveDepthAt(Vector3 p) => WaveVisible
            ? TideWaveImmersion.DepthAt(new(-p.z, p.y - TideSchedule.SeaLevel, p.x - 30f), vertices, Columns)
            : 0f;
    }
}
