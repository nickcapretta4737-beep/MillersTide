// Replace Unity scene objects and the global registry while exercising the real
// runtime hooks with the installed game's profiles and generated terrain.
using System.IO.Compression;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

internal static class TidePlugin
{
    public const string ModId = "local.millerstide";
    public const string WorldId = "MillerTide";
}
internal static class WorldManager { public static string CurrentWorldId = TidePlugin.WorldId; }
internal static class GameManager { public static bool RunSimulation = true; }
internal class Thing
{
    public bool IsCursor;
    public Vector3 ThingTransformPosition;
    public Vector3 Position;
}
internal class DeepMiner : Thing
{
    public Slot ExportSlot = new();
    public void CanConstruct() => throw new NotSupportedException();
}
internal class DeepMinerCartridge : Thing
{
    public Vector3 GetLocation() => ThingTransformPosition;
    public void Redraw() => throw new NotSupportedException();
}
internal class Transform { public Vector3 position; }
internal class Slot { public Transform Location = new(); public Ice Occupant; public Ice Get() => Occupant; }
internal class Ice(string id, Transform location)
{
    internal readonly string Id = id;
    internal readonly Transform Location = location;
    internal int Quantity;
    public void SetQuantity(int quantity) => Quantity = quantity;
}
internal static class OnServer
{
    public static void MoveToSlot(Ice ice, Slot slot)
    {
        if (!GameManager.RunSimulation || slot.Occupant != null || slot.Location != ice.Location)
            throw new InvalidOperationException("Invalid ice export.");
        slot.Occupant = ice;
    }
}
internal static class TideAsteroidIce
{
    internal static bool Missing;
    internal static string[] DeepIds(int index) => [$"Oxite{index}", $"Hydrogen{index}", $"Frost{index}"];
    internal static string Label(string id) => $"[{id}]";
    internal static Ice CreateAt(string id, Transform location) => Missing ? null : new Ice(id, location);
}
internal sealed class TestReagents : Reagents.ReagentAction
{
    public override void ToolTip(System.Text.StringBuilder text, int generations, Assets.Scripts.Objects.Thing prefab)
        => text.AppendLine("Native metal mix");
}

// Enumerate every equally likely combination without relying on a statistical tolerance.
internal sealed class BatchRoll(int chance, int type, int quantity) : System.Random
{
    public override int Next(int maxValue) => maxValue switch
    {
        4 => chance,
        3 => type,
        _ => throw new InvalidOperationException("Changed ice odds.")
    };
    public override int Next(int minValue, int maxValue) =>
        minValue == 3 && maxValue == 6 ? quantity : throw new InvalidOperationException("Changed batch size.");
}
internal static class DataCollection
{
    internal static readonly Dictionary<string, DeepMinablesGenerationData> Profiles = new();
    public static T Get<T>(string id) where T : class => Profiles.GetValueOrDefault(id) as T;
}
internal static class RegionManager
{
    public static readonly Region Surface = new() { Name = new LocalizedStringReference("Surface") };
    public static bool TryGetRegionAtWorldPosition(RegionSet set, Vector3 point, out Region region)
    {
        region = Surface;
        return true;
    }
}

internal class OctTreeCluster;
internal static class VoxelTerrain
{
    internal static OctTreeCluster ReadOnlyOctree = new();
    internal static object Octree = new();
    internal static readonly HashSet<Vector3Int> Excavated = new();
    private static readonly Dictionary<int, (byte[] Bytes, int[] End)> Tiles = new();

    public static float GetDensityWorldSpace(Vector3Int p) =>
        Excavated.Contains(p) ? 0f : GetReadonlyDensityWorldSpace(p) / 256f;

    // CanConstruct requires at most 6,000 L of air in the 8,000 L terrain
    // cell. The native octree stores the integer mean of eight child bytes.
    internal static bool SupportsMiner(Vector3Int center)
    {
        int sum = 0;
        for (int c = 0; c < 8; c++)
            sum += GetReadonlyDensityWorldSpace(center - new Vector3Int(c & 1, c >> 1 & 1, c >> 2));
        return sum / 8 >= 64;
    }

    // Decode the actual Terrain*.dat, including octree child order and both
    // tile address bits on each axis. The drill must work on every rock.
    internal static void Load(string path, params int[] extraTiles)
    {
        foreach (int index in TideAsteroidLayout.Tiles.Concat(extraTiles).Distinct())
        {
            using var file = File.OpenRead(Path.Combine(path, $"Terrain{index}.dat"));
            using var gzip = new GZipStream(file, CompressionMode.Decompress);
            using var buffer = new MemoryStream();
            gzip.CopyTo(buffer);
            byte[] bytes = buffer.ToArray();
            int[] end = new int[bytes.Length];
            int Skip(int cursor)
            {
                int start = cursor;
                switch (bytes[cursor++])
                {
                    case 0:
                        for (int i = 0; i < 8; i++) cursor = Skip(cursor);
                        break;
                    case 1: cursor += 2; break;
                    default: throw new InvalidDataException("Unknown node type.");
                }
                return end[start] = cursor;
            }
            if (BitConverter.ToInt32(bytes) != 10 || Skip(4) != bytes.Length - 4)
                throw new InvalidDataException($"Bad terrain tile {index}.");
            Tiles[index] = (bytes, end);
        }
    }

    internal static byte GetReadonlyDensityWorldSpace(Vector3Int point)
    {
        int x = point.x + 2048, y = point.y, z = point.z + 2048;
        int Child(int bit) => (x >> bit & 1) | (y >> bit & 1) << 1 | (z >> bit & 1) << 2;
        var (bytes, end) = Tiles[8 * Child(11) + Child(10)];
        int cursor = 4;
        for (int bit = 9; bytes[cursor] == 0; bit--)
        {
            cursor++;
            for (int i = Child(bit); i > 0; i--) cursor = end[cursor];
        }
        return bytes[cursor + 1];
    }
}
