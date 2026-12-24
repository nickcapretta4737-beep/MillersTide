using System.Reflection;
using System.Text;
using System.Xml.Serialization;
using Assets.Scripts;
using MillersTide;
using World = Assets.Scripts.Serialization.XmlSaveLoad.WorldData;

// Fixed binary fixtures from the original and flooded-room layouts. A writer and reader
// that introduce the same accidental layout change must still fail this check.
const string v1 = "AQAEdGVzdBUDAAAAAAAAAAAAAADAkkAAAAAAAABFQAAAAAAAvpJAGwAAAAAAAAAAAAAAAABJQAAAAAAAIIxAGwAAAAAAAAACAAAACwAAAAAAAAAWAAAAAAAAAAEAAAAWAAAAAAAAAAEAAAABAAAAAgAAAAMAAAABAAAABAAAAPv///8GAAAAAQAAAPn///8IAAAACQAAAAQAAAA=";
const string v2 = "AgAEdGVzdBUDAAAAAAAAAAAAAADAkkAAAAAAAABFQAAAAAAAvpJAGwAAAAAAAAAAAAAAAABJQAAAAAAAIIxAGwAAAAAAAAACAAAACwAAAAAAAAAWAAAAAAAAAAEAAAAWAAAAAAAAAAEAAAABAAAAAgAAAAMAAAABAAAABAAAAPv///8GAAAAAQAAAPn///8IAAAACQAAAAQAAAABAAAACgAAAAsAAAAMAAAAAACqQQEAAAA1HNzfAgAAAA==";
const string marker = "<?MillerTideState ";
const string arrivalMarker = "<?MillerTideArrivals ";
const string noSeepage = "<?MillerTideSeepage 0?>";
const int maxDrops = 8192;
var serializer = new XmlSerializer(typeof(World));
var state = new TidePersistedSweepState
{
    Frame = new TideSchedule.Frame(1199.5, 27, 50, 900),
    ImpactPass = 27,
    Wave = new()
    {
        PlayerSeenIds = [11, 22], PlayerHitIds = [22],
        WetCells = [new(1, 2, 3)], SurgeCells = [new(4, -5, 6)],
        PendingBreaches = [new(new(-7, 8, 9), 4)]
    }
};
var wave = state.Wave;
RoundTrip(1, v1);
RoundTrip(1, v1, corrosion: true);
RoundTrip(1, v1, seasons: false);
RoundTrip(1, v1, seepage: false);
wave.LockerDropIds = [long.MaxValue, 123, 4294967297];
byte[] dropsOnly = RoundTrip(3);
CheckLayout(dropsOnly, v1, emptyFlood: true);
wave.LockerDropIds = [];
wave.FloodedCells = [new(new(10, 11, 12), 21.25f)];
wave.FloodDamagedPrinterIds = [12345678901];
RoundTrip(2, v2);
wave.LockerDropIds = [627, 9999999999];
byte[] mixed = RoundTrip(3);
CheckLayout(mixed, v2, emptyFlood: false);
CheckInvalidCounts(mixed, Convert.FromBase64String(v2).Length);

long[] Ids(int count, long start) => Enumerable.Range(0, count).Select(i => start + i).ToArray();
wave.PlayerSeenIds = Ids(1024, 1);
wave.PlayerHitIds = Ids(1024, 1);
wave.WetCells = Enumerable.Repeat(wave.WetCells[0], 64).ToArray();
wave.SurgeCells = Enumerable.Repeat(wave.SurgeCells[0], 64).ToArray();
wave.PendingBreaches = Enumerable.Repeat(wave.PendingBreaches[0], 64).ToArray();
wave.FloodedCells = Enumerable.Range(0, 2048).Select(i => new TidePersistedFloodCell(new(i, 10, 100), i)).ToArray();
wave.FloodDamagedPrinterIds = Ids(2048, 10000);
wave.LockerDropIds = Ids(maxDrops, 30000);
RoundTrip(3, corrosion: true, openBerth: true, seasons: false, seepage: false);
wave.LockerDropIds = Ids(maxDrops + 1, 30000);
RoundTrip(3);
CheckArrivalArchives();
CheckExpeditionArchives();
CheckAtmosphereArchives();
CheckWinterArchives();
CheckSeepageArchives();
Console.WriteLine("All locker persistence checks passed.");

