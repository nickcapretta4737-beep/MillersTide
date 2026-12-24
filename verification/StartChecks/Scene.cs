using UnityEngine;

namespace MillersTide;

// Keep the native XML records and positions. Unity's Animator.StringToHash
// requires a player process, so give each location a distinct test hash.
internal class StartLocationData(global::StartLocationData site, int hash)
{
    internal readonly string Id = site.Id;
    internal readonly int IdHash = hash;
    internal virtual Vector3 WorldPosition() => site.WorldPosition();
}

internal sealed class RoundRobinStartLocationData(global::RoundRobinStartLocationData group)
    : StartLocationData(group, -1)
{
    internal readonly List<global::StartLocationData> Locations = group.Locations;
    internal StartLocationData Get() => throw new NotSupportedException();
    internal override Vector3 WorldPosition() => throw new NotSupportedException();
}

internal static class DataCollection
{
    internal static readonly Dictionary<string, StartLocationData> Sites = new();
    internal static T Get<T>(string id) where T : class => Sites.GetValueOrDefault(id) as T;
}

internal static class GameManager
{
    internal static bool IsBatchMode = false;
    internal static readonly Dictionary<ulong, SerializedClientInfo> ClientInfo = new();
}

internal static class Application { internal static bool isBatchMode = false; }
internal static class TidePersistence
{
    internal static bool CorrosionEnabled, SeasonsEnabled, SeepageEnabled;
    internal static void SetSeepage(bool enabled) => SeepageEnabled = enabled;
}
internal static class TideAsteroidStart
{
    internal const string Rotation = "MillerTideRoundRobin", Nightfall = "MillerTideNightfall", Moon = "MillerTideMoon";
}

internal static class TidePlugin
{
    internal const string ModId = "local.millerstide";
    internal const string WorldId = "MillerTide";
}

internal sealed partial class WorldSetting
{
    internal static WorldSetting Current;
    internal string Id;
    internal StartLocationData StartLocationData;
    internal StartConditionData StartConditionData { get; set; }
    internal void SpawnOnNewWorld() => throw new NotSupportedException();
}

internal sealed class Human
{
    internal StartLocationData StartLocation;
}
