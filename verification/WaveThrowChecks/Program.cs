using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Entities;
using LaunchPadBooster.Networking;
using MillersTide;
using UnityEngine;
using static MillersTide.TidePlayerWaveMotion;

static void Check(bool pass, string message)
{
    if (!pass) throw new Exception(message);
}

static bool Advance(MovementController motor) => TidePlayerWaveMotion.Advance(motor.parentEntity);

// Integrate the production owner impulses at several tick rates. Simulate gravity,
// native speed caps, crosswinds and extra resistance even while the swim motor is off.
static float Fly(Human player, Vector3 direction, float drag)
{
    var body = player.ActiveRigidbody;
    var start = body.position;
    float peak = 0;
    float dt = Time.fixedDeltaTime;
    for (int tick = 0; tick < 13f / dt; tick++)
    {
        Vector3 before = body.position;
        bool carried = Advance(player.MovementController);
        Check(before == body.position, "The force must never move the body directly");
        if (!carried)
        {
            float travelled = Vector3.Dot(body.position - start, direction);
            Check(travelled >= 80f && travelled < 98f, $"Travelled {travelled} m");
            Check(peak > 1.5f, "Missing upward launch");
            return travelled;
        }
        Check(body.velocity.magnitude <= player.MaxMovementSpeed + 0.001f, "Exceeded player speed limit");
        body.velocity = (body.velocity + new Vector3(0, -12.75f, 1.5f) * dt) * (1f - drag * dt);
        body.position += body.velocity * dt;
        peak = Math.Max(peak, body.position.y - start.y);
        Time.fixedTime += dt;
    }
    throw new Exception("No release");
}

int count = 0;
foreach (Vector3 direction in new[] { Vector3.left, Vector3.right })
foreach (float dt in new[] { 0.01f, 0.02f, 1f / 30f, 0.05f })
foreach (float pressure in new[] { 1e-8f, 15f, 120f, 360f, TideSchedule.MaximumPressurePsi })
foreach (float drag in new[] { 0f, 4.6f })
foreach (var mode in new[] { MovementController.Mode.Animation, MovementController.Mode.JetpackGravity,
                             MovementController.Mode.Grab, MovementController.Mode.Ladder })
{
    var player = new Human { MaxMovementSpeed = mode == MovementController.Mode.JetpackGravity ? 12 : 20 };
    player.MovementController.ControlMode = mode;
    Time.fixedDeltaTime = dt;
    player.ActiveRigidbody.position = new(1700, drag > 0 ? 15 : 24, -1700);
    player.ActiveRigidbody.velocity = direction * -8f + Vector3.up * -3f;
    Apply(player, direction, pressure);
    OnContact(player.MovementController, new Collision(Vector3.up));
    float distance = Fly(player, direction, drag);
    Check(pressure < 360 || distance >= 96, "Stronger hit did not carry further");
    count++;
}
Console.WriteLine($"PASS {count} open throws in both directions, 80–96 m targets under gravity, resistance and speed caps");

Time.fixedDeltaTime = 0.02f;

// A glancing obstacle may reduce progress to just above the stall threshold
// without triggering the normal-based wall contact callback.
static float PeakLift(Vector3 direction, float forwardLimit)
{
    Time.fixedTime = 0f;
    var player = new Human();
    var body = player.ActiveRigidbody;
    float peak = 0f, dt = Time.fixedDeltaTime;
    Apply(player, direction, 360f);
    while (Advance(player.MovementController))
    {
        Check(Time.fixedTime < 13f, "Obstructed launch never released");
        float forward = Math.Min(forwardLimit, Vector3.Dot(direction, body.velocity));
        body.velocity = direction * forward + Vector3.up * (body.velocity.y - 12.75f * dt);
        body.position += body.velocity * dt;
        peak = Math.Max(peak, body.position.y);
        Time.fixedTime += dt;
    }
    return peak;
}
foreach (var direction in new[] { Vector3.left, Vector3.right })
{
    float clear = PeakLift(direction, 20f);
    Check(clear > 9f && clear < 12f, $"Unexpected open lift {clear} m");
    foreach (float speed in new[] { 5f, 1.1f })
    {
        float peak = PeakLift(direction, speed);
        Check(peak <= clear + 0.05f && peak > 1.5f, $"Lift reached {peak} m at {speed} m/s");
        Check(Time.fixedTime > 11.9f, "Slow progress was mistaken for a stall");
    }
    Console.WriteLine($"PASS {direction.x:+0;-0}X, slow throws stayed within 5 cm of {clear:F2} m peak lift");
}

