using System;
using System.Collections.Generic;
using System.Linq;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using UnityEngine;

namespace Assets.Scripts.GridSystem
{
    public struct Grid3 { }
    public sealed record GridBounds(WeatherStation Station);
}
namespace Assets.Scripts.UI { public class ConstructionPanel { public void Assign(MultiConstructor kit) { } } }
namespace Assets.Scripts
{
    public static class OnServer
    {
        public static void Interact(InteractableState lamp, int mode) => lamp.State = mode;
    }
}
namespace Assets.Scripts.Objects
{
    public class Item : Thing { }
    public sealed class MultiConstructor : Item
    {
        public List<Structure> Constructables = new();
        public int LastSelectedIndex;
        public void Construct(Grid3 position, Quaternion rotation, int index, Item other, bool creative, ulong id) { }
    }
    [Flags] public enum NetworkType { None = 0, Power = 2, Data = 4, PowerAndData = Power | Data }
    public sealed class Connection(NetworkType type)
    {
        public NetworkType ConnectionType = type;
        public Thing Parent;
    }
    public sealed class ToolUse(Item item, int quantity, Item second = null, int secondQuantity = 0)
    {
        public Item ToolEntry = item, ToolEntry2 = second;
        public int EntryQuantity = quantity, EntryQuantity2 = secondQuantity;
        public ToolUse Copy() => (ToolUse)MemberwiseClone();
    }
    public sealed record BuildState(ToolUse Tool);
    public sealed partial class WeatherStation
    {
        public List<BuildState> BuildStates;
        public List<Connection> OpenEnds;
        public string BuildingTip;
        public bool Visuals;
        public object Bounds;
        public GridBounds GridBounds;
        public InteractableState InteractButton1 = new(), InteractMode = new();
        public void OnAllPrefabsLoaded() { }
    }
    public static class Prefab
    {
        public static readonly List<Thing> AllPrefabs = new();
        public static Thing Character => Find<Thing>("Character");
        public static GameObject PrefabsGameObject = new();
        public static event Action OnPrefabsLoaded;
        public static void Loaded() => OnPrefabsLoaded?.Invoke();
        public static T Find<T>(string name) where T : Thing =>
            AllPrefabs.OfType<T>().SingleOrDefault(t => t.PrefabName == name);
    }
}
namespace UnityEngine.Rendering { public enum GraphicsDeviceType { Null, Direct3D11 } }
namespace UnityEngine
{
    public struct Quaternion { }
    public static class SystemInfo { public static Rendering.GraphicsDeviceType graphicsDeviceType; }
    public static class Time { public static float unscaledTime; }
    public class GameObject : Object { public object transform = new(); }
    public class Object
    {
        public static implicit operator bool(Object instance) => instance != null;
        public static bool Destroyed;
        public static void Destroy(GameObject target) => Destroyed = true;
        public static WeatherStation Instantiate(WeatherStation source, object parent) => new()
        {
            BuildStates = source.BuildStates.ConvertAll(s => new BuildState(s.Tool.Copy())),
            OpenEnds = source.OpenEnds.ConvertAll(p => new Connection(p.ConnectionType) { Parent = source })
        };
    }
}
namespace MillersTide
{
    internal static class TideTidalStationVisuals
    {
        internal static void Fit(WeatherStation station) => station.Visuals = true;
    }
    internal static class TideLightningRodBuildable
    {
        internal static T FindSource<T>(string name) where T : Thing => Prefab.Find<T>(name);
        internal static void ClearRenderers(Thing thing) { }
        internal static void SetIdentity(Thing target, string name)
        {
            target.PrefabName = name;
            target.PrefabHash = Animator.StringToHash(name);
        }
        internal static void Publish(Thing thing) => Prefab.AllPrefabs.Add(thing);
    }
}
