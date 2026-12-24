// dotnet run --project verification/AsteroidDeepMiningChecks
using System.Reflection;
using System.Text;
using System.Xml.Linq;
using System.Xml.Serialization;
using MillersTide;
using Mono.Cecil;
using UnityEngine;
using CanConstructInfo = Assets.Scripts.Objects.CanConstructInfo;
using Profile = TerrainSystem.DeepMinablesGenerationData;

static void Check(bool valid, string message)
{
    if (!valid) throw new InvalidOperationException(message);
}

// Check the actual call sites used by the transpiler and the shaft hook.
using (var game = ModuleDefinition.ReadModule(typeof(Profile).Assembly.Location))
{
    var miner = game.GetType("Assets.Scripts.Objects.Pipes.DeepMiner");
    var tablet = game.GetType("Assets.Scripts.Objects.Items.DeepMinerCartridge");
    static int Count(TypeDefinition owner, string name, string member) => owner.Methods.Single(m => m.Name == name)
        .Body.Instructions.Count(i => i.Operand is MemberReference reference && reference.Name == member);
    foreach (var (owner, method) in new[] { (miner, "GetInfoPanelOperationText"), (tablet, "Redraw") })
        Check(Count(owner, method, "TryGetRegionAtWorldPosition") == 1 &&
            Count(owner, method, "DeepMinablesData") == 1 && Count(owner, method, "ToolTip") == 1,
            $"Changed survey at {method}.");
    Check(Count(miner, "GetInfoPanelOperationText", "y") == 1 &&
        Count(miner, "OnRegistered", "ResetSpawnTime") == 1 &&
        Count(miner, "SpawnOre", "SetValues") == 1 &&
        Count(miner, "OnServerExportTick", "get_IsExportChuteBlocked") == 1 &&
        Count(miner, "OnServerExportTick", "SpawnOre") == 1, "Changed native ore selection.");
    foreach (string method in new[] { "DeserializeSave", "DeserializeOnJoin", "ProcessUpdate", "DrillDownAnimation" })
        Check(Count(miner, method, "UpdateDrillShaftScale") == 1, $"Missing shaft update during {method}.");
    Console.WriteLine("PASS installed miner, scanner, output, save and network call sites");
}

string data = Path.Combine(AppContext.BaseDirectory, "../../../../../Mod/GameData");
var serializer = new XmlSerializer(typeof(Profile), new XmlRootAttribute("DeepMinables"));
foreach (string file in new[] { "MillerTideOrbitalDeep.xml", "MillerTideLunar.xml" })
foreach (var element in XDocument.Load(Path.Combine(data, file)).Root.Elements("DeepMinables"))
{
    using var reader = element.CreateReader();
    var profile = (Profile)serializer.Deserialize(reader);
    Check(profile.IsValid() && profile.Conditions.Count == 0 && profile.ConditionCollections.Count == 0 &&
        profile.GetTimeToMine() is >= 100 and <= 120, $"Invalid deep ore profile {profile.Id}");
    double total = 0;
    foreach (var weight in element.Element("ReagentMix").Attributes())
    {
        double value = (double)profile.ReagentAction.GetType().GetField(weight.Name.LocalName).GetValue(profile.ReagentAction);
        Check(value > 0 && value == (double)weight, $"Invalid weight in {profile.Id}.");
        total += value;
    }
    Check(Math.Abs(total - 1) < 1e-5, $"Unbalanced deep ore {profile.Id}.");
    DataCollection.Profiles.Add(profile.Id, profile);
}
var sites = TideAsteroidLayout.DeepSites.Append((Name: "Miller's Moon", ProfileId: "MillerTideLunarRegolith")).ToArray();
Check(sites.Length == 49 && sites.Length == DataCollection.Profiles.Count &&
    sites.Select(s => s.ProfileId).Distinct().Count() == sites.Length, "Expected one unique profile per orbital body.");
var lunarMix = DataCollection.Profiles["MillerTideLunarRegolith"].ReagentAction;
Check(lunarMix.Hydrocarbon == .20 && lunarMix.Carbon == 0 && lunarMix.Cobalt == 0, "Lunar regolith must contain 20% hydrocarbon and no cobalt.");
Check(TideAsteroidLayout.DeepSites.Any(site => DataCollection.Profiles[site.ProfileId].ReagentAction.Cobalt > 0),
    "Lost orbital deep cobalt.");
VoxelTerrain.Load(Path.Combine(data, "Worlds/MillerTide/Terrain"), TideLunarLayout.Tiles);

