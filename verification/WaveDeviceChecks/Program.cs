// dotnet run --project verification/WaveDeviceChecks
// Exercise the production sweep, target filter and water samples against synthetic game state.
using MillersTide;
using UnityEngine;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Pipes;
using Assets.Scripts.Objects.Motherboards;
using Assets.Scripts.Objects.Structures;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Networking;
using Assets.Scripts.UI;
using Networks;
using Objects.Electrical;
using Objects.Rockets;
using Objects.Structures;
using Objects.Pipes;
using TraderUI;

static void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
    Console.WriteLine("PASS " + name);
}

var wave = new WaveImpact();
var pool = OcclusionManager.AllThings.Items;
var destroyed = OnServer.Destroyed;
var rooms = GridController.World.RoomController.Sealed;
var center = new Vector3(1, 21, 1);
var cell = new WorldGrid(center);
SweepCostChecks.Run(Check, args.Contains("--bench"));
long id = 0;
Structure Place(Structure target, string prefab, Vector3? point = null)
{
    target.ReferenceId = ++id;
    target.PrefabName = prefab;
    target.CenterPosition = target.Position = point ?? center;
    pool.Add(target);
    return target;
}
void Sweep(float start = 0, float end = 2) => wave.Apply(Vector3.right, start, end, 18, 210, 360, 1);

foreach (var normal in new[] { Vector3.right, Vector3.left })
{
    bool Skip(Structure part, float x, float y = 21f, bool apertures = true)
    {
        part.CenterPosition = new Vector3(x * normal.x, y, 1f);
        return WaveImpact.OutsideSweep(part, normal, 0f, 2f, 228f, apertures);
    }
    Check(!Skip(new Door(), 14f) && !Skip(new Door(), -551f) && Skip(new Door(), 15f) &&
        !Skip(new Frame(), 66f, 292f) && !Skip(new Wall(), -603f) &&
        Skip(new Wall(), -604f) && Skip(new Frame(), 66f, apertures: false),
        $"the {normal.x:+0;-0} sweep preserves open door and shell search margins");
    var network = new RocketNetwork(RocketState.Launching);
    var run = new Cable { IsStraight = true, StraightUnitLength = 10 };
    Check(Skip(new Cable(), 1000f) && Skip(new Fitting(), 1000f) &&
        !Skip(run, 7.5f) && Skip(run, 7.51f) && Skip(run, -5.5f) && !Skip(run, -5.49f) &&
        !Skip(run, 1f, 233.49f) && Skip(run, 1f, 233.5f) &&
        !Skip(new Cable { RocketNetwork = network }, 1000f) && !Skip(new Hull(), 1000f) &&
        !Skip(new Fitting { RocketNetwork = network }, 1000f) && !Skip(new LandingPadCenter(), 1000f) &&
        Skip(new SolarPanel(), 0f) && !Skip(new SolarPanel(), 2f),
        $"the {normal.x:+0;-0} sweep preserves long cables, rockets, visitors and the exact arrival edge");
    bool SkipDuringFlood(Structure part)
    {
        part.CenterPosition = new Vector3(-1000 * normal.x, 21f, 1f);
        return WaveImpact.OutsideSweep(part, normal, 0f, 2f, 228f, true, flooding: true);
    }
    Check(SkipDuringFlood(new Wall()) && SkipDuringFlood(new Door()) && SkipDuringFlood(new Frame()) &&
        !SkipDuringFlood(new WindTurbineGenerator()) && !SkipDuringFlood(new Transformer()) &&
        !SkipDuringFlood(new Autolathe { PrefabName = "StructureAutolathe" }) &&
        !SkipDuringFlood(new Structure { PrefabName = "StructureStorageLocker" }) &&
        SkipDuringFlood(new Cable()) && !SkipDuringFlood(new Cable { RocketNetwork = network }) &&
        !SkipDuringFlood(new Hull()),
        $"the {normal.x:+0;-0} sweep skips distant shell work during floods and keeps late damage checks");
    Rocket.AllRockets.Remove(network.Rocket);
}

Structure[] targets =
[
    Place(new AreaPowerControl(), "StructureAreaPowerControl"),
    Place(new AreaPowerControl(), "StructureAreaPowerControlReversed"),
    Place(new Transformer(), "StructureTransformerSmall"),
    Place(new Transformer(), "StructureTransformerSmallReversed"),
    Place(new Transformer(), "StructureTransformerMedium"),
    Place(new Transformer(), "StructureTransformerMediumReversed"),
    Place(new Transformer(), "StructureTransformer"),
    Place(new AirConditioner(), "StructureAirConditioner"),
    Place(new FiltrationMachine(), "StructureFiltration"),
    Place(new ElectrolysisMachine(), "StructureElectrolyzer"),
    Place(new Nitrolyzer(), "StructureNitrolyzer"),
    Place(new CombustorMachine(), "StructureCombustor"),
    Place(new Fermenter(), "StructureFermenter"),
    Place(new SolarPanel(), "StructureSolarPanel"),
    Place(new WindTurbineGenerator(), "StructureWindTurbine"),
    Place(new RocketFiltrationMachine(), "StructureRocketFiltrationGas"),
    Place(new Transformer(), "StructureRocketTransformerSmall")
];
Place(new Battery(), "StructureBattery");
var weatherStation = Place(new Structure(), "StructureWeatherStation");
var tideStation = Place(new Structure(), "StructureTidalWeatherStation");
var miningHub = Place(new Structure(), "StructureNaniteMiningHub");
Place(new Structure(), "StructurePipe");
Place(new FiltrationMachine(), "StructureFiltrationLiquid");
Place(new DeviceInputOutputCircuit(), "StructureIndustrialFiltration");
Place(new DeviceInputOutputCircuit(), "StructureIndustrialCombustor");
Place(new AreaPowerControl { IsCursor = true }, "StructureAreaPowerControl");
Place(new Transformer { Indestructable = true }, "StructureTransformer");
Place(new AreaPowerControl { DamageState = new() { Defend = true } }, "StructureAreaPowerControl");
Place(new Transformer { GridController = new() }, "StructureTransformer");
Place(new AirConditioner(), "StructureAirConditioner", new(1, 228, 1));
Place(new AreaPowerControl(), "StructureAreaPowerControl", TerrainShelterChecks.BuriedAt(1));
Place(new FiltrationMachine(), "StructureFiltration", new(1, 21, 5));
rooms[new WorldGrid(new Vector3(1, 21, 5))] = new();

