using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Pipes;
using Objects.Rockets;
using UnityEngine;

namespace MillersTide;

internal sealed partial class WaveImpact
{
    private readonly List<DynamicThing> _spentVessels = new();

    // Smart canisters derive from GasCanister. Both generations of gas and
    // liquid portable tanks use DynamicGasCanister, unlike fixed pipe tanks.
    private static bool IsWaveVessel(DynamicThing item) =>
        item is DynamicGasCanister || item is GasCanister && item.PrefabName != "ItemHighVolumeGasCanisterEmpty";

    private bool CanBurstVessel(DynamicThing vessel) =>
        vessel && !vessel.IsCursor && !vessel.IsBeingDestroyed && !vessel.IsBeingDragged &&
        vessel.GridController == GridController.World && !vessel.Indestructable && !vessel.IsBroken &&
        vessel is not DynamicGasCanister { HasBlown: true } && vessel.InternalAtmosphere is not { BeingDestroyed: true } &&
        vessel.DamageState is not ({ Indestructable: true } or { Defend: true }) &&
        !_spentVessels.Contains(vessel) && !TideArrivalProtection.Protects(vessel);

    private static bool IsExposedMount(DynamicThing vessel)
    {
        Slot slot = vessel.ParentSlot;
        if (slot == null) return true;
        // Suits, hands, tools, belts and other inventories are never direct targets.
        if (slot.Parent is not Structure holder || !holder || holder.IsBeingDestroyed ||
            holder.GridController != GridController.World || slot.Get() != vessel)
            return false;
        // The hull sweep owns installed rocket equipment, even when an orbital
        // storage rack still has a cached surface position.
        if (holder is IRocketInternals { RocketNetwork: not null })
            return false;
        return vessel is GasCanister ? holder is GasTankStorage :
            holder is IPortablesConnector connector && connector.TankSlot == slot;
    }

    private void CollectVesselContact(DynamicThing vessel, Vector3 normal, float previousFront,
        float currentFront, float crestTop)
    {
        if (!IsExposedMount(vessel) || !CanBurstVessel(vessel))
            return;

        // Slotted objects can retain a cached center of mass from before docking.
        Vector3 point = vessel.ParentSlot == null ? vessel.CenterPosition :
            vessel.ThingTransform.TransformPoint(vessel.Bounds.center);
        if (!float.IsFinite(point.sqrMagnitude) || point.y >= crestTop)
            return;

        float front = Vector3.Dot(point, normal);
        if (front > previousFront && front <= currentFront)
            _sweepTargets.Add((vessel, front, vessel.ReferenceId, point));
        else if (_floodedCells.Count != 0 && TideWaveDevices.IsWet(GridController.World, point))
            _sweepTargets.Add((vessel, currentFront, vessel.ReferenceId, point));
    }

    private void ApplyVesselContact(DynamicThing vessel, Vector3 point, Vector3 upstream)
    {
        // Recheck the slot after upstream impacts. A real room flood can reach
        // around a corner after a sheltered vessel escaped the direct crest.
        if (!CanBurstVessel(vessel) || !IsExposedMount(vessel))
            return;
        bool flooded = _floodedCells.Count != 0 && TideWaveDevices.IsWet(GridController.World, point);
        if (!flooded && (InsideEquipmentShelter(point) || IsSheltered(null, point, upstream)))
            return;

        if (vessel is DynamicGasCanister)
        {
            // The tank's own fill slot is exposed too. Detaching mutates the slot.
            foreach (Slot slot in vessel.Slots)
            {
                DynamicThing item = slot.Get();
                if (!item)
                    continue;
                if (TideArrivalProtection.Protects(item))
                {
                    if (slot.Parent != vessel || !TrySpillProtectedGear(vessel, slot, item))
                        return;
                }
                else if (item is GasCanister fitted && fitted.ParentSlot == slot &&
                    IsWaveVessel(fitted) && CanBurstVessel(fitted))
                    BurstVessel(fitted);
            }
        }
        if (CanBurstVessel(vessel) && IsExposedMount(vessel))
            BurstVessel(vessel);
    }

    private void BurstVessel(DynamicThing vessel)
    {
        // Disconnect before release so the pipe cannot refill a ruptured vessel.
        Transform pose = vessel.ThingTransform;
        if (vessel.ParentSlot != null)
        {
            OnServer.MoveToWorld(vessel, pose.position, pose.rotation);
            if (vessel.ParentSlot != null) return;
        }

        _spentVessels.Add(vessel);
        var atmosphere = vessel.InternalAtmosphere;
        bool charged = atmosphere != null && atmosphere.PressureGassesAndLiquids > PressurekPa.Zero;
        // The native handler sends the pressure-scaled explosion and queues a
        // release and reset. A separate lethal damage write would trigger it twice.
        if (charged)
            vessel.OnDamageDestroyed();
        else
            global::Explosion.Explode(0f, pose.position, 1f, 0f, false);
    }

    internal void FinishVesselRemoval()
    {
        if (_spentVessels.Count == 0 || !GameManager.RunSimulation ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId)
            return;

        for (int i = _spentVessels.Count - 1; i >= 0; i--)
        {
            DynamicThing spent = _spentVessels[i];
            try
            {
                if (spent && !spent.IsBeingDestroyed)
                {
                    // PortableAtmospherics.OnDestroy also vents the tank. Let
                    // the native queued reset finish first to avoid a second release.
                    if (spent.InternalAtmosphere is { IsAwaitingEvent: true, BeingDestroyed: false })
                        continue;
                    OnServer.Destroy(spent);
                }
            }
            catch (Exception exception)
            {
                LogImpactTargetFailure(exception);
            }
            _spentVessels.RemoveAt(i);
        }
    }
}
