using System.Reflection;
using Assets.Scripts.Serialization;

namespace Assets.Scripts
{
    public static class GameManager
    {
        public static bool RunSimulation = true;
        public static GridSystem.GameState GameState = GridSystem.GameState.Loading;
    }
}
namespace Assets.Scripts.GridSystem { public enum GameState { Loading, Running } }
namespace Assets.Scripts.Networking { public static class NetworkManager { public static bool IsClient; } }
namespace Assets.Scripts.Serialization
{
    public class XmlSaveLoad
    {
        public class SerializedId { public string Id = "MillerTide"; }
        public class DoubleReference { public double Value; }
        public class OrbitData
        {
            public DoubleReference AccumulatedTime = new() { Value = 1200 };
            public DoubleReference SimulationTime = new() { Value = 42 };
        }
        public class Weather
        {
            public bool IsWeatherEventRunning = true;
            public string CurrentWeatherEventId = "Rain";
        }
        public class WorldData
        {
            public string Id = "test";
            public long DateTime = 789;
            public SerializedId WorldSetting = new();
            public OrbitData CelestialData = new();
            public Weather WeatherManagerData = new();
            public string Padding;
        }
        public static WorldData GetWorldData() => new();
    }
    public static class XmlSerialization { public static void Deserialize() { } }
    public static class SaveHelper
    {
        // The constructor locates the archive writer by its compiler-generated name.
        public static void Save()
        {
            int value = 0;
            Action action = () => value++;
            action();
        }
    }
}

namespace MillersTide
{
    internal class TidePlugin { public const string ModId = "test", WorldId = "MillerTide"; }
    internal static class TideLunarLayoutLoader { internal static void OnRead(XmlSaveLoad.WorldData world, string landing = null) { } }
    internal static class TideArrivalProtection
    {
        internal const int MaximumSnapshotLength = 262144;
        internal static string Snapshot;
        internal static string Capture(XmlSaveLoad.WorldData world) => Snapshot;
        internal static void Restore(string snapshot) => Snapshot = snapshot;
    }
    internal static class TideOrbitalOutpost { internal const int LayoutVersion = 3, OpenBerthVersion = 5; }
    internal static class TideDawnStorm { internal const string EventId = "MillerTideDawnGale"; }
    internal static class TideStationRetrofit
    {
        internal static bool CorrectOrientations(XmlSaveLoad.WorldData world) => true;
        internal static bool UpgradeUtilityFittings(XmlSaveLoad.WorldData world) => true;
    }
    internal static class WaveImpact
    {
        internal const int MaximumFloodedCells = 2048, MaximumFloodDamagedPrinters = 2048;
    }
}
public class OrbitalSimulation
{
    public static OrbitalSimulation System = new();
    public object PlayerBody = new();
    public static void DeserializeSave() { }
    public static void DeserializeOnJoin() { }
    public static void DeserializeDeltaState() { }
}
namespace HarmonyLib
{
    public class Harmony
    {
        public Harmony(string id) { }
        public void UnpatchSelf() { }
        public void Patch(MethodInfo method, HarmonyMethod transpiler = null, HarmonyMethod postfix = null, HarmonyMethod prefix = null) { }
    }
    public class HarmonyMethod { public HarmonyMethod(Type type, string name) { } }
    public static class AccessTools
    {
        public const BindingFlags allDeclared = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        public static MethodInfo DeclaredMethod(Type type, string name, Type[] parameters = null) => null;
        public static MethodInfo Method(Type type, string name, Type[] parameters) => null;
    }
    public class CodeInstruction
    {
        public System.Reflection.Emit.OpCode opcode;
        public object operand;
        public bool Calls(MethodInfo method) => false;
    }
}
namespace UnityEngine
{
    public static class Debug
    {
        public static void LogWarning(string message) => throw new Exception(message);
    }
}
