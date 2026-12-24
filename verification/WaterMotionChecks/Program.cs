using System.Reflection;
using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using HarmonyLib;
using MillersTide;
using UnityEngine;

// Run the real Harmony callback and ground speed calculation. Forces here are
// accelerations the mod adds, before the game's gravity is applied.
using var motion = new TideWaterMotion(_ => new TideSwimSurf.Sample(0, .4f, new(.2f, 0, 0)));
MethodInfo Method(string name) => typeof(TideWaterMotion).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic);
var apply = Method("ApplyWaterMotion").CreateDelegate<Action<MovementController>>();
var speed = Method("ScaleGroundSpeed").CreateDelegate<Func<float, MovementController, float>>();
var allowAir = Method("AllowAirMotion").CreateDelegate<Func<bool, DynamicThing, bool>>();
var filterAir = Method("FilterFloodAir").CreateDelegate<Func<IEnumerable<CodeInstruction>,IEnumerable<CodeInstruction>>>();
var rooms = GridController.World.RoomController.Rooms;
var water = AtmosphericsController.World.Water;
var room = new Room();
var center = new Vector3(1, 15, 1);
var cell = new WorldGrid(center).Value;
var next = new WorldGrid(new Vector3(3, 15, 1)).Value;
var player = new Human();
var motor = player.MovementController = new MovementController { parentEntity = player };
var body = motor.controllingBody;
int total = 0, failed = 0;
bool Near(float a, float b) => MathF.Abs(a - b) < .001f;
void Check(bool ok, string label)
{
    total++;
    if (ok) return;
    Console.WriteLine($"FAIL {label} (water force Y {body.Acceleration.y:F3}, speed {speed(5, motor):F3})");
    failed++;
}

void Place(Vector3 position)
{
    player.CenterPosition = position;
    player.MasterCollider.bounds = new Bounds(position, new Vector3(.6f, 1.8f, .6f));
    player.WorldGrid = new WorldGrid(position);
    body.position = position;
}
void Reset(bool inside = true, float fill = 0)
{
    rooms.Clear();
    water.Clear();
    player.Room = inside ? room : null;
    if (inside) rooms[cell] = room;
    if (fill > 0) water[cell] = new Atmosphere { LiquidVolumeRatio = fill };
    KeyManager.Vertical = KeyManager.Forward = 0;
    body.velocity = TideLunar.Current = default;
    motor.IsSteppingUp = motor.NearGround = motor.IsGround = player.AddExtraGravity = false;
    Physics.gravity = new(0, -9.81f, 0);
    WorldManager.EarthGravityOffset = default;
    TideLunar.Sea = 18;
    TideVents.Strength = 0;
    Place(center);
    GameManager.FixedUpdateFrame += 2;
}
float Step(int frames = 1)
{
    for (int i = 0; i < frames; i++)
    {
        GameManager.FixedUpdateFrame++;
        body.Acceleration = default;
        var initial = body.velocity;
        apply(motor);
        if ((body.velocity - initial).sqrMagnitude > 0)
            throw new Exception("Movement callback directly changed player velocity");
    }
    return body.Acceleration.y;
}
void Dry(string label)
{
    Step(12);
    Check(body.Acceleration.sqrMagnitude == 0 && Near(speed(5, motor), 5) &&
        Near(TideWaterMotion.ReadPose(player).Depth, 0), label);
}

Reset(inside: false);
TideSeaAccess.Connected = false;
Dry("A vented dry mine below sea level has no lift or wading penalty");
Check(!TideWaterMotion.TryGetImmersion(player, center, out _), "Dry mine reports no virtual immersion");
water[cell] = new Atmosphere { LiquidVolumeRatio = .15f };
Check(Step(12) is > 0 and < 1 && !TideWaterMotion.TryGetImmersion(player, center, out _) &&
    TideWaterMotion.TryGetImmersion(player, new(1, 14.15f, 1), out var seep) && seep == water[cell],
    "A shallow seep wets the player's feet without submerging the body");
water.Clear();
TideSeaAccess.Connected = true;
GameManager.FixedUpdateFrame += 4;
Check(Near(Step(12), 9.81f * 1.30f), "Open ocean retains passive lift");
Check(TideWaterMotion.TryGetImmersion(player, center, out var virtualWater) && virtualWater == null,
    "Ocean immersion reports a virtual sea");
