// dotnet run --project verification/LunarDepositChecks -c Release
using Assets.Scripts;
using Assets.Scripts.Networking;
using MillersTide;
using TerrainSystem;
using UnityEngine;
using Clock = MillersTide.Time;
using static TerrainSystem.Vein;

static void Check(bool value, string why)
{
    if (!value) throw new InvalidDataException(why);
}

static Vein[] Deposits() => VeinsLookup.Values.SelectMany(v => v).Distinct()
    .Where(v => v.Id == TideLunarDeposits.Id).ToArray();

static void Expect(params Vector3Int[] points)
{
    var actual = Deposits().SelectMany(v => v.Active).ToArray();
    Check(actual.Length == points.Length && points.ToHashSet().SetEquals(actual),
        $"Unexpected active points [{string.Join(", ", actual)}], expected [{string.Join(", ", points)}]");
    foreach (var p in points)
        Check(GetVeinAtPosition(p)?.Id == TideLunarDeposits.Id, $"Not indexed at {p}");
    Check(VeinsLookup.Values.All(v => v.Count == v.Distinct().Count()), "Duplicate vein in one bucket");
    if (points.Length == 0) Check(Deposits().Length == 0, "Empty impact vein still indexed");
}

const double day = 1200, start = 8 * day;
var root = new Vector3Int(-768, 3383, -768); // intersects four native lookup buckets
Vector3 hit = (Vector3)root + new Vector3(0.25f, 1, 0.25f);
Vector3Int east = root + new Vector3Int(1, 2, 0), west = root + new Vector3Int(-1, -2, 0);
Vector3Int north = root + new Vector3Int(0, 1, 1), south = root + new Vector3Int(0, -1, -1);
Vector3Int[] slope = [root, east, west, north, south];
foreach (var point in slope) VoxelTerrain.Heights[(point.x, point.z)] = point.y;
var permanent = Natural(root + Vector3Int.right * 4);
void CheckPermanent() => Check(GetVeinAtPosition(root + Vector3Int.right * 4) == permanent, "Natural vein lost");

using (var ore = new TideLunarDeposits())
{
    ore.Land(1, 0, hit);
    Expect(); // no callbacks before world readiness
    ore.Tick(start, day, null);
    WorldManager.CurrentWorldId = "Other";
    ore.Land(1, 0, hit);
    WorldManager.CurrentWorldId = TidePlugin.WorldId;
    ore.Land(1, -1, hit);
    ore.Land(1, 32, hit);
    ore.Land(1, 0, Vector3.zero);
    TideLunarImpacts.Covered.Add((root.x, root.z));
    ore.Land(1, 0, hit);
    TideLunarImpacts.Covered.Clear();
    Expect();
    Check(!ore.TryGlint(0, out _), "Covered impact acquired a glint");
    var patch = TideLunarLayout.OrePatches.First();
    var offsets = Convert.FromBase64String(patch.PackedOffsets);
    var authored = Minable.WorldPositionInt(offsets[0], offsets[1], offsets[2], patch.Root);
    VoxelTerrain.Heights[(authored.x, authored.z)] = authored.y;
    ore.Land(1, 1, authored);
    Expect(); // these authored nodes have not entered the native index yet
    ore.Land(1, 0, hit);
    ore.Land(1, 0, hit + Vector3.right * 12);
    ore.Land(1, 1, hit);
    Expect(slope);
    Check(Deposits().Length == 1 && VeinsLookup.Count(k => k.Value.Contains(Deposits()[0])) == 4,
        "Impact missing from adjacent buckets");
    var loaded = Natural(root + Vector3Int.right * 11);
    TideLunarImpacts.Covered.Add((root.x + 12, root.z + 1));
    ore.Land(1, 1, hit + Vector3.right * 12);
    var second = root + Vector3Int.right * 12;
    Expect([..slope, second, second + Vector3Int.right, second + new Vector3Int(0, 0, -1)]);
    ore.ResetSession();
    Expect();
    Check(GetVeinAtPosition(second - Vector3Int.right) == loaded, "Loaded neighbour removed on cleanup");
    TideLunarImpacts.Covered.Clear();
    CheckPermanent();
}
Console.WriteLine("PASS sloped surface, covered columns, duplicate, natural, unloaded and cross-bucket protection");

var host = new Client(true, ClientState.Ready);
var observer = new Client(false, ClientState.Ready);
var late = new Client(false, ClientState.Joining);
NetworkBase.Clients.AddRange([host, observer, late]);
string saved;
using (var ore = new TideLunarDeposits())
{
    ore.Tick(start, day, null);
    ore.Land(1, 0, hit);
    ore.Tick(start, day, null);
    Check(observer.Received.Count == 1 && host.Received.Count == 0 && late.Received.Count == 0, "Recipient filtering failed");
    GetVeinAtPosition(east).Mine(east);
    saved = ore.Capture();
    Check(saved != null && saved != observer.Received[0].Data, "Mined state missing from save");
    late.state = ClientState.Ready;
    Clock.unscaledTime = 4;
    ore.Tick(start + 4, day, null);
    Check(late.Received.Single().Data == saved, "Late join did not get the mined slope");
    Expect(root, west, north, south);
    ore.ResetSession();
    Expect();
    ore.Tick(start + 5, day, new(saved));
    Expect(root, west, north, south);
    Check(saved == ore.Capture(), "Capture/load changed ore or heights");
    foreach (var (seconds, expected) in new (int, Vector3Int[])[] {
        (479, [root, west, north, south]), (480, [root, west, north]), (960, [root, west]),
        (1440, [root]), (1920, [root]), (2399, [root]), (2400, []) })
    {
        ore.Tick(start + seconds, day, null);
        Expect(expected);
    }
    Check(ore.Capture() == null, "Expired cluster was saved");
    CheckPermanent();
    ore.ResetSession();
    ore.Tick(start + 2401, day, new(saved));
    Expect();
    ore.ResetSession();
    WorldManager.Seed++;
    ore.Tick(start + 1, day, new(saved));
    WorldManager.Seed--;
    Expect();
    ore.ResetSession();
    ore.Tick(start + day, day, new(saved));
    Expect(root, west);
    Check(ore.TryGlint(0, out var mark) && mark == root, "Reload lost cobalt glint");
    GetVeinAtPosition(root).Mine(root);
    Check(ore.TryGlint(0, out mark) && mark == west, "Glint did not follow remaining ore");
    GetVeinAtPosition(west).Mine(west);
    Check(!ore.TryGlint(0, out _), "Mined-out vein still has a glint");
    ore.Tick(start + day + 1, day, null);
    Expect();
    Check(ore.Capture() == null, "Empty vein remained in a save");
    CheckPermanent();
}
Console.WriteLine("PASS manual mining, capture/reload, seed isolation, two-day decay and full depletion");

