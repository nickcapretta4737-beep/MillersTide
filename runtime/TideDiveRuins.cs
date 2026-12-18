using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Items;
using TerrainSystem;
using UnityEngine;
using Bay = MillersTide.TideDivePlan.Bay;

namespace MillersTide;

internal sealed class TideDiveRuins
{
    private int attempted;
    private float nextSeed;
    private bool scanFailed;
    private static readonly List<(string Label, string Name, Vector3 Position)> Targets = BuildTargets();
    private readonly Structure[] lockers = new Structure[Targets.Count];
    private float nextScan;

    private static List<(string, string, Vector3)> BuildTargets()
    {
        var targets = new List<(string, string, Vector3)>();
        for (int i = 0; i < TideDiveSites.Sites.Length; i++)
        {
            var site = TideDiveSites.Sites[i];
            foreach (var part in TideDivePlan.Lockers(i))
                targets.Add((part.Label, part.Compartment == Bay.Ruin ? site.Name : part.Label,
                    new Vector3(site.X, site.Y, site.Z) +
                    Orientation(i) * new Vector3(part.X, part.Y, part.Z)));
        }
        return targets;
    }

    private static Quaternion Orientation(int index) => Quaternion.Euler(0f, (index % 4) * 90f, 0f);

    internal void Reset()
    {
        attempted = 0;
        nextSeed = 0;
        scanFailed = false;
        Array.Clear(lockers, 0, lockers.Length);
        nextScan = 0;
    }

    internal void Tick(TidePersistence persistence)
    {
        if (persistence == null || !GameManager.RunSimulation || WorldManager.CurrentWorldId != TidePlugin.WorldId ||
            OrbitalSimulation.System == null || GridController.World?.RoomController == null ||
            VoxelTerrain.ReadOnlyOctree == null || Time.unscaledTime < nextSeed)
            return;

        int done = persistence.DiveProgress | attempted;
        if (done == TideDivePlan.All) return;
        nextSeed = Time.unscaledTime + 0.25f;
        int index = 0;
        while ((done & (1 << index)) != 0) index++;
        int bit = 1 << index;
        attempted |= bit;
        var site = TideDiveSites.Sites[index];
        var origin = new Vector3(site.X, site.Y, site.Z);
        try
        {
            if (IsClear(origin))
            {
                Spawn(index, origin);
                nextScan = 0;
                Debug.Log($"Miller's Tide placed the submerged {site.Name} site at {origin}.");
            }
            else
                Debug.Log($"Miller's Tide left {site.Name} clear because its seabed is occupied or altered.");
            // Persist occupied locations too. Clearing a player's old base must never trigger a new ruin.
            persistence.DiveProgress |= bit;
        }
        catch (Exception error)
        {
            Debug.LogWarning($"Miller's Tide skipped {site.Name} this session. {error}");
        }
    }

    private static bool IsClear(Vector3 origin)
    {
        var world = GridController.World;
        foreach (Thing thing in OcclusionManager.AllThings.Active())
        {
            if (!thing || thing.IsCursor || thing.IsBeingDestroyed || thing is DynamicThing { ParentSlot: not null }) continue;
            Vector3 delta = thing.CenterPosition - origin;
            if (Mathf.Abs(delta.x) <= 8 && Mathf.Abs(delta.z) <= 8 && Mathf.Abs(delta.y) <= 6)
                return false;
        }
        for (int x = -6; x <= 6; x += 2)
        for (int z = -6; z <= 6; z += 2)
        for (int y = -2; y <= 2; y += 2)
        {
            var grid = new WorldGrid(origin + new Vector3(x, y, z));
            if (world.GetCell(grid)?.AllStructures.Count is > 0 || Cell.IsInCrewModule(grid, out _) ||
                RoomController.IsRoomValid(world.RoomController.GetRoom(grid)))
                return false;
        }
        // The authored floor sits between the solid sample at 12 and clear sample at 14.
        for (int x = -5; x <= 5; x++)
        for (int z = -5; z <= 5; z++)
        {
            var point = new Vector3Int((int)origin.x + x, (int)origin.y - 3, (int)origin.z + z);
            if (VoxelTerrain.GetDensityWorldSpace(point) < 127f / 255f ||
                VoxelTerrain.GetDensityWorldSpace(point + Vector3Int.up * 2) >= 127f / 255f ||
                VoxelTerrain.GetDensityWorldSpace(point + Vector3Int.up * 3) >= 127f / 255f)
                return false;
        }
        return true;
    }

