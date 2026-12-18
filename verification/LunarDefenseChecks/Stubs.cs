using UnityEngine;

namespace MillersTide
{
    internal static class TidePlugin { public const string WorldId = "MillerTide"; }
}

namespace TerrainSystem
{
    internal static class VoxelTerrain
    {
        public static object ReadOnlyOctree => null;
        public static byte GetReadonlyDensityWorldSpace(Vector3Int cell) => throw new NotSupportedException();
    }
}

namespace Assets.Scripts
{
    internal static class WorldManager { public static string CurrentWorldId = MillersTide.TidePlugin.WorldId; }
    internal sealed class GridController { public static GridController World = new(); }
}

namespace UnityEngine
{
    internal static class Animator
    {
        public static int StringToHash(string name) => name.GetHashCode(StringComparison.Ordinal);
    }
}

namespace Assets.Scripts.GridSystem
{
    internal readonly record struct Grid3(Vector3 Point)
    {
        public Vector3 ToVector3() => Point;
    }
}

namespace Assets.Scripts.Objects
{
    internal readonly record struct CanConstructInfo(bool CanConstruct, string ErrorMessage)
    {
        public static CanConstructInfo InvalidPlacement(string reason) => new(false, reason);
    }
    internal sealed class MultiConstructor
    {
        public string PrefabName = MillersTide.TideLunarDefense.KitName;
    }
}

namespace Assets.Scripts.Networking
{
    internal sealed class CreateStructureInstance
    {
        public Objects.Pipes.Device Prefab;
        public GridController GridController = GridController.World;
        public Vector3 WorldPosition;
    }

    internal sealed class ConstructionCreationMessage
    {
        public int PrefabHash;
        public Vector3 WorldPosition;
        public GridSystem.Grid3 LocalGrid;
    }
}

namespace Assets.Scripts.Objects.Pipes
{
    internal sealed class Pose
    {
        public Vector3 position;
        public Quaternion rotation = Quaternion.identity;
        public Vector3 TransformPoint(Vector3 offset) => position + rotation * offset;
    }

    internal sealed class Device
    {
        public sealed class Devices : List<Device> { public IEnumerable<Device> Active() => this; }
        public static readonly Devices AllDevices = new();
        public string PrefabName = MillersTide.TideLunarDefense.StructureName;
        public long ReferenceId;
        public bool IsCursor, IsBeingDestroyed, IsBroken, IsStructureCompleted = true, OnOff = true, Powered = true;
        public GridController GridController = GridController.World;
        public readonly Pose ThingTransform = new();
        public static implicit operator bool(Device device) => device != null;
    }
}
