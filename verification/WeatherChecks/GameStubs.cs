using System;
using System.Reflection;
using System.Text;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Motherboards;
using MillersTide;
using System.Collections.Generic;
using System.IO;
using Assets.Scripts.Networking;

namespace MillersTide
{
    internal static class TidePlugin
    {
        internal const string ModId = "test";
        internal const string WorldId = "MillerTide";
    }

    internal static class TideLunarSite
    {
        internal static bool Contains(TestVector p) =>
            p is { x: -768, y: 3384 or 2360, z: -768 };
    }

    // LunarImpactChecks exercises the actual shower planner. Give the weather
    // station a known impact time so it can be overlapped with a real solar storm.
    internal static class TideLunarImpacts
    {
        internal const double WarningSeconds = 30d;
        internal const double Duration = 31 * 2.8d + .65d;
        internal const int ShowerSeed = 18;
        internal static double Age(double elapsed, double period, int seed, out long number)
        {
            number = 1;
            return seed == ShowerSeed ? elapsed - 8d * period : double.NegativeInfinity;
        }
    }

    internal static class TideDawnStorm
    {
        internal const string EventId = "MillerTideDawnGale";
        internal static string CurrentWeatherId;
        internal static bool IsCurrent => WorldManager.CurrentWorldId == TidePlugin.WorldId && CurrentWeatherId == EventId;
        internal static bool IsActive => IsCurrent && Weather.WeatherManager.IsWeatherEventRunning;
    }
}

public sealed class GlobalAtmosphereData { }

public sealed class WorldSetting
{
    public static WorldSetting Current { get; } = new();
    public WorldData Data { get; } = new();
    public sealed class WorldData
    {
        public GlobalAtmosphereData GlobalAtmosphereData { get; } = new();
    }
}

namespace Assets.Scripts.Atmospherics
{
    public readonly record struct TemperatureKelvin(double Value)
    {
        public double ToDouble() => Value;
        public static TemperatureKelvin Zero => default;
        public static TemperatureKelvin operator +(TemperatureKelvin a, TemperatureKelvin b) => new(a.Value + b.Value);
        public static TemperatureKelvin operator -(TemperatureKelvin a, TemperatureKelvin b) => new(a.Value - b.Value);
    }
}

namespace Assets.Scripts
{
    public sealed class GlobalGasMix
    {
        public Atmospherics.TemperatureKelvin GetGlobalGasMixTemperature(GlobalAtmosphereData data, float angle, float energy) => default;
    }

    public static class PlanetaryAtmosphereSimulation
    {
        public static Atmospherics.TemperatureKelvin AggregateTemperature;
        public static Atmospherics.TemperatureKelvin WeatherOffset;
        public static void CacheTemperatureCurveOffsets() { }
    }
}

namespace Assets.Scripts.GridSystem
{
    public enum GameState { Running, Paused }
    public sealed class TestGridController { public RoomController RoomController { get; } = new(); }
}

namespace Assets.Scripts
{
    public sealed class RoomController
    {
        public bool InRoom;
        public int Queries;
        public object GetRoom(int grid)
        {
            Queries++;
            return InRoom ? new object() : null;
        }
    }

    public static class GameManager
    {
        public static float GameTime;
        public static GameState GameState { get; set; } = GameState.Running;
        public static bool RunSimulation { get; set; } = true;
    }
}

public static class WorldManager
{
    public static int Seed;
    public static string CurrentWorldId { get; set; } = TidePlugin.WorldId;
    public static bool HasGravityAtHeight(float height) => height < 1000;
}

namespace Assets.Scripts.Objects.Motherboards
{
    public enum LogicType { Mode, Button1, NextWeatherEventTime, NextWeatherHash, Setting, Time, Horizontal, Pressure, Output, Power, On, Error }
}

namespace Assets.Scripts.Localization2
{
    public static class GameStrings
    {
        public static GameString WeatherEventComing { get; } = new();
        public static GameString DeviceMustBeOutside { get; } = new();
        public sealed class GameString
        {
            public string AsString() => "Incoming weather";
            public string AsString(string name) => name + " must be outside";
        }
    }
}

namespace Assets.Scripts.Objects
{
    public record struct TestVector(float x, float y, float z = 0);
    public enum ChangeDamageType { Set, Increment, Decrement }
    public enum DamageUpdateType { Burn = 2, Brute = 4 }
    public record struct DamageUpdate(float Burn, float Brute);
    public class IndestructableDamageState
    {
        public Thing Parent;
        public float Burn, Brute;
        public virtual void Damage(ChangeDamageType change, float amount, DamageUpdateType kind) { }
        public void Copy(DamageUpdate value) { }
    }
    public class Thing : UnityEngine.Object
    {
        public bool IsCursor;
        public string PrefabName;
        public int PrefabHash;
        public void Awake() { }
        public bool HideInStationpedia;
        public UnityEngine.GameObject gameObject = new();
    }
    public class Structure : Thing
    {
        public long ReferenceId;
        public bool IsStructureCompleted = true;
        public bool IsBeingDestroyed;
        public virtual ThingSaveData SerializeSave() => new();
        public virtual void DeserializeSave(ThingSaveData data) { }
    }
    public class SmallGrid : Structure
    {
        public virtual bool IsBurnable => true;
    }
    public sealed partial class WeatherStation : Pipes.Device
    {
        public static readonly System.Collections.Generic.List<WeatherStation> AllWeatherStations = new();
        public WeatherStation() => PrefabName = "StructureWeatherStation";
        public bool Powered = true;
        public bool OnOff = true;
        public int Error;
        public string ToTooltip() => PrefabName;
        public bool IsWeatherActive;
        public bool IsWeatherScheduled;
        private TestVector position;
        public int PositionReads;
        public TestVector Position
        {
            get { PositionReads++; return position; }
            set => position = value;
        }
        public TestGridController GridController = new();
        public int GridPosition;
        public double GetLogicValue(LogicType type) => 0;
        public bool CanLogicRead(LogicType type) => type != LogicType.Setting;
        public bool CanLogicWrite(LogicType type) => false;
        public StringBuilder GetExtendedText() => new();
    }
}

