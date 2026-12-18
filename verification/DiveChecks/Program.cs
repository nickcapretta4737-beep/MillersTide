using System.Text;
using System.Xml.Linq;
using static MillersTide.TideDivePlan;
using static MillersTide.TideDiveSites;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

// A saved bit points to a site by index. Reordering the list would move old claims.
string[] savedNames = { "Bell Rock", "Broken Keel", "Kestrel", "Cold Current", "Red Hook",
    "The Narrows", "Lookout", "Lost Signal", "Lantern", "Afterglow",
    "Nereid", "Pelagos", "Hadal", "Meridian", "Limen" };
Check(Sites.Select(s => s.Name).SequenceEqual(savedNames), "Dive save IDs changed.");
Check(FirstFacility == 10 && All == 0x7fff, "Unexpected placement bits.");

static void CheckArchive()
{
    const string root = "<WorldData><Name>Marée</Name></WorldData>";
    const string suffix = "<?MillerTideRodStrikes abc?>\n<?MillerTideOrbitalOutpost 4?>\n" +
        "<?MillerTideAtmosphere 5?>\n<?MillerTideState YWJj?>\n";
    Check(ReadStamp(root + suffix) == 0 && ReadStamp("") == 0, "Older worlds should have no claims.");
    for (int mask = 0; mask <= All; mask++)
    {
        string stamp = Stamp(mask);
        Check(stamp == $"\n<?MillerTideDives {mask:X8}?>\n", $"Unexpected stamp for mask {mask}.");
        byte[] bytes = Encoding.UTF8.GetBytes(root + stamp + suffix);
        var document = XDocument.Load(new MemoryStream(bytes));
        Check(document.Root.Element("Name").Value == "Marée", "Dive progress altered native XML.");
        Check(ReadStamp(Encoding.UTF8.GetString(bytes).TrimEnd()) == mask, $"Lost claims for mask {mask}.");
    }
    Check(ReadStamp(Stamp(9) + Stamp(20)) == 20, "Latest claim should win.");
    Check(ReadStamp("<?MillerTideDives 800001ab?>") == 0x1ab, "Unexpected high bits or lowercase parsing.");
    Check(ReadStamp("<?MillerTideDives FFFFFFFF?>") == All, "All claimed sites should remain claimed.");
    // Once the marker is present, invalid progress must never replenish old lockers.
    foreach (string payload in new[] { "", "?>", "00000001", "00000001?", "0000000?>", "000000001?>",
        "zzz00001?>", "0000-001?>", "0000000 ?>", " 0000000?>" })
        Check(ReadStamp(Stamp(1) + "<?MillerTideDives " + payload + suffix) == All,
            $"Damaged progress could restock a ruin: [{payload}].");
}

