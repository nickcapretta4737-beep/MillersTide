using System;
using System.Collections.Generic;
using System.IO;
using Assets.Scripts;
using Assets.Scripts.Networking;
using TerrainSystem;
using UnityEngine;

namespace MillersTide;

// A shower has 32 fixed slots. Keep these temporary veins in the native mining
// and rendering index only. The ordinary terrain save has no vein expiry field.
internal sealed partial class TideLunarDeposits : IDisposable
{
    internal const string Id = "MillerTideImpactCobalt";
    private const int Count = TideLunarImpacts.Count;
    private const int Nodes = 5;
    private const double Lifetime = 2d;
    private static readonly int[] X = { 0, 1, -1, 0, 0 }, Z = { 0, 0, 0, 1, -1 };
    private readonly Deposit[] slots = new Deposit[Count];
    private long shower;
    private int seed;
    private bool ready, warned, changed;
    private double nextDecay;

    // Use the same active nodes the mining tool sees, including partial
    // depletion on a joining client. A forecast impact is not a deposit.
    internal bool TryGlint(int slot, out Vector3Int point)
    {
        if (slots[slot] is Deposit deposit)
            for (int i = 0; i < Nodes; ++i)
                if (deposit.Minables[i].IsActive)
                {
                    point = deposit.Positions[i];
                    return true;
                }
        point = default;
        return false;
    }

    private sealed class Deposit
    {
        internal readonly Vector3Int[] Positions = new Vector3Int[Nodes];
        internal readonly Minable[] Minables = new Minable[Nodes];
        internal Vein Vein;

        internal int Mask
        {
            get
            {
                int mask = 0;
                for (int i = 0; i < Nodes; ++i)
                    if (Minables[i].IsActive) mask |= 1 << i;
                return mask;
            }
        }

        internal bool Attach(int mask)
        {
            var data = DataCollection.Get<VeinGenerationData>(Id);
            if (data == null) return false;
            var root = Positions[0];
            // A saved impact can predate new seams. Even a mined-out impact
            // center would reserve its root and block a permanent vein on load.
            if (NaturalSeam(root)) return false;
            for (int i = 0; i < Nodes; ++i)
            {
                var p = Positions[i];
                bool present = (mask & (1 << i)) != 0 && VoxelTerrain.GetDensityWorldSpace(p) >= 0.5f &&
                    (i == 0 || !NaturalSeam(p)) && Vein.GetVeinAtPosition(p) == null;
                Minables[i] = new Minable((byte)(127 + X[i]), (byte)(127 + p.y - root.y),
                    (byte)(127 + Z[i]), 0, present);
            }
            if (Mask == 0) return false;
            Vein = TideAsteroidOres.CreateVein(data, root, Minables);
            Index(true);
            VoxelTerrain.DirtyAllMinables(root).Forget();
            return true;
        }

        // Render jobs enumerate these lists without taking the writer lock.
        // Publish a fresh list for each touched 32 m bucket and preserve its
        // other entries, including any permanent ore that generated meanwhile.
        private void Index(bool add)
        {
            Vector3Int min = VoxelTerrain.WorldToOctreeSpaceClamped(Vein.VeinBounds.min) / 32 * 32;
            Vector3Int max = VoxelTerrain.WorldToOctreeSpaceClamped(Vein.VeinBounds.max) / 32 * 32;
            for (int x = min.x; x <= max.x; x += 32)
            for (int y = min.y; y <= max.y; y += 32)
            for (int z = min.z; z <= max.z; z += 32)
            {
                var key = new Vector3Int(x, y, z);
                if (!add && !Vein.VeinsLookup.ContainsKey(key)) continue;
                Vein.VeinsLookup.AddOrUpdate(key, _ => add ? new List<Vein> { Vein } : new List<Vein>(), (_, list) =>
                {
                    lock (list)
                    {
                        var copy = new List<Vein>(list);
                        if (add) copy.Add(Vein);
                        else copy.Remove(Vein);
                        return copy;
                    }
                });
            }
        }

        // Deactivate only. Nothing here creates a loose stack, touches a
        // neighbouring vein or reactivates anything the player already mined.
        internal bool Retain(int keep, bool refresh = true)
        {
            int before = Mask, after = before & keep;
            for (int i = 0; i < Nodes; ++i)
                if ((before & ~after & (1 << i)) != 0)
                    Minables[i] = Minable.SetActive(Minables[i], false);
            if (after == 0) Index(false);
            if (refresh && after != before)
                VoxelTerrain.DirtyAllMinables(Positions[0]).Forget();
            return after != 0;
        }
    }