    private static void Spawn(int index, Vector3 origin)
    {
        var plan = TideDivePlan.Layout(index);
        var cargo = new Dictionary<Bay, (string Id, int Count)[]>();
        foreach (var piece in plan)
        {
            if (!Prefab.Find<Structure>(piece.Id)) throw new InvalidOperationException("Missing " + piece.Id);
            if (piece.Id != TideDivePlan.Locker) continue;
            var contents = TideDivePlan.Cargo(index, WorldManager.Seed, piece.Compartment);
            foreach (var entry in contents)
                if (!Prefab.Find<Item>(entry.Id)) throw new InvalidOperationException("Missing " + entry.Id);
            cargo.Add(piece.Compartment, contents);
        }

        Quaternion orientation = Orientation(index);
        var built = new List<Structure>(plan.Count);
        Item pending = null;
        try
        {
            foreach (var piece in plan)
            {
                Vector3 point = origin + orientation * new Vector3(piece.X, piece.Y, piece.Z);
                Quaternion rotation = orientation * Quaternion.Euler(piece.Pitch, piece.Yaw, 0f);
                var part = OnServer.Create<Structure>(Prefab.Find<Structure>(piece.Id), point, rotation);
                if (part) built.Add(part);
                if (!part || part.ReferenceId <= 0) throw new InvalidOperationException("Failed to register " + piece.Id);
                if (!part.IsStructureCompleted)
                    part.UpdateBuildStateAndVisualizer(part.BuildStates.Count - 1, 0);
                var color = GameManager.GetColorSwatch(piece.Color);
                if (color != null) part.SetCustomColor(color);
                if (piece.Label != null) part.RenameThing(piece.Label);
                if (piece.Id != TideDivePlan.Locker) continue;

                foreach (var entry in cargo[piece.Compartment])
                {
                    var prefab = Prefab.Find<Item>(entry.Id);
                    var slot = part.GetNextFreeSlot(prefab);
                    if (slot == null) throw new InvalidOperationException("No slot for " + entry.Id);
                    pending = OnServer.Create<Item>(prefab, point + Vector3.up, Quaternion.identity);
                    if (!pending || pending.ReferenceId <= 0) throw new InvalidOperationException("Failed to create " + entry.Id);
                    if (pending is Stackable stack) stack.SetQuantity(Math.Min(entry.Count, stack.MaxQuantity));
                    OnServer.MoveToSlot(pending, slot);
                    if (pending.ParentSlot != slot) throw new InvalidOperationException("Could not store " + entry.Id);
                    pending = null;
                }
            }
        }
        catch
        {
            if (pending && !pending.IsBeingDestroyed) OnServer.Destroy(pending);
            for (int i = built.Count - 1; i >= 0; i--)
            {
                if (!built[i] || built[i].IsBeingDestroyed) continue;
                built[i].DestroyChildrenOnDead = true;
                OnServer.Destroy(built[i]);
            }
            throw;
        }
    }

    internal static bool IsSiteLocker(Structure part) => SiteLockerIndex(part) >= 0;

    private static int SiteLockerIndex(Structure part)
    {
        if (part.PrefabName != TideDivePlan.Locker || string.IsNullOrEmpty(part.CustomName))
            return -1;
        for (int i = 0; i < Targets.Count; i++)
        {
            var target = Targets[i];
            if ((part.ThingTransformPosition - target.Position).sqrMagnitude < 0.01f &&
                part.CustomName == target.Label)
                return i;
        }
        return -1;
    }

    private void RefreshLockers()
    {
        // Small-grid lockers aren't always listed in the large cell. The host
        // and clients resolve the same native, replicated objects after a load.
        if (Time.unscaledTime < nextScan) return;
        nextScan = Time.unscaledTime + 5f;
        Array.Clear(lockers, 0, lockers.Length);
        foreach (var thing in OcclusionManager.AllThings.Active())
        {
            if (thing is not Structure part || !part || part.IsCursor || part.GridController != GridController.World)
                continue;
            int target = SiteLockerIndex(part);
            if (target >= 0) lockers[target] = part;
        }
    }

    internal string Signal()
    {
        if (scanFailed) return null;
        try
        {
            Human player = Human.LocalHuman;
            if (!player || player.CenterPosition.y > TideSchedule.SeaLevel + 1f ||
                !TideWaterMotion.TryGetImmersion(player, player.CenterPosition, out var liquid) || liquid != null)
                return null;

            RefreshLockers();
            float nearest = 600f * 600f;
            string name = null;
            Vector3 direction = default;
            for (int i = 0; i < lockers.Length; i++)
            {
                var locker = lockers[i];
                if (!locker || locker.IsBeingDestroyed || locker.IsBroken) continue;
                var target = Targets[i];
                Vector3 delta = target.Position + Vector3.up - player.CenterPosition;
                if (delta.sqrMagnitude >= nearest || !HasCargo(locker)) continue;
                direction = delta;
                nearest = delta.sqrMagnitude;
                name = target.Name;
            }
            if (name == null) return null;
            int bearing = TideWindCompassHud.Heading(direction);
            return nearest < 9f || bearing < 0 ? $"{name}   •   Orange locker nearby" :
                $"Dive signal   •   {name}   •   {bearing:000}°   •   {Mathf.CeilToInt(Mathf.Sqrt(nearest))} m";
        }
        catch (Exception error)
        {
            scanFailed = true;
            Debug.LogWarning($"Miller's Tide could not read the dive signal. {error}");
            return null;
        }
    }

    private static bool HasCargo(Structure locker)
    {
        foreach (var slot in locker.Slots)
            if (slot.Get()) return true;
        return false;
    }
}
