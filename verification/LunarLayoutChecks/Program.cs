// dotnet run --project verification/LunarLayoutChecks -c Release
using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using System.Xml.Linq;
using System.Text.RegularExpressions;
using Assets.Scripts.Serialization;
using LaunchPadBooster.Networking;
using MillersTide;
using Mono.Cecil;
using TerrainSystem;
using UnityEngine;

static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
static void Check(bool valid, string message)
{
    if (!valid) throw new InvalidOperationException(message);
}

// Verify call order on the installed game without running Unity or applying patches.
using (var game = ModuleDefinition.ReadModule(typeof(ReadonlyVoxelOctree).Assembly.Location))
{
    string[] Calls(string owner, string asyncName) => game.GetType(owner).NestedTypes
        .Single(t => t.Name.StartsWith("<" + asyncName + ">")).Methods.Single(m => m.Name == "MoveNext")
        .Body.Instructions.Select(i => i.Operand).OfType<MethodReference>()
        .Select(m => m.DeclaringType.Name + "." + m.Name).ToArray();
    var host = Calls("Assets.Scripts.Serialization.XmlSaveLoad", "LoadWorld");
    var client = Calls("Assets.Scripts.NetworkClient", "ProcessJoinData");
    static void Ordered(string[] calls, params string[] wanted)
    {
        int last = -1;
        foreach (string name in wanted)
        {
            last = Array.IndexOf(calls, name, last + 1);
            Check(last >= 0, "Missing or reordered native call " + name);
        }
    }
    Ordered(host, "XmlSerialization.Deserialize", "VoxelTerrain.LoadTerrain", "VoxelTerrain.IsChecksumValid",
        "VoxelTerrain.Deserialize");
    Ordered(client, "GameManager.DeserializeGameTime", "WorldManager.DeserializeOnJoin", "VoxelTerrain.LoadTerrain",
        "Vein.DeserializeOnJoin", "VoxelTerrain.DeSerializeOnJoin");
    Ordered(Calls("TerrainSystem.OctTreeCluster", "Deserialize"), "LoadTerrainJob..ctor");
    var job = game.GetType("TerrainSystem.LoadTerrainJob");
    Check(job.Methods.Single(m => m.IsConstructor && !m.IsStatic).Body.Instructions.Any(i =>
        i.Operand is MethodReference r && r.FullName.Contains("System.IO.File::Exists")),
        "The game no longer tests the terrain path in the constructor");
}

static int Checksum(Stream input)
{
    using var gzip = new GZipStream(input, CompressionMode.Decompress);
    using var data = new MemoryStream();
    gzip.CopyTo(data);
    data.Seek(-4, SeekOrigin.End);
    using var reader = new BinaryReader(data);
    return reader.ReadInt32();
}

string root = Path.GetFullPath(Path.Combine(Here(), "../.."));
string terrain = Path.Combine(root, "Mod/GameData/Worlds/MillerTide/Terrain");
string PathAt(int i) => Path.Combine(terrain, $"Terrain{i}.dat");
int[] current = Enumerable.Range(0, 64).Select(i => File.Exists(PathAt(i)) ? Checksum(File.OpenRead(PathAt(i))) : 0).ToArray();
int[] stable = File.ReadLines(Path.Combine(root, "verification/LunarSaveChecks/PreLunar.csv")).First()
    .Split(',').Select(int.Parse).ToArray();
int[] original = stable.ToArray();
int[] oldSlots = { 16, 20, 48, 17, 21, 49, 24, 28 };
foreach (int lower in oldSlots)
{
    Check(current[lower] == 0 && current[lower + 2] != 0, "Missing or duplicated lunar terrain");
    original[lower] = current[lower + 2];
}

