using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

internal sealed class TideShoreForage
{
    private const string HarvestedSwitchgrass = "ItemCropHay";
    private const string HarvestedFern = "ItemFern";
    private const string Potato = "ItemPotato";
    private const float ItemLift = 0.25f;
    private const float MeshOffset = 0.499f;
    private const float SurfaceDensity = 127f / 255f;
    private const float PositionRoundingTolerance = 0.0001f;
    private const float DeckPatchWidth = 18f;
    private const int MaximumDeckPatches = 96;
    private const int DeckChecksPerPatch = 8;
    private const int MinimumStacksPerPatch = 3;
    private const int MaximumStacksPerPatch = 5;

    private readonly List<(float Distance, Vector3 Position, string PrefabName, int Count)> plan = new();
    private readonly Dictionary<Vector2Int, List<Structure>> deckPatches = new();
    private readonly List<Vector2Int> selectedDeckPatches = new();
    private readonly TideCoastalSalvage salvage = new();
    private long plannedPass = long.MinValue;
    private bool loggedDepositError;

    internal void Deposit(long pass, Vector3 normal, float previousFront, float currentFront, float seaLevel)
    {
        GridController world = GridController.World;
        if (world == null || world.RoomController == null || VoxelTerrain.ReadOnlyOctree == null)
            return;

        if (pass != plannedPass)
            ChooseDeposits(world, pass, normal, seaLevel);

        float previousTail = previousFront - TideSchedule.TailReachForPass(pass);
        float currentTail = currentFront - TideSchedule.TailReachForPass(pass);
        for (int index = FirstGroundDepositAfter(previousTail); index < plan.Count; index++)
        {
            var deposit = plan[index];
            if (deposit.Distance > currentTail)
                break;

            try
            {
                if (CanDepositOnGround(world, deposit.Position, seaLevel))
                    TrySpawnDeposit(deposit.Position, deposit.PrefabName, deposit.Count);
            }
            catch (Exception error)
            {
                LogDepositError(error);
            }
        }
        DepositOnDecks(world, normal.x, previousTail, currentTail, seaLevel);
        salvage.Deposit(world, pass, normal.x, previousTail, currentTail, seaLevel);
    }

    private int FirstGroundDepositAfter(float tail)
    {
        int first = 0;
        int end = plan.Count;
        while (first < end)
        {
            int middle = first + (end - first) / 2;
            if (plan[middle].Distance <= tail)
                first = middle + 1;
            else
                end = middle;
        }
        return first;
    }

    private void ChooseGroundDeposits(System.Random random, long pass, Vector3 normal)
    {
        plan.Clear();
        // Roll one island's supply, then shuffle those same stacks onto each island independently.
        const int patches = TideShorelineLayout.PatchesPerIsland;
        Span<int> patchSizes = stackalloc int[patches];
        int total = 0;
        for (int i = 0; i < patches; i++)
        {
            patchSizes[i] = random.Next(MinimumStacksPerPatch, MaximumStacksPerPatch + 1);
            total += patchSizes[i];
        }
        // Randomized rounding retains the 3/40 potato and 2/40 fern shares over many tides.
        int potatoes = (3 * total + random.Next(40)) / 40;
        int ferns = (2 * total + random.Next(40)) / 40;
        Span<int> quantities = stackalloc int[total];
        for (int i = 0; i < total; i++)
            quantities[i] = random.Next(2, 6);

        int half = (int)((pass ^ WorldManager.Seed) & 1L);
        Span<int> candidates = stackalloc int[TideShorelineLayout.SitesPerPatch / 2];
        Span<int> inventory = stackalloc int[total];
        for (int start = 0; start < TideShorelineLayout.Patches.Length; start += patches)
        {
            for (int i = 0; i < total; i++)
                inventory[i] = i;
            int remaining = total;
            for (int i = 0; i < patches; i++)
            {
                // Consecutive crests use disjoint sites. Draw sites and stacks without replacement.
                Vector3[] patch = TideShorelineLayout.Patches[start + i];
                int count = 0;
                for (int index = half; index < patch.Length; index += 2)
                    candidates[count++] = index;
                for (int index = 0; index < patchSizes[i]; index++)
                {
                    int next = random.Next(count);
                    Vector3 site = patch[candidates[next]];
                    candidates[next] = candidates[--count];
                    int draw = random.Next(remaining);
                    int stack = inventory[draw];
                    inventory[draw] = inventory[--remaining];
                    string prefab = stack < potatoes ? Potato : stack < potatoes + ferns ? HarvestedFern : HarvestedSwitchgrass;
                    plan.Add((Vector3.Dot(site, normal), site, prefab, quantities[stack]));
                }
            }
        }
        plan.Sort(static (first, second) =>
        {
            int distance = first.Distance.CompareTo(second.Distance);
            return distance != 0 ? distance : first.Position.z.CompareTo(second.Position.z);
        });
    }