NetworkManager.IsClient = true;
Sweep();
NetworkManager.IsClient = false;
WorldManager.CurrentWorldId = "Mars";
Sweep();
WorldManager.CurrentWorldId = TidePlugin.WorldId;
Sweep(0, 0.5f);
Check(destroyed.Count == 0, "clients, other worlds and early fronts are inert");
Sweep(0.5f, 1);
Check(destroyed.SequenceEqual(targets), "only exposed devices in the crest are removed once, in sweep order");
Check(pool.Contains(weatherStation) && weatherStation.DamageState.Total == 0, "exposed Weather Station survives the crest undamaged");
Check(pool.Contains(tideStation) && tideStation.DamageState.Total == 0, "exposed Tidal Weather Station survives the crest undamaged");
Check(pool.Contains(miningHub) && miningHub.DamageState.Total == 0, "Marvin's Mining Hub survives the crest undamaged");

var fromEast = Place(new Transformer(), "StructureTransformerMediumReversed", new(-1, 21, 1));
wave.Apply(Vector3.left, 0, 2, 18, 210, 360, 2);
Check(destroyed.Count == targets.Length + 1 && destroyed[^1] == fromEast, "reverse crest direction");

pool.Clear();
destroyed.Clear();
rooms[cell] = new();
var dry = Place(new AreaPowerControl(), "StructureAreaPowerControl", new(1.8f, 21, 1));
var wet = Place(new AreaPowerControl(), "StructureAreaPowerControlReversed", new(2.2f, 21, 1));
dry.Position = wet.Position = new(2, 21, 1);
dry.Rotation = new(Vector3.left);
wet.Rotation = new(Vector3.right);
var otherCell = new WorldGrid(wet.CenterPosition);
rooms[otherCell] = new();
var machine = Place(new AirConditioner(), "StructureAirConditioner", new(3, 21, 1));
var transformer = Place(new Transformer(), "StructureTransformerMedium", new(3, 21, 1));
var panel = Place(new SolarPanel(), "StructureSolarPanel", new(3, 20, 1));
var high = Place(new AreaPowerControl(), "StructureAreaPowerControl", new(3, 21.9f, 1));
var battery = Place(new Battery(), "StructureBattery", new(3, 21, 1));
TideRoomWater.Surface[cell] = 22; // Ordinary water, outside wave membership.
TideRoomWater.Held[otherCell] = 20; // The game has not yet filled the selected cells.
Sweep(0, 4);
Check(destroyed.Count == 0, "sealed rooms, unfilled holds and unrelated water stay safe");
TideRoomWater.Surface[otherCell] = 21.6f;
Cell.Crew = otherCell;
Sweep(4, 5);
Check(destroyed.Count == 0, "crew modules remain safe despite a stale flood selection");
Cell.Crew = null;
Sweep(5, 6);
Check(destroyed.SequenceEqual([wet, machine, transformer, panel]) && pool.SequenceEqual([dry, high, battery]),
    "late flooding reaches each family, sparing the adjacent dry APC, high mount and battery");
TideRoomWater.Held.Clear();
TideRoomWater.Surface[otherCell] = 22;
Sweep(6, 8);
Check(destroyed.Count == 4, "residual water after the wake causes no extra damage");

// Cross a dry turbine bay first. Then let the wave pour in sideways, one
// cell deep. The tall tower's stand and a lower turbine's head are exposed.
pool.Clear();
destroyed.Clear();
TideRoomWater.Surface.Clear();
rooms[new WorldGrid(new Vector3(3, 23, 1))] = new();
rooms[new WorldGrid(new Vector3(3, 19, 1))] = new();
var upright = Place(new WindTurbineGenerator(), "StructureUprightWindTurbine", new(3, 21, 1));
var tall = Place(new LargeWindTurbineGenerator { Rotor = new(3, 25, 1) }, "StructureWindTurbine", new(3, 23, 1));
tall.Position = new(3, 20, 1);
var lower = Place(new WindTurbineGenerator { Rotor = new(3, 21, 1) }, "StructureUprightWindTurbine", new(3, 19, 1));
var roof = Place(new LargeWindTurbineGenerator(), "StructureWindTurbine", new(3, 23, 1));
roof.Position = new(3, 22, 1);
var neighboring = Place(new WindTurbineGenerator(), "StructureUprightWindTurbine");
var protectedTurbine = Place(new WindTurbineGenerator(), "StructureUprightWindTurbine", new(3, 21, 1));
TideArrivalProtection.Ids.Add(protectedTurbine.ReferenceId);
var tidal = Place(new Structure(), "StructureMillerTideTidalTurbine", new(3, 21, 1));
var station = Place(new Structure(), "StructureWeatherStation", new(3, 21, 1));
var wetStation = Place(new Structure(), "StructureTidalWeatherStation", new(3, 21, 1));
var wetHub = Place(new Structure(), "StructureNaniteMiningHub", new(3, 21, 1));
TideRoomWater.Held[otherCell] = 20;
TideRoomWater.Surface[cell] = 22;
Sweep(0, 4);
Check(destroyed.Count == 0, "dry turbine bay and unrelated water survive the initial sweep");
TideRoomWater.Surface[otherCell] = 21.6f;
Cell.Crew = otherCell;
Sweep(4, 5);
Check(destroyed.Count == 0, "crew module still excludes delayed turbine damage");
Cell.Crew = null;
Sweep(5, 6);
Sweep(6, 7);
Check(destroyed.SequenceEqual([upright, tall, lower]),
    "side-entry wave destroys upright, tall stand and submerged rotor exactly once after the crest");
