using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Entities;
using MillersTide;
using UnityEngine;

namespace UnityEngine
{
    public struct Vector3(float x, float y, float z)
    {
        public float x = x, y = y, z = z;
        public static Vector3 up => new(0, 1, 0);
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 operator *(Vector3 a, float scale) => new(a.x * scale, a.y * scale, a.z * scale);
        public static float Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
        public float sqrMagnitude => Dot(this, this);
    }

    public struct Vector3Int
    {
        public static Vector3Int FloorToInt(Vector3 v) => default;
    }

    public class Camera
    {
        public static implicit operator bool(Camera c) => c != null;
        public bool orthographic;
        public Transform transform = new();
    }
    public class Transform { public Vector3 position, forward = new(0, 0, 1); }
    public static class Time { public static float unscaledTime; public static float time => unscaledTime; }
    public static class Debug { public static void LogWarning(string text) => throw new Exception(text); }
}

namespace Assets.Scripts
{
    public static class GameManager { public static bool RunSimulation => !NetworkManager.IsClient; }
    public static class WorldManager { public static int Seed = 8231; }
}

namespace Assets.Scripts.GridSystem
{
    public struct WorldGrid { public WorldGrid(Vector3 point) { } }
    public class GridController
    {
        public static GridController World = new();
        public RoomController RoomController = new();
        public Cell Cell = new();
        public Cell GetCell(WorldGrid grid) => Cell;
    }
    public class RoomController
    {
        public object Room;
        public object GetRoom(WorldGrid grid) => Room;
        public static bool IsRoomValid(object room) => room != null;
    }
    public class Cell
    {
        public List<object> AllStructures = new();
        public static bool IsInCrewModule(WorldGrid grid, out object cabin) { cabin = null; return false; }
    }
}

namespace TerrainSystem
{
    public static class VoxelTerrain
    {
        public static float Density;
        public static float GetDensityWorldSpace(Vector3Int xyz) => Density;
    }
}

namespace Assets.Scripts.Objects.Entities
{
    public class Brain { public bool IsOnline = true; }
    public class Human
    {
        public static implicit operator bool(Human h) => h != null;
        public static List<Human> AllHumans = new();
        public static Human LocalHuman;
        public ulong OwnerClientId;
        public bool IsDead, IsBeingDestroyed, IsLocalPlayer, HasAuthority;
        public Brain OrganBrain = new();
        public Vector3 CenterPosition;
        public bool Cutters = true, CanGive = true;
        public int Granted;
    }
}

namespace MillersTide
{
    internal static class TidePlugin { public const string ModId = "test"; }
    internal static class TideSchedule
    {
        public const float SeaLevel = 18;
        public static bool IsFinite(double value) => double.IsFinite(value);
    }
    internal static class TideLunar
    {
        public static float Water = TideSchedule.SeaLevel;
        public static float WaterLevelAt(Vector3 point) => Water;
    }
    internal class TidePersistence { public string SeaweedProgress; }
    internal class TideVisuals { public float SurfaceHeightAt(Vector3 point) => 0; }
    internal class TideSeaweedVisuals : IDisposable
    {
        public static Dictionary<int, Vector3> Visible = new();
        public void Show(int id, Vector3 point, float seconds) => Visible[id] = point;
        public void Hide(int id) => Visible.Remove(id);
        public void Dispose() => Visible.Clear();
    }
    internal static class TideSeaweedCut
    {
        public const float Reach = 3.7f;
        public static bool HasCutters(Human player) => player.Cutters;
        public static bool CanReach(Human player, Vector3 point) =>
            (player.CenterPosition - point).sqrMagnitude <= Reach * Reach;
        public static bool Press;
        public static bool Pressed() => Press;
        public static bool Give(Human player, Vector3 point, int amount)
        {
            if (!player.CanGive) return false;
            player.Granted += amount;
            return true;
        }
    }
}

namespace Assets.Scripts.Networking
{
    public enum ClientState { Joining, Ready }
    public class Client
    {
        public ulong ClientId;
        public bool IsHost;
        public ClientState state = ClientState.Ready;
        public long Connection;
        public static Client Find(long id) => NetworkBase.Clients.Find(c => c.Connection == id);
    }
    public static class NetworkBase { public static List<Client> Clients = new(); }
    public static class NetworkManager
    {
        public static bool IsServer, IsClient;
        private static long _hostId = 7;
        public static long HostId => _hostId;
    }
    public class RocketBinaryWriter(BinaryWriter w)
    {
        public void WriteInt64(long n) => w.Write(n);
        public void WriteInt32(int n) => w.Write(n);
    }
    public class RocketBinaryReader(BinaryReader r)
    {
        public long ReadInt64() => r.ReadInt64();
        public int ReadInt32() => r.ReadInt32();
    }
}

namespace LaunchPadBooster
{
    public class Mod
    {
        public Mod(string name, string version) { }
        public Registry Networking = new();
        public class Registry { public void RegisterMessage<T>() { } }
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

    // Keep delivery separate from sending to exercise delays and stale state.
    public static class Wire
    {
        public static List<(Client Client, TideSeaweedMessage Snapshot)> Sent = new();
        public static List<TideSeaweedRequest> Requests = new();
        public static void SendToHost(this TideSeaweedRequest message) => Requests.Add(Copy(message));
        public static void SendToClient(this TideSeaweedMessage message, Client client) => Sent.Add((client, Copy(message)));
        public static T Copy<T>(T message) where T : INetworkMessage, new()
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            message.Serialize(new RocketBinaryWriter(writer));
            writer.Flush();
            stream.Position = 0;
            using var reader = new BinaryReader(stream);
            var result = new T();
            result.Deserialize(new RocketBinaryReader(reader));
            if (stream.Position != stream.Length) throw new Exception("Trailing wire data");
            return result;
        }
    }
}
