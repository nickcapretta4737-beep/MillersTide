using System.Reflection;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Pipes;
using MillersTide;
using UnityEngine;

namespace UnityEngine
{
    public static class Application { public static bool isBatchMode; }
    public static class Mathf
    {
        public static float Min(float a, float b) => Math.Min(a, b);
        public static float Clamp(float value, float min, float max) => Math.Clamp(value, min, max);
    }
    public static class Time { public static float time, deltaTime = 1f / 60f; }
    public enum Space { Self }
    public sealed class GameObject { public bool activeInHierarchy = true; }
    public sealed class Transform
    {
        public float Angle;
        public readonly GameObject gameObject = new();
        public bool Available = true;
        public static implicit operator bool(Transform wheel) => wheel is { Available: true };
        public Transform Find(string path) => path == "Tidal Backup Turbine Wired/Impeller" ? this : null;
        public void Rotate(float x, float y, float z, Space space)
        {
            if (x != 0 || y != 0 || space != Space.Self) throw new Exception("Incorrect impeller axis.");
            Angle += z;
        }
    }
    public static class Debug { public static void LogWarning(string message) => throw new Exception(message); }
    public sealed class Collider { }
    public readonly record struct Vector3(float x, float y = 0, float z = 0)
    {
        public float sqrMagnitude => x*x + y*y + z*z;
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x-b.x, a.y-b.y, a.z-b.z);
    }
    public sealed class Camera
    {
        public readonly Transform transform = new();
        public sealed class Transform
        {
            public int Reads;
            private Vector3 location;
            public Vector3 position
            {
                get { Reads++; return location; }
                set => location = value;
            }
        }
        public static implicit operator bool(Camera camera) => camera != null;
    }
}

namespace Assets.Scripts
{
    public static class GameManager
    {
        public static bool IsBatchMode, RunSimulation;
        public const float GameTickSpeedSeconds = .5f;
    }
    public static class WorldManager { public static string CurrentWorldId = TidePlugin.WorldId; }
}

namespace Assets.Scripts.Objects
{
    public class Thing
    {
        public readonly Transform transform = new();
        public static readonly Dictionary<long, Thing> Registry = new();
        public long ReferenceId;
        public static int Lookups, CenterReads;
        private Vector3 center;
        public Vector3 CenterPosition
        {
            get { CenterReads++; return center; }
            set => center = value;
        }
        public bool IsBeingDestroyed;
        public string PrefabName, DisplayName;
        public static bool TryFind(long id, out Thing thing)
        {
            Lookups++;
            return Registry.TryGetValue(id, out thing);
        }
        public static implicit operator bool(Thing thing) => thing != null;
    }
    public record struct PassiveTooltip(string Title, string State, string Extended);
}
namespace Assets.Scripts.Objects.Pipes
{
    public sealed class FloorDrain : Thing { public Vector3 Position => CenterPosition; }
    public sealed class Port
    {
        public Cable Cable;
        public bool Facing = true;
        public object PipeNetwork;
        public Cable GetCable(bool requireConnected) => Facing || !requireConnected ? Cable : null;
        public Port GetINetworkedPipe(bool requireConnected) => PipeNetwork == null ? null : this;
    }
    public class Device : Thing
    {
        public readonly List<Port> OpenEnds = [new(), new(), new()];
        public Cable PowerCable;
        public void InitializeDataConnection() => PowerCable = OpenEnds[0].GetCable(true);
        public bool IsCursor, IsBroken, IsStructureCompleted = true;
        public PassiveTooltip Original;
        public PassiveTooltip GetPassiveTooltip(Collider collider)
        {
            var result = Original;
            HarmonyLib.Harmony.Callback?.Invoke(this, ref result);
            return result;
        }
    }
}
namespace Assets.Scripts.Objects.Entities
{
    public sealed class Human : Thing
    {
        public static readonly List<Human> AllHumans = new();
        public ulong OwnerClientId;
        public Human OrganBrain => this;
        public bool IsOnline = true;
    }
}
namespace Assets.Scripts.Objects.Electrical
{
    public sealed class Cable : Thing
    {
        public Network CableNetwork = new();
        public class Network
        {
            public bool BeingDestroyed;
            public readonly Dictionary<Device, HashSet<Cable>> Devices = new();
            public HashSet<Cable> GetDeviceRegistration(Device unit) => Devices.GetValueOrDefault(unit);
            public void AddDevice(Cable cable, Device unit) => Devices.Add(unit, [cable]);
        }
    }
    public sealed class RadioscopicThermalGenerator : Device { }
}