var rooms = GridController.World.RoomController;
foreach (Action<Human> shelter in new Action<Human>[] {
    p => rooms.Interior = p.WorldGrid,
    p => rooms.Interior = new WorldGrid(p.CenterPosition),
    p => Cell.CabinCell = p.WorldGrid,
    p => Cell.CabinCell = new WorldGrid(p.CenterPosition)
})
{
    foreach (var mode in new[] { MovementController.Mode.Ladder, MovementController.Mode.Grab })
    {
        var player = new Human { GridOffset = Vector3.up };
        player.MovementController.ControlMode = mode;
        shelter(player);
        Apply(player, Vector3.right, 360f);
        Check(player.MovementController.ControlMode == mode, "Delayed wave broke an indoor hold");
        rooms.Interior = Cell.CabinCell = null;
        player.Room = null;
        player.MovementController.ControlMode = MovementController.Mode.Animation;
        Check(!Advance(player.MovementController), "Sheltered hit queued a launch");
    }
    var carried = new Human { GridOffset = Vector3.up };
    Apply(carried, Vector3.right, 360f);
    Check(Advance(carried.MovementController), "No initial launch");
    shelter(carried);
    carried.ActiveRigidbody.velocity = default;
    Check(!Advance(carried.MovementController) && carried.ActiveRigidbody.velocity == default,
        "Shelter failed to stop lift at a doorway");
    rooms.Interior = Cell.CabinCell = null;
    carried.Room = null;
    Check(!Advance(carried.MovementController), "Wave resumed after leaving shelter");
}
var exposed = new Human();
exposed.Room = new(); // Native room cache lags the two live grid lookups on exit.
Cell.CabinCell = exposed.WorldGrid;
Cell.CabinOpen = true;
Apply(exposed, Vector3.right, 360f);
Check(Advance(exposed.MovementController), "Open cabin blocked an exposed throw");
Cell.CabinCell = null;
Cell.CabinOpen = false;
Console.WriteLine("PASS delayed ladder and grab hits, room and cabin seams, entering shelter and open cabins");

foreach (Action<Human> interrupt in new Action<Human>[] {
    p => OnContact(p.MovementController, new Collision(Vector3.up, Vector3.left)),
    p => OnContact(p.MovementController, new Collision(Vector3.up * -1)),
    p => p.HasAuthority = false, p => p.IsDead = true, p => p.ParentSlot = new(),
    p => p.ReferenceId++, p => p.ActiveRigidbody.isKinematic = true,
    p => p.MovementController.ControlMode = MovementController.Mode.CryoTube,
    p => p.MovementController.ControlMode = MovementController.Mode.Seated,
    p => WorldManager.CurrentWorldId = "Mars", p => ResetSession()
})
{
    var player = new Human();
    Apply(player, Vector3.right, 360);
    Check(Advance(player.MovementController), "Could not start");
    interrupt(player);
    Check(!Advance(player.MovementController), "Did not release on interruption");
    WorldManager.CurrentWorldId = TidePlugin.WorldId;
    Check(!Advance(player.MovementController), "Old launch resumed");
}
var stuck = new Human();
Apply(stuck, Vector3.right, 360);
for (int i = 0; i < 10; i++) Advance(stuck.MovementController);
Check(!Advance(stuck.MovementController), "Pushing into stalled collider");
Console.WriteLine("PASS collisions, stalled motion, seats, shelters, ownership, death and world transitions");