static void Require(bool ok, string field)
{
    if (!ok) throw new InvalidDataException(field);
}

static object Invoke(string method, params object[] args) =>
    typeof(TidePersistence).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, args);

World ReadArchive(byte[] xml, Action<World> change = null)
{
    using var stream = new MemoryStream(xml);
    var loadedWorld = (World)serializer.Deserialize(stream);
    change?.Invoke(loadedWorld);
    string file = Path.Combine(AppContext.BaseDirectory, Path.GetRandomFileName());
    try
    {
        File.WriteAllBytes(file, xml);
        Invoke("ReadWorld", file, loadedWorld);
    }
    finally { File.Delete(file); }
    return loadedWorld;
}

byte[] RoundTrip(int schema, string fixture = null, bool corrosion = false, bool openBerth = false,
    bool seasons = true, bool seepage = true)
{
    var world = new World { Padding = new string('x', 300000) };
    string strikes = new string('A', TideRodStormBudget.MaximumSnapshotLength);
    string arrivals = wave.LockerDropIds.Length == maxDrops ? new string('B', TideArrivalProtection.MaximumSnapshotLength) : null;
    string seaweed = schema == 3 ? new string('C', 32) : null;
    string ice = schema == 3 ? new string('F', 64) : null;
    using var stream = new MemoryStream();
    using (var saves = new TidePersistence(() => state, (_, _) => true, () => true, () => strikes, () => openBerth))
    {
        saves.DiveProgress = 0x55;
        saves.SeaweedProgress = seaweed;
        saves.WinterIceProgress = ice;
        Require(TidePersistence.SeasonsEnabled, "new worlds must default to seasons");
        TidePersistence.SeasonsEnabled = seasons;
        Require(TidePersistence.SeepageEnabled, "new worlds must default to seepage");
        TidePersistence.SetSeepage(seepage);
        saves.CaptureDeposits = () => schema == 3 ? new string('C', 1024) : null;
        TidePersistence.CorrosionEnabled = corrosion;
        TideArrivalProtection.Snapshot = arrivals;
        TideFirstLanding.MoonId = schema == 3 ? 123456789012345 : 0;
        TideFirstLanding.PlanetId = schema == 3 ? 345678901234567 : 0;
        if (schema == 3)
        {
            saves.RecordExpeditions(0x81);
            saves.RecordExpeditions(0x104);
            saves.RecordExpeditions(0);
            Require(saves.ExpeditionMask == 0x85, "expedition mask must accumulate low eight bits");
        }
        Invoke("CaptureWorld", world);
        saves.RecordExpeditions(0xFF);
        saves.CaptureDeposits = () => "newer";
        TideFirstLanding.PlanetId = TideFirstLanding.MoonId = 77;
        TidePersistence.CorrosionEnabled = !corrosion;
        saves.SeaweedProgress = new string('D', 32);
        saves.WinterIceProgress = "changed";
        TidePersistence.SeasonsEnabled = !seasons;
        TidePersistence.SetSeepage(!seepage);
        TideArrivalProtection.Snapshot = "changed";
        Invoke("SerializeWithTideState", serializer, stream, world);
    }
    byte[] xml = stream.ToArray();
    string tail = Encoding.UTF8.GetString(xml).TrimEnd();
    Require(tail.Contains("<?MillerTideOrbitalOutpost 4?>") &&
        tail.Contains("<?MillerTideOrbitalOutpost 5?>") == openBerth, "dock migration receipt and legacy marker");
    Require(tail.Contains("<?MillerTideCorrosion 1?>") == corrosion, "corrosion snapshot");
    Require(tail.Contains("<?MillerTideSeasons 0?>") == !seasons, "seasons snapshot");
    Require(tail.Contains(noSeepage) == !seepage, "seepage snapshot changed after capture");
    Require(tail.Contains("<?MillerTideExpeditions 85?>") == (schema == 3), "expedition snapshot changed after capture");
    int arrivalIndex = tail.IndexOf(arrivalMarker, StringComparison.Ordinal);
    Require(arrivals == null ? arrivalIndex == -1 : arrivalIndex >= 0 &&
        arrivalIndex < tail.IndexOf("<?MillerTideCorrosion", StringComparison.Ordinal), "arrival marker order");
    int index = tail.LastIndexOf(marker, StringComparison.Ordinal);
    Require(index >= 0 && tail.EndsWith("?>"), "missing wave state");
    string encoded = tail[(index + marker.Length)..^2];
    byte[] payload = Convert.FromBase64String(encoded);
    Require(BitConverter.ToUInt16(payload) == schema, "schema choice");
    if (fixture != null) Require(encoded == fixture, "legacy binary format");

    using var loads = new TidePersistence(() => null, (_, _) => true);
    var loadedWorld = ReadArchive(xml);
    TidePersistence.CorrosionEnabled = !corrosion;
    TidePersistence.SeasonsEnabled = !seasons;
    TidePersistence.SetSeepage(!seepage);
    Invoke("MarkLoadedState", loadedWorld);
    Require(TideFirstLanding.MoonId == (schema == 3 ? 123456789012345 : 0) &&
            TideFirstLanding.PlanetId == (schema == 3 ? 345678901234567 : 0), "first landing receipts or legacy save");
    Require(TideArrivalProtection.Snapshot == arrivals, "arrival record at maximum archive size or legacy save");
    Require(loads.SeaweedProgress == seaweed, "seaweed harvest snapshot or legacy save");
    Require(loads.WinterIceProgress == ice, "ice harvest snapshot or legacy save");
    Require(TidePersistence.SeasonsEnabled == seasons, "seasons setting or legacy save");
    Require(TidePersistence.SeepageEnabled == seepage, "seepage setting or legacy save");
    Require(loads.LoadedDeposits == (schema == 3 ? new string('C', 1024) : null), "ore snapshot or legacy save");
    Require(loads.ExpeditionMask == (schema == 3 ? 0x85 : 0), "expedition snapshot or legacy save");
    loads.RecordExpeditions(0x02);
    Require(loads.ExpeditionMask == (schema == 3 ? 0x87 : 2), "expeditions after loading");
    OrbitalSimulation.System.PlayerBody = new();
    Require(loads.ExpeditionMask == 0, "expeditions cannot cross planets");
    Require(loads.SeaweedProgress == null, "harvest cannot cross saves");
    Require(loads.WinterIceProgress == null, "winter ice cannot cross planets");
    Require(loads.LoadedDeposits == null, "ore cannot cross saves");
    Require(TidePersistence.CorrosionEnabled == corrosion, "saved corrosion setting");
    Require(loads.DiveProgress == 0x55 && loads.OrbitalOutpostVersion == (openBerth ? 5 : 4), "dive/outpost records");
    Require(loads.TakeLoadedRodStrikes() == strikes, "storm record");
    Require(loads.TryTakeLoadedState(out var actual), "load");
    Require(!loads.TryTakeLoadedState(out _), "stale state");
    Require(state.Frame.Equals(actual.Frame) && state.ImpactPass == actual.ImpactPass, "wave clock");
    var restored = actual.Wave;
    Require(restored.PlayerSeenIds.SequenceEqual(wave.PlayerSeenIds), "seen IDs");
    Require(restored.PlayerHitIds.SequenceEqual(wave.PlayerHitIds), "hit IDs");
    Require(restored.WetCells.SequenceEqual(wave.WetCells), "wet cells");
    Require(restored.SurgeCells.SequenceEqual(wave.SurgeCells), "surge cells");
    Require(restored.PendingBreaches.SequenceEqual(wave.PendingBreaches), "breaches");
    Require(restored.FloodedCells.SequenceEqual(wave.FloodedCells), "floods");
    Require(restored.FloodDamagedPrinterIds.SequenceEqual(wave.FloodDamagedPrinterIds), "damaged printers");
    Require(restored.LockerDropIds.SequenceEqual(wave.LockerDropIds.Take(maxDrops)), "locker IDs");
    loads.RecordExpeditions(1);
    OrbitalSimulation.System = new() { PlayerBody = OrbitalSimulation.System.PlayerBody };
    Require(loads.ExpeditionMask == 0, "expeditions cannot cross systems");
    Require(!TidePersistence.CorrosionEnabled, "corrosion carried into the next session");
    Require(TidePersistence.SeasonsEnabled, "seasons opt-out carried into the next session");
    Require(TidePersistence.SeepageEnabled, "seepage opt-out carried into the next session");
    Console.WriteLine($"v{schema} passed, {wave.LockerDropIds.Length} drops saved as {restored.LockerDropIds.Length}, {restored.FloodedCells.Length} floods, {encoded.Length} encoded bytes.");
    return payload;
}