    private void ChooseDeposits(GridController world, long pass, Vector3 normal, float seaLevel)
    {
        int seed = SeedForPass(pass);
        ChooseGroundDeposits(new System.Random(seed), pass, normal);
        deckPatches.Clear();
        selectedDeckPatches.Clear();
        // Deck forage uses the regular high-water envelope even on neap nights.
        float deckCeiling = seaLevel + DeckHeight(pass);
        foreach (Structure support in GridController.AllStructuresPool.Active())
        {
            if (!TideForageDeck.IsCandidate(support) || support.GridController != world)
                continue;
            Vector3 center = support.CenterPosition;
            if (center.y < seaLevel - 2f || center.y >= deckCeiling ||
                Mathf.Abs(center.x) >= TideSchedule.HalfReach)
                continue;
            var patch = new Vector2Int(Mathf.FloorToInt(center.x / DeckPatchWidth), Mathf.FloorToInt(center.z / DeckPatchWidth));
            if (!deckPatches.TryGetValue(patch, out List<Structure> structures))
            {
                structures = new List<Structure>();
                deckPatches.Add(patch, structures);
                selectedDeckPatches.Add(patch);
            }
            structures.Add(support);
        }

        selectedDeckPatches.Sort((a, b) => CompareRank(seed, PatchKey(a), PatchKey(b)));
        if (selectedDeckPatches.Count > MaximumDeckPatches)
            selectedDeckPatches.RemoveRange(MaximumDeckPatches, selectedDeckPatches.Count - MaximumDeckPatches);
        foreach (Vector2Int patch in selectedDeckPatches)
        {
            int patchSeed = unchecked((int)Rank(seed, PatchKey(patch)));
            deckPatches[patch].Sort((a, b) => CompareRank(patchSeed, a.ReferenceId, b.ReferenceId));
        }
        plannedPass = pass;
    }

    private void DepositOnDecks(GridController world, float direction, float previousTail, float currentTail, float seaLevel)
    {
        int seed = SeedForPass(plannedPass);
        foreach (Vector2Int patch in selectedDeckPatches)
        {
            // Use a fixed trailing edge for the patch, so a reload or a missing deck cannot trigger a second drop.
            float edge = Mathf.Min(TideSchedule.HalfReach, (patch.x + (direction > 0f ? 1 : 0)) * DeckPatchWidth * direction);
            if (edge <= previousTail || edge > currentTail)
                continue;

            List<Structure> supports = deckPatches[patch];
            int checks = Math.Min(supports.Count, DeckChecksPerPatch);
            int patchSeed = unchecked((int)Rank(seed, PatchKey(patch)));
            WorldGrid? firstDropGrid = null;
            System.Random random = null;
            for (int i = 0; i < checks; i++)
            {
                Structure support = supports[i];
                try
                {
                    if (!support || !TryFindDeckDrop(world, support, patchSeed, seaLevel, out Vector3 top))
                        continue;
                    var landingGrid = new WorldGrid(top + Vector3.up * ItemLift);
                    if (firstDropGrid.HasValue && firstDropGrid.Value.Equals(landingGrid))
                        continue;

                    random ??= new System.Random(patchSeed);
                    string prefab = random.Next(40) < 6 ? Potato : HarvestedSwitchgrass;
                    if (!TrySpawnDeposit(top, prefab, random.Next(2, 6)))
                        continue;
                    if (firstDropGrid.HasValue)
                        break;
                    firstDropGrid = landingGrid;
                }
                catch (Exception error)
                {
                    LogDepositError(error);
                }
            }
        }
    }

