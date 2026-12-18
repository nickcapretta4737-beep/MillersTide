// dotnet run --project verification/SoilChecks
// This runs the production refill iterator, with no game, save, or Steam installation required.
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Entities;
using MillersTide;
using TerrainSystem;
using UnityEngine;
using static TerrainSystem.VoxelTerrain;

internal static class Program
{
    private const float Start = -TideSchedule.HalfReach;
    private const float End = TideSchedule.HalfReach + TideSchedule.WaveTailReach;
    private static GridController World => GridController.World;
    private static TideSoilRefill job;

    private static int Main()
    {
        Action[] tests =
        {
            RestoreNaturalProfile, CompressedLeaf, MinedAndUnminedOre, ConnectedExcavations, BothDirections,
            LoadedMidWave, ChangedDuringPass, MovedCable, PlayerEntersDuringFill, ResetAndWorldSwap,
            HeterogeneousSibling, CableMovedDuringFill, UnrelatedCableDuringFill, ConstructionBuffer, PlayerEarthworks,
            SeparatePits, PlayerBetweenBranches, ConstructionBesideTrench, PartialWaveProgress,
            TunnelOpeningIntoMine, ShaftAboveConstruction, AdvanceInStripes, SurfaceAboveTunnel,
            RecoverNewDigs, RecheckMovingPlayer, LateTunnelConnection, ProtectionSurvivesResurvey, ExpiredRetry,
            PlayersBesideOpenMine, ChangingRemoteCables, BusyServerWithNewTunnelCable,
            LongTrenchInWave, StalledWaveExpires, DedicatedThroughput, ClientChecks.ClientColors
        };
        int failures = 0;
        foreach (Action test in tests)
        {
            GridController.World = new GridController();
            Octree = new VoxelOctree();
            Writes.Clear();
            Vein.Active.Clear();
            Human.AllHumans.Clear();
            Cell.Crew.Clear();
            job = new TideSoilRefill();
            try
            {
                test();
                Console.WriteLine($"PASS {test.Method.Name}");
            }
            catch (Exception error)
            {
                Console.Error.WriteLine($"FAIL {test.Method.Name}: {error}");
                failures++;
            }
        }
        return failures == 0 ? 0 : 1;
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static void Sweep(float from = Start, float to = End, long pass = 2, float direction = 1f)
    {
        job.Sweep(pass, direction, from, to);
        Drain(Math.Min(to, 200), pass);
    }

    private static TideSchedule.Frame At(float front = 200, long pass = 2)
    {
        double time = (front + TideSchedule.HalfReach) * TideSchedule.PassageSeconds / (2 * TideSchedule.HalfReach);
        return new TideSchedule.Frame(time, pass, time, 1200);
    }

    private static void Drain(float front = 200, long pass = 2)
    {
        for (int i = 0; i < 1000; i++)
        {
            int before = Writes.Count;
            job.Tick(At(front, pass));
            Check(Writes.Count - before <= 16, "Exceeded per-tick write limit");
        }
    }

    private static void ExpectWrites(params Vector3Int[] expected)
    {
        Check(Writes.Count == expected.Length && Writes.ToHashSet().SetEquals(expected),
            $"Expected {expected.Length} edits, got {Writes.Count}: {string.Join(", ", Writes.Take(10))}");
        foreach (var p in expected)
            Check(GetNodeInfoWorldSpace(p) == Original(p), $"Wrong material or density at {p}");
    }

    private static WorldGrid Grid(Vector3Int p) => new((Vector3)p + VoxelConstants.TerrainMeshOffset);

    private static void RestoreNaturalProfile()
    {
        Vector3Int empty = new(-30, 18, -5), partial = new(0, 19, 0), edge = new(22, 21, 12);
        Edit(empty);
        Edit(partial, 80, Original(partial).NodeType);
        Edit(edge);
        Edit(new(36, 18, 3), 90, VoxelNodeType.Dirt); // Player fill, different material
        Edit(new(50, 20, 0), 192, VoxelNodeType.Dirt); // Raised above the native surface
        Edit(new(60, 22, 0), 255, VoxelNodeType.Dirt);
        Edit(new(70, 1, 0)); // Bedrock
        Edit(new(80, 24, 0)); // Unchanged air
        Edit(new(92, 1990, 0)); // Orbital terrain
        Sweep();
        ExpectWrites(empty, partial, edge);
        Sweep(pass: 3, direction: -1);
        ExpectWrites(empty, partial, edge); // Idempotent across later passes
    }

    private static void CompressedLeaf()
    {
        Vector3Int corner = new(-22, 18, -24);
        Edit(corner, size: 2);
        Sweep();
        var expected = from x in Enumerable.Range(0, 2)
                       from y in Enumerable.Range(0, 2)
                       from z in Enumerable.Range(0, 2)
                       select corner + new Vector3Int(x, y, z);
        ExpectWrites(expected.ToArray());
    }

    private static void MinedAndUnminedOre()
    {
        Vector3Int mined = new(20, 18, -20), unmined = new(30, 18, -20), fragile = new(44, 21, -20);
        Edit(mined);
        Edit(unmined, 180, Original(unmined).NodeType);
        Edit(fragile);
        var ore = Vein.Active[unmined] = new Vein();
        // Below density 127, native clients can interpret the packet as a mining event.
        var customOre = Vein.Active[fragile] = new Vein();
        Sweep();
        ExpectWrites(mined, unmined);
        Check(Vein.Active.Count == 2 && Vein.GetVeinAtPosition(mined) == null &&
            Vein.GetVeinAtPosition(unmined) == ore && Vein.GetVeinAtPosition(fragile) == customOre,
            "Refill changed ore state");
    }

    private static void HeterogeneousSibling()
    {
        // Native CollapseUp compares the aggregate of a branch to a leaf. A write that makes
        // them equal could flatten an unrelated edited branch, even though it contains air.
        Vector3Int p = new(0, 19, 0);
        Edit(p);
        var target = Original(p);
        var leaf = Octree.Locate(p);
        var branch = leaf.Parent;
        foreach (var node in branch.Children.Concat(branch.Parent.Children))
        {
            if (!node.IsLeaf || node == leaf) continue;
            node.Density = target.Density;
            node.NodeType = target.NodeType;
        }
        // One of the seven siblings contains four samples of 255 and four of 127, averaging 191.
        var neighbor = branch.Parent.Children[3];
        neighbor.Children = Enumerable.Range(0, 8).Select(i => new Node
        {
            Depth = 12, Parent = neighbor, Density = i < 4 ? (byte)255 : (byte)127,
            NodeType = target.NodeType
        }).ToArray();
        Check(neighbor != branch && neighbor.Density == target.Density, "Invalid collapse fixture");
        Sweep();
        ExpectWrites();
    }

    private static void ConnectedExcavations()
    {
        // Each protection sits at just one end of its own long tunnel. The far ends must remain open.
        for (int z = 0; z < 100; z += 20)
        for (int x = 0; x <= 40; x++)
            Edit(new(x, 14, z));
        World.Cells[Grid(new(40, 14, 0))] = new Cell { AllStructures = { new object() } };
        World.RoomController.Rooms[Grid(new(40, 14, 20))] = new object();
        World.SmallGridCells[new Grid3(403, 143, 403)] = new object();
        Cell.Crew.Add(Grid(new(40, 14, 60)));
        Human.AllHumans.Add(new Human(new Vector3(40.5f, 14.5f, 80.5f)));
        Vector3Int separate = new(80, 14, 0);
        Edit(separate);
        Sweep();
        ExpectWrites(separate);
    }

    private static void BothDirections()
    {
        for (int direction = 1; direction >= -1; direction -= 2)
        {
            long pass = direction == 1 ? 2 : 3;
            Vector3Int first = new(-80 * direction, 17, 0), last = new(80 * direction, 17, 0);
            Writes.Clear();
            Edit(first);
            Edit(last);
            Sweep(Start, -90, pass, direction);
            ExpectWrites();
            Sweep(-90, 0, pass, direction);
            ExpectWrites(first);
            Sweep(0, End, pass, direction);
            ExpectWrites(first, last);
        }
    }

    private static void LoadedMidWave()
    {
        Vector3Int alreadyPassed = new(-100, 16, 1), ahead = new(100, 16, 1);
        Edit(alreadyPassed);
        Edit(ahead);
        job.Sweep(2, 1, TideSchedule.WaveTailReach, TideSchedule.WaveTailReach + 2);
        Drain(TideSchedule.WaveTailReach + 2);
        ExpectWrites(ahead);
    }

    private static void ChangedDuringPass()
    {
        Vector3Int filled = new(5, 19, 0), dug = new(25, 19, 0), built = new(50, 19, 0), clear = new(70, 19, 0);
        Edit(filled);
        Edit(dug, 100, Original(dug).NodeType);
        Edit(built);
        Edit(clear);
        Sweep(Start, 0);
        Edit(filled, 245, VoxelNodeType.Dirt);
        Edit(dug);
        World.Cells[Grid(built)] = new Cell { AllStructures = { new object() } };
        Sweep(0, End);
        ExpectWrites(clear);
    }

    private static void MovedCable()
    {
        Vector3Int first = new(-80, 16, 0), second = new(80, 16, 0);
        Edit(first);
        Edit(second);
        World.SmallGridCells[Grid(first).Value] = new object();
        Sweep(Start, 0);
        World.SmallGridCells.Remove(Grid(first).Value);
        World.SmallGridCells.Add(Grid(second).Value, new object());
        Sweep(0, End);
        ExpectWrites();
    }

    private static void PlayerEntersDuringFill()
    {
        Edit(new(0, 12, 0), size: 4);
        job.Sweep(2, 1, Start, End);
        for (int i = 0; i < 1000 && Writes.Count == 0; i++) job.Tick(At());
        int firstBatch = Writes.Count;
        Check(firstBatch is >= 1 and <= 16, "Large dug area must fill incrementally");
        Human.AllHumans.Add(new Human(new Vector3(3, 15, 3)));
        Drain();
        Check(Writes.Count == firstBatch, "Refill continued after player entered");
    }

    private static void CableMovedDuringFill()
    {
        Edit(new(0, 12, 0), size: 4);
        Grid3 oldLocation = Grid(new(104, 12, 0)).Value;
        World.SmallGridCells.Add(oldLocation, new object());
        job.Sweep(2, 1, Start, End);
        for (int i = 0; i < 1000 && Writes.Count == 0; i++) job.Tick(At());
        int firstBatch = Writes.Count;
        Check(firstBatch is >= 1 and <= 16, "Expected a partial refill");
        World.SmallGridCells.Remove(oldLocation);
        World.SmallGridCells.Add(Grid(new(2, 15, 2)).Value, new object());
        Drain();
        Check(Writes.Count == firstBatch, "Missed a cable move between batches");
    }

    private static void ConstructionBuffer()
    {
        Vector3Int edge = new(-2, 16, -2), clear = new(-8, 16, -8);
        Edit(edge);
        Edit(clear);
        World.Cells[Grid(new(0, 18, 0))] = new Cell { AllStructures = { new object() } };
        Sweep();
        ExpectWrites(clear);
    }

    private static void SeparatePits()
    {
        // A strip of intact ground between two edits can fit inside adjacent 2 m grid cells.
        for (int x = 0; x <= 2; x++) Edit(new(x, 14, 0));
        World.Cells[Grid(new(0, 14, 0))] = new Cell { AllStructures = { new object() } };
        var pit = Enumerable.Range(5, 9).Select(x => new Vector3Int(x, 14, 0)).ToArray();
        foreach (var p in pit) Edit(p);
        Sweep();
        ExpectWrites(pit);
    }

    private static void PlayerBetweenBranches()
    {
        var trench = Enumerable.Range(0, 41).Select(i => new Vector3Int(0, 14, i))
            .Concat(Enumerable.Range(1, 40).Select(i => new Vector3Int(i, 14, 40))).ToArray();
        foreach (var p in trench) Edit(p);
        Human.AllHumans.Add(new Human(new Vector3(20.5f, 14.5f, 20.5f)));
        Sweep();
        ExpectWrites(trench);
    }

    private static void ConstructionBesideTrench()
    {
        var trench = Enumerable.Range(0, 30).Select(x => new Vector3Int(x, 20, 0)).ToArray();
        foreach (var p in trench) Edit(p);
        World.Cells[Grid(new(-2, 20, 0))] = new Cell { AllStructures = { new object() } };
        Sweep();
        // The first sample is half a metre from the frame. The second is
        // 1.5 m away and can safely fill even though they share a grid cell.
        ExpectWrites(trench.Skip(1).ToArray());
    }

    private static void PartialWaveProgress()
    {
        Vector3Int first = new(-50, 18, 0), last = new(100, 18, 0);
        Edit(first);
        Edit(last);
        job.Sweep(2, 1, Start, 0);
        // A missed stripe must not cancel work still within the wake.
        Sweep(1, End);
        ExpectWrites(first, last);
    }

    private static void TunnelOpeningIntoMine()
    {
        var passage = Enumerable.Range(-20, 20).Select(x => new Vector3Int(x, 14, 0)).ToArray();
        foreach (var p in passage) Edit(p);
        World.SmallGridCells[Grid(passage[0]).Value] = new object();
        var pit = (from x in Enumerable.Range(0, 20)
                   from y in Enumerable.Range(14, 8)
                   select new Vector3Int(x, y, 0)).ToArray();
        foreach (var p in pit) Edit(p);
        var exposed = pit.Where(p => p.x >= 2).ToArray();
        Sweep();
        ExpectWrites(exposed);
        Sweep(pass: 3, direction: -1);
        ExpectWrites(exposed);
    }

    private static void ShaftAboveConstruction()
    {
        for (int y = 8; y <= 21; y++) Edit(new(0, y, 0));
        World.Cells[Grid(new(0, 8, 0))] = new Cell { AllStructures = { new object() } };
        Sweep();
        ExpectWrites();
    }

    private static void SurfaceAboveTunnel()
    {
        // A protected underground corridor and a separate surface trench
        // connect through one open shaft at the end.
        for (int x = -20; x < 0; x++)
        {
            Edit(new(x, 12, 0));
            Edit(new(x, 20, 0));
        }
        for (int y = 12; y <= 20; y++) Edit(new(0, y, 0));
        World.Cells[Grid(new(-20, 12, 0))] = new Cell { AllStructures = { new object() } };
        Sweep();
        ExpectWrites(Enumerable.Range(-20, 20).Select(x => new Vector3Int(x, 20, 0)).ToArray());
    }

    private static void RecoverNewDigs()
    {
        for (int direction = 1; direction >= -1; direction -= 2)
        {
            long pass = direction == 1 ? 2 : 3;
            Writes.Clear();
            Sweep(Start, -500, pass, direction);
            Vector3Int point = new(20 * direction, 20, 0);
            Edit(point);
            for (int i = 0; i < 50; i++) job.NoteRemoval(point);
            Sweep(-500, -30, pass, direction);
            ExpectWrites();
            Sweep(-30, 50, pass, direction);
            ExpectWrites(point);
            Edit(point);
            job.NoteRemoval(point);
            Sweep(50, 150, pass, direction);
            Check(GetNodeInfoWorldSpace(point).Density == 0, "A new cut behind the crest was immediately undone");
            Edit(point, Original(point).Density, Original(point).NodeType);
        }
    }

    private static void LateTunnelConnection()
    {
        Vector3Int far = new(300, 18, 0);
        Edit(far);
        Sweep(Start, -100);
        for (int x = 280; x < 300; x++)
        {
            Vector3Int p = new(x, 18, 0);
            Edit(p);
            job.NoteRemoval(p);
        }
        World.SmallGridCells[Grid(new(280, 18, 0)).Value] = new object();
        Sweep(-100, 240);
        Sweep(240, 340);
        Drain(340);
        ExpectWrites();
    }

    private static void ProtectionSurvivesResurvey()
    {
        // A pit connects a cable to a roofed passage. As the crest advances,
        // the first repairs sever that connection before reaching the tunnel.
        for (int x = 0; x <= 20; x++)
        for (int y = 14; y <= 21; y++) Edit(new(x, y, 0));
        for (int x = 21; x <= 30; x++) Edit(new(x, 14, 0));
        World.SmallGridCells[Grid(new(0, 14, 0)).Value] = new object();
        Sweep(Start, 10);
        Check(Writes.Any(p => p.x == 5), "Pit was not split during the first survey");
        Vector3Int fresh = new(40, 20, 0);
        Edit(fresh);
        job.NoteRemoval(fresh);
        Sweep(10, 100);
        Check(Writes.Contains(fresh), "New edit did not trigger a fresh survey");
        Check(Writes.All(p => p.x < 19 || p == fresh), "Resurvey buried the passage or its exit");
    }

    private static void RecheckMovingPlayer()
    {
        Vector3Int cleared = new(0, 20, 0), occupied = new(0, 20, 20), built = new(0, 20, 40);
        foreach (var p in new[] { cleared, occupied, built })
        {
            Edit(p);
            Human.AllHumans.Add(new Human((Vector3)p + VoxelConstants.TerrainMeshOffset));
        }
        Sweep(Start, 20);
        ExpectWrites();
        Human.AllHumans.RemoveAt(2);
        Human.AllHumans.RemoveAt(0);
        World.Cells[Grid(built)] = new Cell { AllStructures = { new object() } };
        Sweep(20, 320);
        Drain(320);
        ExpectWrites(cleared);
        Human.AllHumans.Clear();
        Sweep(320, 620);
        Drain(620);
        ExpectWrites(cleared);
    }

    private static void ExpiredRetry()
    {
        Vector3Int p = new(0, 20, 0);
        Edit(p);
        Human.AllHumans.Add(new Human(p));
        Sweep(Start, 20);
        Human.AllHumans.Clear();
        job.Sweep(2, 1, 20, 600);
        Drain(600);
        ExpectWrites();
    }

    private static void AdvanceInStripes()
    {
        var pits = Enumerable.Range(-15, 31).Select(i => new Vector3Int(i * 130, 17, 40)).ToArray();
        foreach (var p in pits) Edit(p);
        var reports = new List<string>();
        job.Report = reports.Add;
        var previous = new TideSchedule.Frame(0, 3, 0, 1200);
        for (double t = 0.25; t < 113; t += 0.25)
        {
            var frame = new TideSchedule.Frame(t, 3, t, 1200);
            if (frame.Front > previous.Front)
                job.Sweep(3, frame.Direction, previous.Front, frame.Front);
            int before = Writes.Count;
            for (int i = 0; i < 5; i++) job.Tick(frame);
            ExpectInsideWave(before, frame);
            previous = frame;
        }
        ExpectWrites(pits);
        Check(reports.Count == 1 && reports[0].Contains("31 of 31"), "Expected one completed host report");
    }

    private static void ExpectInsideWave(int before, TideSchedule.Frame frame)
    {
        foreach (var p in Writes.Skip(before))
        {
            float distance = frame.Front - (p.x + VoxelConstants.TerrainMeshOffset.x) * frame.Direction;
            Check(frame.Active && distance >= 0 && distance < TideSchedule.WaveTailReach,
                $"Refilled {p} outside the local wave at {frame.Front}");
        }
    }

    private static void LongTrenchInWave()
    {
        // Longer than two wakes, with a separate pit alongside the middle.
        var trench = Enumerable.Range(-650, 1301).Select(x => new Vector3Int(x, 20, 0))
            .Append(new Vector3Int(0, 18, 30)).ToArray();
        foreach (long pass in new long[] { 2, 3 })
        {
            Writes.Clear();
            foreach (var p in trench) Edit(p);
            for (int x = -700; x <= 700; x += 10)
            {
                var frame = At(x, pass);
                job.Sweep(pass, frame.Direction, x - 10, x);
                int before = Writes.Count;
                Drain(x, pass);
                ExpectInsideWave(before, frame);
                if (x == 20)
                    Check(Writes.Contains(trench.Last()) && Writes.Count is > 640 and < 700,
                        "The middle pit or the first half of the trench waited for the far end");
            }
            ExpectWrites(trench);
        }
    }

    private static void StalledWaveExpires()
    {
        var pit = new Vector3Int(0, 12, 0);
        Edit(pit, size: 4);
        var reports = new List<string>();
        job.Report = reports.Add;
        job.Sweep(2, 1, Start, 10);
        for (int i = 0; i < 1000 && Writes.Count == 0; i++) job.Tick(At(10));
        int before = Writes.Count;
        Check(before is > 0 and <= 16, "Expected pending work when the server stalls");
        Drain(-1);
        Check(Writes.Count == before, "Clock correction allowed work ahead of the crest");
        // The actual wave has moved on, even if impact processing is catching up.
        Drain(600);
        Check(Writes.Count == before && reports.Single().Contains("deferred after wake"),
            "A stalled job filled dry ground after the wave");
        Sweep(pass: 3, direction: -1);
        Check(Writes.Count == 64, "The next wave missed deferred work");
        Edit(pit);
        job.Sweep(4, 1, Start, 10);
        job.Tick(At(10, 5));
        Drain(10, 4);
        Check(Writes.Count == 64, "Old work leaked into another pass");
    }

    private static void DedicatedThroughput()
    {
        var mine = (from x in Enumerable.Range(-20, 40)
                    from z in Enumerable.Range(-20, 40)
                    from y in Enumerable.Range(10, 12)
                    select new Vector3Int(x, y, z)).ToArray();
        foreach (var p in mine) Edit(p);
        var previous = At(-600);
        for (int i = 0; i < 650; i++)
        {
            var frame = At(-600 + i * 1.84f); // 46 m/s at 25 Hz
            if (i % 6 == 0)
            {
                job.Sweep(2, 1, previous.Front, frame.Front);
                previous = frame;
            }
            int before = Writes.Count;
            job.Tick(frame, dedicated: true);
            Check(Writes.Count - before <= 128, "Exceeded the headless network budget");
            ExpectInsideWave(before, frame);
        }
        ExpectWrites(mine);
    }

    private static void PlayersBesideOpenMine()
    {
        // Two bodies, including a parked character, used to veto the entire 80 m cut.
        var pit = (from x in Enumerable.Range(0, 81)
                   from y in Enumerable.Range(10, 12)
                   select new Vector3Int(x, y, 0)).ToArray();
        foreach (var p in pit) Edit(p);
        Human.AllHumans.Add(new Human(new Vector3(0.499f, 11.499f, 0.499f)));
        Human.AllHumans.Add(new Human(new Vector3(80.499f, 20.499f, 0.499f)));
        Sweep();
        // Soil below the upper player's clearance can fill from the bottom.
        ExpectWrites(pit.Where(p => p.x > 4 && (p.x < 76 || p.y < 16)).ToArray());
        // Keep clear all the way up from a player, even above the clearance radius.
        Human.AllHumans.Clear();
        Sweep(pass: 3, direction: -1);
        ExpectWrites(pit);
    }

    private static void ChangingRemoteCables()
    {
        var trench = Enumerable.Range(-400, 801).Select(x => new Vector3Int(x, 20, 0)).ToArray();
        foreach (var p in trench) Edit(p);
        for (int i = 0; i < 2100; i++)
            World.SmallGridCells.Add(new Grid3(i, 210, 4030), new object());
        job.Sweep(2, 1, Start, End);
        for (int i = 0; i < 500 && Writes.Count < trench.Length; i++)
        {
            World.SmallGridCells.Remove(new Grid3(i, 210, 4030));
            World.SmallGridCells.Add(new Grid3(i, 210, 4034), new object());
            int before = Writes.Count;
            job.Tick(At(Math.Min(420, i * 2 - 350)));
            Check(Writes.Count - before <= 16, "Exceeded dedicated server write limit");
        }
        ExpectWrites(trench);
    }

    private static void BusyServerWithNewTunnelCable()
    {
        for (int x = 0; x < 128; x++) Edit(new(x, 12, 0));
        job.Sweep(2, 1, Start, End);
        for (int i = 0; i < 1000 && Writes.Count == 0; i++) job.Tick(At());
        int firstBatch = Writes.Count;
        Check(firstBatch is >= 1 and <= 16, "Expected a partial tunnel refill");
        World.SmallGridCells.Add(Grid(new(122, 12, 0)).Value, new object());
        for (int i = 0; i < 60; i++)
        {
            World.SmallGridCells.Add(new Grid3(i, 210, 5010), new object());
            job.Tick(At());
        }
        Drain();
        Check(Writes.Count == firstBatch, "Missed new construction at the far end of a tunnel");
    }

    private static void UnrelatedCableDuringFill()
    {
        var pit = new Vector3Int(0, 12, 0);
        Edit(pit, size: 4);
        job.Sweep(2, 1, Start, End);
        for (int i = 0; i < 1000 && Writes.Count == 0; i++) job.Tick(At());
        Check(Writes.Count is >= 1 and <= 16, "Expected a partial refill");
        World.SmallGridCells[Grid(new(151, 20, -90)).Value] = new object();
        Drain();
        var expected = from x in Enumerable.Range(0, 4)
                       from y in Enumerable.Range(0, 4)
                       from z in Enumerable.Range(0, 4)
                       select pit + new Vector3Int(x, y, z);
        ExpectWrites(expected.ToArray());
    }

    private static void PlayerEarthworks()
    {
        Vector3Int pit = new(0, 18, 0);
        Edit(pit);
        var mound = new Dictionary<Vector3Int, NodeInfo>();
        for (int y = 19; y < 26; y++)
        {
            Vector3Int p = new(0, y, 0);
            Edit(p, (byte)(254 - (y - 19) * 16), Original(pit).NodeType);
            mound.Add(p, GetNodeInfoWorldSpace(p));
        }
        Sweep();
        ExpectWrites(pit);
        Check(mound.All(pair => GetNodeInfoWorldSpace(pair.Key) == pair.Value),
            "Player dirt above the original profile must stay intact, even beside a refill");
    }

    private static void ResetAndWorldSwap()
    {
        Edit(new(0, 15, 0));
        job.Sweep(2, 1, Start, End);
        job.Reset();
        Drain();
        ExpectWrites();
        Sweep(Start, 0);
        Octree = new VoxelOctree();
        Edit(new(0, 15, 0));
        Sweep(0, End);
        ExpectWrites();
    }
}
