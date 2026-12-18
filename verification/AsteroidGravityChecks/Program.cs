// dotnet run --project verification/AsteroidGravityChecks
using System.Reflection;
using System.Reflection.Emit;
using Assets.Scripts.Util;
using HarmonyLib;
using MillersTide;
using Mono.Cecil;
using UnityEngine;
using DynamicThing = MillersTide.DynamicThing;
using World = MillersTide.WorldManager;
using Game = MillersTide.GameManager;
using static MillersTide.TideAsteroidGravity;

static void Check(bool valid, string detail)
{
    if (!valid) throw new InvalidOperationException(detail);
}
static T Hook<T>(string name) where T : Delegate => typeof(TideAsteroidGravity)
    .GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static).CreateDelegate<T>();

using (var game = ModuleDefinition.ReadModule(typeof(RocketMath).Assembly.Location))
{
    static int Count(TypeDefinition type, string method, string member) =>
        type.Methods.Single(m => m.Name == method).Body.Instructions.Count(i =>
            i.Operand is MemberReference reference && reference.Name == member);
    var movement = game.GetType("Assets.Scripts.MovementController");
    var thing = game.GetType("Assets.Scripts.Objects.DynamicThing");
    var human = game.GetType("Assets.Scripts.Objects.Entities.Human");
    Check(Count(thing, "PhysicsUpdate", "OnGravityDisabled") == 1 &&
        Count(human, "CacheGForce", "HasGravityAtHeight") == 1 &&
        human.Fields.Any(field => field.Name == "_gForce" && field.FieldType.FullName == "System.Single"),
        "Changed native gravity or g-force logic");
    Check(Count(movement, "HandleJump", "MapToScale") == 1 && Count(movement, "LockToGround", "EarthGravityOffset") == 1 &&
        Count(movement, "GetDesiredGroundVelocity", "get_NearGround") == 1 &&
        Count(movement, "GetDesiredGroundVelocity", "get_IsGround") == 1 &&
        Count(movement, "PhysicsUpdate", "MovementHandler") == 1 &&
        Count(movement, "HandleJetpack", "StabilizeJetpack") == 1, "Changed native movement logic");
    Console.WriteLine("PASS installed dynamic physics, movement, g-force and stabilizer call sites");
}

var adapt = Hook<Func<IEnumerable<CodeInstruction>, IEnumerable<CodeInstruction>>>("GroundForces");
var earth = typeof(World).GetField(nameof(World.EarthGravityOffset), BindingFlags.NonPublic | BindingFlags.Static);
var map = typeof(RocketMath).GetMethod(nameof(RocketMath.MapToScale), Enumerable.Repeat(typeof(float), 5).ToArray());
foreach (var (instruction, method) in new[] { (new CodeInstruction(OpCodes.Ldsfld, earth), "GroundOffset"),
             (new CodeInstruction(OpCodes.Call, map), "JumpMultiplier") })
{
    var result = adapt([instruction]).ToArray();
    Check(result.Length == 3 && result[0] == instruction && result[1].opcode == OpCodes.Ldarg_0 &&
        result[2].opcode == OpCodes.Call && result[2].operand is MethodInfo hook && hook.Name == method,
        "Incorrect movement hook");
}

