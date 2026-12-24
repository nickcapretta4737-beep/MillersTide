using Assets.Scripts;
using UnityEngine;

namespace MillersTide;

// The packaged terrain and obstacle search run separately in AsteroidLandingChecks.
// Replay the native creation callbacks with a deterministic pair of clear pads.
internal static class TideAsteroidLanding
{
    internal static bool Clear = true;
    internal static bool TryFind(bool cargo, out Vector3 player, out Vector3 supplies, bool lunar = false)
    {
        var center = lunar ? TideLunarSite.Spawn : new Vector3(-1168, 1921.89f, 1692);
        player = center - 4f * Vector3.forward;
        supplies = cargo ? center + 4f * Vector3.forward : default;
        return Clear;
    }
}

internal static class TidePlugin
{
    internal const string ModId = "local.millerstide";
    internal const string WorldId = "MillerTide";
}

internal static class Debug
{
    internal static void LogWarning(string message) => Console.WriteLine(message);
}

internal static class GameManager
{
    internal static bool RunSimulation = true, IsBatchMode;
    internal static readonly Dictionary<ulong, SerializedClientInfo> Saved = new();
    internal static SerializedClientInfo GetClientInfo(ulong id) => Saved.GetValueOrDefault(id);
}

internal static class NetworkManager
{
    internal static bool IsServer = true;
    internal static bool IsClient => !GameManager.RunSimulation;
    internal static ulong LocalClientId => 1;
}

internal class Client(long connection, ulong id)
{
    internal readonly ulong ClientId = id;
    internal readonly long Connection = connection;
    internal bool IsHost => ClientId == 1;
    internal bool RegisteredHuman { get; set; }
    internal ClientState state = ClientState.Receiving;
    internal static readonly List<Client> All = [new(11, 1), new(12, 2), new(13, 3)];
    internal static Client Find(long connection) => All.Find(c => c.Connection == connection);
    internal static Client Find(ulong id) => All.Find(c => c.ClientId == id);
}

internal class WorldSetting
{
    internal static WorldSetting Current = new();
    internal string Id = TidePlugin.WorldId;
    internal StartLocationData StartLocationData = new() { Id = TideAsteroidStart.Rotation };
    internal StartConditionData StartConditionData = new();
    internal static void OnNewPlayer() { }
    internal static void OnRespawnPlayer() { }
}

internal interface ISpawnPoint { }
internal sealed class CustomSpawn : ISpawnPoint { }

internal class StartLocationData
{
    internal string Id;
    internal int IdHash => Id.GetHashCode(StringComparison.Ordinal);
    internal LocalizedStringReference Name;
    internal Vector2Reference Position;
    public virtual Vector3 WorldPosition() => new(Position.x, 0, Position.y);
    internal void GetSafePositionInRadius() { }
}

internal static class DataCollection
{
    internal static readonly Dictionary<string, object> All = new();
    internal static T Get<T>(string id) where T : class => All[id] as T;
    internal static bool TryGet<T>(string id, out T value) where T : class
    {
        value = All.GetValueOrDefault(id) as T;
        return value != null;
    }
}

internal class Human
{
    internal StartLocationData StartLocation;
    internal void CreateCharacter() { }
}

internal class LanderCapsule
{
    internal Vector3 Position;
    internal float KinematicStartHeight = 100f;
}

internal class SpawnData
{
    internal string Id;
    internal SpawnEvent EventType;
    internal List<DynamicSpawnData> DynamicThings = new();
    internal static readonly List<(string Plan, Human Recipient)> Kits = new();

    internal void Execute(Human parent, Human player)
    {
        if (parent == null || parent != player) throw new Exception("Wrong personal kit owner.");
        Kits.Add((Id, player));
    }
}

internal class DynamicSpawnData(string plan, string prefab)
{
    internal string PrefabId => prefab;
    internal bool Prefab => true;
    internal SpawnPositionData SpawnPositionData = new() { SpawnPositionRule = SpawnPositionRule.Radial };
    internal static readonly List<(string Plan, Vector3 Point)> Deliveries = new();

    internal bool Execute(object parent, Human player)
    {
        if (player?.StartLocation?.Id == "MillerTideLandingShelf" && parent == null &&
            SpawnPositionData.SpawnPositionRule == SpawnPositionRule.Radial)
        {
            Deliveries.Add((plan, player.StartLocation.WorldPosition()));
            return true;
        }
        if (parent != null || player == null || SpawnPositionData.SpawnPositionRule != SpawnPositionRule.Explicit)
            throw new Exception("A root spawn lost its player or used a terrain projection.");
        float yaw = SpawnPositionData.Rotation?.ToVector3().y ?? 0f;
        if (PrefabId == "LanderCapsuleSmall" && 8f * MathF.Abs(MathF.Sin(yaw * MathF.PI / 180f)) < 3f)
            throw new Exception("The ejected capsule door crosses the cargo footprint.");
        Deliveries.Add((plan, SpawnPositionData.Offset.ToVector3()));
        return true;
    }
}
