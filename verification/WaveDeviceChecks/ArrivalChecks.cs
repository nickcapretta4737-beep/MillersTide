using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Clothing.Suits;
using Assets.Scripts.Objects.Items;
using MillersTide;
using UnityEngine;

internal static class ArrivalChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var pool = OcclusionManager.AllThings.Items;
        var safe = TideArrivalProtection.Ids;
        var notices = new List<Human>();
        var wave = new WaveImpact((player, _, _, _) => notices.Add(player));
        var center = new Vector3(1, 21, 1);
        long id = 8_000_000_000;
        T Place<T>(T thing, bool protect = false, Thing parent = null) where T : Thing
        {
            thing.ReferenceId = ++id;
            thing.CenterPosition = thing.Position = thing.ThingTransform.position = center;
            pool.Add(thing);
            if (protect)
                safe.Add(thing.ReferenceId);
            if (parent != null && thing is DynamicThing child)
            {
                var slot = new Slot(parent);
                parent.Slots.Add(slot);
                slot.Insert(child);
            }
            return thing;
        }
        Human Guest(bool protect, Thing capsule = null) =>
            Place(new Human { OrganBrain = new() { IsOnline = true } }, protect, capsule);
        void Sweep(float start = 0, float end = 2) => wave.Apply(Vector3.right, start, end, 18, 210, 360, 2);
        void Reset()
        {
            wave.BeginWave();
            safe.Clear();
            notices.Clear();
            pool.Clear();
            OnServer.Destroyed.Clear();
            TideRoomWater.Surface.Clear();
            TideRoomWater.Held.Clear();
            GridController.World.RoomController.Sealed.Clear();
        }

        Reset();
        var host = Place(new Human { IsLocalPlayer = true }, true);
        var guest = Guest(true);
        var worn = Place(new HardSuit(), false, guest);
        guest.SuitSlot = worn.ParentSlot;
        var veteran = Guest(false);
        var borrowed = Place(new HardSuit(), true, veteran);
        veteran.SuitSlot = borrowed.ParentSlot;
        NetworkManager.IsClient = true;
        Sweep();
        NetworkManager.IsClient = false;
        check(notices.Count == 0 && veteran.DamageState.Total == 0, "clients never decide player wave hits");
        Sweep();
        var late = Guest(true);
        Sweep(2, 3);
        var state = wave.CaptureState();
        check(notices.SequenceEqual([veteran]) && veteran.DamageState.Total > 0 &&
            new Thing[] { host, guest, late, worn, borrowed }.All(t => t.DamageState.Total == 0) &&
            worn.LeakRatio == 0 && borrowed.LeakRatio == 0 && state.PlayerSeenIds.Contains(late.ReferenceId) &&
            state.PlayerHitIds.SequenceEqual([veteran.ReferenceId]),
            "host, guest, wake arrival and borrowed starter suit stay safe while a nearby veteran takes a hit");
        safe.Clear();
        wave.RestoreState(state);
        Sweep(3, 4);
        check(notices.Count == 1, "expiry and reload during the same wake do not replay a protected crossing");
        wave.BeginWave();
        Sweep();
        check(notices.Count == 5 && worn.DamageState.Total > 0 && worn.LeakRatio > 0 &&
            host.DamageState.Total > 0 && guest.DamageState.Total > 0 && late.DamageState.Total > 0,
            "a new crest after expiry resumes throws, player damage, suit wear and leaks");

        Reset();
        var capsule = Place(new LanderCapsule(), true);
        var door = Place(new LanderCapsuleDoor(), true);
        var lander = Place(new Lander(), true);
        var packed = Place(new Container(), false, lander);
        var crate = Place(new Container(), true);
        var tool = Place(new Item(), true);
        var untaggedPod = Place(new LanderCapsule());
        var passenger = Guest(true, untaggedPod);
        var otherLander = Place(new Lander());
        Sweep();
        check(OnServer.Destroyed.SequenceEqual([otherLander]) && notices.Count == 0 &&
            passenger.ParentSlot?.Parent == untaggedPod && packed.ParentSlot?.Parent == lander,
            "direct crest preserves a new drop and cannot eject a protected passenger from another pod");
        safe.Clear();
        wave.BeginWave();
        Sweep();
        check(new Thing[] { capsule, door, lander, packed, crate, tool, untaggedPod }.All(t => t.IsBeingDestroyed) &&
            passenger.ParentSlot == null && notices.SequenceEqual([passenger]) && passenger.DamageState.Total > 0,
            "expired drops are removed and a capsule passenger is ejected and hit once");

        Reset();
        var box = Place(new Container());
        var inner = Place(new CardboardBox(), false, box);
        var kit = Place(new CardboardBox(), true, inner);
        var cargo = Place(new Item(), false, kit);
        var sibling = Place(new Item(), false, inner);
        var loose = Place(new Item());
        var stuck = Place(new Container());
        var jammed = Place(new Item(), true, stuck);
        jammed.ParentSlot.Blocked = true;
        var stale = Place(new Container());
        var hand = Place(new Human());
        var held = Place(new Item(), true, hand);
        stale.Slots.Add(held.ParentSlot);
        Sweep();
        check(box.IsBeingDestroyed && inner.IsBeingDestroyed && sibling.IsBeingDestroyed && loose.IsBeingDestroyed &&
            !kit.IsBeingDestroyed && kit.ParentSlot == null && kit.ThingTransform.parent == null &&
            cargo.ParentSlot?.Parent == kit && !cargo.IsBeingDestroyed,
            "mixed crates spill only the protected subtree before removing unrelated contents");
        check(!stuck.IsBeingDestroyed && !jammed.IsBeingDestroyed && jammed.ParentSlot?.Parent == stuck &&
            !stale.IsBeingDestroyed && !held.IsBeingDestroyed && held.ParentSlot?.Parent == hand,
            "a rejected transfer or stale slot cannot destroy or steal protected inventory");

        Reset();
        var savedTank = Place(new DynamicGasCanister(), true);
        var tank = Place(new DynamicGasCanister());
        var fitted = Place(new GasCanister(), true);
        tank.GasCanisterSlot.Insert(fitted);
        var looseBottle = Place(new GasCanister(), true);
        var jammedTank = Place(new DynamicGasCanister());
        var stuckBottle = Place(new GasCanister(), true);
        jammedTank.GasCanisterSlot.Insert(stuckBottle);
        jammedTank.GasCanisterSlot.Blocked = true;
        foreach (var vessel in new DynamicThing[] { savedTank, tank, fitted, looseBottle, jammedTank, stuckBottle })
            vessel.InternalAtmosphere.PressureGassesAndLiquids = 500;
        Sweep();
        check(tank.Bursts == 1 && savedTank.Bursts == 0 && fitted.Bursts == 0 && fitted.ParentSlot == null &&
            looseBottle.Bursts == 0 && stuckBottle.Bursts == 0 && jammedTank.Bursts == 0,
            "protected vessels avoid rupture and a removable starter canister does not shield its tank");
        tank.CompleteReset();
        wave.FinishVesselRemoval();
        check(OnServer.Destroyed.SequenceEqual([tank]) && pool.Contains(fitted), "delayed tank teardown preserves the released canister");

        Reset();
        var cell = new WorldGrid(center);
        GridController.World.RoomController.Sealed[cell] = new();
        TideRoomWater.Held[cell] = 20;
        TideRoomWater.Surface[cell] = 22;
        var savedTool = Place(new Item(), true);
        var otherTool = Place(new Item());
        Autolathe Printer(bool protect) => Place(new Autolathe
        {
            PrefabName = "StructureAutolathe", BuildStates = [new()], RepairTools = new(),
            IsStructureCompleted = true, GridBounds = new() { _gridsSmall = [default] }
        }, protect);
        var starter = Printer(true);
        var otherPrinter = Printer(false);
        GridController.World.Devices[cell.Value] = new(starter, otherPrinter);
        Sweep(2, 3);
        check(!savedTool.IsBeingDestroyed && otherTool.IsBeingDestroyed &&
            starter.DamageState.Total == 0 && otherPrinter.DamageState.Total == 25 &&
            ((long[])wave.CaptureState().FloodDamagedPrinterIds).SequenceEqual([otherPrinter.ReferenceId]),
            "late wave flooding skips only the protected floor item and starter printer");
        GridController.World.Devices.Clear();
        Reset();
    }
}
