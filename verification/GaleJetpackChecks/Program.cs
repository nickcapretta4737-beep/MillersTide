// dotnet run --project verification/GaleJetpackChecks
// Exercise the production movement callback with synthetic player and physics state.
using Assets.Scripts;
using Assets.Scripts.Objects.Entities;
using MillersTide;
using UnityEngine;

static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}

static MovementController Pilot()
{
    var player = new Human();
    return new MovementController { parentEntity = player, controllingBody = player.ActiveRigidbody };
}

static void NoThrow(string label, Action<MovementController> prepare)
{
    var movement = Pilot();
    prepare(movement);
    TideGaleJetpack.Apply(movement);
    Check(movement.controllingBody.Forces == 0, label);
}

TideDawnStorm.IsActive = false;
NoThrow("ordinary rain or a scheduled gale", _ => { });
TideDawnStorm.IsActive = true;
NoThrow("non-owner physics", m => m.parentEntity.HasAuthority = false);
NoThrow("walking", m => m.ControlMode = MovementController.Mode.Animation);
NoThrow("shuttle seat", m => m.ControlMode = MovementController.Mode.Seated);
NoThrow("slotted", m => m.parentEntity.ParentSlot = new object());
NoThrow("disabled pack", m => m.parentEntity.Pack.JetPackActivate = false);
NoThrow("empty pack", m => m.parentEntity.Pack.HasPropellent = false);
NoThrow("idle on boots", m => { m.parentEntity.Pack.CurrentEmission = 0; m.parentEntity.Grounded = true; });
NoThrow("submerged", m => m.parentEntity.Submerged = true);
NoThrow("orbit", m => m.parentEntity.CenterPosition = new(0, 1900, 0));
NoThrow("above storm", m => m.parentEntity.CenterPosition = new(0, 510, 0));
NoThrow("enclosed", m => m.parentEntity.Inside = true);
NoThrow("room boundary", _ => GridController.World.RoomController.Inside = true);
GridController.World.RoomController.Inside = false;
NoThrow("terrain overhang", _ => TideTerrainShelter.Blocked = true);
TideTerrainShelter.Blocked = false;
NoThrow("invalid velocity", m => m.controllingBody.velocity = new(float.NaN, 0, 0));

var pilot = Pilot();
var body = pilot.controllingBody;
Time.fixedTime = 0;
TideGaleWind.Reset();
TideGaleJetpack.Apply(pilot);
Check(body.Forces == 1 && body.velocity == new Vector3(16, 3, 0), "Initial downwind launch");
body.velocity = default;
for (int i = 0; i < 140; i++)
{
    Time.fixedTime = i / 50f;
    TideGaleJetpack.Apply(pilot);
}
Check(body.Forces == 1, "Unexpected stacked impulse during cooldown");
Time.fixedTime = 2.81f;
TideGaleWind.Update(1.1);
TideGaleJetpack.Apply(pilot);
Check(body.Forces == 2 && body.velocity.x > 16 && body.velocity.y > 3 &&
    body.velocity.magnitude <= pilot.parentEntity.MaxMovementSpeed + 0.001f, "Gust and native movement cap");

var coasting = Pilot();
coasting.ControlMode = MovementController.Mode.Jetpack;
coasting.parentEntity.Pack.CurrentEmission = 0;
TideWind.Direction = new(0, 0, -1);
TideGaleJetpack.Apply(coasting);
Check(coasting.controllingBody.velocity.z < -15, "Coasting pilot and reflected storm direction");
NoThrow("already carried by wave", m => m.controllingBody.velocity = new(0, 8, -32));
Console.WriteLine("PASS Gale flight exposure, ownership, cooldown, wind direction and speed cap.");
