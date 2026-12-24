using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.UI;
using HarmonyLib;
using InputSystem;
using LaunchPadBooster.Networking;
using Objects.Rockets;
using UnityEngine;

namespace MillersTide;

internal sealed partial class TideRocketEva : IDisposable
{
    private readonly Harmony patches = new(TidePlugin.ModId + ".rocketEva");
    private static volatile TideRocketEva active;
    private static bool registered;
    private readonly Dictionary<Human, Rocket> walkers = new();
    private readonly List<Human> returned = new();
    private readonly Dictionary<long, TideRocketEvaRequest> requests = new();
    private readonly Dictionary<long, float> cooldown = new();
    private float serviceAt, inputAt, searchAt, until;
    private Rocket nearby;
    private string hint, notice;
    private volatile TideRocketEvaReply reply;

    private static KeyCode evaKey;
    internal static string BoardHint { get; private set; }
    internal static string LeaveHint { get; private set; }
    internal static string ReturnHint { get; private set; }
    internal static bool HasPrompt => active is { } self && Live && (self.hint == BoardHint || self.hint == LeaveHint);

    static TideRocketEva() => EvaKey = KeyCode.K;

    // The prompt is polled every frame. Format it only when the binding changes.
    internal static KeyCode EvaKey
    {
        get => evaKey;
        set
        {
            evaKey = value;
            string key = value.ToString();
            BoardHint = key + "    Board rocket";
            LeaveHint = key + "    Leave rocket     •     Check helmet and jetpack";
            ReturnHint = "Return within 6 m of the crew module and press " + key;
        }
    }

