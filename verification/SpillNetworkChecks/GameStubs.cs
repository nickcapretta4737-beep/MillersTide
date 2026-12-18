using Assets.Scripts.Networking;
using Assets.Scripts.GridSystem;
using MillersTide;

namespace UnityEngine
{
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
        public static readonly List<Human> AllHumans = new();
        public ulong OwnerClientId;
        public bool IsBeingDestroyed, IsDead;
        public UnityEngine.Vector3 CenterPosition;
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
    public static class GameManager { public static GameState GameState; public static bool RunSimulation = true; }
    public static class WorldManager { public static string CurrentWorldId = TidePlugin.WorldId; public static bool IsGamePaused; }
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
        public static readonly List<(TideSpillMessage Packet, Client Target)> Sent = new();
        public static readonly List<(TideDrainMessage Packet, Client Target)> Drains = new();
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
    internal static class TidePlugin { internal const string ModId = "test", WorldId = "MillerTide"; }
    internal static class WaveImpact { internal const int MaximumFloodedCells = 2048; }
}
