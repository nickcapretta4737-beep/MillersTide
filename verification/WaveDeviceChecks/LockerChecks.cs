using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Structures;
using MillersTide;
using Networks;
using Objects.Rockets;
using UnityEngine;

internal static class LockerChecks
{
    private sealed class SuitLocker : ElectricalInputOutput, IRocketInternals
    {
        public bool StrictlyInternal => false;
        public RocketNetwork RocketNetwork { get; set; }
    }

    internal static void Run(Action<bool, string> check)
    {
        var wave = new WaveImpact();
        var pool = OcclusionManager.AllThings.Items;
        var destroyed = OnServer.Destroyed;
        var rooms = GridController.World.RoomController.Sealed;
        var center = new Vector3(1, 21, 1);
        long id = 4_294_967_300L;
        T Place<T>(T thing, string prefab, Vector3? position = null) where T : Thing
        {
            thing.ReferenceId = ++id;
            thing.PrefabName = prefab;
            thing.ThingTransform.position = thing.CenterPosition = thing.Position = position ?? center;
            pool.Add(thing);
            return thing;
        }
        T Store<T>(Thing parent, T item, string prefab) where T : DynamicThing
        {
            Place(item, prefab, parent.CenterPosition);
            var slot = new Slot(parent);
            parent.Slots.Add(slot);
            slot.Insert(item);
            return item;
        }
        void Sweep(float start, float end) => wave.Apply(Vector3.right, start, end, 18, 210, 360, 1);
        void Reset()
        {
            pool.Clear();
            destroyed.Clear();
            rooms.Clear();
            TideRoomWater.Surface.Clear();
            TideRoomWater.Held.Clear();
            TideDiveRuins.SiteLocker = null;
            wave.BeginWave();
        }

        Reset();
        var locker = Place(new Locker { DestroyChildrenOnDead = true }, "StructureStorageLocker");
        var wrench = Store(locker, new Item(), "ItemWrench");
        locker.Slots.Add(new(locker)); // Leave a gap between occupied slots.
        var box = Store(locker, new CardboardBox(), "CardboardBox");
        var cable = Store(box, new Item(), "ItemCableCoil");
        var tank = Store(locker, new GasCanisterWithDisplay(), "ItemGasCanisterSmart");
        tank.InternalAtmosphere.PressureGassesAndLiquids = 850;
        DynamicThing[] drops = [wrench, box, tank];
        bool Intact() => drops.All(item => item.ParentSlot == null && item.ThingTransform.parent == null &&
            !item.IsBeingDestroyed && pool.Contains(item)) && cable.ParentSlot?.Parent == box &&
            box.Slots[0].Get() == cable && !cable.IsBeingDestroyed && pool.Contains(cable) &&
            tank.Bursts == 0 && tank.InternalAtmosphere.PressureGassesAndLiquids == 850;
        NetworkManager.IsClient = true;
        Sweep(0, 2);
        NetworkManager.IsClient = false;
        WorldManager.CurrentWorldId = "Mars";
        Sweep(0, 2);
        WorldManager.CurrentWorldId = TidePlugin.WorldId;
        Sweep(0, 0.9f);
        check(destroyed.Count == 0 && drops.All(item => item.ParentSlot?.Parent == locker),
            "clients, other worlds and early fronts leave lockers full");
        Sweep(0.9f, 1);
        check(destroyed.SequenceEqual([locker]) && !locker.DestroyChildrenOnDead && Intact(),
            "locker drops the original tool, packed box and charged canister before teardown");

        // A drop can move ahead of the advancing crest. Loose items of the same type remain vulnerable.
        var ahead = new Vector3(1.5f, 21, 1);
        foreach (var item in drops)
            item.ThingTransform.position = item.CenterPosition = item.Position = ahead;
        var loose = Place(new Item(), "ItemWrench", ahead);
        Sweep(1, 1.5f);
        check(destroyed.SequenceEqual([locker, loose]) && Intact(),
            "the same crest spares only the dropped inventory when it catches up");
        var state = wave.CaptureState();
        wave = new WaveImpact();
        wave.RestoreState(state);
        foreach (var item in drops)
            item.ThingTransform.position = item.CenterPosition = item.Position = new(2, 21, 1);
        Sweep(1.5f, 2);
        check(drops.All(item => state.LockerDropIds.Contains(item.ReferenceId)) && Intact(),
            "mid-wave save and restore keeps dropped items and their contents safe");
        wave.BeginWave();
        wave.Apply(Vector3.left, -3, 0, 18, 210, 360, 2);
        check(wrench.IsBeingDestroyed && box.IsBeingDestroyed && cable.IsBeingDestroyed &&
            tank.Bursts == 1 && tank.Releases == 1, "the next crest sweeps loose drops and ruptures the canister normally");
        tank.CompleteReset();
        wave.FinishVesselRemoval();

        Reset();
        var suitLocker = Place(new SuitLocker(), "StructureSuitStorageLocker", new(-1, 21, 1));
        var suit = Store(suitLocker, new Item(), "ItemSpaceSuit");
        var oxygen = Store(suit, new GasCanister(), "ItemGasCanisterOxygen");
        var empty = Place(new Locker(), "StructureShortLocker", new(-1.5f, 21, 1));
        Place(new Locker { GridController = new() }, "StructureStorageLocker", new(-1, 21, 3));
        Place(new Locker { IsCursor = true }, "StructureStorageLocker", new(-1, 21, 5));
        Place(new Locker { Indestructable = true }, "StructureShortLocker", new(-1, 21, 7));
        Place(new Locker { DamageState = new() { Defend = true } }, "StructureShortLocker", new(-1, 21, 9));
        Place(new Locker(), "StructureStorageLocker", new(-1, 228, 1));
        Place(new Locker(), "StructureStorageLocker", TerrainShelterChecks.BuriedAt(-1));
        TideDiveRuins.SiteLocker = Place(new Locker(), "StructureShortLocker", new(-1, 15, 1));
        wave.Apply(Vector3.left, 0, 2, 18, 210, 360, 2);
        check(destroyed.SequenceEqual([suitLocker, empty]) && suit.ParentSlot == null &&
            oxygen.ParentSlot?.Parent == suit && oxygen.Bursts == 0,
            "reverse crest breaks suit and empty short lockers, sparing protected, off-grid and dive lockers");

        Reset();
        var craft = new RocketNetwork();
        var hull = Place(new Hull { RocketNetwork = craft }, "StructureFuselageTypeD4");
        var aboard = Place(new SuitLocker { RocketNetwork = craft }, "StructureSuitStorageLocker", new(3, 21, 1));
        craft.StructureList.Add(hull);
        craft.Internals.Add(aboard);
        var evaSuit = Store(aboard, new Item(), "ItemSpaceSuit");
        var air = Store(evaSuit, new GasCanister(), "ItemGasCanisterOxygen");
        Sweep(0, 2); // Only the hull crosses the crest before native rocket teardown.
        check(craft.IsDeregistered && destroyed.SequenceEqual([aboard, hull]) && evaSuit.ParentSlot == null,
            "a surface rocket loses its hull only after the powered suit locker releases its cargo");
        Sweep(2, 4);
        check(!evaSuit.IsBeingDestroyed && !air.IsBeingDestroyed && air.ParentSlot?.Parent == evaSuit && air.Bursts == 0,
            "the advancing wave leaves the released suit and fitted air canister intact");

        Reset();
        var groundTool = Place(new Item(), "ItemWrench");
        var groundStack = Place(new Stackable { Quantity = 20 }, "ItemIronSheets");
        Place(new Item { GridController = new() }, "ItemWrench");
        var inside = new Vector3(1, 21, 3);
        var wetCell = new WorldGrid(inside);
        var dryCell = new WorldGrid(new Vector3(1, 21, 5));
        rooms[wetCell] = rooms[dryCell] = new();
        var floorTool = Place(new Item(), "ItemWrench", inside);
        var floorStack = Place(new Stackable { Quantity = 12 }, "ItemIronSheets", inside);
        Place(new Item(), "ItemWrench", new(1, 21.4f, 3));
        Place(new Stackable { Quantity = 8 }, "ItemIronSheets", new(1, 21.8f, 3));
        Place(new Stackable { GridController = new(), Quantity = 10 }, "ItemIronSheets", inside);
        Place(new Item(), "ItemWrench", new(1, 21, 5));
        var player = Place(new Human(), "Human", inside);
        var carried = Store(player, new Item(), "ItemWrench");
        var shelf = Place(new Structure(), "StructureStorage", inside);
        var stored = Store(shelf, new Stackable { Quantity = 25 }, "ItemIronSheets");
        Sweep(0, 2);
        check(destroyed.SequenceEqual([groundTool, groundStack]),
            "the crest clears exposed loose tools and stacks, sparing sealed rooms and other grids");
        TideRoomWater.Held[wetCell] = 20;
        TideRoomWater.Surface[wetCell] = 21.4f;
        TideRoomWater.Surface[dryCell] = 22;
        Sweep(2, 3);
        Sweep(3, 4);
        check(destroyed.SequenceEqual([groundTool, groundStack, floorTool, floorStack]) &&
            carried.ParentSlot?.Parent == player && stored.ParentSlot?.Parent == shelf && stored.Quantity == 25,
            "later wave water clears submerged floor items, sparing held, stored, high and unrelated items");
        TideRoomWater.Held.Clear();
        TideRoomWater.Surface[wetCell] = 22;
        Sweep(4, 5);
        check(destroyed.Count == 4, "residual water after wave release leaves loose items alone");

        Reset();
        var wet = Place(new Locker(), "StructureStorageLocker");
        var wetBox = Store(wet, new CardboardBox(), "CardboardBox");
        var wetTank = Store(wet, new GasCanister(), "ItemGasCanisterWater");
        var wetTool = Store(wet, new Item(), "ItemWrench");
        var wetStack = Store(wet, new Stackable { Quantity = 20 }, "ItemIronSheets");
        wetTank.InternalAtmosphere.PressureGassesAndLiquids = 500;
        var high = Place(new Locker(), "StructureShortLocker", new(1, 21.8f, 1));
        var dry = Place(new Locker(), "StructureShortLocker", new(3, 21, 1));
        var cell = new WorldGrid(center);
        var adjacent = new WorldGrid(dry.CenterPosition);
        rooms[cell] = rooms[adjacent] = new();
        TideRoomWater.Held[cell] = 20;
        TideRoomWater.Surface[adjacent] = 22;
        Sweep(0, 4);
        check(destroyed.Count == 0 && wetBox.ParentSlot?.Parent == wet && wetTank.ParentSlot?.Parent == wet,
            "sealed rooms, unfilled flood cells and unrelated water leave lockers untouched");
        TideRoomWater.Surface[cell] = 21.4f;
        Cell.Crew = cell;
        Sweep(4, 5);
        Cell.Crew = null;
        check(destroyed.Count == 0, "a stale flood selection cannot reach a locker inside a crew module");
        Sweep(5, 6);
        Sweep(6, 7);
        check(destroyed.SequenceEqual([wet]) && !high.IsBeingDestroyed && !dry.IsBeingDestroyed &&
            wetTool.ParentSlot == null && wetStack.ParentSlot == null && wetStack.Quantity == 20 &&
            wetBox.ParentSlot == null && wetTank.ParentSlot == null && wetTank.Bursts == 0,
            "late wave flooding only breaks submerged lockers and cannot reclaim their drops");

        Reset();
        var jammed = Place(new Locker(), "StructureStorageLocker");
        var tool = Store(jammed, new Item(), "ItemWrench");
        var stuck = Store(jammed, new Item(), "ItemCrowbar");
        stuck.ParentSlot.Blocked = true;
        var stale = Place(new Locker(), "StructureShortLocker", new(1, 21, 3));
        var held = Store(stale, new Item(), "ItemScrewdriver");
        var hand = new Slot(Place(new Human(), "Human"));
        hand.Insert(held); // Stale locker entry, but this item now belongs to a player.
        Sweep(0, 2);
        tool.ThingTransform.position = tool.CenterPosition = tool.Position = new(3, 21, 1);
        Sweep(2, 4);
        check(destroyed.Count == 0 && stuck.ParentSlot?.Parent == jammed && stuck.ParentSlot.Get() == stuck &&
            pool.Contains(tool) && held.ParentSlot == hand && hand.Get() == held,
            "failed or stale slot releases cannot destroy inventory or take an item from a player");
        Reset();
    }
}
