using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Motherboards;
using Assets.Scripts.Objects.Structures;
using UnityEngine;

namespace MillersTide;

internal sealed partial class WaveImpact
{
    private readonly List<DynamicThing> _sweptCargo = new();
    private readonly List<(Slot Slot, DynamicThing Item)> _protectedCargo = new();
    private readonly HashSet<DynamicThing> _cargoSeen = new();
    private readonly Dictionary<Human, LanderCapsule> _capsuleOccupants = new();
    private readonly List<Entity> _attachedEntities = new();
    private readonly List<(DynamicBodyBag Bag, float Sea, float Height, float Pressure)> _pendingBags = new();
    private bool _loggedEquipmentError;

    // Water can enter around a corner after the crest passes. Test loose gear
    // against the actual liquid surface, keeping landing craft on the direct sweep.
    private static bool IsLooseGear(DynamicThing item) =>
        item is Item or Container or DynamicBodyBag or PortableAtmospherics or DynamicGenerator or
            PortableGenerator or DynamicComposter || item.PrefabName == TideCoastalSalvage.CratePrefab;

    private static bool MountedCrate(DynamicThing item) =>
        item is Container && item.ParentSlot is { Parent: CrateMount mount } slot &&
        mount && !mount.IsBeingDestroyed && mount.GridController == GridController.World &&
        mount.ContainerSlot == slot && slot.Get() == item;

    // Only these three slotted families can take a direct hit, and all
    // require a structural mount. Nested cargo is handled with its parent.
    private static bool StoredCargo(DynamicThing item) => item.ParentSlot is { } slot &&
        (slot.Parent is not Structure || item is not (Container or RocketMotherboard) && !IsWaveVessel(item));

    private static Vector3 EquipmentCenter(DynamicThing item) => item.ParentSlot == null
        ? item.CenterPosition : item.ThingTransform.TransformPoint(item.Bounds.center);

    private bool InWaveFlood(DynamicThing item, Vector3 point) =>
        _floodedCells.Count != 0 && IsLooseGear(item) && TideWaveDevices.IsWet(GridController.World, point);

    private void ApplyEquipmentHit(DynamicThing equipment, float seaLevel, float crestHeight, float pressurePsi)
    {
        try
        {
            if (!IsWaveEquipment(equipment) || TideArrivalProtection.Protects(equipment))
                return;
            Vector3 center = EquipmentCenter(equipment);
            float pressure = pressurePsi * GetDepthFraction(center.y, seaLevel, crestHeight);
            if (pressure <= 0f || !float.IsFinite(center.sqrMagnitude))
                return;
            // Loose gear still benefits from directional rock cover. Landers
            // and payloads require a closed shelter or a fully buried pocket.
            if (!InWaveFlood(equipment, center) && (InsideEquipmentShelter(center) ||
                (IsLooseGear(equipment) && TideTerrainShelter.BlocksWave(center, -_sweepNormal,
                    ShelterDistance, requireRoof: true))))
                return;

            // A bag can still own an offline player's brain. Destroying it now would
            // invalidate the client's respawn target. Keep only this bag pending.
            if (equipment is DynamicBodyBag { PlayerHasRespawned: false } bag)
            {
                foreach (var pending in _pendingBags)
                    if (pending.Bag == bag) return;
                _pendingBags.Add((bag, seaLevel, crestHeight, pressurePsi));
                return;
            }
            if (!PrepareEquipmentRemoval(equipment, pressure))
                return;
            if (equipment.ParentSlot != null)
            {
                if (!MountedCrate(equipment)) return;
                Transform pose = equipment.ThingTransform;
                OnServer.MoveToWorld(equipment, pose.position, pose.rotation);
                if (equipment.ParentSlot != null) return;
            }

            // Destroy the captured slot contents by identity, before their parent may spill them.
            for (int i = _sweptCargo.Count - 1; i >= 0; i--)
            {
                DynamicThing cargo = _sweptCargo[i];
                if (!cargo || cargo.IsBeingDestroyed)
                    continue;
                cargo.DestroyChildrenOnDead = true;
                OnServer.Destroy(cargo);
            }
        }
        catch (Exception exception)
        {
            if (!_loggedEquipmentError)
            {
                _loggedEquipmentError = true;
                Debug.LogWarning($"Miller's Tide skipped exposed equipment: {exception.Message}");
            }
        }
        finally
        {
            ClearCargo();
        }
    }

