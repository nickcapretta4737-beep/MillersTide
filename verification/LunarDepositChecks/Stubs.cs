using System.Collections.Concurrent;
using Assets.Scripts.Networking;
using MillersTide;
using TerrainSystem;
using UnityEngine;

namespace MillersTide
{
    internal static class TidePlugin { internal const string WorldId = "MillerTide", ModId = "test"; }
    internal sealed record TidePersistence(string LoadedDeposits);
    internal static class Time { public static float unscaledTime; }
    internal static class Debug
    {
        public static void LogWarning(string message) => throw new InvalidOperationException(message);
    }
    internal static class TideLunarImpacts
    {
        internal const int Count = 32;
        internal const double Spacing = 2.8d;
        internal static long Day(int seed, long number) => 8 * number;
        internal static readonly HashSet<(int, int)> Covered = new();
        internal static int OpenSurfaces(Span<Vector3> samples)
        {
            int mask = 0;
            for (int i = 0; i < samples.Length; ++i)
            {
                var sample = samples[i];
                var key = (Mathf.FloorToInt(sample.x), Mathf.FloorToInt(sample.z));
                if (Covered.Contains(key)) continue;
                samples[i].y = VoxelTerrain.Top(key) + 1;
                mask |= 1 << i;
            }
            return mask;
        }
    }
    internal static class TideAsteroidOres
    {
        public static Vein CreateVein(VeinGenerationData data, Vector3Int root, Minable[] nodes) =>
            new(data, root, nodes);
    }
}

namespace TerrainSystem
{
    internal sealed record VeinGenerationData(string Id);
    internal readonly record struct Minable(byte X, byte Y, byte Z, byte ParentIndex, bool IsActive)
    {
        public static Minable SetActive(Minable node, bool value) => node with { IsActive = value };
        public static Vector3Int WorldPositionInt(byte x, byte y, byte z, Vector3Int root) =>
            root + new Vector3Int(x - 127, y - 127, z - 127);
        public Vector3Int At(Vector3Int root) => WorldPositionInt(X, Y, Z, root);
    }
    internal sealed class Vein(VeinGenerationData data, Vector3Int root, Minable[] nodes)
    {
        public static readonly ConcurrentDictionary<Vector3Int, List<Vein>> VeinsLookup = new();
        public string Id => data.Id;
        public BoundsInt VeinBounds
        {
            get
            {
                var points = nodes.Select(n => n.At(root)).ToArray();
                var min = points.Aggregate(Vector3Int.Min);
                return new(min, points.Aggregate(Vector3Int.Max) + Vector3Int.one - min);
            }
        }
        public IEnumerable<Vector3Int> Active => nodes.Where(n => n.IsActive).Select(n => n.At(root));
        public static Vector3Int Bucket(Vector3Int p) => VoxelTerrain.WorldToOctreeSpaceClamped(p) / 32 * 32;
        public static Vein GetVeinAtPosition(Vector3Int p) =>
            VeinsLookup.TryGetValue(Bucket(p), out var list) ? list.FirstOrDefault(v => v.Active.Contains(p)) : null;
        public void Mine(Vector3Int p)
        {
            int i = Array.FindIndex(nodes, n => n.IsActive && n.At(root) == p);
            if (i < 0) throw new InvalidOperationException("Mining missing ore");
            // Native mining mutates the same array that CreateVein installed.
            nodes[i] = Minable.SetActive(nodes[i], false);
        }
        public static Vein Natural(Vector3Int p)
        {
            var vein = new Vein(new("Natural"), p, [new(127, 127, 127, 0, true)]);
            VeinsLookup.GetOrAdd(Bucket(p), _ => new()).Add(vein);
            return vein;
        }
    }
    internal static class VoxelTerrain
    {
        public static bool Instance => true;
        public static object Octree { get; } = new();
        public static object ReadOnlyOctree => null;
        public static byte GetReadonlyDensityWorldSpace(Vector3Int p) => throw new NotSupportedException();
        public static readonly Dictionary<(int, int), int> Heights = new();
        public static int Top((int, int) key) => Heights.GetValueOrDefault(key, 3383);
        public static float GetDensityWorldSpace(Vector3Int p) => p.y <= Top((p.x, p.z)) ? 1f : 0f;
        public static Vector3Int WorldToOctreeSpaceClamped(Vector3Int p) => p + new Vector3Int(2048, 0, 2048);
        public static readonly List<Vector3Int> Refreshes = new();
        public static Job DirtyAllMinables(Vector3Int root) { Refreshes.Add(root); return default; }
        public readonly struct Job { public void Forget() { } }
    }
}

namespace Assets.Scripts
{
    internal static class DataCollection
    {
        public static T Get<T>(string id) where T : class =>
            id == "MillerTideImpactCobalt" ? new VeinGenerationData(id) as T : null;
    }
    internal static class WorldManager { public static int Seed = 713; public static string CurrentWorldId = TidePlugin.WorldId; }
    internal static class GameManager { public static bool RunSimulation = true; }
}

namespace Assets.Scripts.Networking
{
    internal static class NetworkManager
    {
        private static readonly long _hostId = 24;
        public static long Host => _hostId;
        public static bool IsClient;
        public static bool IsServer => !IsClient;
    }
    internal enum ClientState { Joining, Ready }
    internal sealed class Client(bool host, ClientState status)
    {
        public bool IsHost => host;
        public ClientState state = status;
        public readonly List<TideDepositMessage> Received = new();
    }
    internal static class NetworkBase { public static readonly List<Client> Clients = new(); }
    public sealed class RocketBinaryWriter(Stream s) : BinaryWriter(s)
    {
        public void WriteInt64(long value) => Write(value);
        public void WriteString(string value) => Write(value);
    }
    public sealed class RocketBinaryReader(Stream s) : BinaryReader(s);
}

namespace LaunchPadBooster
{
    internal sealed class Mod
    {
        public Mod(string name, string version) { }
        public readonly Network Networking = new();
        internal sealed class Network { public void RegisterMessage<T>() { } }
    }
}

namespace LaunchPadBooster.Networking
{
    public interface INetworkMessage
    {
        void Serialize(RocketBinaryWriter writer);
        void Deserialize(RocketBinaryReader reader);
        void Process(long clientId);
    }
    internal static class Wire
    {
        // Exercise the production message's serializer and parser on every send.
        internal static void SendToClient(this TideDepositMessage message, Client client)
        {
            using var stream = new MemoryStream();
            using var writer = new RocketBinaryWriter(stream);
            message.Serialize(writer);
            stream.Position = 0;
            using var reader = new RocketBinaryReader(stream);
            var received = new TideDepositMessage();
            received.Deserialize(reader);
            if (stream.Position != stream.Length) throw new InvalidDataException("Partial read");
            client.Received.Add(received);
        }
    }
}
