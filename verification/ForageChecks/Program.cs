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
        var inventory = new int[islandCount, 3, 6];
        var current = new HashSet<(float, float)>();
        foreach (var item in drops)
        {
            var key = (item.Position.x, item.Position.z);
            int patch = sites[key].index;
            Check(current.Add(key) && !previous.Contains(key), "Repeated deposit site.");
            counts[patch]++;
            Check(item.Name == "ItemPotato" ? item.Quantity == 1 : item.Quantity is >= 2 and <= 5,
                $"Invalid ground stack of {item.Quantity} {item.Name}.");
            int kind = item.Name switch
            {
                "ItemCropHay" => 0,
                "ItemPotato" => 1,
                "ItemFern" => 2,
                _ => throw new Exception("Unknown ground item.")
            };
            inventory[patch / patchesPerIsland, kind, item.Quantity]++;
            stacks++;
            if (kind == 1) potatoes++;
            if (kind == 2) ferns++;
        }
        Check(counts.All(count => count is >= 3 and <= 5), "Missing or overfilled patch.");
        for (int island = 1; island < islandCount; island++)
            for (int kind = 0; kind < inventory.GetLength(1); kind++)
                for (int count = 1; count < inventory.GetLength(2); count++)
                    Check(inventory[island, kind, count] == inventory[0, kind, count], $"Uneven stock for seed {seed}, pass {pass}.");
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

// Exposed decks draw their own crop and quantity separately from the island plan.
const float deckHeight = sea + 150f;
GridController.World.Decks =
[
    new Structure { ReferenceId = 1, CenterPosition = new(3, deckHeight, 3) },
    new Structure { ReferenceId = 2, CenterPosition = new(9, deckHeight, 3) }
];
var deckForage = new TideShoreForage();
int deckPotatoes = 0;
for (int pass = 1; pass <= passes; pass++)
{
    OnServer.Drops.Clear();
    deckForage.Deposit(pass, (pass & 1) == 0 ? Vector3.right : Vector3.left, begin, end, sea);
    var deck = OnServer.Drops.Where(item => item.Position.y == deckHeight + 0.25f).ToArray();
    Check(deck.Length == 2, "Both exposed deck positions must receive forage.");
    foreach (var item in deck)
    {
        if (item.Name == "ItemPotato")
        {
            Check(item.Quantity == 1, "A deck stack contains more than one potato.");
            deckPotatoes++;
        }
        else
            Check(item.Name == "ItemCropHay" && item.Quantity is >= 2 and <= 5, "Unexpected deck forage.");
    }
}
Check(Math.Abs(deckPotatoes / (passes * 2d) - 0.15) < 0.03, "Unexpected potato share on exposed decks.");
TideSchedule.SetMoonDate(new TideSchedule.Frame(0, 0, 0, 1200), 0);
long kingPass = TideSchedule.IsKingTide(20) ? 20 : 24;
OnServer.Drops.Clear();
deckForage.Deposit(kingPass, Vector3.right, begin, 900, sea);
Check(!OnServer.Drops.Any(item => item.Position.y == deckHeight + .25f),
    "King Tide placed supplies in the middle of the wake.");
deckForage.Deposit(kingPass, Vector3.right, 900, TideSchedule.HalfReach + TideSchedule.MaximumTailReach, sea);
Check(OnServer.Drops.Count(item => item.Position.y == deckHeight + .25f) == 2,
    "Deck supplies should arrive just once after the King Tide clears.");
TideSchedule.SetOceanFrame(null);
Console.WriteLine($"PASS {potatoes} ground and {deckPotatoes} deck potato stacks each contained one potato.");
