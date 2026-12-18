using System.Reflection;
using Assets.Scripts.GridSystem;
using UnityEngine;

namespace HarmonyLib
{
    // Run the callbacks selected by the mod's real Register method.
    internal static class AccessTools
    {
        internal static MethodInfo DeclaredMethod(Type type, string name, Type[] parameters) =>
            type.GetMethod(name, BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic, parameters);
    }
    internal sealed class HarmonyMethod(Type type, string name)
    {
        internal readonly Action Invoke = AccessTools.DeclaredMethod(type, name, Type.EmptyTypes).CreateDelegate<Action>();
    }
    internal sealed class Harmony
    {
        private readonly Dictionary<string, Action> callbacks = new();
        internal void Patch(MethodInfo target, HarmonyMethod postfix) => callbacks.Add(target.Name, postfix.Invoke);
        internal void After(string method) => callbacks[method]();
    }
}

namespace Assets.Scripts
{
    internal static class GameManager
    {
        internal static bool IsBatchMode;
        internal static GameState GameState = GameState.Running;
    }
    internal static class WorldManager
    {
        internal static bool IsGamePaused;
        internal static string CurrentWorldId = "MillerTide";
        internal static bool HasGravityAtHeight(float y) => y < PlanetaryAtmosphereSimulation.SpaceHeight;
    }
    internal static class PlanetaryAtmosphereSimulation { internal const float SpaceHeight = 1000f; }
    internal static class CameraController
    {
        internal static Camera CurrentCamera = new();
        internal static bool IsUnderWater;
    }
    internal sealed class WorldSetting
    {
        internal static readonly WorldSetting Current = new();
        internal readonly float MaxSunIntensity = 0.68f;
        internal readonly Material SkyBox = new();
    }
    internal static class OrbitalSimulation
    {
        internal static bool IsValid = true;
        internal static Vector3 WorldSunVector;
        internal static readonly Light WorldSun = new();
        internal static float SolarIntensity, EclipseRatio;
        private static void SetSolarIntensity() { }
    }
    internal sealed class AtmosphericScattering { internal void ManagerUpdate() { } }
}

namespace Assets.Scripts.GridSystem
{
    internal enum GameState { Loading, Running }
    internal sealed class GridController
    {
        internal static GridController World = new();
        internal readonly RoomController RoomController = new();
    }
    internal sealed class RoomController
    {
        internal bool Indoors;
        internal bool GetRoom(Vector3 position) => Indoors;
        internal static bool IsRoomValid(bool room) => room;
    }
    internal readonly record struct WorldGrid(Vector3 Position);
    internal sealed record Cabin(bool IsOpen);
    internal static class Cell
    {
        internal static Cabin Current;
        internal static bool IsInCrewModule(WorldGrid grid, out Cabin cabin) => (cabin = Current) != null;
    }
}

namespace MillersTide
{
    internal static class TidePlugin { internal const string WorldId = "MillerTide"; }
    internal static class TideSchedule
    {
        internal const float SeaLevel = 18f;
        internal static bool IsFinite(float value) => float.IsFinite(value);
    }
    internal static class TideDawnStorm { internal static bool IsActive; }
    internal static class TideRainVisuals
    {
        internal static bool Wet;
        internal static bool IsRainingAt(float y) => Wet && y < 450f;
    }
}