// Native lightning unregisters MovementController. Character has 13 separate
// dynamic limb bodies, with no rigidbodies on its pelvis or spine entries.
foreach (Vector3 direction in new[] { Vector3.right, Vector3.left })
{
    ResetSession();
    var stunned = new Human { IsRagdoll = true };
    stunned.MovementController.enabled = false;
    stunned.RagdollParts.Add(new() { Rigidbody = null });
    stunned.RagdollParts.Add(new() { Rigidbody = null });
    for (int j = 0; j < 13; j++) stunned.RagdollParts.Add(new());
    var fixedPart = new Rigidbody { isKinematic = true };
    stunned.RagdollParts.Add(new() { Rigidbody = fixedPart });
    stunned.RagdollParts.Add(null);
    var root = stunned.ActiveRigidbody;
    Apply(stunned, direction, 360);
    Check(Vector3.Dot(root.velocity, direction) > 18 && root.velocity.y > 8 && root.velocity.magnitude <= 20.001f,
        "No immediate hit while the movement controller was unregistered");
    Check(stunned.RagdollParts.Skip(2).Take(13).All(part => part.Rigidbody.velocity == root.velocity) &&
        fixedPart.velocity == default, "Uneven impulse on the stunned player");
    for (int i = 0; i < 310; i++)
    {
        // Simulate a wake-up partway through the throw and native braking.
        if (i == 30) { stunned.IsRagdoll = false; stunned.MovementController.enabled = true; }
        root.velocity = (root.velocity - Vector3.up * .25f) * .8f;
        Time.fixedTime += .02f;
        AfterPhysics();
        root.position += root.velocity * .02f;
    }
    Check(Vector3.Dot(root.position, direction) >= 96 && !CarriedByCrest(stunned),
        "Unconscious-to-awake handoff stopped or restarted the wave");
}
Console.WriteLine("PASS immediate stun hit, 13 active limbs, disabled movement, recovery and native braking");

using var relay = new TidePlayerWaveNetwork(Apply);
var remote = new Human { HasAuthority = false, IsLocalPlayer = false };
NetworkBase.Clients.Add(new() { ClientId = 9 });
NetworkBase.Clients.Add(new() { ClientId = remote.OwnerClientId });
relay.Send(remote, Vector3.left, TideSchedule.MaximumPressurePsi + 1, 3);
Check(Messages.Sent.Count == 0, "Accepted pressure above a King Tide");
relay.Send(remote, Vector3.left, TideSchedule.MaximumPressurePsi, 3);
Check(Messages.Sent.Count == 1 && Messages.Sent[0].Client.ClientId == remote.OwnerClientId, "Wrong recipient");
Check(!Advance(remote.MovementController), "Moved proxy");
GameManager.RunSimulation = false;
NetworkManager.NetworkRole = NetworkRole.Client;
Human.LocalHuman = new Human();
relay.Drain();
var hit = Messages.Sent[0].Hit;
hit.Process(9);
relay.Drain();
Check(!Advance(Human.LocalHuman.MovementController), "Non-host launch");
hit.Process(NetworkManager.HostId);
relay.Drain();
Fly(Human.LocalHuman, Vector3.left, 4.6f);
hit.Process(NetworkManager.HostId);
relay.Drain();
Check(!Advance(Human.LocalHuman.MovementController), "Duplicate launch");
Console.WriteLine("PASS dedicated server relay, owner-only travel, ignored non-host and repeated messages");