void CheckSeepageArchives()
{
    using var saves = new TidePersistence(() => null, (_, _) => true);
    byte[] Write(World snapshot)
    {
        using var stream = new MemoryStream();
        Invoke("SerializeWithTideState", serializer, stream, snapshot);
        return stream.ToArray();
    }

    var legacy = Write(new World());
    var snapshot = new World();
    TidePersistence.SetSeepage(false);
    Invoke("CaptureWorld", snapshot);
    OrbitalSimulation.System = new();
    Require(TidePersistence.SeepageEnabled, "seepage opt-out crossed worlds");
    var disabled = Write(snapshot);
    var loaded = ReadArchive(disabled);
    Require(TidePersistence.SeepageEnabled, "reading a save changed live seepage before loading");
    Invoke("MarkLoadedState", loaded);
    Require(!TidePersistence.SeepageEnabled, "seepage opt-out lost before first wave");
    Invoke("MarkLoadedState", ReadArchive(legacy));
    Require(TidePersistence.SeepageEnabled, "unmarked save inherited disabled seepage");
    Invoke("MarkLoadedState", ReadArchive(disabled));
    Require(!TidePersistence.SeepageEnabled, "reopening the disabled world lost its choice");

    TidePersistence.SetSeepage(true);
    Invoke("CaptureWorld", snapshot);
    var enabled = Write(snapshot);
    Require(!Encoding.UTF8.GetString(enabled).Contains(noSeepage), "stale opt-out on reused snapshot");
    TidePersistence.SetSeepage(false);
    Invoke("MarkLoadedState", ReadArchive(enabled));
    Require(TidePersistence.SeepageEnabled, "re-enabled seepage did not survive a save");
    Invoke("MarkLoadedState", ReadArchive(disabled, w => w.WorldSetting.Id = "Mars"));
    Require(TidePersistence.SeepageEnabled, "foreign world imported seepage option");
    GameManager.RunSimulation = false;
    try
    {
        Invoke("MarkLoadedState", ReadArchive(disabled));
        Require(TidePersistence.SeepageEnabled, "client imported seepage option");
    }
    finally { GameManager.RunSimulation = true; }
    Console.WriteLine("Water seepage passed for deferred writes, world changes, re-enabling, legacy, foreign and client saves.");
}