Check(Near(speed(5, motor), 2.2f) && Near(TideWaterMotion.ReadPose(player).Swim, 1), "Ocean swim and walking speed");
KeyManager.Vertical = -1;
Check(Near(Step(), 9.81f * 1.30f - 9), "Ocean downward stroke");
KeyManager.Vertical = 1;
Check(Near(Step(), 9.81f * 1.30f + 9), "Ocean upward stroke");
KeyManager.Vertical = 0;
TideLunar.Current = new(1, 0, 0);
TideVents.Strength = 1;
Check(Step() > 9.81f * 1.3f && body.Acceleration.x > 0, "Ocean currents and vent updraft retained");

rooms[cell] = player.Room = room;
body.velocity = new(0, 6, 0);
Check(Step() == 0 && body.Acceleration.sqrMagnitude == 0 && Near(speed(5, motor), 5),
    "Entering a dry base releases all ocean forces immediately without stopping a jump");

Reset(inside: false);
Place(new(1, 18.6f, 1));
Check(Step(12) is > 0 and < 1 && speed(5, motor) is > 4 and < 5, "Ankle-deep surf adds only mild resistance");
motor.IsGround = true;
Check(TideWaterMotion.ReadPose(player) is { Swim: 0f, Wade: > 0f and < 1f },
    "Ankle-deep surf blends a grounded step");
Place(new(1, 18, 1));
Check(Step(12) is > 6 and < 9 && body.Acceleration.x > 0, "Waist-deep surf still moves a wading player");
Check(TideWaterMotion.ReadPose(player) is { Swim: 0f, Wade: 1f },
    "Waist-deep wading preserves the walk cycle");
motor.IsGround = false;
Place(new(1, 19.5f, 1));
Check(Step() == 0 && Near(speed(5, motor), 5), "Leaving the ocean for a dry beach drops all forces");
Place(center);
Cell.CrewModule = new Cabin();
Dry("Closed cabin cannot flood with virtual water");
Cell.CrewModule = null;
player.HasAuthority = false;
Check(Step(12) == 0, "Remote player receives no duplicate movement force");
foreach (int skips in new[] { 1, 2, 3, 4, 10 })
{
    GameManager.FixedUpdateFrame += skips;
    Check(TideWaterMotion.ReadPose(player) is { Swim: 1f, Wade: 0f },
        $"Remote swim survives {skips} physics ticks between renders");
}
motor.IsGround = true;
GameManager.FixedUpdateFrame += 3;
Check(TideWaterMotion.ReadPose(player) is { Swim: 0f, Wade: 1f }, "Remote step retains water depth");
motor.IsGround = false;
player.HasAuthority = true;
WorldManager.CurrentWorldId = "Mars";
Dry("Other worlds keep native movement");
WorldManager.CurrentWorldId = TidePlugin.WorldId;

Reset(fill: 1);
Check(Near(Step(12), 9.81f), "Full sealed room is neutrally buoyant at rest");
Check(TideWaterMotion.TryGetImmersion(player, center, out var actual) && actual == water[cell],
    "Indoor immersion reports the real liquid");
KeyManager.Vertical = 1;
KeyManager.Forward = 1;
Check(Step() > 9.81f && body.Acceleration.z > 0, "Intentional upward and forward strokes in a flooded base");
KeyManager.Vertical = -1;
Check(Step() < 9.81f, "Intentional downward stroke in a flooded base");
KeyManager.Vertical = KeyManager.Forward = 0;
body.velocity = new(0, -5, 0);
Check(Step() > 9.81f, "Drag cushions falling in a full flood");

Reset(fill: 1);
Physics.gravity = new(0, -12.75f, 0);
WorldManager.EarthGravityOffset = new(0, 2.94f, 0);
player.AddExtraGravity = true;
Check(Near(Step(12), 9.81f), "Indoor neutral force accounts for extra gravity");
motor.IsGround = motor.NearGround = true;
Check(Step() <= 9.811f, "No launch off the floor in a flooded room");
KeyManager.Vertical = 1;
Check(Step() <= 9.811f, "No extra swim stroke added to a native jump");
motor.IsGround = false;
motor.IsSteppingUp = true;
Check(Step() <= 9.811f, "No extra swim stroke while climbing a step");
Check(TideWaterMotion.ReadPose(player) is { Wade: 1f, Swim: 0f },
    "Stepping up in a flooded room keeps the wading gait");