// When the original builds are available compare all tiles, including the
// stable planetary and asteroid slots. Never depend on a player's save.
foreach (string version in new[] { "0.2.0", "0.2.1" })
{
    string path = Path.Combine(root, $"dist/MillersTideLunar-{version}.zip");
    if (!File.Exists(path)) path = Path.Combine(root, "..", "MillerTidesLunar", "dist", Path.GetFileName(path));
    if (!File.Exists(path)) continue;
    using var zip = ZipFile.OpenRead(path);
    for (int i = 0; i < original.Length; ++i)
    {
        var entry = zip.Entries.SingleOrDefault(e => e.Name == $"Terrain{i}.dat");
        int saved = entry == null ? 0 : Checksum(entry.Open());
        Check(saved == original[i], $"Unexpected {version} terrain at {i}");
    }
    Console.WriteLine($"PASS {version} archive matches all 64 legacy slots");
}

const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Static;
var begin = typeof(TideLunarLayoutLoader).GetMethod("BeginLoad", Private).CreateDelegate<Action<TerrainSettings, bool>>();
var select = typeof(TideLunarLayoutLoader).GetMethod("SelectTile", Private).CreateDelegate<TileSelection>();
var settings = (TerrainSettings)RuntimeHelpers.GetUninitializedObject(typeof(TerrainSettings));
settings.Size = 4096;
var world = (XmlSaveLoad.WorldData)RuntimeHelpers.GetUninitializedObject(typeof(XmlSaveLoad.WorldData));
world.WorldSetting = new SerializedId { Id = TidePlugin.WorldId };
void Read(int[] header)
{
    world.TerrainChunkChecksums = header?.ToArray();
    TideLunarLayoutLoader.OnRead(world);
    Check(header == null || world.TerrainChunkChecksums.SequenceEqual(header), "Mutated save header");
}
void Load(int[] header, bool expected)
{
    Read(header);
    begin(settings, false);
    Check(TideLunarSite.Legacy == expected, "Wrong saved layout");
}
void TestSlots(int[] header)
{
    var paths = Enumerable.Range(0, 64).ToDictionary(PathAt);
    for (int i = 0; i < 64; ++i)
    {
        string path = PathAt(i);
        var tile = MillersTide.VoxelTerrain.ReadOnlyOctree.Octrees[i];
        select(ref path, tile);
        var job = new LoadTerrainJob(path, tile);
        Check(job.Target == tile && (header[i] == 0 ? job.Path == null : job.Path == path),
            $"The game scheduled a missing or misplaced tile {i}");
        Check(paths.TryGetValue(path, out int mapped) && current[mapped] == header[i], $"Wrong source for tile {i}");
        if (i == mapped) continue;
        Check(oldSlots.Contains(i & ~2) && (i ^ mapped) == 2, $"Unrelated slot {i} changed");
    }
}
Load(original, true);
TestSlots(original);
Check(TideLunarSite.Spawn.y == 2360, "Legacy pad height");
string unrelated = PathAt(16);
select(ref unrelated, new ReadonlyVoxelOctree(16));
Check(unrelated == PathAt(16), "Changed an unrelated tree");
Load(current, false);
TestSlots(current);
Check(TideLunarSite.Spawn.y == 3384, "Raised pad height");
Load(stable, false);
Load(null, false);
Load(original[1..], false);
Load([..original, 0], false);
for (int i = 0; i < original.Length; ++i)
{
    int[] unknown = original.ToArray();
    unknown[i] ^= 1;
    Load(unknown, false);
}
Read(original);
begin(settings, true);
Check(!TideLunarSite.Legacy, "Legacy selection leaked into new game");
Read(original);
MillersTide.WorldSetting.Current.Id = "Other";
begin(settings, false);
Check(!TideLunarSite.Legacy, "Changed another world");
MillersTide.WorldSetting.Current.Id = TidePlugin.WorldId;
settings.Size = 2048;
Load(original, false);
settings.Size = 4096;
Console.WriteLine("PASS legacy, raised, stable, malformed, 64 altered headers, new worlds and world isolation");

