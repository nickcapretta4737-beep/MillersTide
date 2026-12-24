using System;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using HarmonyLib;
using Objects;
using Objects.Rockets;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

internal sealed class TideFirstLanding : IDisposable
{
    private const string MoonName = "Moon • First landing";
    private const string MoonPrefab = "StructureLaunchMountOrbital";
    private const int MountLimit = 32;
    private const float Solid = 127f / 255f;
    private static readonly Vector3[] MoonSites =
    {
        new(-715, 3385, -767), new(-821, 3385, -767), new(-767, 3385, -715), new(-767, 3385, -821)
    };
    private static readonly Vector3[] OriginalSites =
    {
        new(-715, 2361, -767), new(-821, 2361, -767), new(-767, 2361, -715), new(-767, 2361, -821)
    };
    private static Vector3[] ActiveMoonSites => TideLunarSite.Legacy ? OriginalSites : MoonSites;
    private readonly Harmony patches = new(TidePlugin.ModId + ".firstLanding");
    private bool checkedSites;

    // A nonzero saved ID remains a receipt after dismantling or destruction.
    // Nobody can turn a new mount into a starter by copying its display name.
    internal static long MoonId { get; set; }
    // Older saves can have a rocket parked on a partially built surface starter.
    // Only its saved ID can identify it. Never place or adopt a surface mount.
    internal static long PlanetId { get; set; }

    internal TideFirstLanding()
    {
        try
        {
            patches.Patch(AccessTools.DeclaredMethod(typeof(Rocket), nameof(Rocket.ChangeTarget),
                    new[] { typeof(SpaceMapNode) }),
                prefix: new HarmonyMethod(typeof(TideFirstLanding), nameof(AllowTarget)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(Rocket), nameof(Rocket.PhysicsUpdate), Type.EmptyTypes),
                prefix: new HarmonyMethod(typeof(TideFirstLanding), nameof(CheckDeparture)));
            // The native game calls OnLanded after restoring the grid both on
            // touchdown and when loading a parked rocket from a save.
            patches.Patch(AccessTools.DeclaredMethod(typeof(Rocket), "OnLanded", new[] { typeof(bool) }),
                postfix: new HarmonyMethod(typeof(TideFirstLanding), nameof(FinishMoonLanding)));
        }
        catch
        {
            patches.UnpatchSelf();
            throw;
        }
    }

    internal static bool IsGhost(Structure structure) =>
        WorldManager.CurrentWorldId == TidePlugin.WorldId && structure is LaunchMount mount && mount &&
        !mount.IsBeingDestroyed && mount.ReferenceId > 0 &&
        mount.ReferenceId == (mount.IsOrbital ? MoonId : PlanetId) &&
        (!mount.IsStructureCompleted || mount.CurrentBuildStateIndex < mount.BuildStates.Count - 1);

    // Only the Moon has a designated site. An island mount at an old beach
    // coordinate belongs to its builder unless the save identifies it.
    internal static bool IsUnfinishedStarter(Structure structure) =>
        IsGhost(structure) || (NetworkManager.IsClient && WorldManager.CurrentWorldId == TidePlugin.WorldId &&
            structure is LaunchMount pad && pad && !pad.IsBeingDestroyed && pad.IsOrbital &&
            pad.CurrentBuildStateIndex < pad.BuildStates.Count - 1 && AtSite(pad, ActiveMoonSites));

    // Test the departure node only. Manned and automated inbound flights use
    // the native transition, touchdown, grid attachment and hatch controls.
    private static bool Held(Rocket rocket) =>
        GameManager.RunSimulation && !NetworkManager.IsClient && !rocket.BeingDestroyed &&
        rocket.RocketState is RocketState.OnLaunchMount or RocketState.None && rocket.Progress == 0f &&
        rocket.CurrentNode?.Owner is LaunchMount mount && !mount.IsOrbital && IsGhost(mount);

    private static bool AllowTarget(Rocket __instance, SpaceMapNode __0) =>
        __0 == null || __0 == __instance.CurrentNode || !Held(__instance);

