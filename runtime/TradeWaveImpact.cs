using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.UI;
using Objects.Electrical;
using TraderUI;
using UnityEngine;

namespace MillersTide;

internal sealed partial class WaveImpact
{
    private readonly Dictionary<TraderShuttle, (float Front, Vector3 Position)> _traderPositions = new();
    private readonly List<(LandingPadCenter Pad, float Deadline)> _pendingTradePads = new();
    private readonly List<LandingPadCenter> _interruptedPilots = new();
    private readonly TideWindAirflow _hangarAirflow = new(2048);
    private readonly Dictionary<Room, bool> _hangarExposure = new();

    private bool InClosedHangar(Vector3 point)
    {
        // A plane can occupy a 9x9 pad. Search the larger volume once per
        // room per slice, but recheck upstream breaches on every contact.
        Room room = ShelteringRoom(point);
        if (room != null)
        {
            if (!_hangarExposure.TryGetValue(room, out bool exposed))
                _hangarExposure[room] = exposed = _hangarAirflow.HasOutdoorAir(GridController.World, point);
            if (!exposed) return true;
        }
        // Air can extend into an excavated pocket with no room ID.
        return _buried.Contains(point);
    }

    private static Vector3 HullCenter(TraderShuttle shuttle) =>
        shuttle.ShuttleCenter ? shuttle.ShuttleCenter.position : shuttle.Position;

    // The runway threshold and straight, corner and hold taxi tiles share the
    // pad network. The separate trader waypoint never enters the pad sweep.
    private static bool CanAffectTradePad(Structure pad) =>
        pad is not (LandingPadTaxiThreshold or LandingPadTaxiTile) && CanAffectStructure(pad);

    private void CollectTradeContacts(Structure pad, Vector3 normal, float start, float end, float crestTop)
    {
        if (!CanAffectTradePad(pad))
            return;

        Vector3 deck = pad.CenterPosition;
        float distance = Vector3.Dot(deck, normal);
        if (distance > start && distance <= end && deck.y < crestTop)
        {
            // The placement pivot is in the hangar cell. The thin deck mesh almost
            // touches the floor and a 2x2 center straddles four cells.
            _sweepTargets.Add((pad, distance, pad.ReferenceId, pad.Position));
        }

        if (pad is not LandingPadCenter center || !center.Shuttle || center.Shuttle.IsBeingDestroyed)
            return;

        TraderShuttle shuttle = center.Shuttle;
        Vector3 point = HullCenter(shuttle);
        if (!float.IsFinite(point.sqrMagnitude))
            return;

        // A taxiing or approaching trader can cross the entire slice between samples.
        Vector3 from = _traderPositions.TryGetValue(shuttle, out var last) && last.Front == start
            ? last.Position : point;
        _traderPositions[shuttle] = (end, point);
        float before = Vector3.Dot(from, normal) - start;
        float after = Vector3.Dot(point, normal) - end;
        if (!((before > 0f && after <= 0f) || (before < 0f && after >= 0f)))
            return;

        float fraction = before / (before - after);
        Vector3 hit = Vector3.Lerp(from, point, fraction);
        if (hit.y < crestTop)
            _sweepTargets.Add((shuttle, Mathf.Lerp(start, end, fraction), pad.ReferenceId, hit));
    }

    private static void ReleaseTrade(LandingPadCenter pad)
    {
        TraderContact contact = pad.CurrentTradingContact;
        if (contact == null)
            return;
        if (ReferenceEquals(contact.ConnectedPad, pad))
        {
            contact.CurrentlyTrading = false;
            contact.ConnectedPad = null;
        }
        else if (contact.ConnectedPad != null)
        {
            // A departing visitor can already have another booking. The native
            // shuttle teardown unconditionally clears its pad's current trader.
            pad.CurrentTradingContact = null;
        }
    }

    private void ApplyTraderHit(TraderShuttle shuttle, Vector3 point)
    {
        if (!shuttle || shuttle.IsBeingDestroyed || !shuttle.LandingPadCenter ||
            shuttle.LandingPadCenter.Shuttle != shuttle || InClosedHangar(point))
            return;

        LandingPadCenter pad = shuttle.LandingPadCenter;
        if (shuttle.AnimationHandler && shuttle.AnimationHandler.WaitingForAnimation)
            _interruptedPilots.Add(pad);
        ReleaseTrade(pad);
        // This native path removes the pooled ship and pilot, clears pad mode
        // and replicates the loss without a crash explosion mining the hangar.
        pad.ShuttleDepartImmediate();
        _traderPositions.Remove(shuttle);
    }

    private void ApplyTradePadHit(Structure pad, Vector3 point, float crestTop)
    {
        if (!CanAffectTradePad(pad) || InClosedHangar(point))
            return;

        if (pad is LandingPadCenter center)
        {
            // Large visitors can land a metre off-center. Resolve a docked ship
            // before native pad teardown would send it away on a normal flight.
            TraderShuttle shuttle = center.Shuttle;
            if (shuttle && !shuttle.IsBeingDestroyed && center.Mode == (int)ContactStatus.Landed)
            {
                Vector3 hull = HullCenter(shuttle);
                if (hull.y < crestTop)
                    ApplyTraderHit(shuttle, hull);
            }
            ReleaseTrade(center);

            // A destroyed Thing skips its final state delta. Let clients see the
            // empty pad first, or they will play the normal takeoff animation.
            if (PendingShuttleUpdate(center))
            {
                _pendingTradePads.Add((center, Time.unscaledTime + 1f));
                return;
            }
        }
        OnServer.Destroy(pad);
    }

    private static bool PendingShuttleUpdate(LandingPadCenter pad)
    {
        const ushort shuttleStateFlag = 16384;
        if (!NetworkManager.IsServer || pad.Shuttle || (pad.NetworkUpdateFlags & shuttleStateFlag) == 0)
            return false;
        foreach (Client client in NetworkBase.Clients)
            if (client != null && !client.IsHost && client.state == ClientState.Ready)
                return true;
        return false;
    }

    internal void FinishTradePadRemoval()
    {
        // The native door-opening continuation can mark the pilot ready
        // at the end of the frame even after a shuttle was removed.
        foreach (var center in _interruptedPilots)
            if (center && !center.IsBeingDestroyed && !center.Shuttle &&
                center.CurrentTradingContact == null && center.IsTraderReady)
                center.IsTraderReady = false;
        _interruptedPilots.Clear();

        for (int i = _pendingTradePads.Count - 1; i >= 0; i--)
        {
            var (pad, deadline) = _pendingTradePads[i];
            try
            {
                if (CanAffectStructure(pad))
                {
                    if (Time.unscaledTime < deadline && PendingShuttleUpdate(pad))
                        continue;
                    ReleaseTrade(pad);
                    OnServer.Destroy(pad);
                }
            }
            catch (Exception exception)
            {
                LogImpactTargetFailure(exception);
            }
            _pendingTradePads.RemoveAt(i);
        }
    }

    internal static void CloseEndedTrade()
    {
        if (TraderCanvas.Instance && TraderCanvas.Instance.IsVisible &&
            CommsTerminal.CurrentContact is { CurrentlyTrading: false, ConnectedPad: null })
            TraderCanvas.Instance.Hide();
    }
}
