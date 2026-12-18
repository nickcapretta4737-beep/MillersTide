using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects.Electrical;
using HarmonyLib;
using MillersTide;
using static MillersTide.TideLightningRodPower;

static void Check(bool pass, string error)
{
    if (!pass) throw new InvalidOperationException(error);
}

static float Watts(RadioscopicThermalGenerator generator, CableNetwork network)
{
    float offer = -1;
    return Harmony.Query(generator, network, ref offer) ? generator.GetGeneratedPower(network) : offer;
}

using var power = new TideLightningRodPower();
var grid = new CableNetwork();
var other = new CableNetwork();
var rod = new RadioscopicThermalGenerator { PrefabName = TideLightningRodBuildable.StructureName, PowerCableNetwork = grid };
Check(Watts(new() { PrefabName = "Other" }, grid) == 4000f, "Overrode a native generator");

float Tick(float dt = .5f)
{
    GameManager.GameTickSpeedSeconds = dt;
    Harmony.Prepare();
    float offer = Watts(rod, grid);
    Check(offer is >= 0f and <= 5000f && Watts(rod, grid) == offer, "Unstable or excessive power");
    Check(Watts(rod, other) == 0f, "A second network received a pulse");
    Harmony.Finish();
    Check(Watts(rod, grid) == 0f, "Power offered outside the solve");
    return offer;
}

// The storm owns the quota. The generator must deliver every approved pulse
// even if several approvals arrive before the electricity worker runs.
foreach (float dt in new[] { .033f, .1f, .3f, .5f, 1f, 2.2f, 7f })
{
    for (int i = 0; i < 5; i++) BeginStrike(rod);
    Check(Tick(0f) == 0f && Tick(float.NaN) == 0f, "Invalid simulation tick");
    double joules = 0;
    for (int i = 0; i < Math.Ceiling(5d / dt); i++) joules += (double)Tick(dt) * dt;
    Check(Math.Abs(joules - 25000d) < .01d && Tick(dt) == 0f, $"Five strikes at {dt} s gave {joules} J");
}
Console.WriteLine("PASS five rapid approvals supply 25 kJ at up to 5 kW across seven tick lengths");

BeginStrike(rod);
Check(Tick(.75f) == 5000f, "First strike lost");
GameManager.GameTickSpeedSeconds = .5f;
Harmony.Prepare();
Check(Watts(rod, grid) == 2500f, "Partial offer wrong");
BeginStrike(rod);
Check(Watts(rod, grid) == 2500f, "New strike changed an ongoing solve");
Harmony.Finish();
Check(Tick() == 5000f && Tick() == 5000f && Tick() == 0f, "Overlapping strike lost");
Console.WriteLine("PASS a strike during generation queues another second, preserving both reads");

BeginStrike(rod);
BeginStrike(rod);
(grid, other) = (other, grid);
rod.PowerCableNetwork = grid;
BeginStrike(rod);
Check(Tick(1f) == 5000f && Tick(1f) == 0f, "Rewiring dropped a new strike or carried old charge");
BeginStrike(rod);
rod.PowerCableNetwork = null;
Check(Tick() == 0f, "Detached cable kept generating");
BeginStrike(rod);
rod.PowerCableNetwork = grid;
Check(Tick() == 0f, "Unwired strike banked energy");

foreach (Action<bool> disable in new Action<bool>[]
{
    value => rod.IsCursor = value, value => rod.IsBroken = value, value => rod.IsBeingDestroyed = value,
    value => rod.IsStructureCompleted = !value, value => grid.BeingDestroyed = value, value => grid.Valid = !value
})
{
    BeginStrike(rod);
    Harmony.Prepare();
    disable(true);
    Check(Watts(rod, grid) == 0f, "Disabled rod offered power");
    Harmony.Finish();
    Check(Tick() == 0f, "Disabled rod retained a pulse");
    BeginStrike(rod);
    disable(false);
    Check(Tick() == 0f, "Disabled rod banked power");
}
NetworkManager.IsClient = true;
BeginStrike(rod);
NetworkManager.IsClient = false;
Check(Tick() == 0f, "Client queued a pulse");
BeginStrike(rod);
BeginStrike(rod);
Reset();
Check(Tick() == 0f, "Queued power survived reset");
Console.WriteLine("PASS connection changes, disabled rods, invalid grids, client authority and world reset");