// Decode the authored offsets with Stationeers' Minable routine and verify the
// actual terrain that SeedOrePatch consults before creating each mineable node.
const string coal = "MillerTideLunarCoal", cobalt = "MillerTideAsteroidCobalt";
var veins = XDocument.Load(Path.Combine(data, "MillerTideAsteroidMineables.xml")).Root.Elements("OreVein")
    .Concat(XDocument.Load(Path.Combine(data, "MillerTideLunar.xml")).Root.Elements("OreVein"))
    .ToDictionary(e => (string)e.Attribute("Id"), e => (string)e.Attribute("Type"));
var coalRoots = TideLunarLayout.OrePatches.Where(p => p.VeinId == coal).Select(p => p.Root).ToHashSet();
Check(coalRoots.Count == 176 && veins[coal] == "Coal", "Permanent lunar coal seams changed.");
var original = TideLunarLayout.OrePatches.Take(1553).ToArray();
var added = TideLunarLayout.OrePatches.Skip(original.Length).ToArray();
var doubled = new[] { "Iron", "Copper", "Silicon", "Coal", "Nickel", "Silver", "Gold", "Lead" };
Check(added.Length == 971 && added.All(p => doubled.Contains(veins[p.VeinId])), "Unexpected lunar additions");
foreach (string mineral in doubled)
{
    int baseline = original.Count(p => veins[p.VeinId] == mineral);
    var more = added.Where(p => veins[p.VeinId] == mineral).ToArray();
    Check(more.Length == baseline && more.Any(p => Horizontal(p.Root) <= 100f),
        $"Expected twice the {mineral} seams and a source near the landing zone");
}
static float Horizontal(Vector3Int p) => new Vector2(p.x + 768, p.z + 768).magnitude;
Check(added.All(p => Horizontal(p.Root) is >= 80f and <= 955f && Math.Abs(p.Root.z + 768) <= 753),
    "New vein in the landing zone, polar ice or outer rim");
Console.WriteLine("PASS doubled eight minerals, all within 100 m of landing, original ice and uranium counts");
var orbitalCobalt = TideAsteroidLayout.OrePatches.Where(p => p.VeinId == cobalt).Select(p => p.Root)
    .Concat(TideAsteroidLayout.LegacyDeposits.Where(p => p.VeinId == cobalt).Select(p => p.Position)).ToArray();
Check(veins[cobalt] == "Cobalt" && orbitalCobalt.Length > 0 && !coalRoots.Overlaps(orbitalCobalt) &&
    TideAsteroidLayout.OrePatches.All(p => p.VeinId != coal), "Lost orbital cobalt or overlapped lunar coal.");
var lunarNodes = new HashSet<Vector3Int>();
var lunarTypes = new HashSet<string>();
foreach (var (root, id, packed) in TideLunarLayout.OrePatches)
{
    var offsets = Convert.FromBase64String(packed);
    Check(offsets.Length is > 0 and <= 762 && offsets.Length % 3 == 0 &&
        veins.TryGetValue(id, out var type) && type != "Cobalt" && TideLunarSite.Contains(root) &&
        VoxelTerrain.GetReadonlyDensityWorldSpace(root + Vector3Int.up) < 128,
        $"Invalid lunar seam at {root}.");
    lunarTypes.Add(id);
    bool foundRoot = false;
    for (int k = 0; k < offsets.Length; k += 3)
    {
        var point = TerrainSystem.Minable.WorldPositionInt(offsets[k], offsets[k+1], offsets[k+2], root);
        Check(Math.Abs(point.x - root.x) <= 3 && Math.Abs(point.z - root.z) <= 3, "Seam exceeds the impact exclusion check");
        foundRoot |= point == root;
        if (!lunarNodes.Add(point) || VoxelTerrain.GetDensityWorldSpace(point) < 0.5f)
            throw new InvalidOperationException($"Overlapping or unsupported lunar ore at {point}.");
    }
    Check(foundRoot, $"Unmineable lunar root at {root}.");
}
Check(lunarTypes.Count >= 13 && new[] { "Iron", "Ice", "Oxite", "Nitrice", "Volatiles" }
    .All(type => lunarTypes.Contains("MillerTideAsteroid" + type)), "Missing lunar ice or mineral classes.");
Console.WriteLine($"PASS {coalRoots.Count} lunar coal seams, 20% hydrocarbon regolith, {orbitalCobalt.Length} orbital cobalt roots retained");
Console.WriteLine($"PASS {lunarNodes.Count} lunar ore nodes in {TideLunarLayout.OrePatches.Length} seams, {lunarTypes.Count} types");

static T Hook<T>(string name) where T : Delegate => typeof(TideAsteroidDeepMining)
    .GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static).CreateDelegate<T>();