GameManager.RunSimulation = true;
NetworkManager.NetworkRole = NetworkRole.Server;
var origin = new Vector3(18, -24, 12);
var cell = new WorldGrid(origin).Value;
var flood = new Dictionary<Grid3, Grid3>();
foreach (var direction in new[] { Vector3.right, Vector3.left, new Vector3(0, 0, 1), new Vector3(0, 0, -1) })
{
    var player = new Human { Room = new() };
    player.ActiveRigidbody.position = origin;
    player.ActiveRigidbody.velocity = Vector3.up * -2;
    Human.AllHumans = [player];
    flood[cell] = new Grid3((int)direction.x * 20, 0, (int)direction.z * 20);
    var impact = new WaveImpact();
    impact.ApplyBreachPushes(flood, 4, relay);
    var body = player.ActiveRigidbody;
    Check(body.velocity == direction * 18 + Vector3.up * -2 && body.position == origin, "Indoor impulse direction or vertical motion");
    Check(!CarriedByCrest(player), "Indoor push disabled the vertical swim motor");
    body.velocity = default;
    impact.ApplyBreachPushes(flood, 4, relay);
    Check(body.velocity == default && impact._playersHit.Contains(player.ReferenceId), "Repeated indoor force");
}
var limited = new Human { MaxMovementSpeed = 5 };
limited.ActiveRigidbody.position = origin;
limited.ActiveRigidbody.velocity = new Vector3(0, 3, 0);
Human.AllHumans = [limited];
flood[cell] = new Grid3(20, 0, 0);
new WaveImpact().ApplyBreachPushes(flood, 4, relay);
Check(limited.ActiveRigidbody.velocity == new Vector3(4, 3, 0), "Impulse exceeded speed cap or modified lift");
Console.WriteLine("PASS horizontal first contact in four directions, owner speed cap and preserved vertical speed");

foreach (bool asleep in new[] { false, true })
{
    ResetSession();
    var player = new Human { Room = new(), IsRagdoll = asleep };
    player.MovementController.enabled = !asleep;
    var body = player.ActiveRigidbody;
    body.position = origin;
    body.velocity = new Vector3(0, -1, 0);
    player.RagdollParts.Add(new() { Rigidbody = new() { velocity = body.velocity } });
    Check(TideBreachPush.ApplyLocal(player, cell, 0, -1, 1), "Indoor push rejected");
    Check(!asleep || player.RagdollParts[0].Rigidbody.velocity == body.velocity, "Indoor ragdoll left behind");
    for (int tick = 0; tick < 30; tick++)
    {
        body.velocity = Vector3.up * -1f; // Native motor braked the whole horizontal kick.
        Time.fixedTime += .02f;
        AfterPhysics();
        Check(body.velocity.y == -1f && body.velocity.x == 0f, "Jet interfered with swimming");
        body.position += body.velocity * .02f;
    }
    Check(origin.z - body.position.z is > 9.3f and < 10.1f && body.velocity.z == 0,
        "Indoor current was swallowed or pushed beyond the jet");
}
var stale = new Human { GridOffset = new(-20f, 0, 0) };
stale.ActiveRigidbody.position = origin;
Check(!TideBreachPush.ApplyLocal(stale, stale.WorldGrid.Value, 1, 0, 1), "Pushed through a wall from a stale grid");
Console.WriteLine("PASS short indoor carry awake and unconscious with full braking, no vertical force, stale grid rejected");

foreach (Action<Human> exclusion in new Action<Human>[]
{
    p => p.Protected = true, p => p.IsDead = true, p => p.IsBeingDestroyed = true,
    p => p.ActiveRigidbody.detectCollisions = false, p => p.ActiveRigidbody.isKinematic = true,
    p => p.IsForceKinematic = true, p => p.IsBeingDragged = true, p => p.ParentSlot = new(),
    p => p.MovementController.ControlMode = MovementController.Mode.Seated,
    p => p.MovementController.ControlMode = MovementController.Mode.CryoTube,
    p => p.MovementController.ControlMode = MovementController.Mode.Ladder,
    p => Cell.CabinCell = p.WorldGrid, p => p.GridController = new(), p => p.IsLocalPlayer = false,
    p => p.ActiveRigidbody.position += Vector3.up * 2, p => WorldManager.CurrentWorldId = "Mars"
})
{
    var player = new Human();
    player.ActiveRigidbody.position = origin;
    Human.AllHumans = [player];
    exclusion(player);
    var impact = new WaveImpact();
    impact.ApplyBreachPushes(flood, 4, relay);
    Check(player.ActiveRigidbody.velocity == default && impact._playersHit.Count == 0, "Pushed an excluded player");
    Cell.CabinCell = null;
    WorldManager.CurrentWorldId = TidePlugin.WorldId;
}
Console.WriteLine("PASS arrival protection, authority, cabin, health, collisions, hold, location and movement exclusions");

