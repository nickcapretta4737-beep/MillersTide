using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Clothing;
using Assets.Scripts.Objects.Clothing.Suits;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Items;
using LaunchPadBooster.Networking;
using UnityEngine;

namespace MillersTide;

// The owner sees the actual collision. Only the simulation can damage a
// suit, and only for a throw it issued to that player in the current pass.
internal static class TideThrowImpact
{
    internal const float MinimumSpeed = 3f;
    private const float BreachDuration = .85f;
    private const float CrestDuration = TidePlayerWaveMotion.MaximumDuration;
    private const float Crack = .05f;
    private sealed class Window
    {
        internal long PlayerId, Pass;
        internal float Until, Leak, Brute;
        internal Thing Suit;
    }

    private static ConditionalWeakTable<Human, Window> windows = new();
    private static readonly Dictionary<long, TideThrowImpactMessage> reports = new();
    private static readonly object gate = new();
    private static Human owner, pending;
    private static Rigidbody body;
    private static Vector3 direction;
    private static long id, wave, pendingWave;
    private static float start;
    private static bool indoor;

    internal static void Start(Human player, Vector3 inward, long pass, bool breach)
    {
        owner = player;
        id = player.ReferenceId;
        wave = pass;
        body = player.ActiveRigidbody;
        direction = inward;
        indoor = breach;
        start = Time.fixedTime;
        if (GameManager.RunSimulation) AwaitContact(player, pass, breach);
    }

    // Ease swim resistance during the short horizontal jet. Vertical
    // control and the ordinary buoyancy motor remain available.
    internal static float DragScale(Human player)
    {
        if (!indoor || player != owner || body != player.ActiveRigidbody || player.ReferenceId != id) return 1f;
        float age = Time.fixedTime - start;
        return age >= 0f && age < .30f ? .2f + .8f * (age / .30f) : 1f;
    }

    internal static void Stop(Human player)
    {
        if (player != owner) return;
        owner = null;
        body = null;
    }

    internal static void Contact(Human player, Collision contact)
    {
        if (!player || player != owner) return;
        float age = Time.fixedTime - start;
        if (age < 0f || age > (indoor ? BreachDuration : CrestDuration) || !player.HasAuthority ||
            player.ReferenceId != id || !body || body != player.ActiveRigidbody || body.isKinematic ||
            player.ParentSlot != null || player.IsDead || player.IsBeingDestroyed ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId)
        {
            Stop(player);
            return;
        }
        for (int i = 0; i < contact.contactCount; i++)
        {
            var normal = contact.GetContact(i).normal;
            if (!(Vector3.Dot(normal, direction) < -.5f || !indoor && normal.y < -.5f)) continue;
            float speed = Math.Abs(Vector3.Dot(contact.relativeVelocity, normal));
            Stop(player);
            if (!float.IsFinite(speed) || speed < MinimumSpeed) return;
            if (GameManager.RunSimulation)
            {
                pending = player;
                pendingWave = wave;
            }
            else if (NetworkManager.NetworkRole == NetworkRole.Client && player.IsLocalPlayer)
            {
                new TideThrowImpactMessage { PlayerId = id, Pass = wave }.SendToHost();
            }
            return;
        }
    }

    internal static void AwaitContact(Human player, long pass, bool breach)
    {
        windows.Remove(player);
        var suit = player.SuitSlot?.Get<ISuit>();
        var item = suit?.AsThing;
        if (!item || item.DamageState == null || suit is HARMSuit || suit.Indestructable) return;
        windows.Add(player, new Window
        {
            PlayerId = player.ReferenceId, Suit = item, Pass = pass,
            Until = Time.fixedTime + (breach ? BreachDuration : CrestDuration) + (player.HasAuthority ? .1f : 1f),
            Leak = suit.LeakRatio, Brute = item.DamageState.Brute
        });
    }

    internal static void Receive(TideThrowImpactMessage report, long sender)
    {
        if (sender == -1 || report.PlayerId <= 0 || !GameManager.RunSimulation ||
            NetworkManager.NetworkRole != NetworkRole.Server || WorldManager.CurrentWorldId != TidePlugin.WorldId) return;
        lock (gate)
            if (reports.Count < 128) reports[sender] = report;
    }

    // Run after native collision callbacks. Count any damage the game has
    // already applied toward the crack, rather than hitting the suit twice.
    internal static void Flush()
    {
        if (!GameManager.RunSimulation || WorldManager.CurrentWorldId != TidePlugin.WorldId ||
            GameManager.GameState != GameState.Running || WorldManager.IsGamePaused) return;
        Human local = pending;
        pending = null;
        if (local && local.HasAuthority) Apply(local, pendingWave);
        lock (gate)
        {
            foreach (var entry in reports)
            {
                var client = Client.Find(entry.Key);
                if (client == null || client.IsHost || client.ClientId == 0 || client.state != ClientState.Ready) continue;
                foreach (Human player in Human.AllHumans)
                {
                    if (!player || player.HasAuthority || player.OwnerClientId != client.ClientId ||
                        player.ReferenceId != entry.Value.PlayerId || player.OrganBrain?.IsOnline != true) continue;
                    Apply(player, entry.Value.Pass);
                    break;
                }
            }
            reports.Clear();
        }
    }

    private static void Apply(Human player, long pass)
    {
        if (!windows.TryGetValue(player, out var hit) || hit.Pass != pass || hit.PlayerId != player.ReferenceId) return;
        windows.Remove(player);
        if (Time.fixedTime > hit.Until || player.IsBeingDestroyed || player.IsDead || player.ParentSlot != null ||
            player.Invulnerability > 0f || player.DamageState == null || player.DamageState.Indestructable ||
            player.DamageState.Defend || TideArrivalProtection.Protects(player)) return;

        var worn = player.SuitSlot?.Get<ISuit>();
        var item = hit.Suit;
        if (!item || item.IsBeingDestroyed || worn?.AsThing != item || worn.Indestructable ||
            TideArrivalProtection.Protects(item)) return;
        var damage = item.DamageState;
        if (damage == null || damage.Indestructable || damage.Defend) return;
        if (item is AtmosphericItem { LeakReferences.Count: > 0 })
            worn.LeakRatio = Math.Max(worn.LeakRatio, Math.Min(1f, hit.Leak + Crack));
        float extra = damage.MaxDamage * Crack - Math.Max(0f, damage.Brute - hit.Brute);
        if (extra > .00001f) damage.Damage(ChangeDamageType.Increment, extra, DamageUpdateType.Brute);
    }

    internal static void Reset()
    {
        owner = pending = null;
        body = null;
        windows = new();
        lock (gate) reports.Clear();
    }
}

public sealed class TideThrowImpactMessage : INetworkMessage
{
    internal long PlayerId, Pass;
    public void Serialize(RocketBinaryWriter writer)
    {
        writer.WriteInt64(PlayerId);
        writer.WriteInt64(Pass);
    }
    public void Deserialize(RocketBinaryReader reader)
    {
        PlayerId = reader.ReadInt64();
        Pass = reader.ReadInt64();
    }
    public void Process(long clientId) => TideThrowImpact.Receive(this, clientId);
}