namespace HarmonyLib
{
    public sealed class Harmony
    {
        public delegate void Postfix(Device device, ref PassiveTooltip result);
        public static Postfix Callback;
        public Harmony(string id) { }
        public void Patch(MethodInfo target, HarmonyMethod postfix)
        {
            if (target?.Name != nameof(Device.GetPassiveTooltip)) throw new Exception("Unexpected patch target.");
            Callback = postfix.Method.CreateDelegate<Postfix>();
        }
        public void UnpatchSelf() => Callback = null;
    }
    public sealed class HarmonyMethod(Type type, string method)
    {
        public MethodInfo Method => type.GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static);
    }
    public static class AccessTools
    {
        public static MethodInfo DeclaredMethod(Type type, string name, Type[] args) => type.GetMethod(name, args);
    }
}

namespace Assets.Scripts.Networking
{
    public enum NetworkRole { Server, Client }
    public static class NetworkManager
    {
        public static NetworkRole NetworkRole;
        private static long _hostId;
        public static void SetHost(long host) => _hostId = host;
        public static bool IsClient, IsServer;
    }
    public enum ClientState { Joining, Ready }
    public sealed class Client
    {
        public ulong ClientId;
        public bool IsHost;
        public ClientState state = ClientState.Ready;
        public Thing RegisteredHuman;
        public readonly List<byte[]> Received = new();
    }
    public static class NetworkBase { public static readonly List<Client> Clients = new(); }
    public sealed class RocketBinaryWriter(Stream stream) : BinaryWriter(stream)
    {
        public void WriteInt64(long value) => Write(value);
        public void WriteInt32(int value) => Write(value);
        public void WriteSingle(float value) => Write(value);
        public void WriteByte(byte value) => Write(value);
    }
    public sealed class RocketBinaryReader(Stream stream) : BinaryReader(stream) { }
}

namespace LaunchPadBooster
{
    public sealed class Mod
    {
        public Mod(string id, string version) { }
        public readonly Registry Networking = new();
    }
    public class Registry
    {
        public static readonly HashSet<Type> Registered = new();
        public void RegisterMessage<T>()
        {
            if (!Registered.Add(typeof(T))) throw new Exception("Duplicate message registration");
        }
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
    public static class Transport
    {
        public static void SendToClient(this INetworkMessage message, Client client)
        {
            if (!Registry.Registered.Contains(message.GetType())) throw new Exception("Unregistered message");
            using var stream = new MemoryStream();
            using var writer = new RocketBinaryWriter(stream);
            message.Serialize(writer);
            client.Received.Add(stream.ToArray());
        }
    }
}

namespace MillersTide
{
    internal static class TideOverflowBuildable
    {
        internal static bool IsEmitter(FloorDrain drain) => drain.PrefabName == "Overflow";
    }
    internal static class TideOverflowVisuals
    {
        public static (bool Liquid, bool Gas) Cap;
        internal static void SetFlow(Transform transform, bool liquid, bool gas) => Cap = (liquid, gas);
    }
    internal static class TidePlugin
    {
        internal const string ModId = "test";
        internal const string WorldId = "MillerTide";
    }
    internal static class TideTidalTurbineBuildable
    {
        internal const string StructureName = "Turbine";
        internal const int Output = 0, Inlet = 1, Outlet = 2;
    }
    internal static class TideTidalTurbinePower
    {
        internal static readonly Dictionary<long, TideTurbineReading> Samples = new();
        internal static void CopyReadings(Dictionary<long, TideTurbineReading> destination)
        {
            if (NetworkManager.IsClient) throw new Exception("Client tried to simulate power.");
            destination.Clear();
            foreach (var sample in Samples) destination.Add(sample.Key, sample.Value);
        }
    }
    internal sealed class TideTurbineAudio : IDisposable
    {
        public const float AudibleRange = 12;
        public static Vector3 Position;
        public static float Flow;
        public void Tick(Vector3 position, float flow) => (Position, Flow) = (position, flow);
        public void Stop() => Flow = 0;
        public void Dispose() => Stop();
    }
}
