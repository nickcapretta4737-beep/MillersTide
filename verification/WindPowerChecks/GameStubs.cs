using System.Reflection;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using HarmonyLib;
using UnityEngine;

namespace MillersTide
{
    internal static class TidePlugin { public const string ModId = "test", WorldId = "MillerTide"; }
    internal static class TideDawnStorm { public static bool IsActive; }
    internal static class TideWeatherFilters { public const int Gale = 1; }
    internal static class TideWeatherFilterNetwork
    {
        public static double Offset;
        public static double EventSeconds(int hash) => Offset;
    }
}

namespace HarmonyLib
{
    internal sealed record HarmonyMethod(Type Owner, string Method);
    internal sealed record Harmony(string Id)
    {
        // Invoke the actual registered callbacks and verify all method/field names at startup.
        private static readonly Dictionary<string, MethodInfo> Hooks = new();
        public void Patch(MethodInfo target, HarmonyMethod prefix = null, HarmonyMethod postfix = null)
        {
            var patch = prefix ?? postfix;
            Hooks[target.Name] = AccessTools.DeclaredMethod(patch.Owner, patch.Method, null)
                ?? throw new MissingMethodException(patch.Method);
        }
        public static T Callback<T>(string name) where T : Delegate => Hooks[name].CreateDelegate<T>();
        public void UnpatchSelf() { }
    }
    internal static class AccessTools
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        public static MethodInfo DeclaredMethod(Type type, string name, Type[] args) => args == null
            ? type.GetMethod(name, All) : type.GetMethod(name, All, args);
        public static FieldInfo DeclaredField(Type type, string name) => type.GetField(name, All);
    }
}

namespace UnityEngine
{
    internal static class Time { public static float unscaledTime; }
    internal static class Debug
    {
        public static readonly List<string> Warnings = new();
        public static void LogWarning(string message) => Warnings.Add(message);
    }
    internal readonly record struct Quaternion(System.Numerics.Quaternion Value)
    {
        public static int Lookups, Interpolations;
        public static Quaternion LookRotation(Vector3 direction, Vector3 up)
        {
            Lookups++;
            return new(System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitY,
                MathF.Atan2(direction.x, direction.z)));
        }
        public static Quaternion Lerp(Quaternion from, Quaternion to, float fraction)
        {
            Interpolations++;
            return new(System.Numerics.Quaternion.Lerp(from.Value, to.Value, Math.Clamp(fraction, 0, 1)));
        }
    }
    internal sealed record Transform(Vector3 position)
    {
        public int RotationWrites;
        public Quaternion rotation
        {
            get;
            set { field = value; RotationWrites++; }
        } = new(System.Numerics.Quaternion.Identity);
        public static implicit operator bool(Transform value) => value != null;
    }
    internal enum ForceMode { Acceleration }
    internal sealed class Rigidbody
    {
        public Vector3 velocity;
        public bool useGravity = true;
        public bool Sleeping;
        public bool IsSleeping() => Sleeping;
        public bool isKinematic => false;
        public int Forces;
        public Vector3 Applied;
        public void AddForce(Vector3 force, ForceMode mode)
        {
            Sleeping = false;
            Forces++;
            Applied = force;
        }
        public static implicit operator bool(Rigidbody value) => value != null;
    }
}

namespace Weather
{
    internal record WeatherEvent(int IdHash, object StormEffect = null);
    internal static class WeatherManager
    {
        public static WeatherEvent CurrentWeatherEvent;
        public static bool IsWeatherEventRunning => CurrentWeatherEvent != null;
        public static Vector3 StormDirectionVector => Vector3.right;
        public const int RainWeatherEvent = 2;
        public static bool IsAboveStormHeight(float y) => y > 500;
        public static double Offset;
        public static double GetSecondsWhenNextWeatherEventIsActive() => Offset;
    }
}