Check(wetHub.DamageState.Total == 0 && wetStation.DamageState.Total == 0 &&
    pool.SequenceEqual([roof, neighboring, protectedTurbine, tidal, station, wetStation, wetHub]),
    "dry roof, neighbor, arrival protection, tidal generator and weather station survive");
TideArrivalProtection.Ids.Clear();
TideRoomWater.Held.Clear();
Sweep(7, 8);
Check(destroyed.Count == 3, "ending arrival protection after the wake leaves residual water harmless");

pool.Clear();
destroyed.Clear();
rooms.Clear();
TideRoomWater.Surface.Clear();
WallSupportChecks.Run();
CladdingChecks.Run();
WaveDamageChecks.Run(Check);
LockerChecks.Run(Check);
ArrivalChecks.Run(Check);
PlayerShelterChecks.Run(Check);
wave = new WaveImpact();
T Vessel<T>(T item, string name, Vector3? at = null, float pressure = 500) where T : DynamicThing
{
    item.ReferenceId = ++id;
    item.PrefabName = name;
    item.ThingTransform.position = item.Position = item.CenterPosition = at ?? center;
    item.InternalAtmosphere.PressureGassesAndLiquids = pressure;
    pool.Add(item);
    return item;
}

var portable = Vessel(new DynamicGasCanister(), "DynamicGasTankAdvancedOxygen");
var fitted = Vessel(new GasCanisterWithDisplay(), "ItemGasCanisterSmart");
portable.GasCanisterSlot.Insert(fitted);
var dock = (TankConnector)Place(new TankConnector(), "StructurePortablesConnector");
dock.TankSlot.Insert(portable);
var rack = Place(new GasTankStorage(), "StructureGasTankStorage");
rack.Slots.Add(new(rack));
var mounted = Vessel(new GasCanister(), "ItemGasCanisterNitrogen");
rack.Slots[0].Insert(mounted);
var fixedTank = Place(new Structure(), "StructureTank");
DynamicThing[] filled =
[
    Vessel(new GasCanister(), "ItemGasCanisterOxygen"),
    Vessel(new GasCanisterWithDisplay(), "ItemGasCanisterSmart"),
    Vessel(new GasCanister(), "ItemGasCanisterWater"),
    Vessel(new GasCanisterWithDisplay(), "ItemLiquidCanisterSmart"),
    Vessel(new DynamicGasCanister(), "DynamicGasCanisterAir"),
    Vessel(new DynamicGasCanister(), "DynamicGasCanisterWater"),
    Vessel(new DynamicGasCanister(), "DynamicGasTankAdvanced"),
    Vessel(new DynamicGasCanister(), "DynamicMKIILiquidCanisterWater"),
    mounted, portable, fitted
];
var empty = Vessel(new DynamicGasCanister(), "DynamicMKIILiquidCanisterEmpty", new(1, 21, 3), 0);
var emptyHandheld = Vessel(new GasCanister(), "ItemGasCanisterEmpty", new(1, 21, 5), 0);
var worn = Vessel(new GasCanisterWithDisplay(), "ItemGasCanisterSmart");
var suit = new Item();
new Slot(new Human()).Insert(suit);
new Slot(suit).Insert(worn);
var held = Vessel(new GasCanister(), "ItemGasCanisterWater");
new Slot(new Human()).Insert(held);
var stored = Vessel(new DynamicGasCanister(), "DynamicGasCanisterAir");
new Slot(new Structure()).Insert(stored);
var buried = Vessel(new GasCanister(), "ItemGasCanisterFuel", TerrainShelterChecks.BuriedAt(1));
var above = Vessel(new DynamicGasCanister(), "DynamicGasTankAdvanced", new(1, 228, 1));
var crate = Vessel(new Container(), "DynamicCrate");
var tools = Vessel(new Item(), "ItemWrench");
new Slot(crate).Insert(tools);
crate.Slots.Add(tools.ParentSlot);

NetworkManager.IsClient = true;
Sweep();
NetworkManager.IsClient = false;
WorldManager.CurrentWorldId = "Mars";
Sweep();
WorldManager.CurrentWorldId = TidePlugin.WorldId;
Check(!filled.Any(t => t.Bursts > 0) && destroyed.Count == 0 && Explosion.EmptyEffects.Count == 0,
    "clients and other planets cannot rupture vessels or empty slots");
Sweep();
Check(filled.All(t => t.Bursts == 1 && t.Releases == 1) && !dock.TankSlot.Get() && !rack.Slots[0].Get() &&
    !portable.GasCanisterSlot.Get(), "normal and smart gas/liquid canisters, Mk I/II portables and mounted vessels burst once");