motor.IsSteppingUp = false;
Check(Step() > 9.811f, "A swimmer just above the bottom can ascend");
KeyManager.Vertical = 0;
player.Room = null;
Check(Step() <= 9.811f && speed(5, motor) < 5, "Occupied room while Room lags behind near the floor");
motor.IsGround = motor.NearGround = false;
Check(Near(Step(), 12.75f), "Real flooded cell remains swimmable with only grid room information");

Reset();
Dry("Dry room beneath the ocean");
TideLunar.Sea = 1;
Dry("Dry room above the ocean");
Reset();
rooms.Clear();
Dry("Player room protects while both grid lookups lag");
Check(!TideWaterMotion.IsInWater(player, center), "Immersion query respects player room");
player.Room = new Room { Valid = false };
Dry("Ocean does not enter during room deletion");
rooms[cell] = player.Room;
player.Room = null;
Dry("Ocean does not enter during grid room replacement");
Reset();
player.Room = null;
player.WorldGrid = new WorldGrid(next);
Dry("Room at collider center protects despite outside player grid");
var otherSide = next.ToVector3();
Check(!TideWaterMotion.IsInWater(player, otherSide), "Eye on other side of a wall seam stays dry");

Reset();
Place(new(1.99f, 15, 1));
player.MasterCollider.bounds = new Bounds(new(2.01f, 15, 1), new(.6f, 1.8f, .6f));
water[next] = new Atmosphere();
Dry("Flooded exterior cell across a seam cannot lift a dry player");
Check(!TideWaterMotion.IsInWater(player, otherSide), "Exterior liquid is excluded from interior immersion query");
rooms[next] = new Room();
Dry("Flooded adjacent room cannot lift a dry player");
Check(!TideWaterMotion.IsInWater(player, otherSide), "Neighboring room liquid is excluded from interior immersion query");
player.CenterPosition = player.MasterCollider.bounds.center;
Dry("Conflicting center cannot override a matching occupied grid and player room");

Reset();
Place(new(1, 15.8f, 1));
water[cell + Grid3.Up] = new Atmosphere();
Dry("Outside water above a ceiling is excluded");
rooms[cell + Grid3.Up] = room;
Check(Step(12) > 0, "Same-room upper water layer counts");

Reset(inside: false);
Step(12);
rooms[cell] = player.Room = room;
water[cell] = new Atmosphere { LiquidVolumeRatio = .15f };
Check(Step() < 1 && Near(TideWaterMotion.ReadPose(player).Swim, 0),
    "Stepping from ocean into a shallow puddle immediately releases stale lift");
Check(Step(12) < 1 && body.Acceleration.y > 0, "Shallow water provides only minor resistance");
water[cell].LiquidVolumeRatio = 1;
Step(12);
water[cell].LiquidVolumeRatio = .15f;
Check(Step() < 1, "Draining a room cannot leave a frame of full buoyancy");
water.Clear();
body.velocity = new(0, 8, 0);
Check(Step() == 0, "No downward yank on an ordinary dry jump");

// DynamicThing.PhysicsUpdate reads AtmosControl to blend towards wind and
// displaced gas. Check the actual transpiler and exercise that blend before
// movement, as well as when its caller runs after the movement update.
var field = typeof(DynamicThing).GetField(nameof(DynamicThing.AtmosControl));
CodeInstruction[] il = [new(OpCodes.Ldarg_0), new(OpCodes.Ldfld, field), new(OpCodes.Brfalse_S)];
var patched = filterAir(il).ToArray();
Check(patched.Length == 5 && patched[1] == il[1] && patched[2].opcode == OpCodes.Ldarg_0 &&
    patched[3].opcode == OpCodes.Call && Equals(patched[3].operand, Method("AllowAirMotion")) && patched[4] == il[2],
    "Only the native air-velocity decision is intercepted");
