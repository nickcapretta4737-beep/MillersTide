using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Assets.Scripts;
using Assets.Scripts.Objects;
using UnityEngine;

namespace MillersTide;

internal static class Program
{
    private delegate void Assignment(ulong id, bool respawn, ref StartLocationData site, ISpawnPoint spawn);
    private delegate bool Shared(SpawnData data, ref Human player);
    private delegate bool Pad(StartLocationData site, ref Vector3 position);
    private static readonly Type Start = typeof(TideAsteroidStart);
    private static T Hook<T>(string name) where T : Delegate =>
        Start.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic).CreateDelegate<T>();
    private static void Check(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }

    private static void Main()
    {
        // Skip the Harmony installation and invoke its actual callbacks directly.
        var instance = (TideAsteroidStart)RuntimeHelpers.GetUninitializedObject(Start);
        var choice = new TideAsteroidChoice();
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        Start.GetField("active", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, instance);
        Start.GetField("choice", fields).SetValue(instance, choice);
        Start.GetField("requests", fields).SetValue(instance, new ConditionalWeakTable<Client, string>());
        var assign = Hook<Assignment>("AssignSite");
        var arrival = Hook<Func<Human, bool>>("DeliverArrival");
        var respawn = Hook<Func<Human, bool>>("DeliverRespawn");
        var shared = Hook<Shared>("SharedSupplies");
        var pad = Hook<Pad>("UseLandingPad");
        var approach = Hook<Action<LanderCapsule>>("ShortApproach");
        var world = WorldSetting.Current;
        var data = DataCollection.All;
        var deliveries = DynamicSpawnData.Deliveries;
        var rootPath = Path.Combine(AppContext.BaseDirectory, "../../../../../Mod/GameData");
        var locations = XDocument.Load(Path.Combine(rootPath, "Worlds/MillerTide/MillerTide.xml"))
            .Descendants("World").Single().Elements("StartLocation");
        foreach (var entry in locations)
        {
            string id = (string)entry.Attribute("Id");
            var pos = entry.Element("Position");
            data.Add(id, new StartLocationData { Id = id,
                Position = new() { x = (float)pos.Attribute("x"), y = (float)pos.Attribute("y") } });
        }
        var site = (StartLocationData)data[TideAsteroidStart.Nightfall];
        var moon = (StartLocationData)data[TideAsteroidStart.Moon];
        var shelf = (StartLocationData)data["MillerTideLandingShelf"];

        var xml = XDocument.Load(Path.Combine(rootPath, "MillerTideStart.xml"));
        var plans = xml.Root.Elements("Spawn").ToDictionary(e => (string)e.Attribute("Id"));
        foreach (var plan in plans)
        {
            var root = plan.Value.Elements("DynamicThing").SingleOrDefault();
            if (root != null)
                data.Add(plan.Key, new SpawnData { DynamicThings = [new(plan.Key, (string)root.Attribute("Id"))] });
            else
                data.Add(plan.Key, new SpawnData { Id = plan.Key });
        }
        foreach (var pod in new[] { "LanderCapsuleSmall", "LanderCapsuleSmallRespawn" })
            data.Add(pod, new SpawnData { DynamicThings = [new(pod, "LanderCapsuleSmall")] });
        var modes = xml.Root.Elements("StartCondition").Select(e => (string)e.Attribute("Id")).ToArray();
        Check(modes.Length == 6, "Unexpected number of supply modes.");
        Check(plans["MillerTideBrutalLandingCapsule"].Descendants("Spawn").Any(x => (string)x.Attribute("Id") == "CerealBarBag") &&
            plans["MillerTideMoonBrutalCrate"].Descendants("Item").Any(x => (string)x.Attribute("Id") == "SeedBag_Potato" &&
                (int)x.Element("Quantity").Attribute("Value") == 3), "Missing lunar Brutal food or seeds.");
        foreach (var (cargo, package, count) in new[] {
            ("MillerTideMoonBrutalCrate", "MillerTideMoonBrutalPowerPackage", 1),
            ("MillerTideMoonLander", "MillerTideMoonElectricalSupplies", 6) })
            Check(plans[cargo].Descendants("Spawn").Any(x => (string)x.Attribute("Id") == package) &&
                plans[package].Descendants("Item").All(x => (string)x.Attribute("Id") != "ItemKitUprightWindTurbine") &&
                plans[package].Descendants("Item").Where(x => (string)x.Attribute("Id") == "ItemKitSolarPanelBasic")
                    .Sum(x => (int)x.Element("Quantity").Attribute("Value")) == count, "Wrong lunar power kit.");
        StartLocationData Choose(ulong id)
        {
            StartLocationData selected = null;
            assign(id, false, ref selected, null);
            return selected;
        }
        Check(Choose(1) == null, "Default skipped island rotation.");
        foreach (var target in new[] { moon, site })
        foreach (bool fixedSite in new[] { false, true })
        foreach (var mode in modes)
        {
            bool lunar = target == moon;
            world.StartLocationData.Id = fixedSite ? target.Id : TideAsteroidStart.Rotation;
            world.StartConditionData.Id = mode;
            if (!fixedSite) typeof(TideAsteroidChoice).GetField("selected", fields).SetValue(choice, target.Id);
            var selected = Choose(1);
            Check(selected?.IdHash == target.IdHash && (fixedSite || Choose(1) == null), "Incorrect first arrival.");
            var position = Vector3.zero;
            Check(!pad(selected, ref position) && position == selected.WorldPosition() + Vector3.up &&
                position.y > 1923f && lunar == TideLunarSite.Contains(position), "Capsule projected onto wrong surface.");
            var human = new Human { StartLocation = selected };
            deliveries.Clear();
            Check(!arrival(human) && deliveries.Count == 2, "Expected exactly one pod and one cargo delivery.");
            string brutal = !lunar && mode.Contains("BrutalBrutal") ? "NightfallBrutalBrutal" : mode.Contains("Brutal") ? "Brutal" : "";
            string expectedCargo = lunar ? (brutal == "" ? "MillerTideMoonLander" : "MillerTideMoonBrutalCrate") :
                (brutal == "" ? "MillerTideCommunityLander" : $"MillerTide{brutal}Crate");
            Check(deliveries[0].Plan == (brutal == "" ? "LanderCapsuleSmall" : $"MillerTide{brutal}LandingCapsule") &&
                deliveries[1].Plan == expectedCargo,
                "Incorrect supply plan for " + mode);
            Check(deliveries[0].Point.y > 1922.4f && deliveries[1].Point.y > 1922f &&
                deliveries[1].Point.z - deliveries[0].Point.z == 8f, "Delivery clearance.");
            Check(deliveries.All(d => ((SpawnData)data[d.Plan]).DynamicThings.Single().SpawnPositionData.SpawnPositionRule
                == SpawnPositionRule.Radial), "Mutated another player's spawn data.");
            var pod = new LanderCapsule { Position = deliveries[0].Point };
            approach(pod);
            Check(pod.KinematicStartHeight == (lunar ? 3f : 6f), "Wrong final approach height.");
            var condition = xml.Root.Elements("StartCondition").Single(e => (string)e.Attribute("Id") == mode);
            foreach (var entry in condition.Elements("Spawn"))
            {
                var record = new SpawnData { Id = (string)entry.Attribute("Id"),
                    EventType = Enum.Parse<SpawnEvent>((string)entry.Attribute("Event")) };
                bool newWorld = record.EventType == SpawnEvent.NewWorld;
                bool orbitalKit = record.EventType == SpawnEvent.NewPlayerKit && mode.Contains("BrutalBrutal");
                Human local = human, dedicated = null, island = new() { StartLocation = shelf };
                SpawnData.Kits.Clear();
                Check(shared(record, ref local) == !(fixedSite && newWorld || orbitalKit) &&
                    shared(record, ref dedicated) == !(fixedSite && newWorld), "Wrong spawn suppression: " + record.Id);
                Check((local == null) == (newWorld && !fixedSite), "Shared kit followed host to Nightfall.");
                if (!newWorld)
                    Check(shared(record, ref island), "Island or blocked orbital start received an orbital kit.");
                if (orbitalKit)
                {
                    Check(SpawnData.Kits.Single() == ("MillerTideBrutalNewPlayer", human), "Lost original orbital reserves.");
                    world.Id = "Mars";
                    Check(shared(record, ref local) && SpawnData.Kits.Count == 1, "Intercepted a different world.");
                    world.Id = TidePlugin.WorldId;
                }
                else Check(SpawnData.Kits.Count == 0, "Unrelated kit was replaced.");
            }
            GameManager.Saved[1] = new(1, target.IdHash, 0);
            var custom = target;
            assign(1, true, ref custom, new CustomSpawn());
            Check(custom == target, "Custom spawn point overridden.");
            selected = target;
            assign(1, true, ref selected, null);
            deliveries.Clear();
            Check(!respawn(new() { StartLocation = selected }) && deliveries.Count == 1 &&
                deliveries[0].Plan == "LanderCapsuleSmallRespawn", "Respawn repeated starting supplies.");
            GameManager.Saved.Clear();
        }
        Console.WriteLine("PASS Moon and Nightfall fixed and Round Robin arrivals across six loadouts, food, seeds, power, shared supplies, saved respawns and custom sites");

        GameManager.IsBatchMode = true;
        GameManager.RunSimulation = false;
        Check(Choose(2) == null, "Remote client chose its own Nightfall landing.");
        GameManager.RunSimulation = true;
        var explicitLocation = site;
        assign(2, false, ref explicitLocation, null);
        Check(explicitLocation != site && explicitLocation.Id == site.Id &&
            Choose(3)?.Id == site.Id, "Dedicated fixed arrivals required a request.");
        var unrelated = new SpawnData { EventType = SpawnEvent.NewWorld, Id = "OtherPlan" };
        Human nobody = null;
        Check(shared(unrelated, ref nobody), "Suppressed unrelated world supply.");
        TideAsteroidLanding.Clear = false;
        foreach (var target in new[] { moon, site })
        foreach (var mode in modes)
        {
            world.StartLocationData.Id = target.Id;
            world.StartConditionData.Id = mode;
            deliveries.Clear();
            var failed = Choose(2);
            Check(failed == shelf && arrival(new() { StartLocation = failed }), "No safe fixed fallback.");
            var cargo = TideAsteroidStart.Plans(mode, false).Cargo;
            Check(mode.EndsWith("Community") ? deliveries.Count == 0 : deliveries.Single().Plan == cargo,
                "Missing or duplicated fallback cargo.");
            GameManager.Saved[2] = new(2, target.IdHash, 0);
            failed = target;
            assign(2, true, ref failed, null);
            deliveries.Clear();
            Check(failed == shelf && respawn(new() { StartLocation = failed }) && deliveries.Count == 0,
                "Blocked fixed respawn repeated cargo or missed the shelf.");
            GameManager.Saved[2] = new(2, shelf.IdHash, 0);
            TideAsteroidLanding.Clear = true;
            assign(2, true, ref failed, null);
            Check(failed == shelf, "Saved fallback player moved back to orbit.");
            TideAsteroidLanding.Clear = false;
            GameManager.Saved.Clear();
        }
        Console.WriteLine("PASS dedicated fixed Nightfall and Moon blocked landing fallback with surface cargo for all six tiers");
        TideAsteroidLanding.Clear = true;
        TideAsteroidStart.RequestFrom(12);
        world.StartLocationData.Id = TideAsteroidStart.Rotation;
        Check(Choose(2) == null, "Fixed Nightfall accepted an optional Round Robin request.");
        TideAsteroidStart.RequestFrom(12);
        Check(Choose(3) == null && Choose(2)?.Id == site.Id && Choose(2) == null, "Connection binding or consumption.");
        TideAsteroidStart.RequestFrom(12, TideAsteroidStart.Moon);
        TideAsteroidStart.RequestFrom(13, TideAsteroidStart.Nightfall);
        Check(Choose(3)?.Id == site.Id && Choose(2)?.Id == moon.Id && Choose(2) == null, "Concurrent orbital choices swapped.");
        TideAsteroidStart.RequestFrom(12, shelf.Id);
        Check(Choose(2) == null, "A request could override automatic island rotation.");
        Client.Find(12L).state = ClientState.Ready;
        TideAsteroidStart.RequestFrom(12);
        Check(Choose(2) == null, "In-game request accepted.");
        Client.Find(12L).state = ClientState.Receiving;
        GameManager.Saved[2] = new(2, 123, 456);
        TideAsteroidStart.RequestFrom(12);
        Check(Choose(2) == null, "Returning player moved.");
        var existing = new StartLocationData { Id = "MillerTideHighBench" };
        assign(2, true, ref existing, null);
        Check(existing.Id == "MillerTideHighBench" && arrival(new() { StartLocation = existing }), "Island respawn intercepted.");
        GameManager.Saved.Clear();
        TideAsteroidStart.RequestFrom(12);
        Client.All[1] = new(12, 2);
        Check(Choose(2) == null, "Stale choice survived connection reuse.");
        world.StartLocationData.Id = "MillerTideHighBench";
        TideAsteroidStart.RequestFrom(12);
        world.StartLocationData.Id = TideAsteroidStart.Rotation;
        Check(Choose(2) == null, "Fixed world took a request.");
        TideAsteroidLanding.Clear = false;
        TideAsteroidStart.RequestFrom(12, TideAsteroidStart.Moon);
        Check(Choose(2) == null, "Blocked Moon still assigned.");
        TideAsteroidStart.RequestFrom(12);
        Check(Choose(2) == null, "Blocked terrain still assigned.");
        GameManager.Saved[2] = new(2, site.IdHash, 0);
        assign(2, true, ref site, null);
        Check(site == null, "Unsafe site projected into the ocean.");
        Console.WriteLine("PASS dedicated host, simultaneous clients, reconnect, saved locations, fixed spawn and blocked terrain");
    }
}