var select = Hook<SelectDeposit>("SelectDeposit");
var construct = Hook<CheckFoundation>("CheckFoundation");
var stop = Hook<StopAtCore>("StopAtCore");
var ore = Hook<Func<List<Profile>, Thing, List<Profile>>>("ReadProfiles");
var name = Hook<ReadRegion>("ReadRegion");
var distance = Hook<Func<float, DeepMiner, float>>("ReadDistance");
var export = Hook<Func<DeepMiner, Profile, bool>>("CanExport");
var spawn = Hook<Func<DeepMiner, bool>>("SpawnBatch");
var ice = Hook<Func<DeepMiner, System.Random, bool>>("TrySpawnIce");
var contents = Hook<Action<Trading.ActionData, StringBuilder, int, Assets.Scripts.Objects.Thing, Thing>>("ReadContents");
var reagents = new TestReagents();
string ReadText(Thing device)
{
    var text = new StringBuilder();
    contents(reagents, text, 0, null, device);
    return text.ToString();
}
string nativeText = "Native metal mix" + Environment.NewLine;
var surface = new List<Profile> { new() { Id = "Surface" } };
var tabletReader = new DeepMinerCartridge();
var cursor = new DeepMiner { IsCursor = true };
int positions = 0, iceBatches = 0, oreBatches = 0;
for (int i = 0; i < sites.Length; i++)
{
    var site = sites[i];
    bool lunar = i == 48;
    var center = lunar ? Vector3Int.RoundToInt(TideLunarSite.Center) : TideAsteroidLayout.Centers[i];
    var field = lunar ? TideLunarSite.Terrain : TideAsteroidLayout.Fields[i];
    var expected = DataCollection.Profiles[site.ProfileId];
    string[] ids = lunar ? ["MillerTideAsteroidIce", "MillerTideAsteroidOxite", "MillerTideAsteroidVolatiles"]
        : TideAsteroidIce.DeepIds(i);
    // Directly above the correct X/Z but well away from its rock must not
    // pick up either the asteroid or the basin on the planet below.
    tabletReader.ThingTransformPosition = new Vector3(center.x, field.max.y + 25f, center.z);
    Check(ore(surface, tabletReader).Count == 0 && ReadText(tabletReader) == nativeText,
        $"Phantom deposit above {site.Name}.");
    foreach (int dx in new[] { -6, 0, 6 })
    foreach (int dz in new[] { -6, 0, 6 })
    {
        int x = (center.x | 1) + dx, z = (center.z | 1) + dz;
        var origin = new Vector3Int(x, (int)field.max.y | 1, z);
        while (origin.y > center.y && !VoxelTerrain.SupportsMiner(origin))
            origin.y -= 2;
        Check(origin.y > center.y, $"No supported surface at {site.Name} {origin}.");
        var machine = new DeepMiner { Position = origin };
        cursor.ThingTransformPosition = origin;
        tabletReader.ThingTransformPosition = origin + 2f * Vector3.up;
        Profile assigned = surface[0];
        var placement = CanConstructInfo.ValidPlacement;
        construct(cursor, ref placement);
        Check(placement.CanConstruct && select(machine, ref assigned) && assigned == expected &&
            export(machine, assigned), $"Unavailable miner at {site.Name} {origin}.");
        var blocked = CanConstructInfo.InvalidPlacement("Occupied");
        construct(cursor, ref blocked);
        Check(!blocked.CanConstruct && blocked.ErrorMessage == "Occupied", "Replaced native placement rejection.");
        foreach (Thing device in new Thing[] { machine, tabletReader })
        {
            Check(name(null, origin, out var region, device) && (string)region.Name == site.Name &&
                ore(surface, device).Single() == assigned, $"Wrong {device.GetType().Name} reading at {site.Name} {origin}.");
            string text = ReadText(device);
            Check(text.StartsWith(nativeText) && text.Contains("Ice 25%") &&
                ids.All(id => text.Contains(TideAsteroidIce.Label(id))), "Incorrect deep ice readout.");
        }
        Check(TideAsteroidDeepMining.FindBore(origin, out int y) == i && y < origin.y &&
            distance(origin.y, machine) == origin.y - y - 0.5f, $"Incorrect drilling depth on {site.Name}.");
        if (lunar) Check(origin.y - y <= 32, $"Lunar bore exceeded 32 metres at {origin}.");
        var bit = new MillersTide.Transform { position = origin };
        bool reached = false;
        stop(machine, bit, ref reached);
        Check(!reached && bit.position.y == origin.y, "Drill finished before drilling.");
        for (int level = origin.y; level >= y; level--)
        for (int a = 0; a <= 1; a++)
        for (int b = 0; b <= 1; b++)
            VoxelTerrain.Excavated.Add(new Vector3Int(x - a, level, z - b));
        bit.position = new Vector3(x, y + 0.4f, z);
        stop(machine, bit, ref reached);
        Check(reached && bit.position.y == y + 0.5f && distance(bit.position.y, machine) == 0f,
            $"Missed asteroid bedrock at {site.Name}.");
        for (int chance = 0; chance < 4; chance++)
        for (int type = 0; type < 3; type++)
        for (int count = 3; count <= 5; count++)
        {
            bool emitted = ice(machine, new BatchRoll(chance, type, count));
            var output = machine.ExportSlot.Occupant;
            if (chance == 0)
            {
                Check(emitted && output?.Id == ids[type] && output.Quantity == count, "Incorrect ice stack.");
                Check(!ice(machine, new BatchRoll(0, 0, 3)), "Occupied slot overwritten.");
                machine.ExportSlot.Occupant = null;
                iceBatches++;
            }
            else
            {
                Check(!emitted && output == null && assigned == expected, "Native ore cycle replaced.");
                oreBatches++;
            }
        }
        TideAsteroidIce.Missing = true;
        Check(!ice(machine, new BatchRoll(0, 0, 3)) && spawn(machine), "Missing ice prefab lost an ore cycle.");
        TideAsteroidIce.Missing = false;
        GameManager.RunSimulation = false;
        Check(!ice(machine, new BatchRoll(0, 1, 4)) && machine.ExportSlot.Occupant == null, "Client generated ice.");
        GameManager.RunSimulation = true;
        var loaded = new DeepMiner { Position = origin };
        Check(select(loaded, ref assigned) && assigned == expected && export(loaded, assigned) &&
            distance(bit.position.y, loaded) == 0f, "Excavation moved the bedrock after loading.");
        bit.position = new Vector3(x, 0f, z);
        reached = false;
        stop(loaded, bit, ref reached);
        Check(reached && bit.position.y == y + 0.5f, "Legacy shaft extended below the asteroid.");
        VoxelTerrain.Excavated.Add(new Vector3Int(x, y - 1, z));
        Check(!export(loaded, assigned) && ore(surface, loaded).Count == 0 &&
            !ice(loaded, new BatchRoll(0, 1, 4)), "Mined out foundation still producing.");
        VoxelTerrain.Excavated.Clear();
        positions++;
    }
}
Console.WriteLine($"PASS {positions} drill and scanner positions on {sites.Length - 1} asteroids and Miller's Moon, including reloads");
Check(oreBatches == 3 * iceBatches, "Incorrect ice share.");
Console.WriteLine($"PASS {iceBatches} ice outcomes and {oreBatches} native ore outcomes, missing prefabs and client guards");