const float g = 0.4905f;
static bool Near(float a, float b) => MathF.Abs(a - b) < 0.00001f;
static bool Down(Vector3 acceleration) => (acceleration - Vector3.down * g).sqrMagnitude < 1e-10f;
Check(TideAsteroidLayout.Fields.Length == 48, "Expected 48 rocks");
for (int i = 0; i < TideAsteroidLayout.Fields.Length; ++i)
{
    Vector3 center = TideAsteroidLayout.Centers[i];
    Vector3Int axes = TideAsteroidLayout.Radii[i];
    string name = TideAsteroidLayout.DeepSites[i].Name;
    float crown = Math.Min(center.y + axes.y, TideAsteroidLayout.Fields[i].max.y - 3.5f);
    var top = new Vector3(center.x, crown, center.z);
    Check(Down(At(top)) && Down(At(top + 10f * Vector3.up)), $"Missing landing field on {name}");
    Check(Near(At(top + 18f * Vector3.up).magnitude, g * 0.5f), $"Wrong half-strength height on {name}");
    float previous = g;
    for (int step = 0; step <= 260; ++step)
    {
        float current = At(top + step * 0.1f * Vector3.up).magnitude;
        Check(current <= previous + 0.00001f && previous - current < 0.0063f, $"Discontinuity above {name}");
        previous = current;
    }
    Check(previous == 0f, "Gravity extends into open orbit");
    foreach (var (normal, radius) in new[] { (Vector3.left, axes.x), (Vector3.right, axes.x),
        (Vector3.forward, axes.z), (Vector3.back, axes.z), (Vector3.down, axes.y) })
    {
        Check(Near(Vector3.Dot(At(center + normal * radius), normal), -g), $"Wrong force direction on {name}");
        Check(At(center + normal * (radius + 25f)) == Vector3.zero, $"Outlying field on {name}");
    }
}
foreach (var p in new[] { new Vector3(1, 2001f, 1), new Vector3(0, 20f, 0), new Vector3(0, 1200f, 0),
    new Vector3(float.NaN, 1940f, 80f), new Vector3(0, float.PositiveInfinity, 0) })
    Check(!InGravity(p), "Gravity outside the belt");
Console.WriteLine("PASS all 48 crowns, flanks, undersides, 0.1 m ascent steps, Endurance dock and surface");

var pull = Hook<Action<DynamicThing>>("Pull");
var stabilize = Hook<Action<MovementController>>("Stabilize");
var display = Hook<ReadGravity>("ReadGravity");
var jump = Hook<Func<float, MovementController, float>>("JumpMultiplier");
var offset = Hook<Func<Vector3, MovementController, Vector3>>("GroundOffset");
const float lunarG = 9.81f * 0.165f;
var moon = TideLunarSite.Spawn;
foreach (float dz in new[] { -4f, 4f })
for (int x = -36; x <= 36; x += 3)
for (int z = -36; z <= 36; z += 3)
foreach (float lift in new[] { 0.25f, 0.65f, 3.65f, 8f })
{
    var cargo = new DynamicThing { Position = moon + new Vector3(x, lift, z + dz) };
    cargo.ActiveRigidbody.mass = dz < 0 ? 1f : 180f;
    pull(cargo);
    Check((cargo.ActiveRigidbody.acceleration - Vector3.down * lunarG).sqrMagnitude < 1e-8f,
        "Missing or sideways gravity at a lunar landing.");
}
var astronaut = new Human { Position = moon + Vector3.up };
var boots = new MovementController(astronaut);
float meter = 0;
display(astronaut, ref meter);
Check(Near(meter, 0.165f) && offset(World.EarthGravityOffset, boots) == default,
    "Incorrect lunar gravity reading or ground offset.");
float takeoff = jump(1f, boots) * boots.jumpForce / boots.controllingBody.mass;
Check(Near(takeoff * takeoff / (2f * lunarG), 2.5f), "Lunar jump height.");
pull(astronaut);
stabilize(boots);
Check(astronaut.ActiveRigidbody.acceleration == default && astronaut.Gear.CurrentEmission == 1,
    "Lunar hover failed to balance gravity.");
Check(Near(At(moon + Vector3.up * 28f).magnitude, lunarG) &&
    Near(At(moon + Vector3.up * 45f).magnitude, lunarG / 2f) && !InGravity(moon + Vector3.up * 62f),
    "Unexpected lunar gravity range.");
Check(Near(At(TideLunarSite.Center + Vector3.right * TideLunarSite.Radius).x, -lunarG) &&
    Near(At(TideLunarSite.Center + Vector3.down * 136f).y, lunarG), "Lunar rim or underside pull.");
