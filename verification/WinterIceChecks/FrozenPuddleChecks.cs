using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Entities;
using LaunchPadBooster.Networking;
using UnityEngine;

namespace MillersTide;

internal static class FrozenPuddleChecks
{
    internal static void Run(Action<bool, string> check)
    {
        TideClimate.Update(true, 51, 0, 1000);
        Time.unscaledTime = 10;
        NetworkManager.IsClient = false;
        NetworkManager.IsServer = GameManager.IsBatchMode = true;
        Human.LocalHuman = null;
        Human.AllHumans.Clear();
        NetworkBase.Clients.Clear();
        var a = new Client { ClientId = 11, Connection = 60 };
        var b = new Client { ClientId = 12, Connection = 61 };
        var loading = new Client { ClientId = 13, Connection = 62, state = ClientState.Joining };
        NetworkBase.Clients.AddRange([a, b, loading]);
        Vector3 surface = new(-3, 10.25f, 7), eye = surface + Vector3.up;
        var p = new Human { OwnerClientId = a.ClientId, CenterPosition = eye };
        var q = new Human { OwnerClientId = b.ClientId, CenterPosition = eye + Vector3.up * 100 };
        var r = new Human { OwnerClientId = loading.ClientId, CenterPosition = eye };
        Human.AllHumans.AddRange([p, q, r]);
        using var ice = new TideFrozenPuddles();
        var budget = new TideStillWaterBudget();
        void Mix() => budget.BeginMix(GridController.World, new(), new());
        bool Patch(Vector3 point)
        {
            check(budget.Patch(new WorldGrid(point), .25f, out bool harvest), "Site did not fit budget");
            return harvest;
        }
        void Tick() => ice.Tick(budget);
        void Send(long connection, Vector3 point) => Wire.Copy(new TideMinePuddle { Point = point }).Process(connection);
        Mix();
        budget.Survey(0);
        // Insert distant sites first so a truncated, unsorted packet cannot pass.
        for (int i = 4; i >= -4; --i)
        for (int j = 4; j >= -4; --j) Patch(surface + new Vector3(2*i, 0, 2*j));
        Mix();
        Tick();
        var sent = Wire.Puddles.Single();
        var packet = sent.Snapshot;
        check(sent.Client == a && packet.Points.Length == TideFrozenPuddles.Limit && !packet.Full &&
            packet.Points[0].Equals(surface) && packet.Points.All(x => (x-eye).sqrMagnitude <= 256),
            "Dedicated server did not send nearest surfaces only to ready, in-range peers");
        check(TideWinterIceVisuals.Visible.Count == 0, "Dedicated server created visuals");
        var bad = new TidePuddleSnapshot { Sequence = 15, Points = [surface, new(float.NaN, 2, 3)] };
        check(Wire.Copy(bad).Points == null, "Accepted corrupt snapshot");
        using (var stream = new MemoryStream())
        {
            using var writer = new BinaryWriter(stream);
            writer.Write(15L);
            writer.Write(false);
            writer.Write((byte)(TideFrozenPuddles.Limit + 1));
            stream.Position = 0;
            using var reader = new BinaryReader(stream);
            packet = new TidePuddleSnapshot { Points = [surface] };
            packet.Deserialize(new RocketBinaryReader(reader));
            check(packet.Points == null, "Oversized packet retained a prior snapshot");
        }
        Console.WriteLine("PASS frozen puddle wire format, invalid data, bounded nearest sites and dedicated visibility");

        void Reject(string reason, Vector3 point)
        {
            Send(a.Connection, point);
            Tick();
            check(p.Drill.Uses == 0, reason);
        }
        Send(-1, surface); Send(34, surface); Send(loading.Connection, surface); Send(b.Connection, surface);
        Tick();
        check(q.Drill.Uses + r.Drill.Uses == 0, "Joining or distant peer mined");
        p.Blocked = true; Reject("Blocked", surface); p.Blocked = false;
        p.Equipped = false; Reject("No tool", surface); p.Equipped = true;
        p.Drill.Powered = false; Reject("Unpowered drill", surface); p.Drill.Powered = true;
        p.Pickaxe = new(); Reject("Pickaxe used to drill", surface); p.Pickaxe = null;
        p.OrganBrain.IsOnline = false; Reject("Offline", surface); p.OrganBrain.IsOnline = true;
        p.IsDead = true; Reject("Dead", surface); p.IsDead = false;
        a.IsHost = true; Reject("Host packet", surface); a.IsHost = false;
        Reject("Off center", surface + new Vector3(.01f,0,0));
        Reject("Stale height", surface + Vector3.up * .1f);
        Reject("Nonfinite request", new(surface.x, float.NaN, surface.z));
        Reject("Outside bounds", new(WorldGrid.WORLD_EXTENTS * .1f, 10.25f, 7));
        q.CenterPosition = eye;
        Send(a.Connection, surface); Send(a.Connection, surface); Send(b.Connection, surface);
        Tick();
        check(p.Drill.Uses + q.Drill.Uses == 1, "Two players charged for one patch");
        var winner = p.Drill.Uses > 0 ? a : b;
        Vector3 other = surface + new Vector3(2,0,0);
        Send(winner.Connection, other);
        Tick();
        check(p.Drill.Uses + q.Drill.Uses == 1, "Cooldown bypass");
        // Both sites remain frozen through one complete atmosphere update.
        check(!Patch(surface) && !Patch(other), "Mined before next mix");
        Mix();
        check(Patch(surface) && !Patch(other), "Wrong patch released or no mining authorization");
        Console.WriteLine("PASS server player, position, equipment, concurrent mining, cooldown and atmosphere handoff");

        ice.ResetSession();
        NetworkManager.IsServer = GameManager.IsBatchMode = false;
        NetworkManager.IsClient = true;
        p.IsLocalPlayer = p.HasAuthority = true;
        Human.LocalHuman = p;
        var camera = new Camera();
        camera.transform.position = eye;
        camera.transform.forward = Vector3.up * -1;
        void Observe() => ice.Observe(camera, null);
        void Deliver(long seq, bool full = false, long sender = 7)
        {
            Wire.Copy(new TidePuddleSnapshot { Sequence = seq, Points = [surface], Full = full }).Process(sender);
            Tick(); Observe();
        }
        int uses = p.Drill.Uses;
        void Release() => check(!ice.TryDrill(camera, false, out var started) && !started,
            "Release did not return control to terrain");
        void Hold(float seconds)
        {
            Time.unscaledTime += seconds;
            check(ice.TryDrill(camera, true, out var started) && !started,
                "Held input leaked to terrain or started the drill twice");
        }
        Deliver(99, sender: 6);
        check(ice.Prompt == null, "Untrusted sender");
        Deliver(1, full: true);
        ice.TryDrill(camera, true, out _);
        Time.unscaledTime += .15f;
        ice.TryDrill(camera, true, out _);
        check(ice.Prompt?.Contains("Collect") == true && Wire.Mine.Count == 0, "Full budget ignored");
        Release();
        p.Equipped = false;
        Deliver(2);
        check(!ice.TryDrill(camera, true, out _) && Wire.Mine.Count == 0, "Missing tool captured a press");
        Release();
        p.Equipped = true;
        p.Drill.Powered = false;
        check(!ice.TryDrill(camera, true, out _), "Unpowered drill captured a press");
        Release();
        p.Drill.Powered = true;
        p.Pickaxe = new();
        check(!ice.TryDrill(camera, true, out _), "Pickaxe captured a drill press");
        Release();
        p.Pickaxe = null;
        Deliver(1, full: true);
        check(ice.Prompt?.Contains("drill", StringComparison.OrdinalIgnoreCase) == true &&
            Wire.Mine.Count == 0, "Stale packet hid the drill prompt");
        camera.transform.forward = Vector3.up;
        Observe();
        check(ice.Prompt == null && !ice.TryDrill(camera, true, out _), "Looking away captured a press");
        Release();
        camera.transform.forward = Vector3.up * -1;
        TideSeaweedCut.ControlsEnabled = false;
        check(!ice.TryDrill(camera, true, out _), "Disabled controls started the drill");
        Release();
        TideSeaweedCut.ControlsEnabled = true;
        Observe();
        check(ice.TryDrill(camera, true, out var first) && first == p.Drill, "Initial press missed frozen surface");
        Hold(.05f);
        Release();
        Time.unscaledTime += .6f;
        check(Wire.Mine.Count == 0, "Released drill sent a request");
        check(ice.TryDrill(camera, true, out var again) && again == p.Drill, "New press failed to capture");
        Hold(.05f);
        check(Wire.Mine.Count == 0, "Mined before drill completion");
        Hold(.06f);
        Hold(.25f);
        check(Wire.Mine.Single().Point.Equals(surface) && p.Drill.Uses == uses, "Client mined locally or bypassed cooldown");
        Time.unscaledTime += 2;
        Tick(); Observe();
        check(ice.Prompt == null && TideWinterIceVisuals.Visible.Count == 0, "Expired ice remained visible");
        Hold(0);
        Release();
        check(!ice.TryDrill(camera, true, out _) && Wire.Mine.Count == 1, "Expired patch recaptured terrain");
        Release();
        Deliver(3);
        check(ice.Prompt != null, "Missing refreshed ice");
        TideClimate.Reset();
        Tick();
        check(ice.Prompt == null && TideWinterIceVisuals.Visible.Count == 0, "Thaw retained frozen site");
        Console.WriteLine("PASS client authentication, powered drill, early release, cooldown, terrain suppression, expiry and thaw");
        DrillGate.Run(check, p, camera, surface);
        check(Assets.Scripts.Inventory.InventoryManager.Prefix == null, "Drill hook survived disposal");
    }
}