    internal void FinishBodyBagRemoval()
    {
        if (_pendingBags.Count == 0 || !GameManager.RunSimulation || WorldManager.CurrentWorldId != TidePlugin.WorldId)
            return;

        for (int i = _pendingBags.Count - 1; i >= 0; i--)
        {
            var (bag, sea, height, pressure) = _pendingBags[i];
            if (bag && !bag.IsBeingDestroyed && !bag.PlayerHasRespawned) continue;
            _pendingBags.RemoveAt(i);
            if (bag && !bag.IsBeingDestroyed)
                ApplyEquipmentHit(bag, sea, height, pressure);
        }
    }

    private bool PrepareEquipmentRemoval(DynamicThing equipment, float pressurePsi)
    {
        ClearCargo();
        _sweptCargo.Add(equipment);
        _cargoSeen.Add(equipment);
        for (int i = 0; i < _sweptCargo.Count; i++)
        {
            DynamicThing container = _sweptCargo[i];
            if (container is DynamicBodyBag { PlayerHasRespawned: false })
                return false;
            foreach (Slot slot in container.Slots)
            {
                DynamicThing occupant = slot.Get();
                if (!occupant)
                    continue;
                if (slot.Parent != container || occupant.ParentSlot != slot)
                    return false;

                if (occupant is Entity)
                {
                    if (occupant is not Human player || container is not LanderCapsule capsule ||
                        _capsuleOccupants.ContainsKey(player) || TideArrivalProtection.Protects(player))
                        return false;

                    _capsuleOccupants.Add(player, capsule);
                }
                else if (TideArrivalProtection.Protects(occupant))
                {
                    // A starter item can move into somebody else's crate. Save its
                    // own inventory without extending protection to its siblings.
                    _protectedCargo.Add((slot, occupant));
                }
                else if (_cargoSeen.Add(occupant))
                {
                    _sweptCargo.Add(occupant);
                }
            }
        }

        // Unity also destroys transform children, including things that are not exposed as slots.
        foreach (DynamicThing cargo in _sweptCargo)
        {
            if (cargo != equipment && cargo.ThingTransform.IsChildOf(equipment.ThingTransform))
                continue;

            cargo.GetComponentsInChildren(true, _attachedEntities);
            foreach (Entity entity in _attachedEntities)
            {
                if (entity && (entity is not Human player || !_capsuleOccupants.ContainsKey(player)))
                    return false;
            }
        }

        foreach (var saved in _protectedCargo)
            if (!TrySpillProtectedGear(equipment, saved.Slot, saved.Item))
                return false;

        foreach (var occupant in _capsuleOccupants)
        {
            Human player = occupant.Key;
            occupant.Value.Exit(player);
            if (player.ParentSlot != null || player.ThingTransform.IsChildOf(equipment.ThingTransform))
                return false;

            if (!player.IsDead && !player.IsBeingDestroyed && (player.IsLocalPlayer || player.OrganBrain?.IsOnline == true) &&
                !InsideEquipmentShelter(player.CenterPosition) && _playersHit.Add(player.ReferenceId))
                _playerHits.Add((player, pressurePsi));
        }

        return true;
    }

    private static bool TrySpillProtectedGear(Thing root, Slot slot, DynamicThing item)
    {
        if (!item || item.IsBeingDestroyed || item.ParentSlot != slot || slot.Get() != item || !slot.Parent)
            return false;

        // The native move can refuse a release or invoke inventory callbacks.
        // Do not destroy a parent while it still owns the item or its transform.
        OnServer.MoveToWorld(item, 0f);
        return item && !item.IsBeingDestroyed && item.ParentSlot == null && !slot.Get() &&
            !item.ThingTransform.IsChildOf(slot.Parent.ThingTransform) && !item.ThingTransform.IsChildOf(root.ThingTransform);
    }

    private void ClearCargo()
    {
        _sweptCargo.Clear();
        _protectedCargo.Clear();
        _cargoSeen.Clear();
        _capsuleOccupants.Clear();
        _attachedEntities.Clear();
    }

    private bool InsideEquipmentShelter(Vector3 position) => IsShelteredRoom(position) ||
        (Cell.IsInCrewModule(new WorldGrid(position), out var cabin) && !cabin.IsOpen) ||
        _buried.Contains(position);

    private static bool IsWaveEquipment(DynamicThing equipment) => equipment && !equipment.IsBeingDestroyed &&
        !equipment.IsCursor && !equipment.IsBeingDragged && (equipment.ParentSlot == null || MountedCrate(equipment)) &&
        equipment.GridController == GridController.World &&
        (IsLooseGear(equipment) || equipment is RocketPayload or PlayloadDeliveryContainer or Lander or
            LanderCapsule or LanderCapsuleDoor);
}
