using System;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

internal sealed class TideCoastalSalvage
{
    internal const string CratePrefab = "DynamicCrate";
    private const string CrateName = "Washed-Up Salvage";
    private const float CrateLift = 0.60f;

    private static readonly (string Prefab, int Minimum, int Maximum)[][] Cargo =
    {
        new[] { ("ItemIronSheets", 3, 6), ("ItemCableCoil", 2, 5), ("ItemPlasticSheets", 2, 4) },
        new[] { ("ItemSteelSheets", 2, 4), ("ItemGlassSheets", 2, 4), ("ItemDuctTape", 1, 2) },
        new[] { ("ItemSteelSheets", 2, 4), ("ItemCableCoil", 2, 5), ("ItemCableCoilHeavy", 1, 3) }
    };

    private readonly (Vector3[] Sites, float Release, int Seed)[] beaches =
        new (Vector3[], float, int)[TideShorelineLayout.SalvageAreas.Length];
    private long plannedPass = long.MinValue;
    private bool loggedError;

    internal void Deposit(GridController world, long pass, float direction, float previousTail, float currentTail, float seaLevel)
    {
        if (plannedPass != pass)
        {
            for (int area = 0; area < beaches.Length; area++)
                beaches[area] = Plan(TideShorelineLayout.SalvageAreas[area], pass, direction,
                    WorldManager.Seed ^ (area * 0x718a65d));
            plannedPass = pass;
        }

        foreach (var beach in beaches)
        {
            try
            {
                DepositAtBeach(world, beach, previousTail, currentTail, seaLevel);
            }
            catch (Exception error)
            {
                LogError(error);
            }
        }
    }

    private static (Vector3[] Sites, float Release, int Seed) Plan(Vector3[][] beaches, long pass, float direction, int worldSeed)
    {
        // Use each beach once before returning to the first one in that group.
        long index = (pass % beaches.Length + worldSeed % beaches.Length) % beaches.Length;
        Vector3[] sites = beaches[index < 0 ? index + beaches.Length : index];
        float release = float.NegativeInfinity;
        foreach (Vector3 site in sites)
            release = Mathf.Max(release, site.x * direction);
        int lootSeed = unchecked(worldSeed ^ (int)pass * 0x73d0a87);
        return (sites, release, lootSeed);
    }

    private void DepositAtBeach(GridController world, (Vector3[] Sites, float Release, int Seed) beach,
        float previousTail, float currentTail, float seaLevel)
    {
        // Use the same crossing on reload, including when the player edited the beach or its first drop point.
        if (beach.Release <= previousTail || beach.Release > currentTail)
            return;

        var random = new System.Random(beach.Seed);
        int firstSite = random.Next(beach.Sites.Length);
        for (int attempt = 0; attempt < beach.Sites.Length; attempt++)
        {
            Vector3 site = beach.Sites[(firstSite + attempt) % beach.Sites.Length];
            if (!TideShoreForage.CanDepositOnGround(world, site, seaLevel) ||
                !VoxelTerrain.Instance || VoxelTerrain.Instance.OctreeRaycast(site + Vector3.up * CrateLift, Vector3.up))
                continue;

            SpawnCrate(site + Vector3.up * CrateLift, random);
            break;
        }
    }

    private void SpawnCrate(Vector3 position, System.Random random)
    {
        DynamicThing crate = null;
        Item pending = null;
        try
        {
            DynamicThing prefab = Prefab.Find<DynamicThing>(CratePrefab);
            if (!prefab)
                throw new InvalidOperationException("The native salvage crate prefab could not be found.");

            crate = OnServer.Create<DynamicThing>(prefab, position, Quaternion.identity);
            if (!crate || crate.ReferenceId <= 0)
                throw new InvalidOperationException("The salvage crate could not be registered.");
            crate.CachePositionOnSpawn();
            crate.RenameThing(CrateName);
            var color = GameManager.GetColorSwatch("Orange");
            if (color != null)
                crate.SetCustomColor(color);

            foreach (var cargo in Cargo[random.Next(Cargo.Length)])
            {
                var itemPrefab = Prefab.Find<Item>(cargo.Prefab);
                if (!itemPrefab)
                    throw new InvalidOperationException($"Missing native salvage item {cargo.Prefab}.");
                // Duct tape is a consumable. Each roll needs its own slot and default charges.
                int amount = random.Next(cargo.Minimum, cargo.Maximum + 1);
                int slots = itemPrefab is Stackable ? 1 : amount;
                for (int i = 0; i < slots; i++)
                {
                    Slot slot = crate.GetNextFreeSlot(itemPrefab);
                    if (slot == null)
                        throw new InvalidOperationException($"The native salvage crate could not hold {cargo.Prefab}.");

                    pending = OnServer.Create<Item>(itemPrefab, position, Quaternion.identity);
                    if (!pending || pending.ReferenceId <= 0)
                        throw new InvalidOperationException($"The salvage item {cargo.Prefab} could not be registered.");
                    if (pending is Stackable stack)
                        stack.SetQuantity(Math.Min(amount, stack.MaxQuantity));
                    OnServer.MoveToSlot(pending, slot);
                    if (pending.ParentSlot != slot)
                        throw new InvalidOperationException($"Could not put {cargo.Prefab} into the salvage crate.");
                    pending = null;
                }
            }
        }
        catch (Exception error)
        {
            LogError(error);
            if (pending && !pending.IsBeingDestroyed)
                OnServer.Destroy(pending);
            if (crate && !crate.IsBeingDestroyed)
            {
                crate.DestroyChildrenOnDead = true;
                OnServer.Destroy(crate);
            }
        }
    }

    private void LogError(Exception error)
    {
        if (loggedError)
            return;
        Debug.LogWarning($"Miller's Tide could not deposit a salvage crate: {error.Message}");
        loggedError = true;
    }
}
