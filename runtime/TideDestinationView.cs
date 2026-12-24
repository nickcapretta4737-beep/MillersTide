using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Entities;
using Objects.Rockets;
using UnityEngine;

namespace MillersTide;

// Follow the local traveller's actual ship, not a selected map node. Maintain
// the same sky through seat exit and approach. Other crews can be at different
// stops in the shared orbit simultaneously.
internal static class TideDestinationView
{
    internal static string ActiveId { get; private set; }
    internal static string Kind { get; private set; }
    internal static bool Flying { get; private set; }
    internal static bool FinalLeg { get; private set; }
    internal static bool Seated => seated;
    internal static bool Docked => seated && (visit != null || landed);
    internal static TideVerticalFlight Vertical { get; private set; }
    internal static bool Travelling => Flying || Vertical.Active;
    internal static bool Distant => Flying || Vertical.AboveSurface || region >= 0;
    internal static float Progress { get; private set; }
    internal static Vector3 Origin { get; private set; }
    internal static TidePassage Passage { get; private set; }
    private static string leg;
    private static int region = -1;
    private static Rocket visit;
    private static float searchAt;
    private static bool seated;
    private static bool landed;
    private static Rocket traveler;
    private static float advancedAt;
    private static float displayed;
    private static bool stalled;
    private static int sampledFrame = -1;

    internal static void Reset()
    {
        sampledFrame = -1;
        visit = null;
        traveler = null;
        landed = stalled = false;
        Kind = ActiveId = null;
        searchAt = 0;
        seated = false;
        Flying = false;
        FinalLeg = false;
        region = -1;
        leg = null;
        Passage = default;
        Vertical = default;
        Progress = 0;
    }

    private static bool Arrived(Rocket ship) => TideRocketEva.Stopped(ship) &&
        (ship.RocketParentTransform.position - ship.TargetPosition).sqrMagnitude < .01f &&
        TideRocketEvaBerths.Matches(ship.CurrentNode.Id, ship.TargetPosition);

    private static string PadId(LaunchMount pad)
    {
        int index = TideExpeditionLayout.At(pad.Position);
        if (index >= 0) return TideExpeditionLayout.Id(index);
        if ((pad.Position - TideOrbitalClearance.Endurance.center).sqrMagnitude <= 300f * 300f)
            return "MillerTideEndurance";
        return null;
    }

    // A landed crew leaves the moving parent behind. Keep a return bearing
    // to that specific cabin as long as it remains in this area.
    private static bool AtDock(Rocket ship) =>
        ship is { BeingDestroyed: false, RocketState: RocketState.OnLaunchMount } &&
        ship.CurrentNode?.Owner is LaunchMount pad && pad && !pad.IsBeingDestroyed && !WorldManager.HasGravityAtHeight(pad.Position.y) &&
        ship.RocketNetwork?.CrewModule && !ship.RocketNetwork.CrewModule.IsBeingDestroyed;

    private static Vector3 Location(Rocket ship) => ship.RocketState == RocketState.OnLaunchMount
        ? ((LaunchMount)ship.CurrentNode.Owner).Position : ship.TargetPosition;

    internal static bool Bridge(bool sameShip, bool wasFlying, bool lastLeg, bool enRoute, bool transit) =>
        sameShip && wasFlying && !lastLeg && enRoute && !transit;