Check(filterAir(il.Concat(il)).SequenceEqual(il.Concat(il)), "Unknown native layout remains intact");
Check(filterAir(il.Take(2)).SequenceEqual(il.Take(2)), "A read without its conditional branch is left alone");
Reset(fill: .30f);
Check(!allowAir(true, player), "Knee-deep surge blocks displaced air before buoyancy ramps up");
foreach (float ratio in new[] { .52f, .49f, .55f, .46f })
{
    water[cell].LiquidVolumeRatio = ratio;
    Step();
    Check(!allowAir(true, player), "Surface bobbing cannot re-enable upward wind");
}
water[cell].LiquidVolumeRatio = .15f;
Step();
Check(allowAir(true, player), "Shallow water promptly restores normal air behavior");
Reset(fill: .98f);
Check(!allowAir(true, player) && player.AtmosControl, "Air motion stops immediately on a fresh flood, even before buoyancy eases in");
Check(allowAir(true, new DynamicThing()), "Other dynamic objects retain air motion");
Check(!allowAir(false, player), "Native false is never overridden");
player.HasAuthority = false;
Check(allowAir(true, player), "No air change for a remote player");
player.HasAuthority = true;
motor.ControlMode = MovementController.Mode.Jetpack;
Check(allowAir(true, player), "Jetpack flight retains native control");
motor.ControlMode = MovementController.Mode.Animation;
WorldManager.CurrentWorldId = "Mars";
Check(allowAir(true, player), "Air motion on other worlds is untouched");
WorldManager.CurrentWorldId = TidePlugin.WorldId;
Reset(fill: .15f);
Check(allowAir(true, player), "Shallow puddles allow normal air motion");
Reset(inside: false);
Check(allowAir(true, player), "Open-ocean air behavior unchanged");

// Reproduce both update orders as the player crosses into the adjacent cell.
// The first outdoor atmosphere can still carry the doorway's pressure pulse.
foreach (bool sealedRoom in new[] { true, false })
foreach (bool airFirst in new[] { true, false })
{
    Reset(inside: sealedRoom, fill: .98f);
    Place(new(1.97f, 15, 1));
    Step(12);
    player.Room = null;
    Place(new(2.03f, 15, 1));
    TideVents.Strength = 1;
    TideLunar.Current = new(1, 0, 0);
    KeyManager.Forward = 1;
    bool blocked = true;
    for (int i = 0; i < 25; i++)
    {
        GameManager.FixedUpdateFrame++;
        body.Acceleration = default;
        if (!airFirst) apply(motor);
        if (allowAir(true, player))
        {
            blocked = false;
            body.velocity += (new Vector3(0, 80, 0) - body.velocity) * (.5f * Time.fixedDeltaTime);
        }
        if (airFirst) apply(motor);
        body.velocity += (body.Acceleration + Physics.gravity) * Time.fixedDeltaTime;
    }
    Check(blocked && Near(body.velocity.y, 0), $"Flood exit resists displaced air and ocean lift, room={sealedRoom}, airFirst={airFirst}");
    Check(body.velocity.x > 0 && body.velocity.z > 0, "Doorway retains horizontal current and forward stroke");
    KeyManager.Vertical = -1;
    Check(Near(Step(), 9.81f - 9), "A swimmer can dive through a flooded doorway");
    KeyManager.Vertical = 1;
    Check(Near(Step(), 9.81f + 9), "A swimmer can ascend through a flooded doorway");
    KeyManager.Vertical = 0;
    Check(Step(40) > 9.81f * 1.3f && allowAir(true, player), "Ocean buoyancy, vent lift and air return after the crossing");
}

Reset(fill: 1);
Place(new(1.97f, 15, 1));
Step(12);
player.MasterCollider.bounds = new Bounds(new(2.03f, 15, 1), new(.6f, 1.8f, .6f));
Check(Step() == 0 && !allowAir(true, player), "Collider across door before room catches up blocks wind without inventing water");
player.Room = null;
Place(new(2.03f, 15, 1));
Check(Step(12) <= 9.811f && !allowAir(true, player), "Doorway protection survives room reference lag");
Check(Step(48) > 9.81f && allowAir(true, player), "A stale room cannot keep a swimmer pinned outside");

Reset(fill: 1);
TideLunar.Sea = 1;
Step(12);
player.Room = null;
Place(next.ToVector3());
body.velocity = new(5, 2, 0);
Check(Step() == 0 && !allowAir(true, player) && Near(body.velocity.x, 5) && Near(body.velocity.y, 2),
    "Dry exit preserves the existing shove and jump without introducing water forces");
Check(Step(60) == 0 && allowAir(true, player), "Pressure protection expires on dry land");

