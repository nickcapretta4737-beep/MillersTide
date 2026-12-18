using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Structures;
using Objects.Structures;
using UnityEngine;

namespace MillersTide;

internal sealed partial class WaveImpact
{
    internal const float StructureImpactRadius = 36f;
    private const float StructureImpactRadiusSquared = StructureImpactRadius * StructureImpactRadius;

    private struct StructureImpactWitness
    {
        internal Human Player;
        internal long Id;
        internal Vector3 Position;
        internal Vector3 Contact;
        internal float DistanceSquared;
        internal float PressurePsi;
    }

    private readonly List<StructureImpactWitness> _structureImpactWitnesses = new();
    private readonly HashSet<long> _structureImpactWitnessesNotified = new();
    private readonly Action<Human, Vector3, float, long> _notifyStructureHit;

    internal static bool IsNearStructureImpact(Vector3 position, Vector3 contact) =>
        (position - contact).sqrMagnitude <= StructureImpactRadiusSquared;

    private void ResetStructureContacts()
    {
        _structureImpactWitnesses.Clear();
        _structureImpactWitnessesNotified.Clear();
    }

    private void CollectStructureImpactWitnesses(Vector3 normal, float previousFront, float currentFront)
    {
        _structureImpactWitnesses.Clear();
        if (_notifyStructureHit == null)
            return;

        foreach (Human player in Human.AllHumans)
        {
            try
            {
                if (!player || player.IsDead || player.IsBeingDestroyed ||
                    (!player.IsLocalPlayer && player.OrganBrain?.IsOnline != true) ||
                    _structureImpactWitnessesNotified.Contains(player.ReferenceId))
                    continue;

                Vector3 position = player.CenterPosition;
                float front = Vector3.Dot(position, normal);
                if (front < previousFront - StructureImpactRadius || front > currentFront + StructureImpactRadius)
                    continue;

                _structureImpactWitnesses.Add(new StructureImpactWitness
                {
                    Player = player, Id = player.ReferenceId, Position = position,
                    DistanceSquared = StructureImpactRadiusSquared
                });
            }
            catch (Exception exception)
            {
                LogImpactTargetFailure(exception);
            }
        }
    }

    private float RecordStructureContact(Structure structure, Vector3 contact, Vector3 normal, Vector3 across,
        float seaLevel, float crestHeight, float pressurePsi)
    {
        if (_structureImpactWitnesses.Count == 0)
            return -1f;

        try
        {
            bool hasWitness = false;
            foreach (StructureImpactWitness witness in _structureImpactWitnesses)
            {
                if ((contact - witness.Position).sqrMagnitude <= witness.DistanceSquared)
                {
                    hasWitness = true;
                    break;
                }
            }

            // The physical shield remains a contact surface even when its material is immune to damage.
            if (!hasWitness || !structure || structure.IsCursor || structure.IsBeingDestroyed || structure.IsBroken ||
                structure.GridController != GridController.World ||
                !(IsDestroyedOnImpact(structure) || (structure is Wall or Frame or Door && IsIntactSeal(structure))))
                return -1f;

            bool horizontal = (structure is Wall or Door) && IsHorizontalWall(structure);
            float exposure = GetExposure(structure, contact, -normal, across, horizontal);
            float load = pressurePsi * GetDepthFraction(contact.y, seaLevel, crestHeight) * exposure *
                GetStructureFaceLoad(structure, normal, horizontal);
            if (load <= 0f)
                return exposure;

            for (int index = 0; index < _structureImpactWitnesses.Count; index++)
            {
                StructureImpactWitness witness = _structureImpactWitnesses[index];
                float distanceSquared = (contact - witness.Position).sqrMagnitude;
                if (distanceSquared > witness.DistanceSquared ||
                    (distanceSquared == witness.DistanceSquared && load <= witness.PressurePsi))
                    continue;

                witness.Contact = contact;
                witness.DistanceSquared = distanceSquared;
                witness.PressurePsi = load;
                _structureImpactWitnesses[index] = witness;
            }

            return exposure;
        }
        catch (Exception exception)
        {
            LogImpactTargetFailure(exception);
            return -1f;
        }
    }

    private void NotifyStructureImpactWitnesses(long pass)
    {
        foreach (StructureImpactWitness witness in _structureImpactWitnesses)
        {
            try
            {
                if (witness.PressurePsi > 0f && witness.Player && !witness.Player.IsDead &&
                    !witness.Player.IsBeingDestroyed && _structureImpactWitnessesNotified.Add(witness.Id))
                    _notifyStructureHit(witness.Player, witness.Contact, witness.PressurePsi, pass);
            }
            catch (Exception exception)
            {
                LogImpactTargetFailure(exception);
            }
        }
        _structureImpactWitnesses.Clear();
    }
}
