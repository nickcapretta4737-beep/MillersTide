using System;
using System.Collections.Generic;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Clothing;
using Assets.Scripts.Objects.Clothing.Suits;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Items;
using UnityEngine;

namespace MillersTide;

internal sealed partial class WaveImpact
{
    private const float ReferencePlayerPressurePsi = 120f;
    private const float UnsuitedBodyDamageFraction = 0.45f;
    private const float SuitedBodyDamageFraction = 0.26f;
    private const float HardSuitDamageFraction = 0.50f;
    private const float SuitDamageFraction = 0.30f;
    private const float SuitLeakIncrease = 0.06f;
    private const float MaximumContinuousPlayerTravel = 32f;

    private readonly HashSet<long> _playersHit = new();
    private readonly HashSet<long> _playersSawCrest = new();
    private readonly Dictionary<long, (Vector3 Position, uint Sweep)> _playerPositions = new();
    private readonly List<(Human Player, Vector3 Position, float Front, float Load, long Id)> _playerContacts = new();
    private readonly List<(Human Player, float PressurePsi)> _playerHits = new();
    private readonly Action<Human, Vector3, float, long> _notifyPlayerHit;
    private uint _playerSweep;
    private int _nextPlayerContact;

    private void CollectPlayerContacts(Vector3 normal, float previousFront, float currentFront)
    {
        _playerHits.Clear();
        _playerContacts.Clear();
        _nextPlayerContact = 0;
        uint sweep = ++_playerSweep;
        foreach (Human player in Human.AllHumans)
        {
            try
            {
                CollectPlayerContact(player, normal, previousFront, currentFront, sweep);
            }
            catch (Exception exception)
            {
                LogImpactTargetFailure(exception);
            }
        }

        _playerContacts.Sort(static (first, second) =>
        {
            int compare = first.Front.CompareTo(second.Front);
            return compare != 0 ? compare : first.Id.CompareTo(second.Id);
        });
    }

    private void CollectPlayerContact(Human player, Vector3 normal, float previousFront, float currentFront, uint sweep)
    {
        if (!player || player.IsDead || player.IsBeingDestroyed ||
            (!player.IsLocalPlayer && player.OrganBrain?.IsOnline != true))
            return;

        long id = player.ReferenceId;
        if (_playersHit.Contains(id) || _playersSawCrest.Contains(id))
            return;

        Vector3 position = player.CenterPosition;
        bool wasOnline = _playerPositions.TryGetValue(id, out var sample) && sample.Sweep == sweep - 1;
        bool continuous = wasOnline &&
            (position - sample.Position).sqrMagnitude <= MaximumContinuousPlayerTravel * MaximumContinuousPlayerTravel;
        Vector3 previous = continuous ? sample.Position : position;
        _playerPositions[id] = (position, sweep);

        float before = Vector3.Dot(previous, normal) - previousFront;
        float after = Vector3.Dot(position, normal) - currentFront;
        bool crossed = (before > 0f && after <= 0f) || (before < 0f && after >= 0f);
        // Newly online players can first meet the still-visible wake.
        bool firstContactInWake = !wasOnline && after <= 0f && after >= -TideSchedule.WaveTailReach;
        if (!crossed && !firstContactInWake)
            return;

        Vector3 contact = crossed ? Vector3.Lerp(previous, position, before / (before - after)) : position;
        float wakeLoad = crossed ? 1f : 1f + after / TideSchedule.WaveTailReach;
        _playerContacts.Add((player, contact, crossed ? Vector3.Dot(contact, normal) : previousFront, wakeLoad, id));
    }