Reset(fill: 1);
Step(12);
player.Room = null;
Place(next.ToVector3());
float startLift = Step(35), blendedLift = Step(7), endLift = Step(10);
Check(Near(startLift, 9.81f) && blendedLift > startLift && blendedLift < endLift && Near(endLift, 9.81f * 1.3f),
    "The ocean's passive lift fades back in after a submerged crossing");

Reset(fill: 1);
Step(12);
player.Room = null;
Place(new(11, 15, 1));
Check(Step(12) > 9.81f && allowAir(true, player), "A teleport cannot carry flood protection to a distant ocean cell");

Reset(fill: 1);
Step(12);
rooms.Clear();
player.Room = null;
water.Clear();
motor.NearGround = motor.IsGround = true;
Physics.gravity = new(0, -12.75f, 0);
WorldManager.EarthGravityOffset = new(0, 2.94f, 0);
KeyManager.Vertical = 1;
Check(Near(Step(), 9.81f) && !allowAir(true, player), "Room loss at the sill cannot stack an ocean stroke with a native jump");

foreach (bool enclosed in new[] { true, false })
foreach (float sea in new[] { 18f, 1f })
{
    Reset(inside: enclosed, fill: .98f);
    TideLunar.Sea = sea;
    TideLunar.Current = new(1, 0, 0);
    TideVents.Strength = 1;
    Physics.gravity = new(0, -12.75f, 0);
    WorldManager.EarthGravityOffset = new(0, 2.94f, 0);
    player.AddExtraGravity = true;
    motor.NearGround = true;
    Step(12);
    void SimulatePressure(int count)
    {
        for (int i = 0; i < count; i++)
        {
            GameManager.FixedUpdateFrame++;
            body.Acceleration = default;
            // The native blend has t = 0.5 * dt. A strong upward current
            // would overpower even the maximum dive stroke.
            if (allowAir(true, player))
                body.velocity += (new Vector3(24, 80, 0) - body.velocity) * (.5f * Time.fixedDeltaTime);
            apply(motor);
            body.velocity += (body.Acceleration + Physics.gravity + WorldManager.EarthGravityOffset) * Time.fixedDeltaTime;
        }
    }
    SimulatePressure(100);
    Check(body.velocity.sqrMagnitude < .001f, $"Stationary swimmer resists displaced air, sealed={enclosed}, sea={sea}");
    KeyManager.Vertical = -1;
    SimulatePressure(12);
    Check(body.velocity.y < -1f, "Dive input overcomes upward air motion");
    KeyManager.Vertical = 1;
    SimulatePressure(30);
    Check(body.velocity.y > 1f, "Swimmer can deliberately ascend");
    water.Clear();
    GameManager.FixedUpdateFrame++;
    Check(allowAir(true, player), "Air motion immediately returns when the local flood drains");
}
// The mod changes acceleration only. Check both movement and the drift
// subtracted by the swim pose when a player is simply going with the flow.
Reset(fill: 1);
var sideways = new TideDrainCurrent(cell, new(4, 0, 0));
var down = new TideDrainCurrent(cell, new(0, -6, 0));
TideDrainMotion.Update([sideways]);
Check(Near(Step(12), 9.81f) && Near(body.Acceleration.x, 4.6f * .6f * 4f) &&
    Near(TideWaterMotion.SwimDrift(player).x, 2.4f), "A door pulls the swimmer along the measured current");
body.velocity = TideWaterMotion.SwimDrift(player);
Step();
Check(Near(body.Acceleration.x, 0f), "A drifting swimmer does not accelerate past the target speed");
body.velocity = default;
player.HasAuthority = false;
Step();
Check(body.Acceleration.sqrMagnitude == 0f, "A remote swimmer is not accelerated twice");
player.HasAuthority = true;
TideDrainMotion.Update([down]);
Check(Near(Step(12), 9.81f - 1.35f * 2.6f), "Downward drift through a hatch is limited");
body.velocity = new(0, -1.35f, 0);
KeyManager.Vertical = 1f;
for (int i = 0; i < 35; i++)
{
    Step();
    body.velocity += (body.Acceleration + Physics.gravity) * Time.fixedDeltaTime;
}
Check(body.velocity.y > 1f, "A swimmer already sinking at terminal drift can swim up against the strongest drain");
Reset(fill: 1);
Place(new(1.7f, 15, 1));
Step(12);
Check(body.Acceleration.x < 0 && body.Acceleration.y < 9.81f, "The final wet cell converges on the shaft center");
water.Clear();
Step();
Check(body.Acceleration.sqrMagnitude == 0f, "Leaving liquid immediately ends the pull, even before another snapshot");
Reset(inside: false);
Step(12);
Check(Near(body.Acceleration.y, 9.81f * 1.3f), "The virtual ocean ignores a residual room current");