Console.WriteLine("PASS lunar landing positions, 0.165 g, jump, hover, limb, underside and transition to free flight");
var ground = new Vector3(-1168f, 1921.9f, 1692f);
foreach (int dz in new[] { -4, 4 })
for (int x = -12; x <= 12; x += 3)
for (int z = -12; z <= 12; z += 3)
foreach (float lift in new[] { 0.0f, 0.25f, 0.65f, 1.8f, 6.65f, 8f })
{
    var item = new DynamicThing { Position = ground + new Vector3(x, lift, z + dz) };
    item.ActiveRigidbody.mass = dz < 0 ? 1f : 180f;
    pull(item);
    Check(Down(item.ActiveRigidbody.acceleration), "Unstable Nightfall start or alternate pad");
}
Console.WriteLine("PASS Nightfall pod (-1168, 1922.55, 1688), cargo (-1168, 1922.15, 1696), all alternate offsets and lifts to 8 m");

var player = new Human { Position = ground + Vector3.up };
var motor = new MovementController(player);
float reading = 0;
display(player, ref reading);
Check(Near(reading, 0.05f) && offset(World.EarthGravityOffset, motor) == default, "Wrong meter or upward ground force");
float speed = jump(1f, motor) * motor.jumpForce / motor.controllingBody.mass;
Check(Near(speed * speed / (2 * g), 2.5f), "Local jump height");
pull(player);
player.Gear.CurrentEmission = 4;
stabilize(motor);
Check(player.ActiveRigidbody.acceleration == default && player.Gear.CurrentEmission == 5,
    "Stabilizer failed to hold hover or replaced a thrust jet");
player.Gear.OnOff = false;
pull(player);
stabilize(motor);
Check(Down(player.ActiveRigidbody.acceleration), "Unpowered hover");
player.Position += 50f * Vector3.up;
player.ActiveRigidbody.acceleration = default;
player.Gear.OnOff = true;
player.Gear.CurrentEmission = 0;
pull(player);
stabilize(motor);
Check(player.ActiveRigidbody.acceleration == default && player.Gear.CurrentEmission == 0 &&
    offset(World.EarthGravityOffset, motor) == World.EarthGravityOffset && jump(1f, motor) == 1f,
    "Failed to return to native EVA");
var ragdoll = new Human { Position = ground, IsRagdoll = true };
ragdoll.RagdollParts.Add(new Entity.Part(new()));
pull(ragdoll);
Check(Down(ragdoll.RagdollParts[0].Rigidbody.acceleration), "Ragdoll lost local gravity");

foreach (var item in new DynamicThing[] { new Ship(), new() { HasAuthority = false }, new() { Room = new() },
    new() { Cell = new() }, new() { ParentSlot = new() }, new() { OnConveyor = true }, new() { Joint = true },
    new() { IsBeingDragged = true }, new() { IsBeingDestroyed = true }, new() { IsCursor = true },
    new Human { TargetLadder = new() }, new() { ActiveRigidbody = { useGravity = true } },
    new() { ActiveRigidbody = { isKinematic = true } }, new() { ActiveRigidbody = { sleeping = true } } })
{
    item.Position = ground;
    pull(item);
    Check(item.ActiveRigidbody.acceleration == default, "Affected an excluded object");
}
player.Position = ground;
World.IsGamePaused = true;
pull(player);
World.IsGamePaused = false;
World.CurrentWorldId = "Elsewhere";
pull(player);
Check(player.ActiveRigidbody.acceleration == default && !InGravity(ground), "Applied gravity while paused or on another world");
Game.IsBatchMode = true;
World.CurrentWorldId = TidePlugin.WorldId;
pull(player);
Check(Down(player.ActiveRigidbody.acceleration), "Headless physics disabled");
Console.WriteLine("PASS jump, ground contact, G reading, jetpack, authority, headless simulation, room, vehicle and map isolation");

delegate void ReadGravity(Human human, ref float value);