    internal static void Tick()
    {
        // The native atmosphere updates before LateUpdate. Both the sky
        // and the subsequent water, dust and HUD draws need one sample.
        if (sampledFrame == Time.frameCount) return;
        sampledFrame = Time.frameCount;
        Human actor = Human.LocalHuman;
        if (!actor || actor.IsDead || actor.IsBeingDestroyed)
        {
            Reset();
            return;
        }
        bool wasSeated = seated;
        var seat = actor.ParentSlot?.Parent as CrewModuleChair;
        Rocket aboard = seat ? seat.RocketNetwork?.Rocket : null;
        if (!seat && actor.Position.x > 2048f && Cell.IsInCrewModule(actor.Cell, out var cabin) && cabin)
            aboard = cabin.RocketNetwork?.Rocket;
        seated = aboard != null && !aboard.BeingDestroyed;
        bool same = seated && traveler == aboard;
        traveler = seated ? aboard : null;
        TideVerticalFlight previous = same ? Vertical : default;
        Vertical = default;
        if (Bridge(same, Flying, FinalLeg, seated && aboard.RocketState == RocketState.InSpace &&
                aboard.TargetNode != null && aboard.TargetNode != aboard.CurrentNode, aboard?.CurrentTransit != null))
        {
            // Native PhysicsUpdate clears the transit one tick before it
            // selects the next leg. Keep the world and camera continuous.
            Progress = 1f;
            displayed = 1f;
            Passage = new TidePassage(null, leg, Progress);
            ActiveId = leg;
            Kind = TideDestinationSky.Kind(leg);
            return;
        }
        bool continuing = same && Flying;
        Flying = FinalLeg = landed = false;
        if (seated)
        {
            var ship = aboard;
            if (ship is { BeingDestroyed: false, RocketState: RocketState.InSpace, TargetNode: not null } &&
                ship.CurrentTransit?.Destination is { NodeType: NodeType.Entry or NodeType.Static or NodeType.Generated or NodeType.LowOrbitHub } next &&
                ship.RocketNetwork?.CrewModule && float.IsFinite(ship.Progress))
            {
                visit = null;
                region = -1;
                Flying = true;
                FinalLeg = next == ship.TargetNode;
                Origin = ship.RocketNetwork.CrewModule.ThingTransform.position;
                string incoming = next.Id;
                if (ship.TargetNode.Owner is LaunchMount pad && pad && !pad.IsBeingDestroyed &&
                    next == ship.TargetNode.ParentConnection?.Parent && !WorldManager.HasGravityAtHeight(pad.Position.y))
                {
                    incoming = PadId(pad) ?? incoming;
                    FinalLeg = true;
                }
                float progress = Mathf.Clamp01(ship.Progress);
                displayed = continuing && incoming == leg
                    ? TidePassage.Follow(displayed, progress, Time.unscaledDeltaTime) : progress;
                if (!continuing || leg != incoming || Progress != progress) advancedAt = Time.unscaledTime;
                stalled = Time.unscaledTime - advancedAt > 2.5f;
                Progress = progress;
                leg = incoming;
                Passage = new TidePassage(ship.CurrentNode?.Id, leg, displayed);
                ActiveId = Passage.Body;
                Kind = TideDestinationSky.Kind(ActiveId);
                return;
            }
            if (ship == visit && ActiveId != null && TideRocketEva.Stopped(ship) &&
                ship.CurrentNode.Id == ActiveId && (ship.RocketParentTransform.position - ship.TargetPosition).sqrMagnitude < .01f)
                return;
            visit = Arrived(ship) ? ship : null;
            var dockNode = ship.RocketState switch
            {
                RocketState.OnLaunchMount => ship.CurrentNode,
                RocketState.Landing => ship.CurrentTransit?.Destination ?? ship.TargetNode,
                RocketState.Launching => ship.CurrentTransit?.From ?? ship.CurrentNode,
                _ => null
            };
            if (ship.RocketState is RocketState.Launching or RocketState.Landing &&
                dockNode?.Owner is LaunchMount mount && mount && !mount.IsBeingDestroyed &&
                ship.RocketNetwork?.CrewModule)
            {
                Rocket.ReEntryProfiles.TryGetValue(ship.ReEntryProfile, out float entry);
                var site = WorldManager.HasGravityAtHeight(mount.Position.y) ? TideVerticalFlight.Site.Surface :
                    PadId(mount) == null && !TideLunarRoute.Inside(mount.Position) ?
                        TideVerticalFlight.Site.LocalOrbit : TideVerticalFlight.Site.Remote;
                Vertical = previous.Sample(site, ship.RocketState == RocketState.Launching,
                    ship.GetAltitude(), ship.Progress, entry, WorldManager.IsGamePaused ? 0f : Time.unscaledDeltaTime);
                if (Vertical.Active)
                {
                    Origin = ship.RocketNetwork.CrewModule.ThingTransform.position;
                    if (site == TideVerticalFlight.Site.Surface || Vertical.AboveSurface)
                    {
                        region = -1;
                        ActiveId = Vertical.AboveSurface ? TideVerticalFlight.Orbit : null;
                        Kind = TideDestinationSky.Kind(ActiveId);
                        return;
                    }
                }
            }
            // Between a pad leg and a chart leg the game can still be
            // parked on the cabin rack, waiting for the next burn.
            if (ship.RocketState == RocketState.InSpace && ship.CurrentNode?.NodeType == NodeType.Entry &&
                ship.TargetNode != null && ship.CurrentNode != ship.TargetNode &&
                ship.CurrentTransit?.Destination?.NodeType is null or NodeType.LaunchPad)
            {
                Vertical = TideVerticalFlight.AtOrbit;
                region = -1;
                ActiveId = TideVerticalFlight.Orbit;
                Kind = "Miller";
                return;
            }
            if (dockNode?.Owner is LaunchMount dock &&
                dock && !dock.IsBeingDestroyed && !WorldManager.HasGravityAtHeight(dock.Position.y))
            {
                landed = ship.RocketState == RocketState.OnLaunchMount;
                if (!Vertical.Active) Origin = dock.Position;
                region = TideExpeditionLayout.At(dock.Position);
                ActiveId = PadId(dock);
                Kind = TideDestinationSky.Kind(ActiveId);
                if (landed && ActiveId != null && AtDock(ship)) visit = ship;
                return;
            }
        }
        else
        {
            if (visit != null && ((!AtDock(visit) && (!TideRocketEva.Stopped(visit) || visit.CurrentNode.Id != ActiveId)) ||
                (actor.Position - Location(visit)).sqrMagnitude > 480f * 480f)) visit = null;
            // A client may have joined while the astronaut was already outside.
            if (visit == null && actor.Position.y >= 1500f && actor.Position.y < TideLunarFlight.Ceiling && Time.unscaledTime >= searchAt)
            {
                searchAt = Time.unscaledTime + 1f;
                float best = 480f * 480f;
                int local = TideExpeditionLayout.At(actor.Position);
                foreach (var ship in Rocket.AllRockets)
                {
                    bool docked = AtDock(ship);
                    if (docked ? PadId((LaunchMount)ship.CurrentNode.Owner) == null : !TideRocketEva.Stopped(ship)) continue;
                    if (TideExpeditionLayout.At(Location(ship)) != local) continue;
                    float d = (actor.Position - ship.RocketNetwork.CrewModule.ThingTransform.position).sqrMagnitude;
                    if (d < best && (docked || Arrived(ship)))
                    {
                        best = d;
                        visit = ship;
                    }
                }
            }
        }
        region = TideExpeditionLayout.At(visit != null ? Location(visit) : actor.Position);
        ActiveId = AtDock(visit) ? PadId((LaunchMount)visit.CurrentNode.Owner) :
            visit?.CurrentNode.Id ?? (region < 0 ? null : TideExpeditionLayout.Id(region));
        Kind = TideDestinationSky.Kind(ActiveId);
        if (wasSeated && !seated && Kind != null && actor.ParentSlot == null &&
            CameraController.Instance && CameraController.Instance.TrackedEntity == actor)
        {
            Aim(out float yaw, out float pitch);
            TideEvaFlight.FaceDestination(CameraController.Instance, yaw, pitch);
        }
    }