Reset(fill: 1);
TideDrainMotion.Update([new(next, new(4, 0, 0))]);
Step(12);
Check(body.Acceleration.x == 0f, "A current cannot bleed from an adjacent cell");
rooms[cell + Grid3.Up] = room;
Place(new(1, 16.1f, 1));
player.WorldGrid = new(cell);
TideDrainMotion.Update([sideways]);
Step(12);
Check(body.Acceleration.x > 0f, "Wading feet below the collider center sample a current in the same room");
TideDrainMotion.Update([]);
Step();
Check(body.Acceleration.x == 0f, "An explicit stop clears the pull on the next physics step");
Reset(fill: 1);
TideDrainMotion.Update([sideways]);
Time.time += .55f;
TideDrainMotion.Update(null);
Step(12);
Check(body.Acceleration.x > 0f, "A current persists between atmosphere ticks");
Time.time += .6f;
Step();
Check(body.Acceleration.x == 0f, "A missing stop packet cannot leave a stale current");
TideDrainMotion.Update(null);
TideDrainMotion.Update([new(cell, new(0, 1, 0)), new(cell, new(7, 0, 0)), new(cell, new(float.NaN, 0, 0))]);
Step();
Check(body.Acceleration.x == 0f && Near(body.Acceleration.y, 9.81f), "Invalid and upward currents are rejected");

Item Loose() => new() { WorldGrid = new(cell), CenterPosition = center };
TideDrainMotion.Update([sideways]);
var gear = Loose();
Check(Harmony.ItemFlowHooked && !TideDrainMotion.UseNativeFlow(gear) &&
    Near(gear.ActiveRigidbody.Acceleration.x, 14f) && gear.ActiveRigidbody.velocity.sqrMagnitude == 0f,
    "The liquid hook replaces native flow with bounded acceleration on loose local gear");
gear.ActiveRigidbody.Acceleration = default;
gear.ActiveRigidbody.velocity = new(5, 0, 0);
Check(!TideDrainMotion.UseNativeFlow(gear) && gear.ActiveRigidbody.Acceleration.sqrMagnitude == 0f,
    "Gear moving faster than the current gains no extra speed");
TideDrainMotion.Update([down]);
gear = Loose();
gear.CenterPosition = new(1.5f, 15, 1);
Check(!TideDrainMotion.UseNativeFlow(gear) && gear.ActiveRigidbody.Acceleration.x < 0f &&
    gear.ActiveRigidbody.Acceleration.y < 0f, "A floating item follows water inward and down at a floor opening");
void NativeFlow(string reason, Action<Item> configure)
{
    var item = Loose();
    configure(item);
    Check(TideDrainMotion.UseNativeFlow(item) && item.ActiveRigidbody.Acceleration.sqrMagnitude == 0f,
        $"Drain does not move {reason}");
}
NativeFlow("held or stored items", i => i.ParentSlot = new object());
NativeFlow("attached items", i => i.Joint = true);
NativeFlow("dragged items", i => i.IsBeingDragged = true);
NativeFlow("conveyor items", i => i.OnConveyor = true);
NativeFlow("remotely owned items", i => i.HasAuthority = false);
NativeFlow("dry items", i => i.WorldAtmosphere.LiquidVolumeRatio = 0);
NativeFlow("kinematic items", i => i.ActiveRigidbody.isKinematic = true);
NativeFlow("items without collisions", i => i.ActiveRigidbody.detectCollisions = false);
NativeFlow("items in a neighboring cell", i => i.WorldGrid = new(next));
Cell.CrewModule = new Cabin();
NativeFlow("items in crew modules", _ => { });
Cell.CrewModule = null;
WorldManager.IsGamePaused = true;
NativeFlow("items in a paused game", _ => { });
WorldManager.IsGamePaused = false;
var oldWorld = GridController.World;
GridController.World = new();
TideDrainMotion.Update(null);
GridController.World = oldWorld;
NativeFlow("items after a world change", _ => { });
Console.WriteLine($"Water motion: {total - failed}/{total} passed");
return failed == 0 ? 0 : 1;