remote.ActiveRigidbody.position = origin;
Human.AllHumans = [remote];
var server = new WaveImpact();
server._playersHit.Add(remote.ReferenceId);
server.ApplyBreachPushes(flood, 4, relay);
server._playersHit.Clear();
remote.OrganBrain.IsOnline = false;
server.ApplyBreachPushes(flood, 4, relay);
remote.OrganBrain.IsOnline = true;
NetworkBase.Clients[1].state = ClientState.Joining;
server.ApplyBreachPushes(flood, 4, relay);
NetworkBase.Clients[1].state = ClientState.Ready;
Check(Messages.Pushes.Count == 0 && server._playersHit.Count == 0, "Prior hit, offline or joining player was pushed");
flood[cell] = new Grid3(0, 0, -20);
server.ApplyBreachPushes(flood, 4, relay);
server.ApplyBreachPushes(flood, 4, relay);
Check(Messages.Pushes.Count == 1 && Messages.Pushes[0].Client.ClientId == remote.OwnerClientId &&
    remote.ActiveRigidbody.velocity == default, "Wrong push recipient or moved remote proxy");
var writer = new RocketBinaryWriter();
Messages.Pushes[0].Push.Serialize(writer);
var push = new TideBreachPushMessage();
push.Deserialize(new RocketBinaryReader(writer));
Check(push.Cell == cell && push.PlayerId == remote.ReferenceId && push.Pass == 4 && push.Dx == 0 && push.Dz == -1 &&
    writer.Payload.Count == 0, "Breach packet did not round-trip");

GameManager.RunSimulation = false;
NetworkManager.NetworkRole = NetworkRole.Client;
Human.LocalHuman = new Human();
var owned = Human.LocalHuman.ActiveRigidbody;
owned.position = origin;
relay.Drain();
push.Process(9);
new TideBreachPushMessage { PlayerId = remote.ReferenceId, Pass = 4, Cell = cell, Dx = 100 }.Process(NetworkManager.HostId);
relay.Drain();
Check(owned.velocity == default, "Accepted non-host or invalid impulse");
push.Process(NetworkManager.HostId);
relay.Drain();
Check(owned.velocity == new Vector3(0, 0, -18), "Owner did not receive breach force");
owned.velocity = default;
push.Process(NetworkManager.HostId);
new TidePlayerWaveMessage { PlayerId = remote.ReferenceId, Pass = 4, PressurePsi = 360 }.Process(NetworkManager.HostId);
relay.Drain();
Check(owned.velocity == default && !CarriedByCrest(Human.LocalHuman), "Duplicate or mixed wave contact");
Time.fixedTime += .56f;
AfterPhysics();
Check(owned.velocity == default, "Indoor push kept driving after release");
push.Pass = 5;
push.Process(NetworkManager.HostId);
owned.position += Vector3.right * 2;
relay.Drain();
Check(owned.velocity == default, "Late breach moved a player outside the flooded cell");
Console.WriteLine("PASS breach wire format, dedicated owner relay, sender authentication, stale location and shared crest deduplication");

GameManager.RunSimulation = true;
NetworkManager.NetworkRole = NetworkRole.Server;
static Human Launch()
{
    ResetSession();
    var p = new Human();
    Check(TideBreachPush.ApplyLocal(p, p.WorldGrid.Value, 1, 0, 23), "No incoming throw");
    return p;
}
static void Smash(Human p, float speed = 9f)
{
    OnContact(p.MovementController, new Collision(Vector3.left) { relativeVelocity = Vector3.right * speed });
    TideThrowImpact.Flush();
}
var thrown = Launch();
var equipment = thrown.SuitSlot.Suit;
Check(TideThrowImpact.DragScale(thrown) < .3f, "Swim drag swallowed the initial impulse");
OnContact(thrown.MovementController, new Collision(Vector3.up) { relativeVelocity = Vector3.up * -8f });
TideThrowImpact.Flush();
Check(equipment.LeakRatio == 0, "Support floor cracked a suit");
Smash(thrown);
Smash(thrown);
Check(equipment.LeakRatio == .05f && equipment.AsThing.DamageState.Brute == 5 &&
    TideThrowImpact.DragScale(thrown) == 1f, "Expected one crack, with normal drag restored");