    internal void Land(long number, int slot, Vector3 center)
    {
        if (!ready || !GameManager.RunSimulation || NetworkManager.IsClient ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId || (uint)slot >= Count ||
            number < 1 || number < shower || !TideLunarSite.Contains(center)) return;
        try
        {
            if (number != shower) ClearSlots(number);
            if (slots[slot] != null) return;
            Span<Vector3> samples = stackalloc Vector3[Nodes];
            for (int i = 0; i < Nodes; ++i)
                samples[i] = new Vector3(center.x + X[i], center.y, center.z + Z[i]);
            int open = TideLunarImpacts.OpenSurfaces(samples);
            if ((open & 1) == 0) return;
            var deposit = new Deposit();
            int mask = 0;
            for (int i = 0; i < Nodes; i++)
            {
                var sample = samples[i];
                int x = Mathf.FloorToInt(sample.x), z = Mathf.FloorToInt(sample.z);
                var point = new Vector3Int(x, deposit.Positions[0].y, z);
                if ((open & (1 << i)) != 0)
                {
                    // Snap to the highest intact voxel under the actual ray hit,
                    // including freshly excavated terrain and sloping crater rims.
                    int surface = Mathf.FloorToInt(sample.y);
                    for (int y = surface + 2; y >= surface - 3; --y)
                    {
                        var p = new Vector3Int(x, y, z);
                        if (VoxelTerrain.GetDensityWorldSpace(p) < 0.5f) continue;
                        if ((i == 0 || Math.Abs(y - deposit.Positions[0].y) <= 5) && TideLunarSite.Contains(p) &&
                            Vein.GetVeinAtPosition(p) == null)
                        {
                            point = p;
                            mask |= 1 << i;
                        }
                        break;
                    }
                }
                if (i == 0 && mask == 0) return;
                deposit.Positions[i] = point;
            }
            if (deposit.Attach(mask))
            {
                slots[slot] = deposit;
                changed = true;
            }
        }
        catch (Exception error) { Warn(error); }
    }

    // Authored seams can still be unloaded on a headless server. Check their
    // actual node positions so a later deduplication pass cannot eat either ore.
    private static bool NaturalSeam(Vector3Int p)
    {
        p = TideLunarSite.LayoutRoot(p);
        foreach (var patch in TideLunarLayout.OrePatches)
        {
            var root = patch.Root;
            if (Math.Abs(root.x - p.x) > 3 || Math.Abs(root.z - p.z) > 3) continue;
            var bytes = Convert.FromBase64String(patch.PackedOffsets);
            for (int i = 0; i < bytes.Length; i += 3)
                if (Minable.WorldPositionInt(bytes[i], bytes[i + 1], bytes[i + 2], root) == p) return true;
        }
        return false;
    }

    internal static int Remaining(double ageDays)
    {
        if (ageDays >= Lifetime) return 0;
        if (ageDays <= 0d) return (1 << Nodes) - 1;
        // The core is the last node to disappear.
        return (1 << (Nodes - (int)(ageDays * Nodes / Lifetime))) - 1;
    }

    private int AgeMask(int index, double elapsed, double day) =>
        Remaining((elapsed - TideLunarImpacts.Day(seed, shower) * day - index * TideLunarImpacts.Spacing) / day);

    internal void Tick(double elapsed, double day, TidePersistence saves)
    {
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId || !VoxelTerrain.Instance ||
            VoxelTerrain.Octree == null || !double.IsFinite(elapsed) || !double.IsFinite(day) || day < 30d) return;
        try
        {
            bool host = GameManager.RunSimulation && !NetworkManager.IsClient;
            if (!ready)
            {
                ready = true;
                seed = WorldManager.Seed;
                if (host && saves?.LoadedDeposits is string saved) Apply(saved, elapsed, day);
            }
            if (host)
            {
                if (shower == 0 || elapsed < nextDecay && !changed) return;
                nextDecay = elapsed + 0.5d;
                bool any = false;
                for (int i = 0; i < Count; ++i)
                {
                    if (slots[i] is not Deposit vein) continue;
                    int mask = AgeMask(i, elapsed, day);
                    if ((vein.Mask & ~mask) != 0) changed = true;
                    if (vein.Retain(mask)) any = true;
                    else { slots[i] = null; changed = true; }
                }
                Publish(any);
            }
            else if (NetworkManager.IsClient) Consume(elapsed, day);
        }
        catch (Exception error) { Warn(error); }
    }

    private void ClearSlots(long next, bool refresh = true)
    {
        for (int i = 0; i < Count; i++)
        {
            slots[i]?.Retain(0, refresh);
            slots[i] = null;
        }
        shower = next;
    }

    private void Warn(Exception error)
    {
        if (!warned) Debug.LogWarning($"Miller's Tide could not update lunar impact ore. {error}");
        warned = true;
    }

    internal void ResetSession()
    {
        if (!ready) return;
        ready = changed = warned = false;
        ClearSlots(0, refresh: false);
        nextDecay = 0;
        ResetNetwork();
    }

    public void Dispose()
    {
        if (active == this) active = null;
        ResetSession();
    }
}