    private bool TryFindDeckDrop(GridController world, Structure support, int patchSeed, float seaLevel, out Vector3 top)
    {
        uint draw = Rank(patchSeed, support.ReferenceId);
        float side = (plannedPass & 1) == 0 ? -1f : 1f;
        float x = side * (0.34f + 0.30f * (draw & 255) / 255f);
        float z = -0.60f + 1.20f * ((draw >> 8) & 255) / 255f;
        Vector3 center = support.CenterPosition;
        float crestTop = seaLevel + DeckHeight(plannedPass);
        return TideForageDeck.TryGetSurface(world, support, center + new Vector3(x, 0f, z), seaLevel, crestTop, out top) ||
            TideForageDeck.TryGetSurface(world, support, center, seaLevel, crestTop, out top);
    }

    private static float DeckHeight(long pass) =>
        TideSchedule.IsKingTide(pass) ? TideSchedule.MaximumCrestHeight : TideSchedule.CrestHeight;

    private static int SeedForPass(long pass) => unchecked((int)Rank(WorldManager.Seed, pass));

    private static long PatchKey(Vector2Int patch) => (long)patch.x << 32 | (uint)patch.y;

    private static int CompareRank(int seed, long a, long b)
    {
        int priority = Rank(seed, a).CompareTo(Rank(seed, b));
        return priority != 0 ? priority : a.CompareTo(b);
    }

    private static uint Rank(int seed, long key)
    {
        unchecked
        {
            uint value = (uint)seed ^ ((uint)(key >> 32) * 0x9e3779b9u) ^ (uint)key;
            value = (value ^ (value >> 16)) * 0x7feb352du;
            return value ^ (value >> 15);
        }
    }

    internal static bool CanDepositOnGround(GridController world, Vector3 position, float seaLevel)
    {
        // Check the original terrain sample against live terrain and construction.
        var lower = new Vector3Int(Mathf.FloorToInt(position.x),
            Mathf.FloorToInt(position.y - MeshOffset + PositionRoundingTolerance),
            Mathf.FloorToInt(position.z));
        float below = VoxelTerrain.GetDensityWorldSpace(lower);
        float above = VoxelTerrain.GetDensityWorldSpace(lower + Vector3Int.up);
        if (below < SurfaceDensity || above >= SurfaceDensity)
            return false;
        float surface = lower.y + MeshOffset + (below - SurfaceDensity) / (below - above);
        if (surface <= seaLevel || Mathf.Abs(surface - position.y) > ItemLift)
            return false;

        Vector3 spawn = position + Vector3.up * ItemLift;
        var grid = new WorldGrid(spawn);
        return world.GetCell(grid)?.AllStructures.Count is not > 0 &&
            !RoomController.IsRoomValid(world.RoomController.GetRoom(grid)) && !Cell.IsInCrewModule(grid, out _) &&
            !AtmosphereHelper.IsSubmerged(position);
    }

    private bool TrySpawnDeposit(Vector3 position, string prefabName, int count)
    {
        Stackable item = null;
        try
        {
            var prefab = Prefab.Find<Stackable>(prefabName);
            if (!prefab)
                throw new InvalidOperationException("The native washed-up forage prefab could not be found.");

            item = OnServer.Create<Stackable>(prefab, position + Vector3.up * ItemLift, Quaternion.identity);
            if (item.ReferenceId <= 0)
                throw new InvalidOperationException("The washed-up forage item could not be registered.");
            // Apply at creation for both shores and decks. Keep the quantity
            // draws above so other crops and sites stay stable across reloads.
            item.SetQuantity(prefabName == Potato ? 1 : Math.Min(count, item.MaxQuantity));
            return true;
        }
        catch (Exception error)
        {
            LogDepositError(error);
            if (item && !item.IsBeingDestroyed)
                OnServer.Destroy(item);
            return false;
        }
    }

    private void LogDepositError(Exception error)
    {
        if (loggedDepositError)
            return;
        loggedDepositError = true;
        Debug.LogWarning($"Miller's Tide could not deposit washed-up forage: {error.Message}");
    }
}