// Read only the saved base header and first-landing receipt. No game loading,
// save rewriting or copying player details into test fixtures.
foreach (string file in args)
{
    using var zip = ZipFile.OpenRead(file);
    using var xml = zip.GetEntry("world.xml").Open();
    var doc = XDocument.Load(xml);
    var header = doc.Descendants("TerrainChunkChecksums").Single().Elements().Select(x => (int)x).ToArray();
    var tag = doc.Nodes().OfType<XProcessingInstruction>().Single(x => x.Target == "MillerTideFirstLanding");
    var receipt = Regex.Match(tag.Data, "[0-9A-F]{32}$").Value;
    Check(receipt.Length == 32, "Missing lunar landing receipt");
    var mount = doc.Descendants("PrefabName").Single(x => x.Value == "StructureLaunchMountOrbital" &&
        (float)x.Parent.Element("WorldPosition").Element("y") == 2361f).Parent;
    var point = mount.Element("WorldPosition");
    var data = (ThingSaveData)RuntimeHelpers.GetUninitializedObject(typeof(ThingSaveData));
    data.ReferenceId = (long)mount.Element("ReferenceId");
    data.PrefabName = (string)mount.Element("PrefabName");
    data.WorldPosition = new Vector3((float)point.Element("x"), (float)point.Element("y"), (float)point.Element("z"));
    world.OrderedThings = [data];
    Read(header);
    TideLunarLayoutLoader.OnRead(world, receipt);
    begin(settings, false);
    Check(TideLunarSite.Legacy, "Failed to recover the old Moon");
    TestSlots(original);
    Check(world.TerrainChunkChecksums.SequenceEqual(header), "Save header changed");
    Read(stable);
    data.ReferenceId++;
    TideLunarLayoutLoader.OnRead(world, receipt);
    begin(settings, false);
    Check(!TideLunarSite.Legacy, "Unrelated pad identified as a lunar save");
    data.ReferenceId--;
    data.WorldPosition += Vector3.up * 1024;
    TideLunarLayoutLoader.OnRead(world, receipt);
    begin(settings, false);
    Check(!TideLunarSite.Legacy, "Wrong altitude identified as a lower Moon");
    world.OrderedThings = null;
    Console.WriteLine("PASS read-only save and native terrain jobs " + Path.GetFileName(file));
}

// Execute the mod serializer with the installed game's reader/writer. The
// constructor registers Unity hooks, so only instantiate the serializer here.
var prefix = (IJoinPrefixSerializer)RuntimeHelpers.GetUninitializedObject(typeof(TideLunarLayoutLoader));
foreach (bool old in new[] { true, false, true })
{
    Load(old ? original : current, old);
    using var writer = new RocketBinaryWriter(16);
    prefix.SerializeJoinPrefix(writer);
    Check(writer.Position == 1, "Unexpected layout section size");
    writer.WriteInt32(1234567);
    // Unity's mscorlib Span<T> signature cannot be called directly on CoreCLR.
    var bytes = (byte[])typeof(RocketBinaryWriter).GetField("_buffer",
        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(writer);
    var reader = new RocketBinaryReader(new MemoryStream(bytes, 0, writer.Position));
    MillersTide.NetworkManager.IsClient = true;
    Read(old ? current : original);
    prefix.DeserializeJoinPrefix(reader);
    begin(settings, false);
    Check(TideLunarSite.Legacy == old && reader.ReadInt32() == 1234567, "Layout or reader alignment changed");
    begin(settings, false);
    Check(!TideLunarSite.Legacy, "Stale client selection");
    MillersTide.NetworkManager.IsClient = false;
}
Console.WriteLine("PASS LaunchPad join prefix, native reader alignment and reconnects");

delegate void TileSelection(ref string path, ReadonlyVoxelOctree tile);

namespace MillersTide
{
    internal static class TidePlugin { internal const string WorldId = "MillerTide", ModId = "test"; }
    internal sealed class WorldSetting
    {
        internal static readonly WorldSetting Current = new();
        internal string Id = TidePlugin.WorldId;
    }
    internal static class NetworkManager { internal static bool IsClient; }
    internal static class VoxelTerrain
    {
        internal sealed class Cluster
        {
            internal readonly ReadonlyVoxelOctree[] Octrees = Enumerable.Range(0, 64).Select(i => new ReadonlyVoxelOctree(i)).ToArray();
        }
        internal static readonly Cluster ReadOnlyOctree = new();
        internal static void LoadTerrain(TerrainSettings settings, bool newGame) => throw new NotSupportedException();
        internal static byte GetReadonlyDensityWorldSpace(Vector3Int p) => throw new NotSupportedException();
    }
}
