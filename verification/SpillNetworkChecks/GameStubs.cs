using Assets.Scripts.Networking;
using Assets.Scripts.GridSystem;
using MillersTide;

namespace UnityEngine
{
    public static class Time { public static float unscaledTime; }
    public static class Application { public static bool isBatchMode; }
    public static class Debug { public static int Warnings; public static void LogWarning(string message) => Warnings++; }
    public readonly record struct Vector3(float x, float y, float z)
    {
        public static Vector3 up => new(0f, 1f, 0f);
        public static float Dot(Vector3 a, Vector3 b) => a.x*b.x + a.y*b.y + a.z*b.z;
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x-b.x, a.y-b.y, a.z-b.z);
        public static Vector3 operator *(Vector3 a, float n) => new(a.x*n, a.y*n, a.z*n);
        public float sqrMagnitude => x * x + y * y + z * z;
    }
}

namespace Assets.Scripts.Objects.Entities
{
    public class Human
    {
        private static readonly List<Human> humans = new();
        public static int Scans;
        public static List<Human> AllHumans { get { ++Scans; return humans; } }
        public ulong OwnerClientId;
        public bool IsBeingDestroyed, IsDead;
        public static int CenterReads;
        private UnityEngine.Vector3 center;
        public UnityEngine.Vector3 CenterPosition
        {
            get { ++CenterReads; return center; }
            set => center = value;
        }
        public static implicit operator bool(Human player) => player != null;
    }
}

namespace Assets.Scripts.GridSystem
{
    public enum GameState { Running, Paused, None }
    public readonly record struct Grid3(int x, int y, int z)
    {
        public UnityEngine.Vector3 ToVector3() => new(x / 10f, y / 10f, z / 10f);
    }
    public static class WorldGrid { public const int WORLD_EXTENTS = 81920; }
}

namespace Assets.Scripts
{
    public static class GameManager { public static GameState GameState; public static bool RunSimulation = true, IsBatchMode; }
    public static class WorldManager { public static string CurrentWorldId = TidePlugin.WorldId; public static bool IsGamePaused; public static int Seed = 51; }
}

namespace Assets.Scripts.Networking
{
    public enum NetworkRole { Server, Client }
    public enum ClientState { Ready, Joining }
    public class Client { public bool IsHost, Failed; public ClientState state; public ulong ClientId; }
    public static class NetworkBase { public static List<Client> Clients = new(); }
    public static class NetworkManager
    {
        public static NetworkRole NetworkRole;
        public static bool IsClient => NetworkRole == NetworkRole.Client;
        public static bool IsServer => NetworkRole == NetworkRole.Server;
        private static long _hostId = 7;
        public static long HostId { get => _hostId; set => _hostId = value; }
    }

    public class RocketBinaryWriter(Stream target) : BinaryWriter(target)
    {
        public void WriteInt64(long n) => Write(n);
        public void WriteInt32(int n) => Write(n);
        public void WriteByte(byte n) => Write(n);
        public void WriteSingle(float n) => Write(n);
        public void WriteBoolean(bool n) => Write(n);
    }
    public class RocketBinaryReader(Stream source) : BinaryReader(source);
}

namespace LaunchPadBooster
{
    public class Mod
    {
        public Mod(string id, string version) { }
        public Networking.Relay Networking = new();
    }
}

namespace LaunchPadBooster.Networking
{
    public interface INetworkMessage { }
    public class Relay
    {
        public static readonly List<Type> Registered = new();
        public void RegisterMessage<T>() => Registered.Add(typeof(T));
    }
    public static class Messages
    {
        public static readonly List<(TideSeasonMessage Packet, Client Target)> Seasons = new();
        public static void SendToClient(this TideSeasonMessage packet, Client target)
        {
            if (target.Failed) throw new IOException("Client disconnected");
            Seasons.Add((packet, target));
        }
        public static readonly List<(TideSpillMessage Packet, Client Target)> Sent = new();
        public static readonly List<(TideDrainMessage Packet, Client Target)> Drains = new();
        public static readonly List<(TideLeakMessage Packet, Client Target)> Leaks = new();
        public static void SendToClient(this TideLeakMessage packet, Client target)
        {
            if (target.Failed) throw new IOException("Client disconnected");
            Leaks.Add((packet, target));
        }
        public static void SendToClient(this TideDrainMessage packet, Client target)
        {
            if (target.Failed) throw new IOException("Client disconnected");
            Drains.Add((packet, target));
        }
        public static readonly List<(TideSurgeMessage Packet, Client Target)> Surges = new();
        public static void SendToClient(this TideSurgeMessage packet, Client target)
        {
            if (target.Failed) throw new IOException("Client disconnected");
            Surges.Add((packet, target));
        }
        public static void SendToClient(this TideSpillMessage packet, Client target)
        {
            if (target.Failed) throw new IOException("Client disconnected");
            Sent.Add((packet, target));
        }
    }
}

namespace MillersTide
{
    internal static class TidePlugin
    {
        internal const string ModId = "test", WorldId = "MillerTide";
        internal static bool IsWorldSession() => Assets.Scripts.WorldManager.CurrentWorldId == WorldId &&
            Assets.Scripts.GameManager.GameState is GameState.Running or GameState.Paused;
    }
    internal static class TidePersistence { internal static bool SeasonsEnabled = true; }
    internal static class WaveImpact { internal const int MaximumFloodedCells = 2048; }
}

namespace BepInEx.Configuration
{
    public sealed class ConfigEntry<T> { public T Value; }
    public sealed class ConfigFile
    {
        public ConfigEntry<bool> Entry;
        public ConfigEntry<bool> Bind(string section, string key, bool initial, string description)
        {
            if (section != "Server" || key != "Seasons" || !initial) throw new Exception("Wrong server setting");
            return Entry ??= new() { Value = initial };
        }
    }
}
