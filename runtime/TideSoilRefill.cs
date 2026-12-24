using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Entities;
using TerrainSystem;
using TerrainSystem.Lods;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace MillersTide;

// Survey sparse edits on the host. The original tiles remain read-only.
internal sealed class TideSoilRefill
{
    private const int MaximumWritesPerTick = 16;
    private const int MaximumDedicatedWrites = 128;
    private const int MaximumSamples = 262144;
    private const int GridStep = 20; // Grid3 uses decimetres.
    private static readonly long BudgetTicks = Math.Max(1, Stopwatch.Frequency / 1000);
    private static readonly Vector3Int[] Faces =
    {
        new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1)
    };
    private enum Step { Scan, Wait, Added }
    private readonly record struct Sample(Vector3Int Point, byte Before, byte Target, VoxelNodeType Material);
    private sealed class Block
    {
        internal readonly WorldGrid Grid;
        internal readonly List<Sample> Samples = new(8);
        internal bool Buffered;
        internal Block(WorldGrid grid) => Grid = grid;
    }

    private sealed class Dig
    {
        internal readonly List<Block> Blocks = new();
        private readonly Dictionary<WorldGrid, Block> index = new();
        internal readonly HashSet<Vector3Int> Reserved = new();
        internal readonly Dictionary<(int x, int z), int> PlayerColumns = new();
        internal readonly Dictionary<(int x, int z), int> Ceilings = new();
        internal bool NearBuild;
        internal bool Surveyed;
        internal bool TunnelsChecked;
        internal int CompletedBlocks;
        private Vector3 min;
        private Vector3 max;
        private int lastPlayerTick = -1;

        internal void Include(Sample sample)
        {
            Vector3 point = (Vector3)sample.Point + VoxelConstants.TerrainMeshOffset;
            if (Blocks.Count == 0)
                min = max = point;
            var grid = new WorldGrid(point);
            if (!index.TryGetValue(grid, out Block block))
            {
                index.Add(grid, block = new Block(grid));
                Blocks.Add(block);
            }
            block.Samples.Add(sample);
            min = Vector3.Min(min, point);
            max = Vector3.Max(max, point);
        }

        internal bool OpenAt(Vector3Int point)
        {
            if (index.TryGetValue(new WorldGrid((Vector3)point + VoxelConstants.TerrainMeshOffset), out Block block))
                foreach (Sample sample in block.Samples)
                    if (sample.Point == point && sample.Before < 127) return true;
            return false;
        }

        internal void KeepShaft(Vector3Int point)
        {
            // Stop at intact ground. A pit above a buried frame can belong
            // to the same dig by way of a distant staircase.
            while (Reserved.Add(point))
            {
                point += new Vector3Int(0, 1, 0);
                if (!OpenAt(point)) break;
            }
        }

        internal bool WithinConstructionBuffer(WorldGrid grid)
        {
            // A device is relevant only in a sampled cell or its one-cell halo.
            Grid3 c = grid.Value;
            const float reach = 3f;
            if (c.x * .1f < min.x - reach || c.x * .1f > max.x + reach ||
                c.y * .1f < min.y - reach || c.y * .1f > max.y + reach ||
                c.z * .1f < min.z - reach || c.z * .1f > max.z + reach)
                return false;
            for (int x = -GridStep; x <= GridStep; x += GridStep)
            for (int y = -GridStep; y <= GridStep; y += GridStep)
            for (int z = -GridStep; z <= GridStep; z += GridStep)
                if (index.ContainsKey(new WorldGrid(c.x + x, c.y + y, c.z + z)))
                    return true;
            return false;
        }

        internal void ReservePlayers(int tick)
        {
            if (lastPlayerTick == tick)
                return;
            lastPlayerTick = tick;
            PlayerColumns.Clear();
            const float clearance = 4.001f; // allow for round-off on the 4 m boundary
            foreach (Human human in Human.AllHumans)
            {
                if (!human)
                    continue;
                Vector3 p = human.CenterPosition;
                if (p.x < min.x - clearance || p.x > max.x + clearance ||
                    p.y < min.y - clearance || p.y > max.y + clearance ||
                    p.z < min.z - clearance || p.z > max.z + clearance)
                    continue;
                // Keep a route to the surface above each body, including offline
                // players. One observer must not veto an entire open mine.
                Grid3 lo = new WorldGrid(p + new Vector3(-clearance, -clearance, -clearance)).Value;
                Grid3 hi = new WorldGrid(p + new Vector3(clearance, clearance, clearance)).Value;
                for (int x = lo.x; x <= hi.x; x += GridStep)
                for (int y = lo.y; y <= hi.y; y += GridStep)
                for (int z = lo.z; z <= hi.z; z += GridStep)
                {
                    if (!index.TryGetValue(new WorldGrid(x, y, z), out Block block))
                        continue;
                    foreach (Sample sample in block.Samples)
                    {
                        Vector3 s = (Vector3)sample.Point + VoxelConstants.TerrainMeshOffset;
                        if (Math.Abs(s.x - p.x) <= clearance && Math.Abs(s.y - p.y) <= clearance &&
                            Math.Abs(s.z - p.z) <= clearance)
                        {
                            var column = (sample.Point.x, sample.Point.z);
                            if (!PlayerColumns.TryGetValue(column, out int low) || low > sample.Point.y)
                                PlayerColumns[column] = sample.Point.y;
                        }
                    }
                }
            }
        }
    }

    private IEnumerator<Step> work;
    private long pass = long.MinValue;
    private float committed;
    private float front;
    private float tail;
    private float direction;
    private float cutoff;
    private float retryAt = float.PositiveInfinity;
    private float refreshAfter;
    private bool idle;
    // A second survey can see a tunnel disconnected from its base after
    // the first survey filled the adjoining pit. Keep its original protection.
    private readonly HashSet<Vector3Int> protectedThisWave = new();
    private readonly object edits = new();
    private float firstEdit = float.PositiveInfinity;
    private int tick;
    private int filled;
    internal Action<string> Report { get; set; }
    internal Action<string> Progress { get; set; }

    internal void Reset()
    {
        work?.Dispose();
        work = null;
        pass = long.MinValue;
        lock (edits)
        {
            direction = 0;
            firstEdit = float.PositiveInfinity;
        }
        idle = false;
        protectedThisWave.Clear();
        retryAt = float.PositiveInfinity;
        filled = 0;
    }

    // Mining can happen long after the wave starts at the map edge. Coalesce
    // the drill's individual voxel edits without reading terrain on its thread.
    internal void NoteRemoval(Vector3 position)
    {
        if (position.y >= TideSchedule.SeaLevel + TideSchedule.MaximumCrestHeight) return;
        lock (edits)
        {
            float distance = position.x * direction;
            if (direction != 0 && distance > committed)
                firstEdit = Math.Min(firstEdit, distance);
        }
    }

    // Resume the same job across forward jumps between impact stripes. Never
    // replay the part of a wave that had gone by when a save was loaded.
    internal void Sweep(long currentPass, float direction, float previousFront, float currentFront)
    {
        if (pass != currentPass || previousFront < committed - 0.01f)
        {
            Reset();
            pass = currentPass;
            cutoff = previousFront - TideSchedule.TailReachForPass(pass);
            refreshAfter = previousFront;
            work = Refill(GridController.World, direction, cutoff);
        }
        lock (edits)
        {
            committed = currentFront;
            this.direction = direction;
        }
    }

    internal void Tick(TideSchedule.Frame live, bool dedicated = false)
    {
        if (pass == long.MinValue) return;

        // The impact solver may be catching up after a save or server hitch.
        // Start only behind its confirmed crest and stop at the *live* wake.
        if (live.Pass != pass || !live.Active)
        {
            if (work != null)
                Report?.Invoke($"Dirt refill pass {pass}: {filled} restored before the wave cleared. Remaining work deferred.");
            Reset();
            return;
        }
        front = Math.Min(live.Front, committed);
        tail = live.Front - TideSchedule.TailReachForPass(pass);
        // Refresh only between strips, never in the middle of a busy survey.
        // A full connected survey keeps new branches of a built tunnel safe.
        const float lead = (float)TideSchedule.CrestSpeed * 2f;
        if (idle && front >= refreshAfter)
        {
            bool refresh;
            lock (edits)
            {
                refresh = front >= retryAt || front + lead >= firstEdit;
                if (refresh) firstEdit = float.PositiveInfinity;
            }
            if (refresh)
            {
                retryAt = float.PositiveInfinity;
                refreshAfter = front + lead;
                work?.Dispose();
                filled = 0;
                work = Refill(GridController.World, direction, Math.Max(cutoff, tail));
            }
        }
        if (work == null) return;
        idle = false;
        tick++;
        long started = Stopwatch.GetTimestamp();
        // Headless servers run fewer frames. Allow more edits per frame while
        // retaining both the time limit and a hard limit on network events.
        int writeLimit = dedicated ? MaximumDedicatedWrites : MaximumWritesPerTick;
        long budget = dedicated ? BudgetTicks * 4 : BudgetTicks;
        int scanLimit = dedicated ? 4096 : 1024;
        int writes = 0;
        for (int step = 0; step < scanLimit; step++)
        {
            if (!work.MoveNext())
            {
                work.Dispose();
                work = null;
                idle = true;
                return;
            }
            idle = work.Current == Step.Wait;
            if (idle || (work.Current == Step.Added && ++writes >= writeLimit) ||
                Stopwatch.GetTimestamp() - started >= budget)
                return;
        }
    }

    private IEnumerator<Step> Refill(GridController world, float direction, float start)
    {
        var tree = VoxelTerrain.Octree;
        var original = VoxelTerrain.ReadOnlyOctree;
        if (tree?.Root == null || original == null || world?.RoomController == null)
            throw new InvalidOperationException("Terrain or grid unavailable at the start of the wave.");

        Progress?.Invoke($"Dirt survey started for pass {pass}.");
        float surveyTop = TideSchedule.SeaLevel +
            (TideSchedule.IsKingTide(pass) ? TideSchedule.MaximumCrestHeight : TideSchedule.CrestHeight);
        var unvisited = new Dictionary<Vector3Int, Sample>();
        var order = new List<Vector3Int>();
        var pending = new Stack<(Node Node, Vector3Int Origin, int Size)>();
        pending.Push((tree.Root, Vector3Int.zero, 1 << tree.MaxDepth));
        int count = 0;
        while (pending.Count > 0)
        {
            yield return Step.Scan;
            var (node, origin, size) = pending.Pop();
            if (node == null || !node.IsModified || origin.y >= surveyTop)
                continue;
            if (node.Children is { } children)
            {
                int half = size / 2;
                for (int i = 0; i < 8; i++)
                    pending.Push((children[i], origin + new Vector3Int((i & 1) * half,
                        ((i >> 1) & 1) * half, (i >> 2) * half), half));
                continue;
            }
            byte before = node.Density;
            if (before == byte.MaxValue)
                continue;

            // Native saves combine uniform edited cubes into a single leaf.
            for (int y = 0; y < size && origin.y + y < surveyTop; y++)
            for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++)
            {
                yield return Step.Scan;
                var oct = origin + new Vector3Int(x, y, z);
                var natural = original.Get(oct, (sbyte)tree.MaxDepth);
                if (natural.Density <= before || !IsSoil(natural.NodeType))
                    continue;
                Vector3Int point = VoxelTerrain.OctreeToWorldSpace(oct);
                if (LodManager.IsAtOrUnderBedrock(point))
                    continue;
                // Never decide that an incomplete scan represents an isolated hole.
                if (++count > MaximumSamples)
                    throw new InvalidOperationException("Too many missing terrain samples to check connected digs safely.");
                order.Add(point);
                unvisited.Add(point, new Sample(point, before, natural.Density, natural.NodeType));
            }
        }

        // Only face-connected 1 m edits share a tunnel. Adjacent 2 m build cells
        // can contain separate holes with intact ground between them.
        // Preserve protection across each connected mine, but schedule edits
        // in spatial order across ALL mines. A long trench cannot hold up
        // nearby holes while the crest travels to its far end.
        var strips = new SortedDictionary<int, List<(Dig Dig, Block Block)>>();
        var search = new Queue<Sample>();
        int digs = 0;
        foreach (Vector3Int point in order)
        {
            yield return Step.Scan;
            if (!unvisited.Remove(point, out Sample seed))
                continue;
            var dig = new Dig();
            search.Enqueue(seed);
            while (search.Count > 0)
            {
                yield return Step.Scan;
                Sample sample = search.Dequeue();
                dig.Include(sample);
                foreach (Vector3Int offset in Faces)
                    if (unvisited.Remove(sample.Point + offset, out Sample next))
                        search.Enqueue(next);
            }
            digs++;
            foreach (Block block in dig.Blocks)
            {
                int x = block.Grid.Value.x * (int)direction;
                if (!strips.TryGetValue(x, out var strip))
                    strips.Add(x, strip = new());
                strip.Add((dig, block));
                block.Samples.Sort((a, b) => a.Point.y.CompareTo(b.Point.y));
                yield return Step.Scan;
            }
        }
        order = null;
        unvisited = null;

        Progress?.Invoke($"Dirt survey pass {pass}: {count} missing samples in {digs} digs.");
        var active = new HashSet<Dig>();
        var smallDevices = new HashSet<WorldGrid>();
        var nextDevices = new HashSet<WorldGrid>();
        var deviceKeys = world.SmallGridCells.Keys.GetEnumerator();
        int previousCount = -1;
        int validatedTick = -1;

        // A cable can move between two batches with no net change in cell count.
        // The native Dictionary invalidates its enumerators on insertion. Probe a
        // copy once per busy tick to avoid rescanning a whole base every frame.
        bool DevicesUnchanged()
        {
            if (previousCount != world.SmallGridCells.Count)
                return false;
            if (validatedTick == tick)
                return true;
            var probe = deviceKeys;
            try
            {
                probe.MoveNext();
                validatedTick = tick;
                return true;
            }
            catch (InvalidOperationException)
            {
                previousCount = -1;
                return false;
            }
        }

        IEnumerable<Step> RefreshDevices()
        {
            // Retry a constantly changing dictionary in one coherent tick.
            // Only construction near an active dig invalidates its survey.
            for (int attempt = 0; ; attempt++)
            {
                nextDevices.Clear();
                deviceKeys = world.SmallGridCells.Keys.GetEnumerator();
                var keys = deviceKeys;
                previousCount = world.SmallGridCells.Count;
                validatedTick = tick;
                while (DevicesUnchanged() && keys.MoveNext())
                {
                    var grid = new WorldGrid(keys.Current);
                    if (nextDevices.Add(grid) && !smallDevices.Contains(grid))
                        foreach (Dig dig in active)
                            if (dig.Surveyed && dig.WithinConstructionBuffer(grid))
                                dig.Surveyed = false;
                    if (attempt == 0)
                        yield return Step.Scan;
                }
                if (!DevicesUnchanged())
                    continue;
                (smallDevices, nextDevices) = (nextDevices, smallDevices);
                yield break;
            }
        }

        int byPlayer = 0, sheltered = 0, unchanged = 0, passed = 0, deferred = 0;
        bool CurrentWorld() => world == GridController.World && tree == VoxelTerrain.Octree &&
            original == VoxelTerrain.ReadOnlyOctree && world.RoomController != null;
        foreach (var strip in strips)
        {
            // A strip spans one 2 m grid cell. Wait until both columns have
            // been struck, then fill from the bottom up to leave an exit.
            float farEdge = strip.Key * 0.1f + 1f;
            strip.Value.Sort((a, b) => a.Block.Grid.Value.y.CompareTo(b.Block.Grid.Value.y));
            foreach (var (dig, block) in strip.Value)
            {
                int next = 0;
                while (next < block.Samples.Count)
                {
                    // A small solar clock correction can move the crest back
                    // over a partially processed strip without starting a new pass.
                    while (front < farEdge && tail < farEdge)
                        yield return Step.Wait;
                    if (!CurrentWorld())
                        yield break;
                    if (farEdge <= tail)
                    {
                        if (farEdge <= start)
                            passed += block.Samples.Count - next;
                        else
                            deferred += block.Samples.Count - next;
                        break;
                    }
                    if (!DevicesUnchanged())
                    {
                        foreach (Step step in RefreshDevices()) yield return step;
                        continue;
                    }
                    if (!dig.Surveyed)
                    {
                        active.Add(dig);
                        foreach (Block candidate in dig.Blocks)
                        {
                            if (!CurrentWorld())
                                yield break;
                            candidate.Buffered = ReserveBuilds(world, smallDevices, dig, candidate);
                            dig.NearBuild |= candidate.Buffered;
                            yield return Step.Scan;
                        }
                        dig.Surveyed = true;
                        continue; // Recheck the world and devices after a multi-frame survey.
                    }

                    dig.ReservePlayers(tick);
                    if (!dig.TunnelsChecked && (dig.NearBuild || dig.PlayerColumns.Count > 0))
                    {
                        // An occupied tunnel can open into a large surface mine.
                        foreach (Step step in ProtectTunnels(dig))
                        {
                            yield return step;
                            if (!CurrentWorld())
                                yield break;
                        }
                        dig.TunnelsChecked = true;
                        continue;
                    }
                    if (ReserveBuilds(world, smallDevices, dig, block) && !block.Buffered)
                    {
                        dig.Surveyed = false;
                        continue;
                    }
                    int checkedTick = tick;
                    while (next < block.Samples.Count && checkedTick == tick)
                    {
                        Sample sample = block.Samples[next++];
                        var column = (sample.Point.x, sample.Point.z);
                        float distance = (sample.Point.x + VoxelConstants.TerrainMeshOffset.x) * direction;
                        if (distance <= start)
                            passed++;
                        else if (distance <= tail)
                            deferred++;
                        else if (protectedThisWave.Contains(sample.Point) || dig.Reserved.Contains(sample.Point))
                        {
                            protectedThisWave.Add(sample.Point);
                            sheltered++;
                        }
                        else if (dig.PlayerColumns.TryGetValue(column, out int low) && sample.Point.y >= low)
                        {
                            byPlayer++;
                            // Retry once behind the crest if a swimmer moves away.
                            float revisit = distance + TideSchedule.TailReachForPass(pass) * .5f;
                            if (revisit > front) retryAt = Math.Min(retryAt, revisit);
                        }
                        else if (AddMissingSoil(sample))
                        {
                            if (++filled == 1)
                                Progress?.Invoke($"First dirt addition confirmed for pass {pass} at {sample.Point}, {tail + TideSchedule.TailReachForPass(pass) - distance:F1} m behind the crest.");
                            yield return Step.Added;
                            continue;
                        }
                        else
                            unchanged++;
                        yield return Step.Scan;
                    }
                }
                if (++dig.CompletedBlocks == dig.Blocks.Count)
                    active.Remove(dig);
                yield return Step.Scan;
            }
        }
        Report?.Invoke($"Dirt refill pass {pass}: {filled} of {count} missing samples restored, " +
            $"{sheltered} protected by builds or tunnels, {byPlayer} near players, " +
            $"{passed} passed before load, {deferred} deferred after wake, {unchanged} changed or unsafe.");
    }

    private IEnumerable<Step> ProtectTunnels(Dig dig)
    {
        var tops = new Dictionary<(int x, int z), int>();
        var up = new Vector3Int(0, 1, 0);
        foreach (Block block in dig.Blocks)
        foreach (Sample sample in block.Samples)
        {
            yield return Step.Scan;
            Vector3Int p = sample.Point;
            var column = (p.x, p.z);
            if (!tops.TryGetValue(column, out int highest) || p.y > highest)
                tops[column] = p.y;
            // An air-to-solid transition marks a ceiling even if someone
            // also mined away the surface above the tunnel.
            if (sample.Before < 127 && VoxelTerrain.GetNodeInfoWorldSpace(p + up).Density >= 127 &&
                (!dig.Ceilings.TryGetValue(column, out int old) || p.y > old))
                dig.Ceilings[column] = p.y;
        }
        foreach (var top in tops)
        {
            yield return Step.Scan;
            var above = new Vector3Int(top.Key.x, top.Value + 1, top.Key.z);
            if (VoxelTerrain.GetNodeInfoWorldSpace(above).Density >= 127)
                dig.Ceilings[top.Key] = top.Value;
        }

        // Protect a passage below its ceiling, leaving a separate surface
        // cut above intact rock eligible. Preserve two metres of open exit
        // where a passage actually connects to a pit, not through corners.
        foreach (var pair in dig.Ceilings)
        {
            yield return Step.Scan;
            var roof = new Vector3Int(pair.Key.x, pair.Value, pair.Key.z);
            if (!dig.OpenAt(roof)) continue;
            foreach (Vector3Int side in Faces)
            {
                if (side.y != 0) continue;
                Vector3Int p = roof;
                for (int i = 0; i < 2; i++)
                {
                    p += side;
                    var column = (p.x, p.z);
                    if (dig.Ceilings.TryGetValue(column, out int cap) && cap >= p.y ||
                        !dig.OpenAt(p)) break;
                    dig.KeepShaft(p);
                }
            }
        }

        // Another mining edit can restart the survey before the crest
        // reaches the far end. Remember the whole passage now, in batches.
        foreach (Block block in dig.Blocks)
        {
            foreach (Sample sample in block.Samples)
            {
                Vector3Int p = sample.Point;
                if (dig.Reserved.Contains(p) ||
                    dig.Ceilings.TryGetValue((p.x, p.z), out int ceiling) && p.y <= ceiling)
                    protectedThisWave.Add(p);
            }
            yield return Step.Scan;
        }
    }

    internal static bool IsSoil(VoxelNodeType type) =>
        type == (VoxelNodeType.Macro | VoxelNodeType.Dirt) ||
        type == (VoxelNodeType.Macro | VoxelNodeType.Crust) ||
        type == (VoxelNodeType.Macro | VoxelNodeType.Dirt | VoxelNodeType.Crust);

    private static bool ReserveBuilds(GridController world, HashSet<WorldGrid> devices, Dig dig, Block block)
    {
        // Survey the same one-cell neighborhood for tunnels, but reserve
        // only the occupied volume plus 1 m for terrain meshing.
        Grid3 center = block.Grid.Value;
        bool buffered = false;
        for (int x = -GridStep; x <= GridStep; x += GridStep)
        for (int y = -GridStep; y <= GridStep; y += GridStep)
        for (int z = -GridStep; z <= GridStep; z += GridStep)
        {
            var near = new WorldGrid(center.x + x, center.y + y, center.z + z);
            if (!devices.Contains(near) && !(world.GetCell(near)?.AllStructures.Count > 0) &&
                !RoomController.IsRoomValid(world.RoomController.GetRoom(near)) && !Cell.IsInCrewModule(near, out _))
                continue;
            buffered = true;
            Grid3 c = near.Value;
            foreach (Sample sample in block.Samples)
            {
                Vector3 p = (Vector3)sample.Point + VoxelConstants.TerrainMeshOffset;
                if (Math.Abs(p.x - c.x * .1f) <= 2.001f && Math.Abs(p.y - c.y * .1f) <= 2.001f &&
                    Math.Abs(p.z - c.z * .1f) <= 2.001f)
                    dig.KeepShaft(sample.Point);
            }
        }
        return buffered;
    }

    private static bool AddMissingSoil(Sample sample)
    {
        // No terrain reset or vein operations. Check again on the simulation
        // thread in case someone added soil or dug here while the wave advanced.
        var tree = VoxelTerrain.Octree;
        var live = tree.Get(sample.Point + VoxelConstants.OriginOffsetInt, out Node leaf, tree.MaxDepth);
        if (leaf?.IsModified != true || live.Density != sample.Before || live.Density >= sample.Target ||
            (live.Density != 0 && live.NodeType != sample.Material) ||
            CouldFlattenNeighbor(leaf, tree.MaxDepth, sample.Target))
            return false;
        // Native clients process sub-surface-density updates as potential ore releases.
        if (sample.Target < 127 && Vein.GetVeinAtPosition(sample.Point) != null)
            return false;
        VoxelTerrain.SetDensityWorldSpace(sample.Point, sample.Target / 255f,
            RoomChangeSource.VoxelAdd, true, true, sample.Material);
        var restored = VoxelTerrain.GetNodeInfoWorldSpace(sample.Point);
        return restored.Density == sample.Target && restored.NodeType == sample.Material;
    }

    private static bool CouldFlattenNeighbor(Node leaf, int depth, byte target)
    {
        // Native CollapseUp compares child averages. A subdivided neighbor can
        // have the same average as a partial fill but contain a raised corner.
        // A new split always has untouched siblings at the old density.
        if (leaf.Depth != depth)
            return target - leaf.Density <= 1;
        if (target == byte.MaxValue)
            return false;
        for (Node branch = leaf; branch.Parent != null; branch = branch.Parent)
        {
            bool mixed = false;
            foreach (Node other in branch.Parent.Children)
            {
                if (other == branch)
                    continue;
                if (other.Children != null || (!other.IsModified && other.Depth < depth))
                    mixed = true;
                else if (other.Density != target)
                    return false; // This parent cannot merge, so neither can its ancestors.
            }
            if (mixed)
                return true;
        }
        return false;
    }
}