namespace HarmonyLib
{
    public sealed class Harmony
    {
        public Harmony(string id) { }
        public void Patch(MethodInfo method, HarmonyMethod prefix = null, HarmonyMethod postfix = null)
        {
            if (method == null) throw new MissingMethodException("Missing patch target in test doubles.");
        }
        public void UnpatchSelf() { }
    }
    public sealed class HarmonyMethod
    {
        public HarmonyMethod(Type type, string name)
        {
            if (type.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public) == null)
                throw new MissingMethodException(type.FullName, name);
        }
    }
    public static class AccessTools
    {
        public static MethodInfo DeclaredPropertyGetter(Type type, string name) => type.GetProperty(name)?.GetMethod;
        public static MethodInfo DeclaredMethod(Type type, string name, Type[] arguments = null) =>
            arguments == null ? type.GetMethod(name) : type.GetMethod(name, arguments);
    }
}

namespace Assets.Scripts.Objects
{
    public sealed class ThingSaveData
    {
        public List<InteractableState> States = new();
    }

    public sealed class InteractableState
    {
        public string StateName;
        public int State;
    }
}

namespace Assets.Scripts.Objects.Pipes
{
    public class Device : SmallGrid
    {
        public virtual void SetLogicValue(LogicType type, double value) { }
    }
}

namespace Assets.Scripts.Networking
{
    public static class NetworkManager
    {
        private static long _hostId = 42;
        public static long HostId => _hostId;
        public static bool IsClient => !GameManager.RunSimulation;
        public static bool IsServer => !IsClient;
    }
    public static class NetworkBase
    {
        public static readonly List<Client> Clients = new();
    }
    public enum ClientState { Joining, Ready }
    public sealed class Client
    {
        public bool IsHost;
        public ClientState state;
        public long connectionId;
        public List<byte[]> Messages = new();
    }
    public sealed class RocketBinaryWriter(Stream stream) : BinaryWriter(stream)
    {
        public void WriteInt64(long value) => Write(value);
        public void WriteInt32(int value) => Write(value);
        public void WriteSingle(float value) => Write(value);
    }
    public sealed class RocketBinaryReader(Stream stream) : BinaryReader(stream) { }
}

namespace UnityEngine
{
    public static class Debug
    {
        public static string Error;
        public static void Log(string message) { }
        public static void LogError(string message) => Error = message;
        public static void LogWarning(string message) => throw new InvalidOperationException(message);
    }

    public static class Animator
    {
        // Signed CRC32 values for the ASCII event IDs used by IC10 HASH().
        public static int StringToHash(string text)
        {
            uint crc = uint.MaxValue;
            foreach (byte value in System.Text.Encoding.UTF8.GetBytes(text))
            {
                crc ^= value;
                for (int bit = 0; bit < 8; bit++)
                    crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xedb88320u);
            }
            return unchecked((int)~crc);
        }
    }
}

public sealed class WeatherEvent
{
    public string Id;
    public object StormEffect;
    public int IdHash => UnityEngine.Animator.StringToHash(Id);
}

namespace Weather
{
    public static class WeatherManager
    {
        public static WeatherEvent CurrentWeatherEvent;
        public static readonly int RainWeatherEvent = UnityEngine.Animator.StringToHash("Rain");
        public static bool IsWeatherEventRunning;
        public static float NativeSeconds;
        public static bool IsWeatherEventScheduled => CurrentWeatherEvent != null;
        public static int TimerReads;
        public static float GetSecondsWhenNextWeatherEventIsActive()
        {
            TimerReads++;
            return IsWeatherEventScheduled ? NativeSeconds : 0f;
        }
    }
}

namespace LaunchPadBooster
{
    public sealed class Mod
    {
        public Mod(string name, string version) { }
        public NetworkRegistry Networking { get; } = new();
        public sealed class NetworkRegistry
        {
            public void RegisterMessage<T>() where T : Networking.INetworkMessage { }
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
    public static class NetworkExtensions
    {
        public static void SendToClient(this INetworkMessage message, Client client)
        {
            using var stream = new MemoryStream();
            using var writer = new RocketBinaryWriter(stream);
            message.Serialize(writer);
            client.Messages.Add(stream.ToArray());
        }
    }
}
