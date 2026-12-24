using System;
using System.Runtime.CompilerServices;
using System.Threading;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using LaunchPadBooster.Networking;
using UnityEngine;

namespace MillersTide;

internal sealed class TideAsteroidStart : IDisposable
{
    internal const string Rotation = "MillerTideRoundRobin";
    internal const string Nightfall = "MillerTideNightfall";
    internal const string Moon = "MillerTideMoon";
    private const string Shelf = "MillerTideLandingShelf";
    private static TideAsteroidStart active;
    private static bool registered;
    private readonly Harmony patches = new(TidePlugin.ModId + ".nightfall");
    private readonly ConditionalWeakTable<Client, string> requests = new();
    private readonly TideAsteroidChoice choice = new();

    internal TideAsteroidStart()
    {
        try
        {
            if (!registered)
            {
                // Version 1 only registered the Nightfall request. Peers must
                // agree on the expanded RPC table before selecting a site.
                var mod = new LaunchPadBooster.Mod(TidePlugin.ModId + ".nightfall", "2");
                mod.Networking.RegisterRPC<TideNightfallRequest>();
                mod.Networking.RegisterRPC<TideMoonRequest>();
                registered = true;
            }

            void Prefix(Type type, string name, string hook) =>
                patches.Patch(AccessTools.DeclaredMethod(type, name), prefix: new HarmonyMethod(typeof(TideAsteroidStart), hook));
            if (!Application.isBatchMode)
            {
                patches.Patch(AccessTools.DeclaredMethod(typeof(UI.MainMenuPage), nameof(UI.MainMenuPage.Show)),
                    postfix: new HarmonyMethod(typeof(TideAsteroidStart), nameof(ShowChoice)));
                Prefix(typeof(NetworkClient), nameof(NetworkClient.RequestCharacterAsync), nameof(RequestCharacter));
            }
            Prefix(typeof(Human), nameof(Human.CreateCharacter), nameof(AssignSite));
            Prefix(typeof(StartLocationData), nameof(StartLocationData.GetSafePositionInRadius), nameof(UseLandingPad));
            Prefix(typeof(WorldSetting), nameof(WorldSetting.OnNewPlayer), nameof(DeliverArrival));
            Prefix(typeof(WorldSetting), nameof(WorldSetting.OnRespawnPlayer), nameof(DeliverRespawn));
            patches.Patch(AccessTools.DeclaredMethod(typeof(SpawnData), nameof(SpawnData.Execute),
                new[] { typeof(Thing), typeof(Human) }),
                prefix: new HarmonyMethod(typeof(TideAsteroidStart), nameof(SharedSupplies)));
            Prefix(typeof(LanderCapsule), "BeginDescent", nameof(ShortApproach));
            active = this;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // The fixed menu entry registers the same ID used by earlier Round Robin saves.
    private static string WorldStartId => WorldSetting.Current?.Id == TidePlugin.WorldId
        ? WorldSetting.Current.StartLocationData?.Id : null;

    private static void ShowChoice(UI.MainMenuPage __instance)
    {
        try { active?.choice.Show(__instance); }
        catch (Exception error) { Debug.LogWarning($"Miller's Tide could not show orbital arrival options. {error}"); }
    }

    // The join package identifies the world but doesn't include the host's start
    // location. Ask the host first and wait for acknowledgement before the normal
    // character request, so two independent network channels cannot race.
    private static bool RequestCharacter(bool __0, CancellationToken __1, ref UniTask __result)
    {
        if (__0 || !NetworkManager.IsClient || active?.choice.Take(forJoin: true) is not string site ||
            WorldSetting.Current?.Id != TidePlugin.WorldId)
            return true;

        __result = RequestThenJoin(site, __1);
        return false;
    }

    private static async UniTask RequestThenJoin(string site, CancellationToken token)
    {
        try
        {
            // The world is paused during joining. Don't wait out LaunchPad's full
            // 30-second RPC timeout if the host never acknowledges this preference.
            var timeout = TimeSpan.FromSeconds(4);
            if (site == Moon)
                await new TideMoonRequest().CallHost().Timeout(timeout, DelayType.Realtime).AttachExternalCancellation(token);
            else
                await new TideNightfallRequest().CallHost().Timeout(timeout, DelayType.Realtime).AttachExternalCancellation(token);
        }
        catch (Exception error) when (!token.IsCancellationRequested)
        {
            Debug.LogWarning($"Miller's Tide could not confirm {site}. Continuing the character request. {error.Message}");
        }
        await UniTask.SwitchToMainThread(token);
        token.ThrowIfCancellationRequested();
        // Take consumed the button selection, so this invokes the original exactly once.
        await NetworkClient.RequestCharacterAsync(false, token);
    }

    internal static void RequestFrom(long sender, string site = Nightfall)
    {
        if (active == null || sender == -1 || !NetworkManager.IsServer || WorldStartId != Rotation ||
            site is not (Nightfall or Moon)) return;
        Client client = Client.Find(sender);
        if (client == null || client.IsHost || client.state is ClientState.Disconnected or ClientState.Ready ||
            client.RegisteredHuman || GameManager.GetClientInfo(client.ClientId) != null)
            return;
        active.requests.GetValue(client, _ => site);
    }

    private string TakeRequest(ulong id)
    {
        if (!GameManager.IsBatchMode && id == NetworkManager.LocalClientId)
            return choice.Take(forJoin: false);
        Client client = Client.Find(id);
        if (client == null || client.IsHost || !requests.TryGetValue(client, out var site)) return null;
        requests.Remove(client);
        return site;
    }

    private static void AssignSite(ulong __0, bool __3, ref StartLocationData __4, ISpawnPoint __5)
    {
        if (active == null || !GameManager.RunSimulation || __5 != null) return;
        string mode = WorldStartId;
        if (mode is not (Rotation or Nightfall or Moon)) return;
        var saved = GameManager.GetClientInfo(__0);
        string site;
        if (__3)
        {
            site = __4?.Id;
            if (site is not (Nightfall or Moon) || saved?.StartLocationHash != __4.IdHash) return;
        }
        else
        {
            if (saved != null || (__4 != null && (mode == Rotation || __4.Id != mode))) return;
            site = mode == Rotation ? active.TakeRequest(__0) : mode;
            if (site == null) return;
        }

        // A null location asks the game to run its normal island rotation. For
        // fixed orbital starts explicitly save the safe island if the pad is full.
        __4 = mode == Rotation ? null : DataCollection.Get<StartLocationData>(Shelf);
        string fallback = mode == Rotation ? "the next island" : "Landing Shelf";
        try
        {
            if (Landing.TryPrepare(site, WorldSetting.Current.StartConditionData?.Id, __3, out var landing))
            {
                __4 = landing;
                return;
            }
            Debug.LogWarning($"Miller's Tide could not prepare a clear {site} landing. Using {fallback}.");
        }
        catch (Exception error)
        {
            Debug.LogWarning($"Miller's Tide could not prepare {site}. Using {fallback}. {error}");
        }
    }

    private static bool UseLandingPad(StartLocationData __instance, ref Vector3 __result)
    {
        if (__instance is not Landing landing) return true;
        __result = landing.WorldPosition() + Vector3.up;
        return false;
    }

    private static bool DeliverArrival(Human __0) => Deliver(__0, false);
    private static bool DeliverRespawn(Human __0) => Deliver(__0, true);

    private static bool SharedSupplies(SpawnData __instance, ref Human __1)
    {
        // Run the original full-reserve kit once for an actual orbital landing.
        // On Round Robin the host and each joiner can have different destinations.
        if (__instance.EventType == SpawnEvent.NewPlayerKit && __instance.Id == "MillerTideBrutalBrutalNewPlayer" &&
            __1?.StartLocation is Landing && WorldStartId is Rotation or Nightfall or Moon &&
            DataCollection.TryGet<SpawnData>("MillerTideBrutalNewPlayer", out var orbitalKit))
        {
            orbitalKit.Execute(__1, __1);
            return false;
        }
        if (__instance.EventType != SpawnEvent.NewWorld) return true;
        // A dedicated server creates the world before anyone joins. Fixed
        // orbital supplies arrive with each player, including the Autolathe kit.
        if (WorldStartId is Nightfall or Moon && __instance.Id is "MillerTideLander" or "MillerTideStarterAutolathe"
            or "MillerTideBrutalCrate" or "MillerTideBrutalBrutalCrate")
            return false;
        // Round Robin still needs its shared supplies on the first island,
        // even when the local host has already landed in orbit.
        if (WorldStartId == Rotation && __1?.StartLocation is Landing) __1 = null;
        return true;
    }

    private static bool Deliver(Human player, bool respawn)
    {
        if (player?.StartLocation is not Landing landing)
        {
            // If a fixed start fell back to the shelf, the game places the pod
            // and any Community cargo there. Supply the missing shared-tier kit.
            if (!respawn && WorldStartId is Nightfall or Moon && player?.StartLocation?.Id == Shelf)
            {
                string condition = WorldSetting.Current.StartConditionData?.Id;
                if (condition is "MillerTideStandard" or "MillerTideBrutal" or "MillerTideBrutalBrutal")
                    Landing.Root(Plans(condition, false).Cargo)?.Execute(null, player);
            }
            return true;
        }
        landing.Deliver(player, respawn);
        // Human.CreateCharacter still applies the selected species and difficulty kit,
        // records the assigned location and registers the player's own brain.
        return false;
    }

    private static void ShortApproach(LanderCapsule __instance)
    {
        Vector3 at = __instance.Position;
        if (WorldStartId is Rotation or Nightfall && at.y > 1850f && at.y < 1950f &&
            Mathf.Abs(at.x + 1168f) < 50f && Mathf.Abs(at.z - 1692f) < 50f)
            __instance.KinematicStartHeight = 6f;
        else if (WorldStartId is Rotation or Moon && TideLunarSite.Contains(at) &&
            (at - TideLunarSite.Spawn).sqrMagnitude < 70f * 70f)
            __instance.KinematicStartHeight = 3f;
    }

    // These are the same populated plans used by Community starts. Only their
    // root objects need a new position. Keep child slots and pod actions native.
    internal static (string Pod, string Cargo) Plans(string condition, bool respawn, string site = null) =>
        respawn ? ("LanderCapsuleSmallRespawn", null) : condition switch
        {
            "MillerTideStandard" or "MillerTideStandardCommunity" =>
                ("LanderCapsuleSmall", site == Moon ? "MillerTideMoonLander" : "MillerTideCommunityLander"),
            "MillerTideBrutal" or "MillerTideBrutalCommunity" or
                "MillerTideBrutalBrutal" or "MillerTideBrutalBrutalCommunity" when site == Moon =>
                ("MillerTideBrutalLandingCapsule", "MillerTideMoonBrutalCrate"),
            "MillerTideBrutal" or "MillerTideBrutalCommunity" =>
                ("MillerTideBrutalLandingCapsule", "MillerTideBrutalCrate"),
            "MillerTideBrutalBrutal" or "MillerTideBrutalBrutalCommunity" when site == Nightfall =>
                ("MillerTideNightfallBrutalBrutalLandingCapsule", "MillerTideNightfallBrutalBrutalCrate"),
            "MillerTideBrutalBrutal" or "MillerTideBrutalBrutalCommunity" =>
                ("MillerTideBrutalBrutalLandingCapsule", "MillerTideBrutalBrutalCrate"),
            _ => default
        };

    private sealed class Landing : StartLocationData
    {
        private Vector3 podPosition, cargoPosition;
        private DynamicSpawnData pod, cargo;

        public override Vector3 WorldPosition() => podPosition;

        internal static DynamicSpawnData Root(string id)
        {
            if (id == null || !DataCollection.TryGet<SpawnData>(id, out var plan) || plan.DynamicThings.Count != 1)
                return null;
            var root = plan.DynamicThings[0];
            return root.Prefab ? root : null;
        }

        internal static bool TryPrepare(string site, string condition, bool respawn, out Landing landing)
        {
            landing = null;
            var plans = Plans(condition, respawn, site);
            var pod = Root(plans.Pod);
            var cargo = Root(plans.Cargo);
            if (pod?.PrefabId != "LanderCapsuleSmall" ||
                (!respawn && cargo?.PrefabId is not ("LanderMkII" or "DynamicCrate")) ||
                !TideAsteroidLanding.TryFind(!respawn, out var player, out var supplies, site == Moon))
                return false;
            landing = new Landing
            {
                Id = site,
                Name = new LocalizedStringReference(site == Moon ? "Miller's Moon" : "Nightfall"),
                Position = new Vector2Reference { x = player.x, y = player.z },
                podPosition = player + Vector3.up * 0.65f,
                cargoPosition = supplies + Vector3.up * 0.25f,
                pod = pod,
                cargo = cargo
            };
            return true;
        }

        internal void Deliver(Human player, bool respawn)
        {
            Place(pod, player, podPosition);
            if (!respawn && cargo != null)
                Place(cargo, player, cargoPosition);
        }

        private static void Place(DynamicSpawnData root, Human player, Vector3 point)
        {
            var previous = root.SpawnPositionData;
            try
            {
                root.SpawnPositionData = new SpawnPositionData
                {
                    SpawnPositionRule = SpawnPositionRule.Explicit,
                    Offset = new Vector3Reference(point),
                    // The pod ejects its door at 9 m/s along local +Z. Turn it
                    // across the pad so the door clears the loaded lander 8 m north.
                    Rotation = root.PrefabId == "LanderCapsuleSmall"
                        ? new Vector3Reference(new Vector3(0f, 22.5f, 0f)) : null
                };
                if (!root.Execute(null, player))
                    Debug.LogWarning($"Miller's Tide could not deliver {root.PrefabId} to {player.StartLocation.Id}.");
            }
            finally { root.SpawnPositionData = previous; }
        }
    }

    public void Dispose()
    {
        if (active == this) active = null;
        choice.Dispose();
        patches.UnpatchSelf();
    }
}

// The sender can request only its own first arrival. No player ID, coordinates,
// item choice or persistent teleport command are sent over the wire.
public sealed class TideNightfallRequest : INetworkRPC
{
    public void SerializeCall(RocketBinaryWriter writer) { }
    public void DeserializeCall(RocketBinaryReader reader) { }
    public void SerializeResult(RocketBinaryWriter writer) { }
    public void DeserializeResult(RocketBinaryReader reader) { }
    public async UniTask ProcessCall(long clientId)
    {
        await UniTask.SwitchToMainThread();
        TideAsteroidStart.RequestFrom(clientId);
    }
}

// Keep the original Nightfall message unchanged for existing clients.
public sealed class TideMoonRequest : INetworkRPC
{
    public void SerializeCall(RocketBinaryWriter writer) { }
    public void DeserializeCall(RocketBinaryReader reader) { }
    public void SerializeResult(RocketBinaryWriter writer) { }
    public void DeserializeResult(RocketBinaryReader reader) { }
    public async UniTask ProcessCall(long clientId)
    {
        await UniTask.SwitchToMainThread();
        TideAsteroidStart.RequestFrom(clientId, TideAsteroidStart.Moon);
    }
}