static void CheckLayout(int index)
{
    var site = Sites[index];
    bool lab = (index & 1) != 0;
    var parts = Layout(index);
    void Require(bool ok, string message) => Check(ok, $"{site.Name}: {message}");
    Require((site.X & site.Y & site.Z & 1) == 1 && site.Y == 15, "off the surveyed grid.");
    Require(!Sites.Take(index).Any(s => Math.Abs(s.X - site.X) <= 10 && Math.Abs(s.Z - site.Z) <= 10),
        "overlapping sites.");
    Require(parts.SequenceEqual(Layout(index)), "layout changed on reload.");
    Require(parts.Select(p => (p.X, p.Y, p.Z)).Distinct().Count() == parts.Count, "duplicate part position.");
    var frames = parts.Where(p => p.Id == Frame).Select(p => (p.X, p.Y, p.Z)).ToHashSet();
    bool Floor(int x, int z) => frames.Contains((x, -2, z));
    Require(Floor(0, 2) && frames.Count(f => f.Y == -2) == (index >= FirstFacility ? 23 : lab ? 10 : 7),
        "missing deck.");

    foreach (var p in parts)
    {
        Require(Math.Abs(p.X) <= 5 && Math.Abs(p.Z) <= 5 && p.Y is >= -2 and <= 1,
            $"{p.Id} extends beyond the surveyed footprint.");
        Require(p.Yaw is 0 or 90 or 180 or 270 && p.Pitch is 0 or 90, $"invalid rotation for {p.Id}.");
        bool aligned = ((p.X | p.Z) & 1) == 0;
        if (p.Id == Frame)
            Require(aligned && p.Y is -2 or 0 && Floor(p.X, p.Z), "frame off the deck grid.");
        else if (p.Id == Pane && p.Pitch == 90)
            Require(p.Y == 1 && Floor(p.X, p.Z), "misplaced canopy.");
        else if (p.Id == Pane)
        {
            bool supported = p.Yaw % 180 == 0
                ? Floor(p.X, p.Z - 1) || Floor(p.X, p.Z + 1)
                : Floor(p.X - 1, p.Z) || Floor(p.X + 1, p.Z);
            Require(p.Y == 0 && supported, "wall off the deck edge.");
        }
        else if (p.Id == "StructureComputerBigScreenWallMounted")
            Require(p.Y == 0 && p.Yaw == 0 && frames.Contains((p.X, 0, p.Z - 1)), "unsupported display.");
        else
            Require(p.Y == -1 && p.Pitch == 0 && Floor(p.X, p.Z), $"no native floor under {p.Id}.");
    }

    bool Clear(int x, int z) => !parts.Any(p => p.Y > -2 && p.X == x && p.Z == z);
    Require(parts.Where(p => p.Id == Locker).SequenceEqual(Lockers(index)), "locker lookup disagrees with layout.");
    if (index >= FirstFacility)
    {
        var caches = Lockers(index).ToArray();
        Require(caches.Length == 3 && caches.Select(p => p.Compartment).Distinct().Count() == 3,
            "three distinct compartments required.");
        Require(caches.Select(p => p.Label).Distinct().Count() == 3 &&
            caches.All(p => p.Label.StartsWith(site.Name + " • ")), "ambiguous locker names.");
        foreach (var cache in caches)
        {
            Require(cache.Z == -4 && cache.Yaw == 0 && (cache.X, cache.Color) == (cache.Compartment switch
            {
                Bay.Samples => (-2, "Orange"), Bay.Engineering => (2, "Orange"), Bay.Archive => (0, "Orange"),
                _ => throw new InvalidOperationException("Unexpected compartment")
            }), "missing or inaccessible locker.");
            for (int z = -3; z <= 2; z++) Require(Clear(cache.X, z), "blocked compartment approach.");
        }
        for (int x = -5; x <= 5; x++) Require(Clear(x, 2), "blocked gallery or side exit.");
        for (int z = 2; z <= 5; z++) Require(Clear(0, z), "blocked entrance.");
        foreach (int x in new[] { -1, 1 })
            foreach (int z in new[] { -2, -4 })
                Require(parts.Any(p => p.Id == Pane && p.X == x && p.Z == z && p.Pitch == 0),
                    "missing partition.");
        return;
    }
    var locker = parts.Single(p => p.Id == Locker);
    Require((locker.X, locker.Y, locker.Z, locker.Yaw) == (0, -1, 0, 0) && locker.Color == "Orange",
        "salvage locker misplaced.");
    Require(locker.Label == LockerName(index) && locker.Label == site.Name +
        (lab ? " • Research salvage" : " • Crew salvage"), "wrong salvage label.");
    Require(parts.Any(p => p.Id == "StructureComputerBigScreenWallMounted") == lab &&
        parts.Any(p => p.Id == "StructureStorageLocker") != lab, "wrong room type.");

    // Trace cell centers AND the intervening wall faces down the front aisle and out the side.
    for (int d = 1; d <= 5; d++)
        Require(Clear(0, d) && Clear(d, 2), "blocked approach or side exit.");
    Require(!parts.Any(p => p.X == 0 && p.Z == 0 && p.Y >= 0), "covered locker hatch.");
}