var rig = new DeepMiner { Position = new Vector3(0, 1900, 0) };
tabletReader.ThingTransformPosition = rig.Position;
cursor.ThingTransformPosition = rig.Position;
var emptyPlacement = CanConstructInfo.ValidPlacement;
construct(cursor, ref emptyPlacement);
Profile deposit = surface[0];
Check(ore(surface, tabletReader).Count == 0 && name(null, rig.Position, out var empty, tabletReader) &&
    (string)empty.Name == "Open orbit" && !select(rig, ref deposit) && deposit == null &&
    !emptyPlacement.CanConstruct && !export(rig, surface[0]) && !ice(rig, new BatchRoll(0, 1, 4)),
    "Surface bleed into empty orbit.");
foreach (var (world, altitude) in new[] { (TidePlugin.WorldId, 10), ("Mars", 1900) })
{
    MillersTide.WorldManager.CurrentWorldId = world;
    rig.Position = tabletReader.ThingTransformPosition = Vector3.up * altitude;
    deposit = surface[0];
    Check(ore(surface, tabletReader) == surface && name(null, rig.Position, out var region, tabletReader) &&
        region == RegionManager.Surface && select(rig, ref deposit) && deposit == surface[0] &&
        distance(altitude, rig) == altitude && !ice(rig, new BatchRoll(0, 1, 4)) &&
        ReadText(tabletReader) == nativeText && ReadText(rig) == nativeText, $"Changed normal behavior on {world}.");
}
Console.WriteLine("PASS empty orbit, planetary surface and unrelated world");

delegate bool SelectDeposit(DeepMiner machine, ref Profile assigned);
delegate void CheckFoundation(DeepMiner machine, ref CanConstructInfo result);
delegate void StopAtCore(DeepMiner machine, MillersTide.Transform bit, ref bool reached);
delegate bool ReadRegion(RegionSet set, Vector3 point, out Region region, Thing reader);