void CheckWinterArchives()
{
    using var saves = new TidePersistence(() => null, (_, _) => true);
    foreach (string invalid in new[] { "", "?>", "é", new string('a', 65) })
    {
        saves.WinterIceProgress = invalid;
        Require(saves.WinterIceProgress == null, "invalid ice snapshot");
    }
    TidePersistence.SeasonsEnabled = false;
    saves.WinterIceProgress = "2026:1A3E";
    var world = new World();
    Invoke("CaptureWorld", world);
    using var stream = new MemoryStream();
    Invoke("SerializeWithTideState", serializer, stream, world);
    var xml = stream.ToArray();
    Invoke("MarkLoadedState", ReadArchive(xml, w => w.DateTime++));
    Require(saves.WinterIceProgress == null, "ice snapshot from a mismatched save");
    Invoke("MarkLoadedState", ReadArchive(xml));
    Require(saves.WinterIceProgress == "2026:1A3E" && !TidePersistence.SeasonsEnabled, "ice save without a wave");
    Invoke("MarkLoadedState", ReadArchive(xml, w => w.WorldSetting.Id = "Mars"));
    Require(saves.WinterIceProgress == null && TidePersistence.SeasonsEnabled, "foreign world imported winter data");
    GameManager.RunSimulation = false;
    try
    {
        Invoke("MarkLoadedState", ReadArchive(xml));
        Require(saves.WinterIceProgress == null && TidePersistence.SeasonsEnabled, "client imported winter data");
    }
    finally { GameManager.RunSimulation = true; }
    Console.WriteLine("Seasons and winter harvests passed for host, foreign, client, mismatched and legacy saves.");
}

