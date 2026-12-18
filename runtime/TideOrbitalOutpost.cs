using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Objects.Rockets;
using UnityEngine;

namespace MillersTide;

internal sealed class TideOrbitalOutpost
{
    internal const int LayoutVersion = 3;
    internal const int OpenBerthVersion = 5;
    internal const string StationSpawnId = "MillerTideOrbitalStation";
    private const string LaunchMountPrefab = "StructureLaunchMountOrbital";
    private const string LegacyName = "Endurance Research Platform";
    private const string DockName = "Endurance Rocket Dock";
    private const float ClearanceMargin = 250f;
    private const float StructureClearance = 100f;
    private static readonly Vector3 Anchor = new Vector3(1f, 2001f, 1f);

    private bool checkedSite;
    private LaunchMount legacyDock;
    private float nextDockCheck;
    internal bool Provisioned { get; private set; }
    internal bool DockMigrationComplete { get; private set; }

    internal void ResetSession()
    {
        checkedSite = false;
        legacyDock = null;
        nextDockCheck = 0;
        DockMigrationComplete = false;
        Provisioned = false;
    }

    internal void TrySeed(int previousVersion, bool habitatReady = true)
    {
        if (checkedSite && (DockMigrationComplete || !Provisioned || !habitatReady ||
            Time.unscaledTime < nextDockCheck))
            return;
        if (!GameManager.RunSimulation || GameManager.GameState != GameState.Running ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId || GridController.World == null ||
            SpaceMap.Current?.LowOrbitHubNode == null)
            return;

        if (checkedSite)
        {
            CheckLegacyDock();
            return;
        }
        checkedSite = true;
        HashSet<long> existingSpawnIds = null;
        try
        {
            // A new world has no generated dock. In older worlds retain a reference
            // to the specific fitting while the native rocket registry finishes loading.
            if (previousVersion > 0 && previousVersion < OpenBerthVersion)
                legacyDock = FindExistingOutpost();
            DockMigrationComplete = !legacyDock;
            nextDockCheck = Time.unscaledTime + 2f;
            if (previousVersion >= LayoutVersion)
            {
                Provisioned = true;
                return;
            }
            if (!legacyDock && previousVersion > 0)
                return;
            if (!legacyDock && !IsNewSiteClear())
            {
                Debug.Log("Miller's Tide skipped placing Endurance because its orbit site is occupied.");
                return;
            }

            var plan = DataCollection.Get<SpawnData>(StationSpawnId);
            if (plan == null || plan.Structures.Count == 0)
            {
                Debug.LogWarning("Miller's Tide could not find the Endurance platform blueprint.");
                return;
            }

            List<StructureSpawnData> pending = GetMissingStructures(plan, previousVersion);
            existingSpawnIds = new HashSet<long>(ThingSpawnData.PreSpawnedThingIds);
            foreach (StructureSpawnData part in pending)
            {
                if (!part.Execute(null, (Human)null))
                    throw new InvalidOperationException("An Endurance platform structure could not be created.");
            }

            Provisioned = true;
            Debug.Log($"Miller's Tide prepared the Endurance ring in low orbit with {pending.Count} new parts.");
        }
        catch (Exception error)
        {
            try
            {
                if (existingSpawnIds != null)
                {
                    var createdParts = new List<Structure>();
                    foreach (long id in ThingSpawnData.PreSpawnedThingIds)
                    {
                        if (!existingSpawnIds.Contains(id) && Thing.Find(id) is Structure part && part &&
                            InOutpostClearance(part.Position))
                            createdParts.Add(part);
                    }
                    foreach (Structure part in createdParts)
                        OnServer.Destroy(part);
                }
            }
            catch (Exception cleanupError)
            {
                Debug.LogWarning($"Miller's Tide could not remove the unfinished Endurance platform: {cleanupError.Message}");
            }
            Debug.LogWarning($"Miller's Tide could not place the Endurance platform: {error.Message}");
        }
    }

    private void CheckLegacyDock()
    {
        nextDockCheck = Time.unscaledTime + 10f;
        try
        {
            if (!legacyDock || !IsOriginalDock(legacyDock))
            {
                legacyDock = null;
                DockMigrationComplete = true;
                return;
            }
            // Native teardown can explode a parked rocket or abort a flight.
            // Let the mount deregister its own node and notify clients on destruction.
            SpaceMapNode node = legacyDock.SpaceMapNode;
            if (legacyDock.IsBeingDestroyed || legacyDock.HasOccupiedSlot || node == null ||
                !ReferenceEquals(node.Owner, legacyDock) || node.BeingDestroyed ||
                node.RocketsHere == null || node.RocketsHere.Count != 0 || InUseByRocket(node))
                return;

            OnServer.Destroy(legacyDock);
            // Destruction is deferred. Wait for confirmation before saving revision 5.
            nextDockCheck = Time.unscaledTime + 1f;
            Debug.Log("Miller's Tide requested removal of the unoccupied original Endurance launch mount.");
        }
        catch (Exception error)
        {
            nextDockCheck = float.PositiveInfinity;
            Debug.LogWarning($"Miller's Tide deferred Endurance mount removal until reload: {error.Message}");
        }
    }