    private static void FinishMoonLanding(Rocket __instance, bool __0)
    {
        if (!GameManager.RunSimulation || NetworkManager.IsClient || GameManager.GameState != GameState.Running ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId || SpaceMap.Current == null ||
            __instance is not { BeingDestroyed: false, RocketState: RocketState.OnLaunchMount }) return;

        try
        {
            // An immediate snap can run OnLanded before PhysicsUpdate commits
            // the final leg. Only use that destination on a real touchdown,
            // never a future target restored by OnLanded(immediate: true).
            bool loading = __0;
            SpaceMapNode node;
            if (__instance.Progress == 0f)
                node = __instance.CurrentNode ?? FindUnlinkedFitting(__instance);
            else if (!loading && __instance.Progress >= 1f && __instance.CurrentTransit?.Destination == __instance.TargetNode)
                node = __instance.TargetNode;
            else return;
            if (node == null || node.BeingDestroyed || node.Owner is not LaunchMount pad || !pad ||
                pad.IsBeingDestroyed || pad.IsBroken || pad.IsCursor || pad.SpaceMapNode != node ||
                pad.ReferenceId <= 0 || !TideLunarRoute.Inside(pad.Position) ||
                pad.BuildStates is not { Count: > 1 } || pad.CurrentBuildStateIndex < 0 ||
                pad.CurrentBuildStateIndex >= pad.BuildStates.Count - 1) return;

            // Destroying a mount can explode its rocket. Complete the same
            // structure and let the native build update replicate the change.
            int final = pad.BuildStates.Count - 1;
            pad.UpdateBuildStateAndVisualizer(final, 0);
            if (pad.CurrentBuildStateIndex != final || !pad.IsStructureCompleted)
                throw new InvalidOperationException("Lunar mount did not reach its final construction stage.");
            if (__instance.CurrentNode == null && __instance.Progress == 0f)
            {
                __instance.SetCurrentNode(node);
                __instance.SetRocketSizeToLaunchMount(pad);
            }
            Debug.Log($"Miller's Tide completed occupied Moon launch mount {pad.ReferenceId}.");
        }
        catch (Exception error)
        {
            Debug.LogWarning($"Miller's Tide could not finish a lunar landing mount. {error}");
        }
    }

    // Older saves can lose the rocket's node link. A nearby pad is not
    // sufficient. Require one exact, unoccupied engine socket on the Moon.
    private static SpaceMapNode FindUnlinkedFitting(Rocket ship)
    {
        var engine = ship.RocketNetwork?.Anchor;
        if (!engine || engine.IsBeingDestroyed || ship.TargetNode != null || ship.Velocity != 0f ||
            !TideLunarRoute.Inside(engine.ThingTransformPosition)) return null;
        SpaceMapNode match = null;
        foreach (var node in SpaceMapNode.AllSpaceMapNodes)
        {
            if (node == null || node.BeingDestroyed || node.Owner is not LaunchMount pad || !pad ||
                pad.IsBeingDestroyed || pad.SpaceMapNode != node ||
                (pad.RocketTransformPosition - engine.ThingTransformPosition).sqrMagnitude > .01f) continue;
            if (match != null || node.RocketsHere.Count != 0) return null;
            match = node;
        }
        return match;
    }

    private static void CheckDeparture(Rocket __instance)
    {
        // An existing route may have been serialized or queued before landing.
        // At zero progress the current node tells ChangeTarget to drop the
        // transit and path. Keep the native physics tick to reset acceleration.
        if (__instance.TargetNode != null && __instance.TargetNode != __instance.CurrentNode && Held(__instance))
            __instance.ChangeTarget(__instance.CurrentNode);
    }

    internal void Tick()
    {
        if (checkedSites || !GameManager.RunSimulation || NetworkManager.IsClient ||
            GameManager.GameState != GameState.Running || WorldManager.CurrentWorldId != TidePlugin.WorldId ||
            GridController.World?.RoomController == null || !VoxelTerrain.Instance ||
            VoxelTerrain.Octree == null || VoxelTerrain.ReadOnlyOctree == null ||
            SpaceMap.Current?.LowOrbitHubNode == null || SpaceMap.Current.EntryNode == null)
            return;
        checkedSites = true;
        // The load callback can run before GameState.Running. Reconcile once
        // when the map is ready, including renamed and player-built mounts.
        foreach (var ship in Rocket.AllRockets) FinishMoonLanding(ship, true);
        if (MoonId == 0) MoonId = PrepareMoon();
    }

    private static long PrepareMoon()
    {
        Vector3[] candidates = ActiveMoonSites;
        LaunchMount pad = null;
        try
        {
            // Keep the native limit even for the orbital hub, which has its
            // own child connections distinct from the surface entry node.
            SpaceMap map = SpaceMap.Current;
            int mounts = 0;
            foreach (SpaceMapNode node in SpaceMapNode.AllSpaceMapNodes)
            {
                if (node.Owner is not LaunchMount existing || !existing || existing.IsBeingDestroyed) continue;
                mounts++;
                if (existing.PrefabName == MoonPrefab && AtSite(existing, candidates) &&
                    (existing.CustomName == MoonName || node.RocketsHere.Count > 0))
                    return existing.ReferenceId;
            }
            if (mounts >= MountLimit || map.EntryNode.DynamicNodeCount() >= MountLimit ||
                map.LowOrbitHubNode.DynamicNodeCount() >= MountLimit)
            {
                Debug.Log($"Miller's Tide left {MoonName} unplaced because the launch node limit is full.");
                return 0;
            }

            var template = Prefab.Find<LaunchMount>(MoonPrefab);
            if (!template || !template.IsOrbital || template.BuildStates is not { Count: >= 2 })
                throw new InvalidOperationException($"Missing {MoonPrefab} construction stages.");
            foreach (var site in candidates)
            {
                if (!Clear(site)) continue;
                // LaunchMount.OnAssignedReference creates the native map node
                // immediately, even at build stage zero. Never create it twice.
                pad = Thing.Create<LaunchMount>(template.PrefabHash, site, Quaternion.identity, 0L);
                if (!pad) throw new InvalidOperationException("Missing starter mount.");
                if (pad.CurrentBuildStateIndex != 0) pad.UpdateBuildStateAndVisualizer(0, 0);
                if (pad.ReferenceId <= 0 || pad.CurrentBuildStateIndex != 0 || !ReferenceEquals(pad.SpaceMapNode?.Owner, pad) ||
                    (pad.RocketTransformPosition - site - Vector3.up * 2f).sqrMagnitude > 0.01f)
                    throw new InvalidOperationException("Landing node or rocket alignment is invalid.");
                pad.CustomName = MoonName;
                Debug.Log($"Miller's Tide registered {MoonName} at {site}.");
                return pad.ReferenceId;
            }
            Debug.Log($"Miller's Tide left {MoonName} unplaced because no safe site was clear.");
        }
        catch (Exception error)
        {
            if (pad) OnServer.Destroy(pad);
            Debug.LogWarning($"Miller's Tide could not place {MoonName}. {error}");
        }
        return 0;
    }

