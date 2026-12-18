using System;
using System.Collections.Generic;
using System.IO;

namespace MillersTide;

internal sealed class TideRodStormBudget
{
    internal const int MaximumStrikes = 3;
    internal const double AttractionChance = 0.30d;
    internal const int MaximumSnapshotLength = 65536;

    private const string Prefix = "v2:";
    // Even with one group per ID, 4096 * (8 + 3) bytes fit the Base64 save limit.
    private const int MaximumIds = 4096;
    private sealed class Group
    {
        internal readonly List<long> Ids = new();
        internal int Strikes;
    }

    // Rods and networks share the native reference ID space. Remember both because
    // Stationeers can issue a new network ID when a cable is removed or replaced.
    private readonly Dictionary<long, Group> groups = new();
    private float? stormStart;
    private int legacyStrikes;

    internal void Observe(float start, bool continuation = false)
    {
        if (stormStart.HasValue && stormStart.Value != start && !continuation)
            Restore(null);
        stormStart = start;
    }

    internal void Register(long networkId, long rodId)
    {
        // Unwired towers share ID zero, but never bridge separate powered grids.
        if (!stormStart.HasValue || networkId == 0 || rodId == 0 || networkId == rodId || legacyStrikes >= MaximumStrikes)
            return;
        groups.TryGetValue(networkId, out var grid);
        groups.TryGetValue(rodId, out var rod);
        if (grid == null || rod == null)
        {
            if (groups.Count >= MaximumIds) return;
            var group = grid ?? rod ?? new Group();
            if (grid == null) AddId(group, networkId);
            if (rod == null) AddId(group, rodId);
            return;
        }
        if (grid == rod) return;

        // Join storm histories once. Splitting a grid again cannot duplicate its allowance.
        if (grid.Ids.Count < rod.Ids.Count)
            (grid, rod) = (rod, grid);
        grid.Strikes = Math.Min(MaximumStrikes - legacyStrikes, grid.Strikes + rod.Strikes);
        foreach (long id in rod.Ids)
        {
            groups[id] = grid;
            grid.Ids.Add(id);
        }
    }

    private void AddId(Group group, long id)
    {
        // If extreme rewiring exceeds the save limit, do not offer fresh allowances
        // to untracked IDs. This restriction ends with the current storm.
        if (groups.Count >= MaximumIds) return;
        groups.Add(id, group);
        group.Ids.Add(id);
    }

    internal bool CanSpend(long networkId) =>
        stormStart.HasValue && legacyStrikes < MaximumStrikes &&
        (groups.TryGetValue(networkId, out var group)
            ? group.Strikes + legacyStrikes < MaximumStrikes
            : groups.Count < MaximumIds);

    internal bool TrySpend(long networkId, double roll) =>
        roll >= 0d && roll < AttractionChance && TryCapture(networkId);

    // Rain rolls attraction per grid. A gale bolt already aimed at a covered
    // area rolls interception instead. Both draw from the same grid limit.
    internal bool TryCapture(long networkId)
    {
        if (!CanSpend(networkId))
            return false;
        if (!groups.TryGetValue(networkId, out var group))
        {
            group = new Group();
            AddId(group, networkId);
        }
        group.Strikes++;
        return true;
    }

    internal string Capture(float start)
    {
        if (stormStart != start || (groups.Count == 0 && legacyStrikes == 0)) return null;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((byte)legacyStrikes);
        foreach (var pair in groups)
        {
            Group group = pair.Value;
            if (group.Strikes == 0 || pair.Key != group.Ids[0]) continue;
            writer.Write((byte)group.Strikes);
            writer.Write((ushort)group.Ids.Count);
            foreach (long id in group.Ids) writer.Write(id);
        }
        if (stream.Length == 1 && legacyStrikes == 0) return null;
        return Prefix + Convert.ToBase64String(stream.GetBuffer(), 0, (int)stream.Length);
    }

    internal void Restore(string data)
    {
        stormStart = null;
        legacyStrikes = 0;
        groups.Clear();
        if (string.IsNullOrEmpty(data)) return;
        if (data.Length == 1 && data[0] is >= '1' and <= '5')
        {
            // Older saves only know the map-wide count. Apply that once per grid.
            legacyStrikes = Math.Min(data[0] - '0', MaximumStrikes);
            return;
        }
        if (data.Length > MaximumSnapshotLength || !data.StartsWith(Prefix, StringComparison.Ordinal)) return;
        byte[] bytes;
        try { bytes = Convert.FromBase64String(data.Substring(Prefix.Length)); }
        catch (FormatException) { return; }
        if (!ReadGroups(bytes))
        {
            legacyStrikes = 0;
            groups.Clear();
        }
    }

    private bool ReadGroups(byte[] bytes)
    {
        if (bytes.Length == 0 || bytes[0] > MaximumStrikes) return false;
        using var stream = new MemoryStream(bytes);
        using var reader = new BinaryReader(stream);
        legacyStrikes = reader.ReadByte();
        while (stream.Position < stream.Length)
        {
            if (stream.Length - stream.Position < 3) return false;
            int used = reader.ReadByte();
            int count = reader.ReadUInt16();
            if (used == 0 || used + legacyStrikes > MaximumStrikes || count == 0 ||
                count + groups.Count > MaximumIds || stream.Length - stream.Position < count * sizeof(long))
                return false;
            var group = new Group { Strikes = used };
            for (int i = 0; i < count; i++)
            {
                long id = reader.ReadInt64();
                if ((id == 0 && count != 1) || groups.ContainsKey(id)) return false;
                AddId(group, id);
            }
        }
        return true;
    }
}