    private void ApplyPlayerContactsThrough(float frontExclusive, float seaLevel, float crestHeight, float pressurePsi)
    {
        while (_nextPlayerContact < _playerContacts.Count && _playerContacts[_nextPlayerContact].Front < frontExclusive)
        {
            var contact = _playerContacts[_nextPlayerContact++];
            try
            {
                if (!contact.Player || _playersHit.Contains(contact.Id) || !_playersSawCrest.Add(contact.Id))
                    continue;
                // Consume this crossing even if grace ends while the player is still in its wake.
                if (TideArrivalProtection.Protects(contact.Player))
                    continue;
                float depth = GetDepthFraction(contact.Position.y, seaLevel, crestHeight);
                if (contact.Load <= 0f || depth <= 0f || IsShelteredRoom(contact.Position) ||
                    (Cell.IsInCrewModule(new WorldGrid(contact.Position), out var cabin) && !cabin.IsOpen))
                    continue;
                // The crest wraps around buildings. Only a rock roof with upstream
                // terrain can shelter a player outside a sealed room or cabin.
                if (TideTerrainShelter.BlocksWave(contact.Position, -_sweepNormal, ShelterDistance, requireRoof: true))
                    continue;
                _playersHit.Add(contact.Id);
                _playerHits.Add((contact.Player, pressurePsi * depth * contact.Load));
            }
            catch (Exception exception)
            {
                LogImpactTargetFailure(exception);
            }
        }
    }

    internal void IgnorePassedPlayerContacts(Vector3 normal, float front)
    {
        foreach (Human player in Human.AllHumans)
        {
            try
            {
                if (player && Vector3.Dot(player.CenterPosition, normal) <= front)
                    _playersSawCrest.Add(player.ReferenceId);
            }
            catch (Exception exception)
            {
                LogImpactTargetFailure(exception);
            }
        }
    }

    private void ApplyPlayerHits(Vector3 normal, long pass)
    {
        foreach (var hit in _playerHits)
        {
            // Capsule evacuations also enqueue hits here. The owning client starts
            // its throw and pressure warning as soon as it receives the notification.
            if (!hit.Player || TideArrivalProtection.Protects(hit.Player))
                continue;
            // A broken wall can erase native room membership during this
            // sweep. Let the incoming jet reach the player before any shove.
            if (InsideBreach(hit.Player.CenterPosition))
            {
                _playersHit.Remove(hit.Player.ReferenceId);
                continue;
            }
            try
            {
                _notifyPlayerHit?.Invoke(hit.Player, normal, hit.PressurePsi, pass);
            }
            catch (Exception exception)
            {
                LogImpactTargetFailure(exception);
            }

            try
            {
                ApplyPlayerHit(hit.Player, hit.PressurePsi);
            }
            catch (Exception exception)
            {
                LogImpactTargetFailure(exception);
            }
        }
        _playerHits.Clear();
    }

    private static void ApplyPlayerHit(Human player, float pressurePsi)
    {
        if (!player || player.IsDead || player.IsBeingDestroyed || player.DamageState == null ||
            player.DamageState.Indestructable || player.DamageState.Defend)
            return;

        ISuit wornSuit = player.SuitSlot?.Get<ISuit>();
        if (wornSuit is HARMSuit)
            return;

        float load = pressurePsi / ReferencePlayerPressurePsi;
        Thing suit = wornSuit?.AsThing;
        float bodyDamageFraction = Mathf.Min(HighestDamageFraction,
            load * (suit ? SuitedBodyDamageFraction : UnsuitedBodyDamageFraction));
        player.DamageState.Damage(ChangeDamageType.Increment, player.DamageState.MaxDamage * bodyDamageFraction,
            DamageUpdateType.Brute);

        var suitDamage = suit ? suit.DamageState : null;
        if (suitDamage == null || suitDamage.Indestructable || suitDamage.Defend || TideArrivalProtection.Protects(suit))
            return;

        if (suit is AtmosphericItem { LeakReferences.Count: > 0 })
            wornSuit.LeakRatio = Mathf.Min(1f, wornSuit.LeakRatio + Mathf.Min(0.12f, load * SuitLeakIncrease));
        float suitWear = wornSuit switch
        {
            HardSuit => HardSuitDamageFraction,
            NormalSuit or SpaceSuit => 1f,
            // Older saves and the native Hardsuit start still use these original suit prefabs.
            _ when suit.PrefabName == "ItemHardSuit" => HardSuitDamageFraction,
            _ when suit.PrefabName == "ItemEvaSuit" => 1f,
            _ => Mathf.Min(HighestDamageFraction, load * SuitDamageFraction)
        };
        suitDamage.Damage(ChangeDamageType.Increment, suitDamage.MaxDamage * suitWear, DamageUpdateType.Brute);
    }
}