    private static bool InUseByRocket(SpaceMapNode node)
    {
        foreach (Rocket rocket in Rocket.AllRockets)
        {
            // Native LaunchMount.OnDestroy walks this same registry without a null guard.
            if (rocket == null) return true;
            if (rocket.CurrentNode == node || rocket.TargetNode == node ||
                rocket.CurrentTransit?.From == node || rocket.CurrentTransit?.Destination == node)
                return true;
            // Reset retains old paths after clearing the active flight plan.
            if ((rocket.TargetNode == null && rocket.CurrentTransit == null) || rocket.AllPaths == null)
                continue;
            foreach (var leg in rocket.AllPaths)
                if (leg?.From == node || leg?.Destination == node)
                    return true;
        }
        return false;
    }

    private static bool IsOriginalDock(LaunchMount mount) =>
        mount.IsOrbital && mount.OwnerClientId == 0 && mount.Rotation == Quaternion.identity &&
        IsStationDock(mount.PrefabName, mount.CustomName, mount.Position);

    internal static bool IsStationDock(string prefab, string name, Vector3 position) =>
        prefab == LaunchMountPrefab && (name == LegacyName || name == DockName) &&
        (position - Anchor).sqrMagnitude < 0.01f;

    private static LaunchMount FindExistingOutpost()
    {
        foreach (Thing thing in OcclusionManager.AllThings.Active())
        {
            if (thing is LaunchMount mount && mount && !mount.IsBeingDestroyed && IsOriginalDock(mount))
                return mount;
        }
        return null;
    }

    private static List<StructureSpawnData> GetMissingStructures(SpawnData plan, int previousVersion)
    {
        var keys = new HashSet<(Vector3Int Position, int Prefab)>();
        var positions = new HashSet<Vector3Int>();
        foreach (StructureSpawnData part in plan.Structures)
        {
            if (part.Prefab is not Structure prefab || prefab is LaunchMount || part.SpawnPositionData?.Offset == null ||
                part.SpawnPositionData.SpawnPositionRule != SpawnPositionRule.Explicit)
                throw new InvalidOperationException("The Endurance ring requires explicit structure positions.");

            Vector3 position = part.SpawnPositionData.Offset.ToVector3();
            Vector3Int placement = Placement(position);
            if (!InOutpostClearance(position) || !keys.Add((placement, prefab.PrefabHash)))
                throw new InvalidOperationException("The Endurance ring has an invalid or repeated construction position.");
            positions.Add(placement);
        }

        var existing = new HashSet<(Vector3Int Position, int Prefab)>();
        foreach (Thing thing in OcclusionManager.AllThings.Active())
        {
            if (thing is not Structure structure || !structure || structure.IsBeingDestroyed ||
                !InOutpostClearance(structure.Position))
                continue;
            Vector3Int placement = Placement(structure.Position);
            if (!positions.Contains(placement))
                continue;
            var key = (placement, structure.PrefabHash);
            if (!keys.Contains(key))
            {
                // A player-modified auxiliary circuit keeps its existing junction and extra branches.
                if (previousVersion == 2 && TideStationRetrofit.IsLegacyAuxiliaryFitting(structure.PrefabName, structure.Position))
                {
                    positions.Remove(placement);
                    continue;
                }
                throw new InvalidOperationException("An existing structure occupies part of the Endurance ring plan.");
            }
            existing.Add(key);
        }

        var result = new List<StructureSpawnData>(plan.Structures.Count);
        foreach (StructureSpawnData part in plan.Structures)
        {
            Vector3Int placement = Placement(part.SpawnPositionData.Offset.ToVector3());
            if (positions.Contains(placement) && !existing.Contains((placement, part.Prefab.PrefabHash)))
                result.Add(part);
        }
        return result;
    }

    // Native walls, doors and utility parts can share a large grid cell.
    private static Vector3Int Placement(Vector3 position) => Vector3Int.RoundToInt(position * 100f);

    private static bool IsNewSiteClear()
    {
        Bounds orbit = Rocket.LowOrbitPlayableBounds;
        var permitted = new Bounds(orbit.center, orbit.size - Vector3.one * (2f * ClearanceMargin));
        if (!permitted.Contains(Anchor))
            return false;

        bool nearbyMount = false;
        foreach (SpaceMapNode node in SpaceMapNode.AllSpaceMapNodes)
        {
            if (node.Owner is not LaunchMount mount || !mount || !mount.IsOrbital || mount.IsBeingDestroyed)
                continue;
            Vector3 offset = mount.Position - Anchor;
            offset.y = 0f;
            nearbyMount |= offset.sqrMagnitude < ClearanceMargin * ClearanceMargin;
        }
        if (nearbyMount)
            return false;

        // The payload checks actual colliders. The world registry also catches saved objects whose
        // distant colliders may be temporarily disabled while the player is still on the surface.
        foreach (Thing thing in OcclusionManager.AllThings.Active())
        {
            if (thing is Structure structure && structure && !structure.IsBeingDestroyed &&
                InOutpostClearance(structure.CenterPosition))
                return false;
        }

        Vector3 center = new Vector3(Anchor.x, orbit.center.y, Anchor.z);
        Vector3 halfExtents = new Vector3(StructureClearance, orbit.extents.y, StructureClearance);
        return !Physics.CheckBox(center, halfExtents, Quaternion.identity, LayerMask.GetMask("Default"),
            QueryTriggerInteraction.Ignore);
    }

    private static bool InOutpostClearance(Vector3 position)
    {
        Bounds orbit = Rocket.LowOrbitPlayableBounds;
        return position.y >= orbit.min.y && position.y <= orbit.max.y &&
            Mathf.Abs(position.x - Anchor.x) <= StructureClearance &&
            Mathf.Abs(position.z - Anchor.z) <= StructureClearance;
    }
}