Check(destroyed.Contains(crate) && destroyed.Contains(tools) && tools.Bursts == 0,
    "ordinary loose cargo still uses the existing equipment sweep");
Check(new DynamicThing[] { worn, held, stored, buried, above }.All(t => t.Bursts == 0 && !t.IsBeingDestroyed) &&
    !fixedTank.IsBeingDestroyed && !dock.IsBeingDestroyed && !rack.IsBeingDestroyed,
    "player, storage, terrain, altitude, fixed tanks and the mounting hardware stay safe");
wave.FinishVesselRemoval();
Check(empty.IsBeingDestroyed && emptyHandheld.IsBeingDestroyed && empty.Releases + emptyHandheld.Releases == 0 &&
    Explosion.EmptyEffects.Count == 2 && Explosion.EmptyEffects.Contains(empty.CenterPosition) &&
    Explosion.EmptyEffects.Contains(emptyHandheld.CenterPosition), "empties pop without pressurized releases or collateral damage");
Check(!filled.Any(t => t.IsBeingDestroyed), "pressure releases finish before shell removal");
foreach (var vessel in filled) vessel.CompleteReset();
NetworkManager.IsClient = true;
wave.FinishVesselRemoval();
NetworkManager.IsClient = false;
WorldManager.CurrentWorldId = "Mars";
wave.FinishVesselRemoval();
WorldManager.CurrentWorldId = TidePlugin.WorldId;
Check(!filled.Any(t => t.IsBeingDestroyed), "pending shell removal stays host-only and local to the tide world");
wave.FinishVesselRemoval();
wave.FinishVesselRemoval();
Check(filled.All(t => t.IsBeingDestroyed && t.Releases == 1), "spent shells disappear once after native atmosphere reset");

pool.Clear();
destroyed.Clear();
rooms[cell] = rooms[otherCell] = new();
var dryMount = Vessel(new GasCanister(), "ItemGasCanisterFuel", new(1.9f, 21, 1));
var wetMount = Vessel(new GasCanisterWithDisplay(), "ItemGasCanisterSmart", new(2.1f, 21, 1));
new Slot(new GasTankStorage()).Insert(dryMount);
new Slot(new GasTankStorage()).Insert(wetMount);
// The native slot transforms are accurate even when cached centers are stale.
(dryMount.CenterPosition, wetMount.CenterPosition) = (wetMount.CenterPosition, dryMount.CenterPosition);
var flooded = Vessel(new DynamicGasCanister(), "DynamicMKIILiquidCanisterWater", new(3, 21, 1));
var higher = Vessel(new GasCanister(), "ItemGasCanisterOxygen", new(3, 21.9f, 1));
TideRoomWater.Held[otherCell] = 20;
TideRoomWater.Surface[cell] = 22;
Sweep(0, 4);
Check(pool.Cast<DynamicThing>().All(t => t.Bursts == 0), "sealed rooms and unflooded holds protect vessels");
TideRoomWater.Surface[otherCell] = 21.6f;
Sweep(4, 5);
Sweep(5, 6);
Check(wetMount.Bursts == 1 && flooded.Bursts == 1 && dryMount.Bursts == 0 && higher.Bursts == 0 &&
    dryMount.ParentSlot != null, "flooding reaches loose and mounted vessels once, using the right side of a shared wall");
wetMount.CompleteReset();
flooded.CompleteReset();
wave.FinishVesselRemoval();
TideRoomWater.Held.Clear();
TideRoomWater.Surface[otherCell] = 22;
Sweep(6, 8);
Check(pool.SequenceEqual([dryMount, higher]) && higher.Bursts == 0, "residual water after release leaves dry vessels intact");

pool.Clear();
destroyed.Clear();
rooms.Clear();
var otherRack = new GasTankStorage();
var otherDock = new TankConnector();
var nonTankSlot = Vessel(new DynamicGasCanister(), "DynamicGasCanisterAir");
new Slot(otherDock).Insert(nonTankSlot);
var stale = Vessel(new GasCanister(), "ItemGasCanisterNitrogen");
stale.ParentSlot = new Slot(otherRack);
var highVolume = Vessel(new GasCanister(), "ItemHighVolumeGasCanisterEmpty");
new Slot(otherRack).Insert(highVolume);
Vessel(new GasCanister { IsCursor = true }, "ItemGasCanisterEmpty");
Vessel(new DynamicGasCanister { Indestructable = true }, "DynamicGasTankAdvanced");
Vessel(new GasCanister { DamageState = new() { Defend = true } }, "ItemGasCanisterFuel");
Vessel(new DynamicGasCanister { GridController = new() }, "DynamicGasTankAdvanced");
Vessel(new DynamicGasCanister { IsBeingDragged = true }, "DynamicGasCanisterOxygen");
Vessel(new GasCanister { IsBroken = true }, "ItemGasCanisterOxygen");
Vessel(new GasCanister(), "ItemGasCanisterWater").InternalAtmosphere.BeingDestroyed = true;
Cell.Crew = new WorldGrid(new Vector3(1, 21, 7));
Vessel(new GasCanisterWithDisplay(), "ItemGasCanisterSmart", new(1, 21, 7));
Sweep();
Cell.Crew = null;
Check(pool.Cast<DynamicThing>().All(t => t.Bursts == 0) && destroyed.Count == 0,
    "wrong and stale slots, high-volume rack, protected, dragged, off-grid and crew vessels are excluded");