void CheckArrivalArchives()
{
    const string data = "AQIDBA==";
    using var saves = new TidePersistence(() => null, (_, _) => true);
    byte[] Save(string arrivals, string setting = TidePlugin.WorldId)
    {
        var world = new World();
        world.WorldSetting.Id = setting;
        TideArrivalProtection.Snapshot = arrivals;
        Invoke("CaptureWorld", world);
        // A new native save gets its final ID between capture and writing on another thread.
        world.Id = "new-save-id";
        TideArrivalProtection.Snapshot = "other";
        using var stream = new MemoryStream();
        Invoke("SerializeWithTideState", serializer, stream, world);
        return stream.ToArray();
    }

    string Restore(byte[] xml, Action<World> change = null)
    {
        TideArrivalProtection.Snapshot = "old session";
        var world = ReadArchive(xml, change);
        Require(TideArrivalProtection.Snapshot == "old session", "reading XML changed the active world");
        Invoke("MarkLoadedState", world);
        Require(!saves.TryTakeLoadedState(out _), "arrival record needs no sweep");
        return TideArrivalProtection.Snapshot;
    }

    byte[] archive = Save(data);
    Require(Restore(archive) == data, "missing arrival before first sweep");
    Require(Restore(archive, w => w.Id = "different") == null, "different world ID");
    Require(Restore(archive, w => w.DateTime++) == null, "different save of the same world");
    Require(Restore(archive, w => w.CelestialData.AccumulatedTime.Value--) == null, "different elapsed time");
    Require(Restore(archive, w => w.CelestialData.SimulationTime.Value++) == null, "different solar time");
    Require(Restore(archive, w => w.WorldSetting.Id = "Mars") == null, "foreign world");
    Require(!Encoding.UTF8.GetString(Save(data, "Mars")).Contains(arrivalMarker), "foreign world capture");
    GameManager.RunSimulation = false;
    try
    {
        Require(Restore(archive) == null, "client imported host protection");
        Require(!Encoding.UTF8.GetString(Save(data)).Contains(arrivalMarker), "client captured protection");
    }
    finally { GameManager.RunSimulation = true; }

    string oversized = new string('A', TideArrivalProtection.MaximumSnapshotLength + 4);
    Require(!Encoding.UTF8.GetString(Save(oversized)).Contains(arrivalMarker), "oversized capture");
    string text = Encoding.UTF8.GetString(archive);
    Require(Restore(Encoding.UTF8.GetBytes(text.Replace(data, oversized))) == null, "oversized archive record");
    Require(Restore(Encoding.UTF8.GetBytes(text.Replace(data, ""))) == null, "empty archive record");
    Require(Restore(archive) == data && Restore(Save(null)) == null, "stale protection carried into unmarked save");
    Console.WriteLine("Arrival protection passed without a sweep, across saves, and with mismatched or oversized records.");
}