    internal TideRocketEva()
    {
        try
        {
            if (!registered)
            {
                var mod = new LaunchPadBooster.Mod(TidePlugin.ModId + ".rocketEva", "1");
                mod.Networking.RegisterMessage<TideRocketEvaRequest>();
                mod.Networking.RegisterMessage<TideRocketEvaReply>();
                registered = true;
            }
            patches.Patch(AccessTools.DeclaredMethod(typeof(Rocket), nameof(Rocket.ChangeTarget),
                    new[] { typeof(SpaceMapNode) }),
                prefix: new HarmonyMethod(typeof(TideRocketEva), nameof(CheckDeparture)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(Rocket), nameof(Rocket.PhysicsUpdate), Type.EmptyTypes),
                prefix: new HarmonyMethod(typeof(TideRocketEva), nameof(CancelQueuedFlight)));
            active = this;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static bool Live => WorldManager.CurrentWorldId == TidePlugin.WorldId &&
        GameManager.GameState == GameState.Running && !WorldManager.IsGamePaused;

    // Arrival calls Rocket.Reset(), which clears the route and zeroes velocity.
    // Passing through a node or stopping the engines mid-leg is insufficient.
    internal static bool Stationary(RocketState state, bool target, bool transit, float progress, float velocity) =>
        state is RocketState.InSpace or RocketState.OnLaunchMount &&
        !target && !transit && progress == 0f && velocity == 0f;

    private static bool Idle(Rocket ship) => ship != null && !ship.BeingDestroyed &&
        ship.CurrentNode is { BeingDestroyed: false } &&
        Stationary(ship.RocketState, ship.TargetNode != null, ship.CurrentTransit != null,
            ship.Progress, ship.Velocity) && ship.RocketNetwork?.CrewModule;

    internal static bool Stopped(Rocket ship) => Idle(ship) && ship.RocketState == RocketState.InSpace &&
        ship.RocketParentTransform && ship.RocketParkSlot != null &&
        ship.CurrentNode.NodeType is not (NodeType.LaunchPad or NodeType.LowOrbitLaunchPad);

    private static bool CanVisit(Rocket ship)
    {
        // A landed craft no longer has a parent transform or a parking slot.
        // Keep surface launchpads on Miller on their normal cabin controls.
        if (ship?.RocketState == RocketState.OnLaunchMount)
            return Idle(ship) && ship.CurrentNode.Owner is LaunchMount mount && mount &&
                !mount.IsBeingDestroyed && !ship.RocketParentTransform && !WorldManager.HasGravityAtHeight(mount.Position.y);

        return Stopped(ship) && (ship.RocketParentTransform.position - ship.TargetPosition).sqrMagnitude < .01f &&
            TideRocketEvaBerths.Matches(ship.CurrentNode.Id, ship.TargetPosition) &&
            !WorldManager.HasGravityAtHeight(ship.TargetPosition.y);
    }

    // Hold only a ship being used for a spacewalk. A crew member settling
    // on a real launchpad can leave the docked ship behind as usual.
    private static bool Held(Rocket ship)
    {
        var self = active;
        if (self == null || !Live || !GameManager.RunSimulation || NetworkManager.IsClient ||
            ship.RocketState != RocketState.InSpace || ship.BeingDestroyed || ship.Progress != 0f) return false;
        lock (self.walkers) return self.walkers.ContainsValue(ship);
    }

    private static bool CheckDeparture(Rocket __instance, SpaceMapNode __0) =>
        __0 == null || __0 == __instance.CurrentNode || !Held(__instance);

    private static void CancelQueuedFlight(Rocket __instance)
    {
        // An IC can write the target without going through ChangeTarget.
        if ((__instance.TargetNode != null || __instance.CurrentTransit != null) && Held(__instance))
        {
            __instance.Reset();
            __instance.AllPaths = null;
        }
    }

    private void ReleaseWalkers()
    {
        lock (walkers)
        {
            foreach (var entry in walkers)
            {
                var actor = entry.Key;
                var ship = entry.Value;
                if (!actor || actor.IsDead || actor.IsBeingDestroyed || actor.ParentSlot != null ||
                    actor != Human.LocalHuman && actor.OrganBrain?.IsOnline != true ||
                    ship.BeingDestroyed || ship.RocketState != RocketState.InSpace)
                    returned.Add(actor);
            }
            foreach (var actor in returned) walkers.Remove(actor);
            returned.Clear();
        }
    }

    internal void Tick()
    {
        hint = null;
        if (!Live || GridController.World?.RoomController == null) return;
        if (GameManager.RunSimulation && !NetworkManager.IsClient)
        {
            if (Time.unscaledTime >= serviceAt)
            {
                serviceAt = Time.unscaledTime + .5f;
                ReleaseWalkers();
            }
            HandleRequests();
        }
        if (!GameManager.IsBatchMode && !Application.isBatchMode) Poll();
    }

    private Rocket FindShip(Human actor, bool pressed)
    {
        if (actor.ParentSlot != null)
            return actor.ParentSlot.Parent is CrewModuleChair seat && seat ? seat.RocketNetwork?.Rocket : null;
        // A prompt can lag a quarter of a second. A keypress always rechecks
        // which crew module is nearest, even on a crowded orbital platform.
        if (!pressed && Time.unscaledTime < searchAt) return nearby;
        nearby = null;
        searchAt = Time.unscaledTime + .25f;
        float best = BoardRange * BoardRange;
        foreach (var ship in Rocket.AllRockets)
        {
            if (!Idle(ship)) continue;
            var cabin = ship.RocketNetwork.CrewModule;
            if (cabin.IsBeingDestroyed || cabin.IsBroken) continue;
            float distance = (actor.Position - cabin.ThingTransform.position).sqrMagnitude;
            if (!(distance <= best) || !CanVisit(ship)) continue;
            nearby = ship;
            best = distance;
        }
        return nearby;
    }

    private void Poll()
    {
        var actor = Human.LocalHuman;
        var response = System.Threading.Interlocked.Exchange(ref reply, null);
        if (response != null && actor && response.ActorId == actor.ReferenceId)
            Report(response.Result);
        // Surface players on foot cannot board an orbital cabin. Still deliver
        // host responses above and preserve chair controls at every altitude.
        if (!actor || (actor.ParentSlot == null && actor.Position.y < Rocket.LowOrbitPlayableBounds.min.y)) return;
        if (!Ready(actor) || !actor.HasAuthority || !Application.isFocused || CameraController.CinematicMode ||
            ConsoleWindow.IsOpen || InputWindowBase.IsInputWindow || Stationpedia.IsOpenAndLocked ||
            KeyManager.InputState != KeyInputState.Game || Cursor.visible) return;
        bool pressed = Time.unscaledTime >= inputAt && Input.GetKeyDown(EvaKey) &&
            !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt);
        var ship = FindShip(actor, pressed);
        if (!CanVisit(ship)) return;
        bool board = actor.ParentSlot == null;
        if (board && !Near(actor, ship.RocketNetwork.CrewModule)) return;
        if (!board && ship.RocketState == RocketState.InSpace && !WorldManager.IsCreative())
        {
            hint = "Choose a finished orbital mount to disembark";
            return;
        }
        hint = board ? BoardHint : LeaveHint;
        if (!pressed) return;
        inputAt = Time.unscaledTime + .6f;
        if (NetworkManager.IsClient)
        {
            new TideRocketEvaRequest
            {
                RocketId = ship.ReferenceId, NodeId = ship.CurrentNode.ReferenceId, Board = board
            }.SendToHost();
        }
        else Report(Transfer(actor, ship, board));
    }

    private void Report(EvaResult result)
    {
        notice = result switch
        {
            EvaResult.Outside => ReturnHint,
            EvaResult.Boarded => "Aboard rocket",
            EvaResult.Obstructed => "No clear space beside this crew module",
            EvaResult.Blocked => "Move within 6 m of the crew module with a clear path",
            EvaResult.Full => "No free crew seat",
            EvaResult.Unavailable => "Crew module unavailable",
            _ => "Wait for a complete stop and try again"
        };
        until = Time.unscaledTime + 2.5f;
    }

    internal void Draw()
    {
        if (!Live || Event.current.type != EventType.Repaint) return;
        string label = Time.unscaledTime < until && notice != null ? notice : hint;
        if (label == null) return;
        float width = Mathf.Min(430, Screen.width - 16);
        GUI.Box(new Rect((Screen.width - width) * .5f, Screen.height * .72f, width, 28), label);
    }

    internal void ResetSession()
    {
        lock (walkers) walkers.Clear();
        lock (requests) requests.Clear();
        cooldown.Clear();
        returned.Clear();
        nearby = null;
        reply = null;
        serviceAt = searchAt = inputAt = until = 0;
        notice = hint = null;
    }

    public void Dispose()
    {
        if (active == this) active = null;
        patches.UnpatchSelf();
        ResetSession();
    }
}