namespace Assets.Scripts
{
    internal enum GameState { Running, Paused }
    internal static class GameManager
    {
        public static GameState GameState = GameState.Running;
        public static float DeltaTime = 1f / 60f;
        public static int FixedUpdateFrame = 1;
        public static bool RunSimulation = true;
    }
    internal static class OrbitalSimulation
    {
        public static Vector3 WorldSunVector;
        public static bool IsValid => true;
    }
    internal static class OcclusionManager
    {
        public static readonly Registry AllThings = new();
        public sealed class Registry : List<Thing>
        {
            public int Scans { get; private set; }
            public IEnumerable<Thing> Active() { Scans++; return this; }
        }
        public static void Register(Thing thing)
        {
            AllThings.Add(thing);
            Harmony.Callback<Action<Thing>>(nameof(Register))(thing);
        }
        public static void Deregister(Thing thing)
        {
            AllThings.Remove(thing);
            Harmony.Callback<Action<Thing>>(nameof(Deregister))(thing);
        }
        public static void ClearAll()
        {
            AllThings.Clear();
            Harmony.Callback<Action>(nameof(ClearAll))();
        }
    }
}

namespace Assets.Scripts.Atmospherics
{
    internal readonly record struct PressurekPa(float Value)
    {
        public static PressurekPa Zero => default;
        public float ToFloat() => Value;
    }
    internal record Atmosphere(PressurekPa PressureGasses)
    {
        public PressurekPa PressureGassesAndLiquids => new(PressureGasses.Value + 100);
    }
    internal static class AtmosphericsController
    {
        public static float Pressure = 100;
        public static Grid3 LastQuery;
        public static Atmosphere ReadonlyGlobalAtmosphere(Grid3 cell)
        {
            LastQuery = cell;
            return new(new(Pressure));
        }
    }
}

namespace Assets.Scripts.Objects
{
    internal class Item : DynamicThing;
    internal class DynamicThing : Thing
    {
        public string PrefabName;
        public bool AtmosControl => true;
        public bool HasAuthority => true;
        public bool IsBeingDragged;
        public bool Joint => false;
        public bool OnConveyor => false;
        public bool IsForceKinematic => false;
        public object ParentSlot => null;
        public readonly Rigidbody ActiveRigidbody = new();
        private static readonly Atmosphere Air = new(new(100));
        public int AirReads;
        public Atmosphere WorldAtmosphere { get { AirReads++; return Air; } }
        public void PhysicsUpdate() { }
        public Vector3 GetStormWindVector() => default;
    }
}
namespace Assets.Scripts.Objects.Entities
{
    internal sealed class Human : DynamicThing
    {
        public bool IsDead => false;
        public bool IsLocalPlayer => true;
        public Human OrganBrain => null;
        public bool IsOnline => false;
    }
}

namespace Objects
{
    internal sealed class WindTurbineGenerator : Structure
    {
        private Transform bladesTransform, headRotator;
        public void Mount(Transform blades, Transform head = null) => (bladesTransform, headRotator) = (blades, head);
        public bool IsBroken { get; set; }
        public bool IsStructureCompleted { get; set; } = true;
        public bool Large { get; init; }
        public float MAXPowerOutput => Large ? 1000 : 500;
        public float MaxPowerOutputStorm => Large ? 20000 : 1000;
        public float NoiseIntensity => Large ? 25 : 10;
        public static float WindStrength;
        public static Vector3 WindDirection = Vector3.right;
        public static Vector3 GetWindDirection() => WindDirection;
        private delegate bool Prefix<T>(WindTurbineGenerator turbine, ref T result);
        private delegate void Rotation(WindTurbineGenerator turbine, ref float speed);
        public PressurekPa GetWorldAtmospherePressure()
        {
            PressurekPa result = default;
            return Harmony.Callback<Prefix<PressurekPa>>(nameof(GetWorldAtmospherePressure))(this, ref result)
                ? new(123) : result;
        }
        public bool BaseInRoom;
        public PressurekPa GetWorldAtmospherePressureClamped()
        {
            if (BaseInRoom) return default;
            float kPa = GetWorldAtmospherePressure().Value;
            return kPa < 1 ? default : new(Math.Clamp(kPa, 5, 25));
        }
        public float CalculateGenerationRate()
        {
            float result = default;
            return Harmony.Callback<Prefix<float>>(nameof(CalculateGenerationRate))(this, ref result) ? 123 : result;
        }
        public float SetTurbineRotationSpeed(float speed)
        {
            Harmony.Callback<Rotation>(nameof(SetTurbineRotationSpeed))(this, ref speed);
            return speed;
        }
        private void SetTurbineDirection(Vector3 direction) { }
    }
}