// Move an old impact snapshot across one of the new unloaded veins.
string OldImpact(Vector3Int p, byte mask)
{
    var bytes = Convert.FromBase64String(saved);
    using var writer = new BinaryWriter(new MemoryStream(bytes));
    writer.BaseStream.Position = 13; // seed, shower and slot
    writer.Write(mask);
    writer.Write((short)p.x);
    writer.Write((short)p.z);
    for (int i = 0; i < 5; i++) writer.Write((short)p.y);
    VoxelTerrain.Heights[(p.x, p.z)] = p.y;
    return Convert.ToBase64String(bytes);
}
foreach (bool legacy in new[] { true, false })
{
    TideLunarSite.SelectLayout(legacy);
    using var ore = new TideLunarDeposits();
    var seam = TideLunarLayout.OrePatches[1553];
    var center = TideLunarSite.WorldRoot(seam.Root);
    ore.Tick(start + 1, day, new(OldImpact(center, 4))); // inactive center must still leave the root free
    Expect();
    ore.ResetSession();
    var packed = Convert.FromBase64String(seam.PackedOffsets);
    var edge = Enumerable.Range(0, packed.Length / 3)
        .Select(k => Minable.WorldPositionInt(packed[k*3], packed[k*3+1], packed[k*3+2], center))
        .OrderByDescending(p => p.x).First();
    VoxelTerrain.Heights[(edge.x, edge.z)] = edge.y;
    var clear = edge + Vector3Int.right;
    ore.Tick(start + 1, day, new(OldImpact(clear, 5)));
    Expect(clear); // the west node belongs to the new seam
}
Console.WriteLine("PASS saved impact overlapping a new lunar vein on both layouts");

NetworkManager.IsClient = true;
GameManager.RunSimulation = false;
using (var client = new TideLunarDeposits())
{
    var full = observer.Received.First();
    var partial = late.Received.First();
    var expired = observer.Received.First(m => Convert.FromBase64String(m.Data).Length == 12);
    client.Tick(start, day, new(saved));
    client.Land(1, 0, hit);
    full.Process(-1);
    full.Process(111);
    client.Tick(start, day, null);
    Expect();
    partial.Process(NetworkManager.Host);
    full.Process(NetworkManager.Host);
    client.Tick(start + 5, day, null);
    Expect(root, west, north, south);
    Check(client.TryGlint(0, out var mark) && mark == root, "Missing glint after late join");
    full.Process(NetworkManager.Host);
    client.Tick(start + 6, day, null);
    Expect(root, west, north, south);
    expired.Process(NetworkManager.Host);
    client.Tick(start + 2400, day, null);
    Expect();
    Check(!client.TryGlint(0, out _), "Expired deposit still has a glint");
    CheckPermanent();
    client.ResetSession();
    full.Process(NetworkManager.Host);
    client.Tick(start + 2, day, null);
    Expect(slope);
    GetVeinAtPosition(west).Mine(west);
    partial.Process(NetworkManager.Host);
    client.Tick(start + 5, day, null);
    Expect(root, north, south); // an older server mask must not restore local depletion
    client.Tick(start + 2500, day, null); // missed all final snapshots
    Expect();
    CheckPermanent();
}
Check(VoxelTerrain.Refreshes.Contains(root), "No native ore render refresh");
Console.WriteLine("PASS server-only creation, wire round-trip, late join, sender/order checks and stale cleanup");

NetworkManager.IsClient = false;
GameManager.RunSimulation = true;
using (var shower = new TideLunarDeposits())
{
    shower.Tick(start, day, null);
    for (int i = 0; i < TideLunarImpacts.Count; i++)
    {
        shower.Land(1, i, hit + new Vector3(6 * (i % 8) - 21, 0, 6 * (i / 8) - 9));
        shower.Tick(start + i * TideLunarImpacts.Spacing, day, null);
    }
    var packed = shower.Capture();
    Check(packed is { Length: <= 1024 } && packed == observer.Received.Last().Data, "Shower did not fit one packet");
    shower.ResetSession();
    shower.Tick(start + 90, day, new(packed));
    Check(Deposits().Length == 32 && Deposits().All(v => v.Active.Count() == 5), "Lost nodes at maximum capacity");
    shower.Tick(start + 2 * day, day, null);
    Check(Deposits().Length == 31 && Deposits().All(v => v.Active.Count() == 1), "Expiry ignored individual impact times");
    shower.Tick(start + 2 * day + 87, day, null);
    Expect();
    CheckPermanent();
}
Console.WriteLine("PASS all 32 clusters and 160 nodes in one snapshot with staggered expiry");
