using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Objects;
using MillersTide;
using TerrainSystem;
using UnityEngine;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

const float sea = TideSchedule.SeaLevel;
const float begin = -TideSchedule.HalfReach;
const float end = TideSchedule.HalfReach + TideSchedule.WaveTailReach;
const int islandCount = 6;
const int patchesPerIsland = 9;
const int passes = 512;
var seeds = new[] { 9451306, 6775582, 4244619, 803353 };
var patches = TideShorelineLayout.Patches;
var sites = patches.SelectMany((patch, index) => patch.Select(position => (position, index)))
    .ToDictionary(site => (site.position.x, site.position.z));
Check(patches.Length == islandCount * patchesPerIsland && patches.All(patch => patch.Length == 24),
    "Expected nine 24-site patches on each of six islands.");
VoxelTerrain.Load(sites.Values.Select(site => site.position),
    Path.Combine(AppContext.BaseDirectory, "../../../../../Mod/GameData/Worlds/MillerTide/Terrain"));
foreach (var site in sites.Values)
    Check(TideShoreForage.CanDepositOnGround(GridController.World, site.position, sea),
        $"Invalid surface at {site.position}.");

var visited = new HashSet<(float, float)>();
int stacks = 0, potatoes = 0, ferns = 0;
foreach (int seed in seeds)
{
    WorldManager.Seed = seed;
    var forage = new TideShoreForage();
    var previous = new HashSet<(float, float)>();
    for (long pass = 1; pass <= passes; pass++)
    {
        var normal = (pass & 1) == 0 ? Vector3.right : Vector3.left;
        OnServer.Drops.Clear();
        forage.Deposit(pass, normal, begin, end, sea);
        var drops = OnServer.Drops.Select(item => (item.Position, item.Name, item.Quantity)).ToArray();
        var counts = new int[patches.Length];
        var inventory = new int[islandCount, 12];
        var current = new HashSet<(float, float)>();
        foreach (var item in drops)
        {
            var key = (item.Position.x, item.Position.z);
            int patch = sites[key].index;
            Check(current.Add(key) && !previous.Contains(key), "Repeated deposit site.");
            counts[patch]++;
            Check(item.Quantity is >= 2 and <= 5, "Invalid stack quantity.");
            int kind = item.Name switch
            {
                "ItemCropHay" => 0,
                "ItemPotato" => 1,
                "ItemFern" => 2,
                _ => throw new Exception("Unknown ground item.")
            };
            inventory[patch / patchesPerIsland, kind * 4 + item.Quantity - 2]++;
            stacks++;
            if (kind == 1) potatoes++;
            if (kind == 2) ferns++;
        }
        Check(counts.All(count => count is >= 3 and <= 5), "Missing or overfilled patch.");
        for (int island = 1; island < islandCount; island++)
            for (int slot = 0; slot < inventory.GetLength(1); slot++)
                Check(inventory[island, slot] == inventory[0, slot], $"Uneven stock for seed {seed}, pass {pass}.");
        Check(drops.Select(item => item.Name).Distinct().Count() == 3, "A forage species was missing.");
        previous = current;
        visited.UnionWith(current);

        if (pass > 2) continue;
        // Recreate the planner part way through both wave directions, exactly on a site's crossing.
        float middle = Vector3.Dot(drops[drops.Length / 2].Position, normal) + TideSchedule.WaveTailReach;
        OnServer.Drops.Clear();
        forage.Deposit(pass, normal, begin, middle, sea);
        new TideShoreForage().Deposit(pass, normal, middle, end, sea);
        Check(drops.SequenceEqual(OnServer.Drops.Select(item => (item.Position, item.Name, item.Quantity))),
            "Mid-wave reload lost or duplicated a stack.");
        OnServer.Drops.Clear();
        var blocked = drops[0].Position;
        AtmosphereHelper.Flooded = sites[(blocked.x, blocked.z)].position;
        forage.Deposit(pass, normal, begin, end, sea);
        Check(OnServer.Drops.Count == drops.Length - 1 && OnServer.Drops.All(item => item.Position != blocked),
            "A flooded site should be skipped.");
        AtmosphereHelper.Flooded = null;
    }
}

double mean = stacks / (double)(seeds.Length * passes);
double potatoShare = potatoes / (double)stacks;
double fernShare = ferns / (double)stacks;
Check(visited.Count == sites.Count, "Some dry sites were never eligible.");
Check(Math.Abs(mean / islandCount - 36) < 0.5 && Math.Abs(potatoShare - 0.075) < 0.003 && Math.Abs(fernShare - 0.05) < 0.003,
    "Unexpected world supply or species shares.");
Console.WriteLine($"PASS {visited.Count} terrain sites and {passes * seeds.Length} waves with equal island inventories.");
Console.WriteLine($"Mean stacks per island {mean / islandCount:F2}, potatoes {potatoShare:P2}, ferns {fernShare:P2}, hay {1 - potatoShare - fernShare:P2}.");