void CheckExpeditionArchives()
{
    using var saves = new TidePersistence(() => null, (_, _) => true);
    string Save(string setting = TidePlugin.WorldId)
    {
        var world = new World();
        world.WorldSetting.Id = setting;
        Invoke("CaptureWorld", world);
        using var stream = new MemoryStream();
        Invoke("SerializeWithTideState", serializer, stream, world);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    void Restore(string text, int expected)
    {
        int before = saves.ExpeditionMask;
        var world = ReadArchive(Encoding.UTF8.GetBytes(text));
        Require(saves.ExpeditionMask == before, "reading an archive changed live expeditions");
        Invoke("MarkLoadedState", world);
        Require(saves.ExpeditionMask == expected, "wrong expedition state after loading");
    }

    const string marker = "<?MillerTideExpeditions ";
    string legacy = Save();
    Require(!legacy.Contains(marker), "unmarked save acquired a receipt");
    saves.RecordExpeditions(0xA5);
    string marked = Save();
    Require(marked.Contains(marker + "A5?>") && !Save("Mars").Contains(marker), "foreign expedition capture");
    saves.RecordExpeditions(0x02);
    Restore(marked, 0xA5);
    Restore(legacy, 0);
    foreach (string damaged in new[] { "", "A", "ABC", "XX" })
        Restore(marked.Replace(marker + "A5", marker + damaged), 0xFF);
    GameManager.RunSimulation = false;
    try
    {
        Restore(marked, 0);
        saves.RecordExpeditions(0x12);
        Require(!Save().Contains(marker), "client saved expeditions");
    }
    finally { GameManager.RunSimulation = true; }
    Require(saves.ExpeditionMask == 0, "client imported host expeditions");
    Console.WriteLine("Expedition checks passed for legacy and malformed saves, host authority and world changes.");
}

void CheckAtmosphereArchives()
{
    const string flag = "-MillerTideLowOxygen";
    static string Stamp(int revision) => $"<?MillerTideAtmosphere {revision}?>";
    string Save()
    {
        var world = new World();
        Invoke("CaptureWorld", world);
        using var stream = new MemoryStream();
        Invoke("SerializeWithTideState", serializer, stream, world);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    string Reload(string xml, string[] args, int from, int to, bool succeed = true)
    {
        int calls = 0;
        using var saves = new TidePersistence(() => null, (_, upgrade) =>
        {
            calls++;
            Require(upgrade.Source.Version == from && upgrade.Target.Version == to, "Unexpected atmosphere migration");
            return succeed;
        }, launchArguments: args);
        Invoke("MarkLoadedState", ReadArchive(Encoding.UTF8.GetBytes(xml)));
        Require(calls == (from < to ? 1 : 0), "Atmosphere conversion repeated or skipped");
        string result = Save();
        int expected = succeed ? Math.Max(from, to) : from;
        for (int v = 1; v <= 6; v++)
            Require(result.Contains(Stamp(v)) == (v <= expected), $"Unexpected atmosphere stamp {v} after v{from}");
        OrbitalSimulation.System = new();
        Require(Save().Contains(Stamp(6)), "Loaded atmosphere carried into a new world");
        return result;
    }

    string fresh;
    using (var saves = new TidePersistence(() => null, (_, _) => false, launchArguments: []))
        fresh = Save();
    Require(Enumerable.Range(1, 6).All(v => fresh.Contains(Stamp(v))), "Missing fresh atmosphere stamps");
    string legacy = fresh.Replace(Stamp(6), "");
    string preserved = Reload(legacy, [], 5, 5);
    Reload(preserved, [flag + "Off"], 5, 5);
    string failed = Reload(preserved, [flag], 5, 6, succeed: false);
    string converted = Reload(failed, ["-batchmode", flag.ToLowerInvariant()], 5, 6);
    Reload(converted, [flag], 6, 6);
    Reload(converted, [], 6, 5);
    for (int v = 4; v >= 0; v--)
    {
        legacy = legacy.Replace(Stamp(v + 1), "");
        Reload(legacy, [], v, 5);
        Reload(legacy, [flag], v, 6);
    }
    using var host = new TidePersistence(() => null, (_, _) => throw new Exception("Unexpected atmosphere conversion"),
        launchArguments: [flag]);
    ReadArchive(Encoding.UTF8.GetBytes(legacy), world => world.WorldSetting.Id = "Mars");
    GameManager.RunSimulation = false;
    try { ReadArchive(Encoding.UTF8.GetBytes(legacy)); }
    finally { GameManager.RunSimulation = true; }
    Console.WriteLine("Atmosphere archives passed for fresh, legacy, opted-in, failed, foreign and client loads.");
}

void CheckLayout(byte[] binary, string legacy, bool emptyFlood)
{
    byte[] expected = Convert.FromBase64String(legacy);
    Require(binary.AsSpan(2, expected.Length - 2).SequenceEqual(expected.AsSpan(2)), "legacy prefix");
    using var reader = new BinaryReader(new MemoryStream(binary));
    reader.BaseStream.Position = expected.Length;
    if (emptyFlood) Require(reader.ReadInt32() == 0 && reader.ReadInt32() == 0, "empty flood sections");
    Require(reader.ReadInt32() == wave.LockerDropIds.Length, "locker count");
    foreach (long id in wave.LockerDropIds) Require(reader.ReadInt64() == id, "locker ID");
    Require(reader.BaseStream.Position == binary.Length, "trailing data");
}

static void CheckInvalidCounts(byte[] payload, int offset)
{
    foreach (int count in new[] { -1, maxDrops + 1 })
    {
        byte[] corrupt = payload.ToArray();
        BitConverter.GetBytes(count).CopyTo(corrupt, offset);
        try
        {
            Invoke("ReadState", marker + Convert.ToBase64String(corrupt) + "?>", new World());
            throw new Exception("Accepted invalid locker count");
        }
        catch (TargetInvocationException ex) when (ex.InnerException is InvalidDataException) { }
    }
    Console.WriteLine("Rejected negative and oversized locker counts.");
}