pool.Clear();
var spent = Vessel(new DynamicGasCanister(), "DynamicGasTankAdvanced");
spent.OnDamageDestroyed();
Sweep();
wave.FinishVesselRemoval();
Check(spent.Bursts == 1 && spent.Releases == 1 && !spent.IsBeingDestroyed,
    "the wave leaves a portable tank already rupturing from another impact to the native handler");

var reverseTank = Vessel(new DynamicGasCanister(), "DynamicGasTankAdvanced", new(-1, 21, 1));
wave.Apply(Vector3.left, 0, 1, 18, 210, 360, 2);
wave.Apply(Vector3.left, 1, 2, 18, 210, 360, 2);
Check(reverseTank.Bursts == 1, "reverse crest touches a tank once at a shared sweep boundary");

pool.Clear();
destroyed.Clear();
rooms.Clear();
TideRoomWater.Surface.Clear();
wave = new WaveImpact();
var bag = Vessel(new Assets.Scripts.DynamicBodyBag(), "DynamicBodyBag");
var linked = Vessel(new Assets.Scripts.DynamicBodyBag { PlayerHasRespawned = false }, "DynamicBodyBag");
var brain = Vessel(new Item(), "ItemOrganBrain");
linked.Slots.Add(new(linked));
linked.Slots[0].Insert(brain);
var carton = Vessel(new CardboardBox(), "CardboardBoxLarge");
var smallBox = Vessel(new CardboardBox(), "CardboardBox");
var contents = Vessel(new Item(), "ItemCableCoil");
carton.Slots.Add(new(carton));
carton.Slots[0].Insert(smallBox);
smallBox.Slots.Add(new(smallBox));
smallBox.Slots[0].Insert(contents);
var crateMount = (CrateMount)Place(new CrateMount(), "StructureCrateMount");
var mkII = Vessel(new Container(), "CrateMkII");
crateMount.ContainerSlot.Insert(mkII);
mkII.CenterPosition = new(900, 400, 20);
var heldBox = Vessel(new CardboardBox(), "ItemEmergencySuppliesBox");
new Slot(new Human()).Insert(heldBox);
var shelved = Vessel(new CardboardBox(), "CardboardBox");
new Slot(new Structure()).Insert(shelved);
var spare = Vessel(new Container(), "DynamicCrate");
spare.ParentSlot = new(crateMount);
var distantBag = Vessel(new Assets.Scripts.DynamicBodyBag { GridController = new() }, "DynamicBodyBag");
var overhead = Vessel(new CardboardBox(), "CardboardBox", new(1, 228, 1));
NetworkManager.IsClient = true;
Sweep();
NetworkManager.IsClient = false;
Check(destroyed.Count == 0, "clients cannot destroy boxes or bags");
Sweep();
Check(bag.IsBeingDestroyed && mkII.IsBeingDestroyed && !crateMount.ContainerSlot.Get() && !crateMount.IsBeingDestroyed &&
    destroyed.IndexOf(contents) >= 0 && destroyed.IndexOf(contents) < destroyed.IndexOf(smallBox) &&
    destroyed.IndexOf(smallBox) < destroyed.IndexOf(carton), "bags, cartons and nested cargo wash away, including a mounted Mk II crate");
Check(!heldBox.IsBeingDestroyed && !shelved.IsBeingDestroyed && !spare.IsBeingDestroyed && !distantBag.IsBeingDestroyed &&
    !overhead.IsBeingDestroyed, "inventories, stale mounts, off-world bags and boxes above the crest stay safe");
wave.FinishBodyBagRemoval();
Check(!linked.IsBeingDestroyed && !brain.IsBeingDestroyed, "a pending respawn survives an exposed bag hit");
linked.PlayerHasRespawned = true;
NetworkManager.IsClient = true;
wave.FinishBodyBagRemoval();
NetworkManager.IsClient = false;
Check(!linked.IsBeingDestroyed, "only the host may finish a deferred bag removal");
wave.FinishBodyBagRemoval();
wave.FinishBodyBagRemoval();
Check(linked.IsBeingDestroyed && brain.IsBeingDestroyed && destroyed.Count == 7,
    "after respawn the bag is removed once without waiting for another wave");

pool.Clear();
destroyed.Clear();
rooms[cell] = new();
var dryBox = Vessel(new CardboardBox(), "CardboardBoxLarge", new(1, 21.8f, 1));
var wetBox = Vessel(new CardboardBox(), "CardboardBox");
var shelteredBag = Vessel(new Assets.Scripts.DynamicBodyBag(), "DynamicBodyBag");
var reverseCrate = Vessel(new Container(), "DynamicCrate", new(-1, 21, 1));
Sweep();
Check(destroyed.Count == 0, "sealed room protects boxes and bags");
TideRoomWater.Held[cell] = 20;
TideRoomWater.Surface[cell] = 21.4f;
Sweep(2, 3);
Check(wetBox.IsBeingDestroyed && shelteredBag.IsBeingDestroyed && !dryBox.IsBeingDestroyed,
    "a later wave flood destroys only the boxes and bags that the water reaches");
TideRoomWater.Held.Clear();
TideRoomWater.Surface.Clear();
wave.Apply(Vector3.left, 0, 1, 18, 210, 360, 2);
Check(reverseCrate.IsBeingDestroyed, "a westward surface crossing also sweeps away unmounted crates");

pool.Clear();
destroyed.Clear();
rooms.Clear();
wave = new WaveImpact();
LandingPadCenter Pad(Vector3? location = null) =>
    (LandingPadCenter)Place(new LandingPadCenter(), "Landingpad_CenterPiece01", location);
