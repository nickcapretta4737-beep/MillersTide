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
        Near(TideWaterMotion.SwimPoseWeight(player), 0), label);
}

Reset(inside: false);
Check(Near(Step(12), 9.81f * 1.30f), "Open ocean retains passive lift");
Check(TideWaterMotion.TryGetImmersion(player, center, out var virtualWater) && virtualWater == null,
    "Ocean immersion reports a virtual sea");
Check(Near(speed(5, motor), 2.2f) && Near(TideWaterMotion.SwimPoseWeight(player), 1), "Ocean swim and walking speed");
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
Place(new(1, 18, 1));
Check(Step(12) is > 6 and < 9 && body.Acceleration.x > 0, "Waist-deep surf still moves a wading player");
Place(new(1, 19.5f, 1));
Check(Step() == 0 && Near(speed(5, motor), 5), "Leaving the ocean for a dry beach drops all forces");
Place(center);
Cell.CrewModule = new Cabin();
Dry("Closed cabin cannot flood with virtual water");
Cell.CrewModule = null;
player.HasAuthority = false;
Check(Step(12) == 0, "Remote player receives no duplicate movement force");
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
Check(Step() < 1 && Near(TideWaterMotion.SwimPoseWeight(player), 0),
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
Console.WriteLine($"Water motion: {total - failed}/{total} passed");
return failed == 0 ? 0 : 1;