var coast = Launch();
float travel = 0f;
for (int step = 0; step < 50; step++)
{
    var rigid = coast.ActiveRigidbody;
    rigid.velocity *= 1f - .02f * 4.6f * TideThrowImpact.DragScale(coast);
    travel += rigid.velocity.x * .02f;
    Time.fixedTime += .02f;
}
Check(travel > 4f && travel < 7f && TideThrowImpact.DragScale(coast) == 1f, "Unbounded or imperceptible indoor travel");
Smash(coast);
Check(coast.SuitSlot.Suit.LeakRatio == 0, "Late impact cracked a suit");
var soft = Launch();
Smash(soft, 2f);
Check(soft.SuitSlot.Suit.LeakRatio == 0, "Slow contact caused damage");
var native = Launch();
native.SuitSlot.Suit.LeakRatio = .09f;
native.SuitSlot.Suit.AsThing.DamageState.Brute = 7;
Smash(native);
Check(native.SuitSlot.Suit.LeakRatio == .09f && native.SuitSlot.Suit.AsThing.DamageState.Brute == 7, "Double native damage");
foreach (Action<Human> exempt in new Action<Human>[]
{
    p => p.SuitSlot.Suit = new(), p => p.Protected = true, p => p.Invulnerability = 1,
    p => p.SuitSlot.Suit.AsThing.Protected = true, p => p.SuitSlot.Suit.AsThing.DamageState.Defend = true,
    p => p.HasAuthority = false, p => p.IsDead = true, p => p.ParentSlot = new(), p => p.ReferenceId++,
    p => p.SuitSlot.Suit.Indestructable = true, p => ResetSession()
})
{
    var p = Launch();
    exempt(p);
    Smash(p);
    Check(p.SuitSlot.Suit.LeakRatio == 0 && p.SuitSlot.Suit.AsThing.DamageState.Brute == 0, "Invalid suit hit");
}
var outdoor = new Human();
Apply(outdoor, Vector3.right, 360, 24);
Check(Advance(outdoor.MovementController), "No outdoor surge");
Smash(outdoor);
Check(outdoor.SuitSlot.Suit.LeakRatio == .05f && !Advance(outdoor.MovementController), "Outdoor collision lost");
Console.WriteLine($"PASS collision speed and direction, suit and player protections, native damage credit, wet travel {travel:F2} m");

ResetSession();
remote = new Human { HasAuthority = false, IsLocalPlayer = false };
Human.AllHumans = [remote];
Check(relay.SendBreach(remote, remote.WorldGrid.Value, 1, 0, 37), "Failed to arm remote window");
GameManager.RunSimulation = false;
NetworkManager.NetworkRole = NetworkRole.Client;
var clientPlayer = Human.LocalHuman = new Human();
relay.Drain();
Messages.Pushes.Last().Push.Process(NetworkManager.HostId);
relay.Drain();
Smash(clientPlayer);
Check(Messages.Contacts.Count == 1 && clientPlayer.SuitSlot.Suit.LeakRatio == 0, "Expected one report without client damage");
var packet = new RocketBinaryWriter();
Messages.Contacts.Single().Serialize(packet);
var report = new TideThrowImpactMessage();
report.Deserialize(new RocketBinaryReader(packet));
GameManager.RunSimulation = true;
NetworkManager.NetworkRole = NetworkRole.Server;
long sender = (long)remote.OwnerClientId;
report.Process(9);
TideThrowImpact.Flush();
new TideThrowImpactMessage { PlayerId = remote.ReferenceId, Pass = 36 }.Process(sender);
TideThrowImpact.Flush();
Check(remote.SuitSlot.Suit.LeakRatio == 0, "Wrong sender or pass accepted");
report.Process(sender);
TideThrowImpact.Flush();
report.Process(sender);
TideThrowImpact.Flush();
Check(remote.SuitSlot.Suit.LeakRatio == .05f && remote.SuitSlot.Suit.AsThing.DamageState.Brute == 5, "Expected one remote impact");
Console.WriteLine("PASS dedicated owner report, host validation, mismatched sender, stale pass and replay");