var outdoor = Pad();
var visitor = outdoor.Visit(new(1.9f, 23, 1));
var trade = outdoor.CurrentTradingContact;
var deck = Place(new LandingPadTile(), "Landingpad_StraightPiece01");
var largeCenter = Place(new LandingPadCenter(), "Landingpad_2x2CenterPiece01");
var pump = Place(new LandingPadGas(), "Landingpad_GasConnectorInwardPiece");
// All five builds from Kit (Landing Pad Runway) sit in the same exposed slice.
Structure[] runway =
[
    Place(new LandingPadTaxiThreshold(), "Landingpad_ThreshholdPiece"),
    Place(new LandingPadTaxiTile(), "Landingpad_TaxiPieceStraight"),
    Place(new LandingPadTaxiTile(), "Landingpad_TaxiPieceHold"),
    Place(new LandingPadTaxiTile(), "Landingpad_TaxiPieceCorner"),
    Place(new Trading.Waypoints.Waypoint(), "StructureTraderWaypoint")
];
Place(new Structure(), "StructureLaunchMount");
Place(new Structure(), "StructureShuttleLandingPad");
Place(new Structure(), "Landingpad_Decorative");
Vessel(new DynamicShuttleStandIn(), "ShuttlecraftMk3");
Place(new LandingPadTile { IsCursor = true }, "Landingpad_BlankPiece");
Place(new LandingPadTile { Indestructable = true }, "Landingpad_BlankPiece");
Place(new LandingPadTile { DamageState = new() { Indestructable = true } }, "Landingpad_BlankPiece");
Place(new LandingPadTile { DamageState = new() { Defend = true } }, "Landingpad_ArrowPiece");
Place(new LandingPadTile { GridController = new() }, "Landingpad_CrossPiece");
var highPad = Pad(new(1, 228, 1));
var highVisitor = highPad.Visit(new(1, 231, 1));
CommsTerminal.CurrentContact = trade;
TraderCanvas.Instance.IsVisible = true;
NetworkManager.IsClient = true;
Sweep();
NetworkManager.IsClient = false;
WorldManager.CurrentWorldId = "Mars";
Sweep();
WorldManager.CurrentWorldId = TidePlugin.WorldId;
Sweep(0, 0.9f);
WaveImpact.CloseEndedTrade();
Check(trade.CurrentlyTrading && TraderCanvas.Instance.IsVisible && destroyed.Count == 0,
    "a client, another world or an early crest cannot interrupt trade");
Sweep(0.9f, 1);
Sweep(1, 2);
WaveImpact.CloseEndedTrade();
Check(destroyed.SequenceEqual([outdoor, deck, largeCenter, pump]) && !highVisitor.IsBeingDestroyed,
    "both exposed trade pad centers, regular deck and services respect protected builds and crest height");
Check(runway.All(piece => pool.Contains(piece) && !piece.IsBeingDestroyed),
    "runway threshold, all three taxi tiles and trader waypoint survive the loss of the pad");
Check(visitor.IsBeingDestroyed && outdoor.Removals == 1 && !trade.CurrentlyTrading &&
      trade.ConnectedPad == null && !TraderCanvas.Instance.IsVisible,
    "offset landed shuttle cleared before pad, trade released and window closed");

pool.Clear();
destroyed.Clear();
wave.BeginWave();
var hangar = Pad();
hangar.CenterPosition = new(1, 19.99f, 1);
var sheltered = hangar.Visit(new(1, 23, 1));
rooms[cell] = rooms[new(sheltered.Position)] = new();
Sweep();
Check(!sheltered.IsBeingDestroyed && hangar.CurrentTradingContact.CurrentlyTrading && destroyed.Count == 0,
    "closed hangar protects both the thin pad deck and the visitor");
wave.BeginWave();
TideWindAirflow.DoorOpen = true;
Sweep();
TideWindAirflow.DoorOpen = false;
Check(sheltered.IsBeingDestroyed && destroyed.SequenceEqual([hangar]), "an open hangar lets the wave through");

wave.BeginWave();
var movingPad = Pad();
movingPad.Mode = (int)ContactStatus.Moving;
var moving = movingPad.Visit(new(5, 25, 1));
moving.AnimationHandler.WaitingForAnimation = true;
Sweep(0, 1);
moving.ShuttleCenter.position = new(-1, 25, 1);
Sweep(1, 2);
Check(moving.IsBeingDestroyed && !movingPad.IsBeingDestroyed && movingPad.CurrentTradingContact == null,
    "a visiting ship crossing the wave between samples is lost even if its pad is indoors");
movingPad.IsTraderReady = true;
wave.FinishTradePadRemoval();
Check(!movingPad.IsTraderReady, "late animation cannot leave a pilot on an empty pad");

wave.BeginWave();
var called = movingPad.Visit(new(-1, 25, 1));
var reassigned = movingPad.CurrentTradingContact;
var otherPad = Pad(new(21, 21, 1));
reassigned.ConnectedPad = otherPad;
called.ShuttleCenter = null;
wave.Apply(Vector3.left, 0, 1, 18, 210, 360, 2);
Check(called.IsBeingDestroyed && reassigned.CurrentlyTrading && reassigned.ConnectedPad == otherPad,
    "reverse sweep with no center transform preserves a later booking at a different pad");