    internal static void Aim(out float yaw, out float pitch)
    {
        if (Vertical.Active)
        {
            Vector3 axis = TidePassage.Approach(TideVerticalFlight.Orbit);
            yaw = Mathf.Atan2(axis.x, axis.z) * Mathf.Rad2Deg;
            pitch = Vertical.CameraPitch;
            return;
        }
        // Camera caching can also run during a network teardown, between
        // destruction of a cabin and the next LateUpdate.
        var cabin = visit?.RocketNetwork?.CrewModule;
        Vector3 point = cabin ? cabin.ThingTransform.position : landed ? Origin :
            Human.LocalHuman ? Human.LocalHuman.Position : TideRocketEvaBerths.Center(ActiveId);
        Vector3 bearing = Flying ? TidePassage.Approach(leg) :
            region >= 0 ? (TideExpeditionLayout.Landmark(region) - point).normalized :
            TideDestinationSky.Bearing(ActiveId, point);
        if (Flying && displayed < .9f)
        {
            var horizon = new Vector3(bearing.x, .30f, bearing.z).normalized;
            bearing = Vector3.Lerp(horizon, bearing, Mathf.InverseLerp(.70f, .90f, displayed)).normalized;
        }
        yaw = Mathf.Atan2(bearing.x, bearing.z) * Mathf.Rad2Deg;
        pitch = -Mathf.Asin(Mathf.Clamp(bearing.y, -1f, 1f)) * Mathf.Rad2Deg;
        if (Flying && displayed < .2f && Passage.Body == TideVerticalFlight.Orbit)
        {
            var axis = TidePassage.Approach(TideVerticalFlight.Orbit);
            float pan = Mathf.SmoothStep(0f, 1f, displayed * 5f);
            yaw = Mathf.LerpAngle(Mathf.Atan2(axis.x, axis.z) * Mathf.Rad2Deg, yaw, pan);
            pitch = Mathf.Lerp(27f, pitch, pan);
        }
    }

    internal static string Status(Vector3 observer)
    {
        if (Vertical.Active && Vertical.Altitude > 0f)
            return $"{(Vertical.Launch ? "Launch" : "Landing")}    •    {Vertical.Altitude:N0} m above pad    •    Shift + wheel to zoom";
        if (Flying) return stalled ? $"No route progress    •    {Progress:P0}    •    Check thrust and fuel" :
            $"In transit    •    {Progress:P0} of this leg    •    Shift + wheel to zoom";
        if (Kind == null) return null;
        string label = Kind switch
        {
            "Mann" => "Mann’s Planet",
            "Edmunds" => "Edmunds’ Planet",
            "Saturn" => "Saturn’s Rings",
            "Cooper" => "Cooper Station Approach",
            "Wormhole" => ActiveId == "MillerTideSaturnWormhole" ? "Saturn Wormhole" : "Gargantua Wormhole",
            "Miller" => "Miller’s Tide",
            _ => Kind
        };
        Vector3 position = Human.LocalHuman ? Human.LocalHuman.Position : observer;
        if (region >= 0)
        {
            Vector3 site = TideExpeditionLayout.Landmark(region);
            label += $"    •    Site {Vector3.Distance(position, site):0} m    •    X {site.x:0}   Y {site.y:0}   Z {site.z:0}";
        }
        if (!TideRocketEva.Stopped(visit) && !AtDock(visit)) return region < 0 ? null : label;
        if (seated) return label + "    •    In orbit    •    Shift + wheel to zoom";
        Vector3 cabin = visit.RocketNetwork.CrewModule.ThingTransform.position;
        if (region >= 0) label += "\n";
        return $"{label}    •    Crew module {Vector3.Distance(position, cabin):0} m    •    X {cabin.x:0}   Y {cabin.y:0}   Z {cabin.z:0}";
    }
}