    private static bool Clear(Vector3 site)
    {
        // Check the full approach against registered objects as well as active
        // colliders. Distant grids on a dedicated host can have no colliders.
        var approach = new Bounds(site + Vector3.up * 500f, new Vector3(12f, 1004f, 12f));
        foreach (Thing thing in OcclusionManager.AllThings.Active())
        {
            if (!thing || thing.IsBeingDestroyed || thing.IsCursor || thing is DynamicThing { ParentSlot: not null }) continue;
            float width = Mathf.Max(0.5f, thing.Bounds.size.magnitude);
            if (approach.Intersects(new Bounds(thing.CenterPosition, Vector3.one * width))) return false;
        }
        if (Physics.CheckBox(approach.center, approach.extents, Quaternion.identity,
                Physics.DefaultRaycastLayers & ~(1 << (int)Layers.Terrain), QueryTriggerInteraction.Ignore) ||
            RoomController.IsRoomValid(GridController.World.RoomController.GetRoom(site)))
            return false;

        // Reject missing lunar tiles, excavations and added terrain. The grids
        // use odd metre centers, with ground one metre below the pivot.
        int floor = (int)site.y - 1;
        for (int x = (int)site.x - 4; x < site.x + 4; x++)
        for (int z = (int)site.z - 4; z < site.z + 4; z++)
        {
            if (VoxelTerrain.GetDensityWorldSpace(new Vector3Int(x, floor - 1, z)) < Solid ||
                VoxelTerrain.GetDensityWorldSpace(new Vector3Int(x, floor + 1, z)) >= Solid)
                return false;
            var origin = new Vector3(x + 0.5f, floor + 1.5f, z + 0.5f);
            if (VoxelTerrain.Instance.OctreeRaycast(origin, Vector3.up, out Vector3? rock) && rock.HasValue &&
                rock.Value.y < site.y + 1002f) return false;
        }
        return true;
    }

    private static bool AtSite(LaunchMount mount, Vector3[] sites)
    {
        foreach (Vector3 site in sites)
            if ((site - mount.Position).sqrMagnitude < 0.01f) return true;
        return false;
    }

    internal static string Advice(Vector3 position) => Advice(position, out _);

    internal static string Advice(Vector3 position, out LaunchMount preview)
    {
        preview = null;
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId || SpaceMap.Current == null) return null;
        foreach (SpaceMapNode node in SpaceMapNode.AllSpaceMapNodes)
        {
            if (node.Owner is not LaunchMount pad || !pad || pad.IsBeingDestroyed || pad.IsBroken ||
                pad.CurrentBuildStateIndex >= pad.BuildStates.Count - 1 ||
                (pad.Position - position).sqrMagnitude > 42f * 42f) continue;
            // Clients have the native mount and its replicated stage. The
            // server's saved IDs remain authoritative for all game actions.
            if (!IsUnfinishedStarter(pad))
                continue;
            if (pad.IsOrbital)
            {
                preview = pad;
                return "Moon landing site  •  The launch mount completes automatically on touchdown";
            }
            return pad.CurrentBuildStateIndex == 0
                    ? "Launch locked  •  Use a screwdriver and 4 steel sheets on a mount upright"
                    : "Launch locked  •  Weld the mount with 4 more steel sheets";
        }
        return null;
    }

    internal void ResetSession()
    {
        // LeaveWorld also runs between deserializing a save and entering the
        // running state. Preserve IDs restored during those loading frames.
        if (!checkedSites) return;
        MoonId = PlanetId = 0;
        checkedSites = false;
    }

    public void Dispose()
    {
        ResetSession();
        patches.UnpatchSelf();
    }
}