pool.Clear();
rooms.Clear();
destroyed.Clear();
wave.BeginWave();
NetworkManager.IsServer = true;
NetworkBase.Clients.Add(new() { state = ClientState.Ready });
var netPad = Pad();
var netShuttle = netPad.Visit(center);
var pending = Pad();
pending.Visit(center);
Sweep();
wave.FinishTradePadRemoval();
Check(netShuttle.IsBeingDestroyed && destroyed.Count == 0, "remote clients can see the shuttle loss before pad teardown");
netPad.NetworkUpdateFlags = 0;
wave.FinishTradePadRemoval();
Check(destroyed.SequenceEqual([netPad]), "native delta releases the struck pad");
Time.unscaledTime += 1.1f;
wave.FinishTradePadRemoval();
wave.FinishTradePadRemoval();
Check(destroyed.SequenceEqual([netPad, pending]), "a stalled native delta cannot permanently save the pad");

NetworkBase.Clients.Clear();
NetworkManager.IsServer = false;
pool.Clear();
destroyed.Clear();
rooms.Clear();
wave.BeginWave();
var support = (RocketTower)Place(new RocketTower(), "StructureRocketTower", new(1, 19, 1));
GridController.World.Supports[new WorldGrid(support.Position)] = support;
var towerBridge = (AccessBridge)Place(new AccessBridge(), "StructureAccessBridge", new(1, 19, 2));
var towerStairs = Place(new Stairs { GridBounds = new(new Grid3(0, 0, -40)) },
    "StructureStairwellFrontLeft", new(1, 21, 5));
var officeStairs = Place(new Stairs { GridBounds = new(new Grid3(0, 0, 0)) },
    "StructureStairwellFrontLeft", new(1, 21, 15));
var officeBridge = Place(new AccessBridge(), "StructureAccessBridge", new(1, 21, 16));
var pipe = Place(new Fitting(), "StructurePipe");
var console = Place(new Computer(), "StructureConsole");
var board = Vessel(new RocketMotherboard(), "MotherboardRockets", new(90, 90, 90));
new Slot(console).Insert(board);
var spareBoard = Vessel(new RocketMotherboard(), "MotherboardRockets");
new Slot(new Human()).Insert(spareBoard);
Thing[] exposedHardware =
[
    support, towerBridge, towerStairs, board,
    Place(new Engine(), "StructurePressureFedLiquidEngineHeavy"),
    Place(new Fitting(true), "StructureCapsuleTankGas"),
    Place(new Fitting(true), "StructureBatteryMedium"),
    Place(new Umbilical(), "StructurePowerUmbilicalMale"),
    Place(new RocketCrewUmbilicalDoor(), "StructureCrewUmbilicalDoor"),
    Place(new RocketManufactory(), "StructureRocketManufactory"),
    Place(new RocketDataLink(), "StructureLogicRocketUplinkCompact"),
    Place(new Cable(), "StructureCrewModuleCableConnectorB"),
    Place(new Structure(), "StructureRocketEngineSmall"),
    Place(new LaunchMount(), "StructureLaunchMountOrbital"),
    Place(new Hull(), "StructureFairingTypeA1"),
    Vessel(new Item(), "ItemKitRocketBattery"),
    Vessel(new RocketPayload(), "DynamicOrbitalLaunchMountPayload")
];
NetworkManager.IsClient = true;
Sweep();
NetworkManager.IsClient = false;
WorldManager.CurrentWorldId = "Mars";
Sweep();
WorldManager.CurrentWorldId = TidePlugin.WorldId;
Check(destroyed.Count == 0 && board.ParentSlot != null, "clients and unrelated worlds leave rocket hardware intact");
Sweep();
Check(destroyed.SequenceEqual(exposedHardware) && pool.SequenceEqual([officeStairs, officeBridge, pipe, console, spareBoard]) &&
    board.ParentSlot == null, "only dedicated rocket hardware, mounted controls, loose kits and launch access are lost");
GridController.World.Supports.Clear();

pool.Clear();
destroyed.Clear();
wave.BeginWave();
var mount = (LaunchMount)Place(new LaunchMount(), "StructureLaunchMount");
var craft = new RocketNetwork();
craft.Rocket.SetCurrentNode(mount.SpaceMapNode);
var frame = (Hull)Place(new Hull { RocketNetwork = craft }, "StructureEngineMountTypeA2");
var top = (Hull)Place(new Hull { RocketNetwork = craft }, "StructureFairingTypeA2", new(1, 230, 1));
var chair = (CrewModuleChair)Place(new CrewModuleChair { RocketNetwork = craft }, "StructureCrewModuleChair");
var plumbing = (Fitting)Place(new Fitting { RocketNetwork = craft }, "StructurePipe", new(4, 25, 1));
craft.StructureList.AddRange([frame, top]);
craft.Internals.AddRange([chair, plumbing]);
var pilot = new Human();
chair.Slots.Add(new(chair));
chair.Slots[0].Insert(pilot);
rooms[cell] = new();
rooms[new WorldGrid(plumbing.Position)] = new();
Sweep();
Check(destroyed.Count == 0 && pilot.ParentSlot != null && craft.Rocket.CurrentNode == mount.SpaceMapNode,
    "sealed hangar keeps mount, connected rocket and seated crew safe");
TideWindAirflow.DoorOpen = true;
Sweep();
TideWindAirflow.DoorOpen = false;
Check(craft.IsDeregistered && destroyed.SequenceEqual([mount, chair, plumbing, frame, top]) &&
    pilot.ParentSlot == null && !pilot.IsBeingDestroyed && pilot.DamageState.Total == 0,
    "one exposed section removes the entire assembly once and exits the pilot before native teardown");

