using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using UnityEngine;

namespace Assets.Scripts.GridSystem
{
    // Stationeers stores grid coordinates in decimeters. Cell centers are at odd meters.
    internal readonly record struct Grid3(int x, int y, int z)
    {
        internal Vector3 ToVector3() => new(x / 10f, y / 10f, z / 10f);
        public static Grid3 operator -(Grid3 a, Grid3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
    }
    internal readonly record struct WorldGrid
    {
        internal Grid3 Value { get; }
        internal WorldGrid(Grid3 grid) : this(grid.ToVector3()) { }
        internal WorldGrid(Vector3 p) => Value = new(Center(p.x), Center(p.y), Center(p.z));
        private static int Center(float coordinate) => (int)MathF.Floor(coordinate / 2f) * 20 + 10;
    }
}

namespace Assets.Scripts
{
    internal static class GameManager { internal static int FixedUpdateFrame; }
    internal sealed class RoomController
    {
        internal readonly HashSet<Grid3> Sealed = [];
        internal object GetRoom(WorldGrid grid) => Sealed.Contains(grid.Value) ? this : null;
        internal static bool IsRoomValid(object room) => room != null;
    }
    internal sealed class GridController
    {
        internal static readonly GridController World = new();
        internal readonly RoomController RoomController = new();
        internal Dictionary<Grid3, List<Structure>> FaceLookup => FaceIndex ??
            Panes.SelectMany(part => (part.BlockingGrids ?? []).Select(face => (face, part)))
                .GroupBy(pair => pair.face).ToDictionary(group => group.Key, group => group.Select(pair => pair.part).ToList());
        internal readonly List<Structure> Panes = [];
        internal readonly HashSet<Grid3> Solid = [];
        internal int FaceChecks;
        internal Dictionary<Grid3, List<Structure>> FaceIndex;
        internal IEnumerable<Structure> GetFaceStructures(Grid3 face)
        {
            FaceChecks++;
            if (FaceIndex != null) return FaceIndex[face];
            return Panes.Where(part => part.BlockingGrids.Contains(face));
        }
        internal bool CanContainAtmos(WorldGrid cell, bool allowCrewModules) => !Solid.Contains(cell.Value);
    }
    internal sealed class AtmosphericsController
    {
        internal static readonly AtmosphericsController World = new();
        internal readonly Dictionary<Grid3, float> Surfaces = [];
    }
    namespace Atmospherics { }
}

namespace Assets.Scripts.Objects
{
    internal class Structure : UnityEngine.Object
    {
        internal GridController GridController = GridController.World;
        internal Grid3[] BlockingGrids;
        internal string PrefabName = "StructureWindowPadded";
        internal bool IsCursor, IsBeingDestroyed, IsBroken, CanAirPass;
    }
    namespace Structures
    {
        internal class Wall : Structure
        {
            internal enum WallMaterial { Glass, Steel }
            internal WallMaterial WallMaterialType = WallMaterial.Glass;
        }
        internal class WallTransparent : Wall;
        internal class Door : Structure;
    }
}
namespace Objects { namespace Structures { } }

namespace MillersTide
{
    internal static class TideSurfProfile { internal const float MaximumCrest = .8f; }
    internal static class TideWaterMotion
    {
        internal static int Reads;
        internal static float LiquidSurface(AtmosphericsController world, Grid3 cell)
        {
            Reads++;
            return world.Surfaces.GetValueOrDefault(cell, float.NegativeInfinity);
        }
    }
    internal sealed class TideVisuals
    {
        internal bool WaterVisible = true;
        internal Func<Vector3, float> Wave;
        internal bool WaveVisible => Wave != null;
        internal bool Distant;
        internal float MaxY = float.PositiveInfinity;
        internal bool WaveAtPane(float x, float bottom) => WaveVisible && !Distant && bottom <= MaxY;
        internal float WaveDepthAt(Vector3 point) => Wave?.Invoke(point) ?? 0f;
        internal int SurfaceQueries;
        internal float SurfaceHeightAt(Vector3 point) { SurfaceQueries++; return Swell; }
        internal float Swell;
    }
    internal static class TideUnderwaterView
    {
        // Expose the inputs so the checks can distinguish calm and surge samples.
        internal static Color WaterColor(float daylight, float sunlight, float churn) => new(daylight, sunlight, churn);
    }
}
