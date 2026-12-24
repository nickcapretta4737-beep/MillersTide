using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using UnityEngine;

namespace UnityEngine
{
    public readonly record struct Vector3Int(int x, int y, int z)
    {
        public static Vector3Int FloorToInt(Vector3 point) =>
            new((int)MathF.Floor(point.x), (int)MathF.Floor(point.y), (int)MathF.Floor(point.z));
    }
}

namespace TerrainSystem
{
    internal static class VoxelConstants
    {
        internal const int Offset = 2048;
        internal const int Size = 2 * Offset;
        internal static readonly Vector3 TerrainMeshOffset = new(0.499f, 0.499f, 0.499f);
    }

    internal sealed class VoxelTerrain
    {
        internal static readonly VoxelTerrain Instance = new();
        internal sealed class Tree { public object Root = new(); }
        internal static Tree Octree = new();
        internal static object ReadOnlyOctree = new();
        internal static int CoastX = int.MinValue;
        internal static float? RoofHeight;
        internal bool OctreeRaycast(Vector3 from, Vector3 direction, out Vector3? roof)
        {
            roof = RoofHeight.HasValue ? new Vector3(from.x, RoofHeight.Value, from.z) : null;
            return roof.HasValue;
        }
        internal static byte GetReadonlyDensityWorldSpace(Vector3Int p) => p.x < CoastX ? (byte)255 : (byte)0;
        internal static readonly Dictionary<Vector3Int, byte> Live = new();
        internal static int Reads;
        internal static int SolidThrough = -1;
        internal static float GetDensityWorldSpace(Vector3Int p)
        {
            Reads++;
            return p.y <= SolidThrough ? 1f : Live.GetValueOrDefault(p) / 255f;
        }
        public static implicit operator bool(VoxelTerrain terrain) => terrain != null;
    }
}

namespace Assets.Scripts.Objects
{
    public class Thing { }
    public class Swatch { public object Normal = new(); }
    public class RepairTool
    {
        public RepairTool ToolEntry2 => this;
        public string PrefabName = "ItemIronSheets";
        public bool IsValid() => true;
    }
    public enum ChangeDamageType { Increment }
    public enum DamageUpdateType { Brute }
    public sealed class IndestructableDamageState
    {
        public bool Indestructable;
        public float Total, MaxDamage = 100f;
        public void Damage(ChangeDamageType _, float amount, DamageUpdateType type) => Total += amount;
    }
}

namespace Assets.Scripts.Objects.Items
{
    public class PureIce : Thing
    {
        public object ParentSlot;
        public bool IsBeingDestroyed;
        public Atmospherics.Chemistry.GasType GasType;
    }
}

namespace Assets.Scripts.Objects.Structures
{
    public sealed class Wall : Structure
    {
        public bool Unsealed;
        public override bool CanAirPass => Unsealed;
    }
}

namespace MillersTide
{
    internal static class OcclusionManager
    {
        internal static class AllThings
        {
            internal static Thing[] Panels = [];
            internal static Thing[] Active() => Panels;
        }
    }
    internal static class TideTerrainShelter
    {
        internal static bool Locked;
        internal static int Probes;
        internal static bool IsTerrainLocked(Vector3 center)
        {
            Probes++;
            return Locked;
        }
    }
    internal sealed partial class WaveImpact
    {
        internal void PublishFloodForTest(WorldGrid grid) => _roomWater.Publish(GridController.World, [grid]);
        private static readonly Vector3[] FrameFaces =
            [Vector3.right, -Vector3.right, Vector3.forward, -Vector3.forward, Vector3.up, -Vector3.up];
        private static bool CanAffectStructure(Structure s) =>
            s && !s.IsCursor && !s.IsBeingDestroyed && !IsSteelFrame(s) && !s.DamageState.Indestructable;
        private static bool IsOutdoorBreachSide(WorldGrid grid) =>
            !Cell.IsInCrewModule(GridController.World.GetCell(grid), out _) &&
            GridController.World.GetCell(grid).IsOpenAir(allowCrewModules: false);
    }
}