pool.Clear();
destroyed.Clear();
rooms.Clear();
wave.BeginWave();
var occupied = new RocketNetwork();
var blockedSeat = (CrewModuleChair)Place(new CrewModuleChair { RocketNetwork = occupied, Blocked = true },
    "StructureCrewModuleChair");
occupied.Internals.Add(blockedSeat);
blockedSeat.Slots.Add(new(blockedSeat));
blockedSeat.Slots[0].Insert(pilot);
Sweep();
Check(!occupied.IsDeregistered && pilot.ParentSlot != null && destroyed.Count == 0,
    "a failed seat exit cannot trigger native occupant damage");
blockedSeat.Blocked = false;
blockedSeat.AttachedPassenger = new Human();
Sweep();
Check(!occupied.IsDeregistered && pilot.ParentSlot == null && destroyed.Count == 0,
    "nested passengers cannot be recursively deleted with their parent");

pool.Clear();
destroyed.Clear();
rooms.Clear();
wave.BeginWave();
var detachedMount = (LaunchMount)Place(new LaunchMount(), "StructureLaunchMount");
var dryCraft = new RocketNetwork();
dryCraft.Rocket.SetCurrentNode(detachedMount.SpaceMapNode);
var dryHull = (Hull)Place(new Hull { RocketNetwork = dryCraft }, "StructureFuselageTypeD4", new(1, 228, 1));
dryCraft.StructureList.Add(dryHull);
var orbit = new RocketNetwork(RocketState.InSpace);
var parked = (Hull)Place(new Hull { RocketNetwork = orbit }, "StructureFuselageTypeC1");
orbit.StructureList.Add(parked);
var orbitRack = (GasTankStorage)Place(new GasTankStorage { RocketNetwork = orbit }, "StructureGasTankStorage");
orbit.Internals.Add(orbitRack);
var orbitTank = Vessel(new GasCanister(), "ItemGasCanisterOxygen");
new Slot(orbitRack).Insert(orbitTank);
var flight = new RocketNetwork(RocketState.Launching);
flight.Rocket.SetCurrentNode(detachedMount.SpaceMapNode);
var flying = (Hull)Place(new Hull { RocketNetwork = flight }, "StructureFuselageTypeA1");
flying.ThingTransform.position = new(1, 250, 1);
flight.StructureList.Add(flying);
Sweep();
Check(destroyed.SequenceEqual([detachedMount]) && dryCraft.Rocket.CurrentNode == null &&
    flight.Rocket.CurrentNode == detachedMount.SpaceMapNode && !orbit.IsDeregistered && orbitTank.Bursts == 0,
    "mount loss cannot explode a ship above the crest, a launch in progress or an orbital craft");
wave.BeginWave();
flight.Rocket.RocketState = RocketState.Landing;
flying.ThingTransform.position = new(-1, 100, 1);
wave.Apply(Vector3.left, 0, 2, 18, 210, 360, 2);
Check(destroyed.SequenceEqual([detachedMount, flying]) && flight.IsDeregistered,
    "the reverse sweep uses a descending rocket's live position");
Rocket.AllRockets.Clear();

var wash = new WaveImpact();
var soilGrid = new WorldGrid(new Vector3(103f, 27f, -11f));
var soilSample = new Vector3Int(102, 25, -12);
TerrainSystem.VoxelTerrain.Density.Add(soilSample, 255);
var drySoil = AtmosphericsController.World.Cells[soilGrid] = new Atmosphere { Volume = new(8000d) };
Check(wash.CheckWashIn(soilGrid) && drySoil.LastAdded == null,
    "a breach over soil finishes without queuing fresh wash-in water");
TerrainSystem.VoxelTerrain.Density.Remove(soilSample);
foreach (int y in new[] { 17, 19 })
{
    var ground = new WorldGrid(new Vector3(103f, y, -11f));
    var sample = new Vector3Int(102, y - 2, -12);
    TerrainSystem.VoxelTerrain.Density.Add(sample, 255);
    rooms[ground] = new();
    Check(TideSoil.Touches(GridController.World, ground) &&
        TideSoil.Absorbs(GridController.World, ground) == (y == 19),
        $"a registered room absorbs water on exposed soil only at or above sea level (floor at {y - 1} m)");
    rooms.Remove(ground);
    Check(TideSoil.Absorbs(GridController.World, ground),
        $"the same soil absorbs water outdoors (floor at {y - 1} m)");
    TerrainSystem.VoxelTerrain.Density.Remove(sample);
}
foreach (double kelvin in new[] { 283.15d, 423.15d })
{
    PlanetaryAtmosphereSimulation.AggregateTemperature = new(kelvin);
    var grid = new WorldGrid(new Vector3(101f, 3f, (float)kelvin));
    var atmosphere = AtmosphericsController.World.Cells[grid] = new Atmosphere { Volume = new(8000d) };
    Check(wash.CheckWashIn(grid) && atmosphere.LastAdded is { } water &&
        Math.Abs(water.Water.Amount.Value - 16d / 9d) < 1e-8 &&
        Math.Abs(water.PollutedWater.Amount.Value - 1584d / 9d) < 1e-8 &&
        Math.Abs(water.TotalEnergy / water.HeatCapacity - kelvin) < 1e-8,
        $"breach wash-in adds 1,600 litres at the current {kelvin} K during the same wave");
}

TerrainShelterChecks.Run(Check);
BuriedEquipmentChecks.Run(Check);
MountShelterChecks.Run(Check);
RollCoverChecks.Run(Check);

internal class DynamicShuttleStandIn : DynamicThing;
