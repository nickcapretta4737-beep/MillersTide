// dotnet run --project verification/StartChecks
using System.Reflection;
using System.Xml.Linq;
using System.Xml.Serialization;
using Assets.Scripts;
using Assets.Scripts.Objects;
using UnityEngine;
using Placement = (Assets.Scripts.SpawnPositionData Position, Vector3Reference Offset);

namespace MillersTide;

internal static class Program
{
    private delegate bool Prefix<T, U>(T instance, ref U result);
    private delegate void Place(SpawnData spawn, Thing parent, Human player, out Placement state);
    private static T Hook<T>(string name) where T : Delegate => typeof(WorldStart)
        .GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static).CreateDelegate<T>();

    private static void Require(bool ok, string description)
    {
        if (!ok) throw new InvalidOperationException(description);
    }

    private static T Read<T>(XElement element)
    {
        using var reader = element.CreateReader();
        return (T)new XmlSerializer(typeof(T), new XmlRootAttribute(element.Name.LocalName)).Deserialize(reader);
    }

    private static void CheckNightStart()
    {
        var create = Hook<Action<WorldSetting>>("ResetNewWorldClock");
        OrbitalSimulation.System = new OrbitalSimulation(1);
        var testWorld = new WorldSetting { Id = TidePlugin.WorldId };
        create(testWorld);
        static (bool Corrosion, bool Seasons, bool Seepage) Options() =>
            (TidePersistence.CorrosionEnabled, TidePersistence.SeasonsEnabled, TidePersistence.SeepageEnabled);
        Require(Options() == (false, true, true), "World option defaults.");
        static void Select(string name, bool value) => typeof(TideCorrosionChoice)
            .GetField(name, BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, value);
        Select("corrosion", true);
        create(testWorld);
        Require(Options() == (true, true, true), "Corrosion checkbox changed another setting.");
        Select("seasons", false);
        create(testWorld);
        Require(Options() == (false, false, true), "Seasons checkbox changed another setting.");
        Select("seepage", false);
        create(testWorld);
        Require(Options() == (false, true, false), "Seepage checkbox changed another setting.");
        create(testWorld);
        Require(Options() == (false, true, true), "World options carried over.");
        Select("seepage", false);
        TideCorrosionChoice.Clear();
        create(testWorld);
        Require(Options() == (false, true, true), "Cancelled menu choices carried over.");
        GameManager.IsBatchMode = true;
        Select("seasons", false);
        Select("seepage", false);
        create(testWorld);
        Require(TidePersistence.SeasonsEnabled && TidePersistence.SeepageEnabled, "Dedicated host inherited a menu choice.");
        Require(TidePersistence.CorrosionEnabled == Environment.GetCommandLineArgs().Contains("-MillerTideCorrosion"),
            "Dedicated new world ignored its switch.");
        GameManager.IsBatchMode = false;
        Console.WriteLine("PASS corrosion, seasons and water seepage choices, reset and dedicated defaults");
        foreach (var sign in new[] { -1, 1 })
        foreach (var period in new[] { 300, 600, 1200, 2400, 86400 })
        {
            var sim = OrbitalSimulation.System = new OrbitalSimulation(sign, period);
            sim.TotalRealTimeSeconds = 1234d;
            double initial = 769d * period / 1200d * sim.TimeScale;
            OrbitalSimulation.SetSimulationTime(initial);
            create(new WorldSetting { Id = "Mars" });
            Require(sim.TotalRealTimeSeconds == 1234d && sim.SimulationTimeSeconds == initial,
                "A different world had its clock reset.");

            var world = new WorldSetting { Id = TidePlugin.WorldId };
            var clock = new SolarTides(world);
            Require(clock.TryGetFrame(0, out var original), "Missing original clock.");
            create(world);
            Require(sim.TotalRealTimeSeconds == 0d && sim.WorldVector.y < -0.32f,
                "Expected a new world at night with zero play time.");
            double until = period - Math.Max(70d, period * 70d / 1200d);
            Require(clock.TryGetFrame(0, out var start) && start.Pass == original.Pass &&
                !start.Active && !start.WaveVisible &&
                Math.Abs(TideSchedule.SecondsToNextCrest(start, 0) - until) < 0.01d,
                $"Unexpected first crest for a {period}s day.");
            Require(clock.TryGetDawn(out long day, out double sunrise) && day == 0 &&
                sunrise > 0 && sunrise < until, "The first sunrise must precede the first wave.");
            double savedPhase = sim.SimulationTimeSeconds + 25 * sim.TimeScale;
            OrbitalSimulation.SetSimulationTime(savedPhase);
            Require(new SolarTides(world).TryGetFrame(25, out var restored) &&
                Math.Abs(TideSchedule.SecondsToNextCrest(restored, 0) - (until - 25)) < 0.01d,
                "Rebuilding the clock after a load must preserve the remaining time.");
        }
        Console.WriteLine("PASS early night, first dawn and crest, clock reload and other worlds at five day lengths");
    }

    private static void Main()
    {
        NativeCalls.Check();
        CheckNightStart();
        var root = Path.Combine(AppContext.BaseDirectory, "../../../../../Mod/GameData");
        var xml = XDocument.Load(Path.Combine(root, "Worlds/MillerTide/MillerTide.xml")).Descendants("World").Single();
        var concrete = xml.Elements("StartLocation").Select(Read<global::StartLocationData>).ToArray();
        foreach (var record in concrete)
        {
            Require(record.IsValid(), $"Invalid location {record.Id}.");
            DataCollection.Sites.Add(record.Id, new(record, 131 * (DataCollection.Sites.Count + 1)));
        }
        var native = Read<global::RoundRobinStartLocationData>(xml.Elements("RandomStartLocation").Single());
        var group = new RoundRobinStartLocationData(native);
        DataCollection.Sites.Add(group.Id, group);
        var sites = group.Locations.Select(r => DataCollection.Sites[r.Id]).ToArray();
        var nightfall = DataCollection.Sites["MillerTideNightfall"];
        var moon = DataCollection.Sites["MillerTideMoon"];
        Require(native.IsValid() && group.Id == "MillerTideRoundRobin" && concrete.Length == 7 && sites.Length == 5 &&
            sites.Distinct().Count() == 5 && !sites.Contains(group) && !sites.Contains(nightfall) && !sites.Contains(moon) &&
            sites[0].Id == "MillerTideLandingShelf" && nightfall.WorldPosition() == sites[0].WorldPosition() &&
            moon.WorldPosition() == sites[0].WorldPosition(),
            "Expected five islands in rotation and separate Nightfall and Moon options with a dry surface fallback.");
        WorldSetting.Current = new() { Id = TidePlugin.WorldId, StartLocationData = group };

        var next = Hook<Prefix<RoundRobinStartLocationData, StartLocationData>>("ChooseNextIsland");
        var shared = Hook<Prefix<RoundRobinStartLocationData, Vector3>>("SharedLandingPosition");
        var choose = Hook<Prefix<WorldSettingData, StartLocationData>>("ChooseDefaultLandingShelf");
        StartLocationData result = null;
        Require(!choose(new() { Id = TidePlugin.WorldId }, ref result) && result == sites[0], "Default site changed.");
        var clients = GameManager.ClientInfo;
        var saves = new XmlSerializer(typeof(SerializedClientInfo[]));
        for (int i = 0; i < 16; i++)
        {
            Vector3 origin = Vector3.up;
            Require(!shared(group, ref origin) && origin == sites[0].WorldPosition(), "Shared supplies moved.");
            var expected = sites[i % sites.Length];
            for (int retry = 0; retry < 3; retry++)
            {
                result = null;
                Require(!next(group, ref result) && result == expected && clients.Count == i, $"Wrong assignment at arrival {i + 1}.");
            }
            ulong id = (ulong)(9000 + i);
            clients.Add(id, new(id, result.IdHash, i == 1 ? 985 : 0));

            // Save midway through a cycle, then change enumeration order as well.
            if (i is 2 or 8)
            {
                using var buffer = new MemoryStream();
                saves.Serialize(buffer, clients.Values.ToArray());
                clients.Clear();
                buffer.Position = 0;
                foreach (var info in ((SerializedClientInfo[])saves.Deserialize(buffer)).Reverse())
                    clients.Add(info.ClientId, info);
            }
            // Native ordinary respawns resolve the saved ID before CreateCharacter.
            foreach (var info in clients.Values)
                Require(info.StartLocationHash == sites[(info.ClientId - 9000) % (ulong)sites.Length].IdHash &&
                    info.SpawnPointReference == (info.ClientId == 9001 ? 985 : 0), "Lost a saved site or a custom spawn point.");
        }
        Console.WriteLine("PASS 16 arrivals, repeated previews, shared supplies, two native client-info XML round trips");

        // An imbalanced save should use the first least-populated location.
        clients.Remove(9003);
        Require(!next(group, ref result) && result == sites[3], "Skipped the least occupied island.");
        // Nightfall uses its own saved hash outside the five island references.
        clients.Add(42, new(42, nightfall.IdHash, 0));
        Require(!next(group, ref result) && result == sites[3], "Nightfall used an island turn.");
        clients.Add(43, new(43, moon.IdHash, 0));
        Require(!next(group, ref result) && result == sites[3], "Moon used an island turn.");
        clients.Add(9003, new(9003, sites[3].IdHash, 0));
        Require(!next(group, ref result) && result == sites[1], "Island order changed after a Nightfall arrival.");
        clients.Clear();
        CheckAutolathe(root, sites.Append(group));

        Vector3 untouched = Vector3.up;
        WorldSetting.Current.Id = "Mars";
        result = sites[2];
        Require(choose(new() { Id = "Mars" }, ref result) && next(group, ref result) && result == sites[2] &&
            shared(group, ref untouched) && untouched == Vector3.up, "Changed an unrelated world.");
        WorldSetting.Current.Id = TidePlugin.WorldId;
        var other = new RoundRobinStartLocationData(new() { Id = "OtherRoundRobin" });
        Require(next(other, ref result) && shared(other, ref untouched), "Changed a different spawn group.");
        group.Locations.Clear();
        group.Locations.Add(new() { Id = group.Id });
        group.Locations.Add(new() { Id = "Missing" });
        Require(!next(group, ref result) && result == sites[0], "Bad references must fall back to Landing Shelf.");
        Console.WriteLine("PASS imbalance, invalid references and other worlds");
    }

    private static void CheckAutolathe(string root, IEnumerable<StartLocationData> sites)
    {
        var source = XDocument.Load(Path.Combine(root, "MillerTideStart.xml")).Root.Elements("Spawn")
            .Single(s => (string)s.Attribute("Id") == "MillerTideStarterAutolathe");
        var data = Read<SpawnData>(source);
        var position = data.Structures.Single().SpawnPositionData;
        var original = position.Offset;
        var place = Hook<Place>("PlaceStarterAutolathe");
        var restore = Hook<Action<Placement>>("RestoreAutolathePlacement");
        var expected = new Dictionary<string, Vector3>
        {
            ["MillerTideLandingShelf"] = new(24, 20.5f, -10),
            ["MillerTideRoundRobin"] = new(24, 20.5f, -10),
            ["MillerTideHighBench"] = new(470, 70, -288),
            ["MillerTideOuterRidge"] = new(-564, 55.65f, 295),
            ["MillerTideFarWatch"] = new(-1306, 21.9f, -1290),
            ["MillerTideLastLight"] = new(1344, 26.75f, 1320)
        };
        foreach (var site in sites)
        {
            foreach (bool local in new[] { false, true })
            {
                WorldSetting.Current.StartLocationData = local ? DataCollection.Sites["MillerTideRoundRobin"] : site;
                var player = local ? new Human { StartLocation = site } : null;
                place(data, null, player, out var state);
                try
                {
                    Require(position.Offset.ToVector3() == expected[site.Id], $"Incorrect printer placement at {site.Id}.");
                }
                finally { restore(state); }
                Require(position.Offset == original, "Location-specific offset leaked into the next game.");
            }
        }
        Console.WriteLine("PASS shared printer placement and cleanup for five islands and Round Robin with and without a local host");
    }
}
