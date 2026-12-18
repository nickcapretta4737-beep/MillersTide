using System.Reflection;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Networking;

namespace MillersTide
{
    static class TidePlugin { public const string ModId = "test", WorldId = "MillerTide"; }
    static class TideSchedule { internal static bool IsFinite(double n) => double.IsFinite(n); }
}

namespace UnityEngine
{
    static class Debug { public static void LogWarning(string message) => Console.WriteLine(message); }
    static class Time { public static float unscaledTime; }
}

namespace Assets.Scripts.GridSystem { enum GameState { Joining, Loading, Running, Paused } }
namespace Assets.Scripts.Serialization
{
    static class XmlSaveLoad
    {
        internal class WorldData(IEnumerable<long> ids)
        {
            public IEnumerable<Thing> GetThings() => ids.Select(id => new Thing(id));
        }
    }
    class Settings
    {
        public static Settings CurrentData = new();
        public bool StartLocalHost;
    }
}
namespace Assets.Scripts.Networking
{
    static class NetworkManager
    {
        public static bool IsClient, IsServer;
        public static ulong LocalClientId;
        private static long _hostId = 17;
        public static long HostId => _hostId;
    }
    enum ClientState { Joining, Ready }
    class Client
    {
        public bool IsHost;
        public ClientState state;
        public ulong ClientId;
    }
    static class NetworkBase { public static readonly List<Client> Clients = new(); }
    public class RocketBinaryWriter(Stream stream) : BinaryWriter(stream)
    {
        public void WriteInt64(long value) => Write(value);
        public void WriteDouble(double value) => Write(value);
    }
    public class RocketBinaryReader(Stream stream) : BinaryReader(stream);
}
namespace LaunchPadBooster
{
    class Mod
    {
        public Mod(string id, string version) { }
        public readonly Networking.Relay Networking = new();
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
    class Relay
    {
        public void RegisterMessage<T>() where T : INetworkMessage, new() => Messages.Registered.Add(typeof(T));
    }
    static class Messages
    {
        public static readonly HashSet<Type> Registered = new();
        public static readonly List<(Client Client, MillersTide.TideArrivalMessage Message)> Sent = new();
        public static void SendToClient(this MillersTide.TideArrivalMessage message, Client client)
        {
            if (!Registered.Contains(message.GetType())) throw new Exception("Unregistered message");
            using var wire = new MemoryStream();
            using var writer = new RocketBinaryWriter(wire);
            message.Serialize(writer);
            writer.Flush();
            wire.Position = 0;
            using var reader = new RocketBinaryReader(wire);
            var copy = new MillersTide.TideArrivalMessage();
            copy.Deserialize(reader);
            if (wire.Position != wire.Length) throw new Exception("Unread packet bytes");
            Sent.Add((client, copy));
        }
    }
}
namespace Assets.Scripts.Objects
{
    class Thing(long id)
    {
        public long ReferenceId => id;
        public static implicit operator bool(Thing target) => target != null;
    }
}
namespace Assets.Scripts.Objects.Entities
{
    class Human(long id) : Thing(id)
    {
        public static readonly List<Human> AllHumans = new();
        public static Human LocalHuman;
        public bool IsLocalPlayer, HasAuthority, IsDead, IsBeingDestroyed;
        public ulong OwnerClientId;
        public static Human CreateCharacter(ulong client, string name, object cosmetics, bool respawn) => throw new NotImplementedException();
    }
}
namespace Assets.Scripts
{
    static class GameManager
    {
        public static GridSystem.GameState GameState;
        public static bool IsBatchMode;
        public static bool RunSimulation => !NetworkManager.IsClient;
        public static readonly Dictionary<ulong, object> ClientInfo = new();
        public static object GetClientInfo(ulong client) => ClientInfo.GetValueOrDefault(client);
    }
    enum SpawnEvent { NewWorld, NewPlayer }
    class SpawnData
    {
        public string Id;
        public SpawnEvent EventType;
        public void Execute(Thing parent, Human player) => throw new NotImplementedException();
    }
}

class WorldSetting
{
    public static WorldSetting Current = new();
    public string Id = "MillerTide";
}

class OrbitalSimulation
{
    public static OrbitalSimulation System;
    public int DayLengthSeconds = 1200;
    public double SignedDayAngle = -368.123;
    public double? SyncedRate;
    public double TimeScale => SyncedRate ?? CalculateTimeScale(this);
    public object PlayerBody = new();
    public double SimulationTimeSeconds = 12345.67;
    public static double CalculateTimeScale(OrbitalSimulation sky) => sky.SignedDayAngle / sky.DayLengthSeconds;
}

static class ThingSpawnData { public static readonly HashSet<long> PreSpawnedThingIds = new(); }

namespace HarmonyLib
{
    static class AccessTools
    {
        public static MethodInfo DeclaredMethod(Type type, string name, Type[] signature = null) =>
            signature == null ? type.GetMethod(name) : type.GetMethod(name, signature);
    }
    class HarmonyMethod(Type type, string name)
    {
        public readonly MethodInfo Handler = type.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static);
    }
    class Harmony
    {
        public readonly Dictionary<Type, (MethodInfo Before, MethodInfo After)> Hooks = new();
        public void Patch(MethodInfo target, HarmonyMethod prefix, HarmonyMethod postfix) =>
            Hooks.Add(target.DeclaringType, (prefix.Handler, postfix.Handler));
    }
}