static void CheckCargo(int index, int[] seeds)
{
    bool lab = (index & 1) != 0;
    string[] alloys = { "ItemStelliteIngot", "ItemAstroloyIngot", "ItemInconelIngot" };
    var observed = new HashSet<string>();
    var first = Cargo(index, seeds[0]);
    bool variesBySeed = false, variesBySite = false;
    foreach (int seed in seeds)
    {
        var items = Cargo(index, seed);
        string context = $"{Sites[index].Name}, seed {seed}";
        Check(items.SequenceEqual(Cargo(index, seed)), $"Cargo changed on reload at {context}.");
        variesBySeed |= !items.SequenceEqual(first);
        variesBySite |= !items.SequenceEqual(Cargo((index + 2) % FirstFacility, seed));
        Check(items.Length == 4 && items.Select(i => i.Id).Distinct().Count() == 4,
            $"Expected four distinct stacks at {context}.");
        Check(items.Count(i => alloys.Contains(i.Id)) == (lab ? 1 : 0), $"Wrong alloy count at {context}.");
        foreach (var (id, count) in items)
        {
            observed.Add(id);
            bool valid = id switch
            {
                "ItemSteelSheets" => !lab && count is >= 4 and <= 8,
                "ItemCableCoilHeavy" => !lab && count is >= 3 and <= 5,
                "ItemSolderIngot" => !lab && count == 4,
                "ItemGoldIngot" => !lab && count is >= 2 and <= 4,
                "ItemStelliteGlassSheets" => lab && count == 2,
                "ItemElectrumIngot" => lab && count is >= 4 and <= 8,
                "ItemElectronicParts" => lab && count == 3,
                _ => lab && alloys.Contains(id) && count is >= 3 and <= 6
            };
            Check(valid, $"Unexpected {count} × {id} at {context}.");
        }
    }
    Check(variesBySeed && variesBySite && (!lab || alloys.All(observed.Contains)),
        $"Missing cargo variety at {Sites[index].Name}.");
}

static void CheckFacilityCargo(int index, int[] seeds)
{
    int legacy = ReadStamp("<?MillerTideDives 000003FF?>");
    Check(legacy == 0x3ff && (legacy & (1 << index)) == 0, "Old save already spawned a new lab.");
    var alloys = new HashSet<string>();
    foreach (int seed in seeds)
    {
        foreach (var locker in Lockers(index))
        {
            var items = Cargo(index, seed, locker.Compartment);
            Check(items.SequenceEqual(Cargo(index, seed, locker.Compartment)), "Contents changed on reload.");
        }
        var archive = Cargo(index, seed, Bay.Archive);
        var lab = Cargo(index, seed, Bay.Samples);
        var workshop = Cargo(index, seed, Bay.Engineering);
        Check(lab.Length == 2 && lab[0] is ("ItemElectrumIngot", >= 3 and <= 5) &&
            lab[1].Count is >= 2 and <= 3 && archive.Length == 2 &&
            archive[0] is ("ItemElectronicParts", >= 2 and <= 4) && archive[1] == ("ItemGoldIngot", 2) &&
            workshop.Length == 2 && workshop[0] == ("ItemStelliteGlassSheets", 2) &&
            workshop[1] is ("ItemSolderIngot", >= 3 and <= 4), "Unexpected lab salvage.");
        alloys.Add(lab[1].Id);
    }
    Check(alloys.SetEquals(new[] { "ItemStelliteIngot", "ItemAstroloyIngot", "ItemInconelIngot" }), "Alloy pool.");
}

int[] seeds = Enumerable.Range(-256, 512).Append(int.MinValue).Append(int.MaxValue).ToArray();
for (int index = 0; index < Sites.Length; index++)
{
    CheckLayout(index);
    if (index < FirstFacility) CheckCargo(index, seeds);
    else CheckFacilityCargo(index, seeds);
}
Console.WriteLine($"PASS {Sites.Length} submerged layouts, deck supports, open approaches and {Enumerable.Range(0, Sites.Length).SelectMany(Lockers).Count() * seeds.Length} seeded lockers.");
CheckArchive();
Console.WriteLine($"PASS {All + 1} XML placement masks, legacy worlds, duplicate and malformed records.");
