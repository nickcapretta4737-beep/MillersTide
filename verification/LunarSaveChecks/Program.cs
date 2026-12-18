using System.IO.Compression;
using System.Runtime.CompilerServices;
using Assets.Scripts;
using HarmonyLib;
using MillersTide;
using TerrainSystem;

// Run with dotnet run --project verification/LunarSaveChecks
// Optionally pass CSV files with one 64-value TerrainChunkChecksums array per row.
static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
static void Check(bool passed, string message)
{
    if (!passed) throw new InvalidOperationException(message);
}

// ReadonlyVoxelOctree.Deserialize loads an absent V2 tile as empty, and reads the
// signed checksum after the serialized octree on each populated tile.
static int ReadTile(string path)
{
    if (!File.Exists(path)) return 0;
    using var zip = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
    using var data = new MemoryStream();
    zip.CopyTo(data);
    using var reader = new BinaryReader(data);
    data.Position = 0;
    Check(reader.ReadInt32() == 10, $"Unexpected tile depth at {path}");
    data.Seek(-4, SeekOrigin.End);
    return reader.ReadInt32();
}

using var patch = new TideAsteroidTerrain();
var validate = Harmony.After["IsChecksumValid"].CreateDelegate<ChecksumCheck>();
bool Accepted(int[] saved, bool native = false)
{
    validate(saved, ref native);
    return native;
}

var terrain = Path.Combine(Here(), "../../Mod/GameData/Worlds/MillerTide/Terrain");
var tiles = VoxelTerrain.ReadOnlyOctree.Octrees;
for (int i = 0; i < tiles.Length; i++)
    tiles[i].CheckSum = ReadTile(Path.Combine(terrain, $"Terrain{i}.dat"));
var current = tiles.Select(t => t.CheckSum).ToArray();
var signatures = File.ReadAllLines(Path.Combine(Here(), "PreLunar.csv"));
int checkedHeaders = 0;
foreach (var row in signatures.Concat(args.SelectMany(path => File.ReadLines(path))))
{
    int[] saved = row.Split(',').Select(int.Parse).ToArray();
    var original = saved.ToArray();
    Check(saved.Length == 64 && !saved.SequenceEqual(current), "Expected a pre-lunar world");
    Check(Accepted(saved), $"Valid world header {checkedHeaders} rejected");
    Check(saved.SequenceEqual(original), "Save data was modified during migration");
    if (checkedHeaders == 0)
    {
        var changed = Enumerable.Range(0, 64).Where(i => current[i] != saved[i]);
        Check(changed.SequenceEqual(TideLunarLayout.Tiles.Order()), "Stable migration changed other tiles");
        Check(TideLunarLayout.Tiles.All(i => saved[i] == 0), "Nonempty stable tiles would be replaced");
    }
    for (int i = 0; i < saved.Length; i++)
    {
        saved[i] ^= 1;
        Check(!Accepted(saved), $"Unknown save checksum accepted at tile {i}");
        saved[i] ^= 1;
        tiles[i].CheckSum ^= 1;
        Check(!Accepted(saved), $"Unknown installed checksum accepted at tile {i}");
        tiles[i].CheckSum ^= 1;
    }
    checkedHeaders++;
}
var stable = signatures[0].Split(',').Select(int.Parse).ToArray();
foreach (int upper in TideLunarLayout.Tiles)
    (tiles[upper], tiles[upper ^ 2]) = (tiles[upper ^ 2], tiles[upper]);
Check(!TideAsteroidTerrain.LunarTerrainLoaded() && !Accepted(stable), "Unexpected legacy tiles accepted");
TideLunarSite.SelectLayout(true);
Check(TideAsteroidTerrain.LunarTerrainLoaded() && Accepted(stable), "Missing Moon cannot be restored");
foreach (int upper in TideLunarLayout.Tiles)
{
    var old = tiles[upper ^ 2];
    old.CheckSum ^= 1;
    Check(!Accepted(stable), "Bad legacy tile passed recovery");
    old.CheckSum ^= 1;
}
foreach (int upper in TideLunarLayout.Tiles)
    (tiles[upper], tiles[upper ^ 2]) = (tiles[upper ^ 2], tiles[upper]);
TideLunarSite.SelectLayout(false);
Console.WriteLine("PASS lower Moon recovery, missing and wrong-layer safeguards");
Check(!Accepted(null) && !Accepted(stable[1..]) && !Accepted([..stable, 0]), "Malformed array accepted");
WorldSetting.Current.Id = "OtherWorld";
Check(!Accepted(stable) && Accepted(current, true), "Changed a different world's native result");
WorldSetting.Current.Id = TidePlugin.WorldId;
VoxelConstants.Size = 2048;
Check(!Accepted(stable), "Accepted the wrong terrain size");
Check(current.SequenceEqual(tiles.Select(t => t.CheckSum)), "Installed checksums were modified");
Console.WriteLine($"PASS {checkedHeaders} pre-lunar headers, {128 * checkedHeaders} unknown tile cases, " +
    "malformed arrays, world and size isolation. Only eight empty tiles changed from stable.");

delegate void ChecksumCheck(int[] saved, ref bool valid);
