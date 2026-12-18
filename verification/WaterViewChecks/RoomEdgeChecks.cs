using Assets.Scripts;
using Assets.Scripts.GridSystem;
using MillersTide;
using UnityEngine;

internal static class RoomEdgeChecks
{
    internal static void Run(TideOceanPattern pattern)
    {
        var sea = new TideOceanNearMesh();
        var mesh = new Mesh();
        var coast = new TideOceanCoast();
        int revision = 0;
        // Connected cells, an inside corner and a separate room with open water between them.
        Vector2Int[] rooms = [new(3, 3), new(5, 3), new(3, 5), new(-1, 3)];
        foreach (int shift in new[] { 0, 8, 16, 24, -8 })
        {
            var anchor = new Vector2Int(shift, -shift);
            sea.BuildIfNeeded(mesh, null, anchor, ++revision, rooms, []);
            sea.Animate(mesh, null, pattern, coast, default, new Vector2(.13f, .34f), 1f,
                new TideOceanReflection(0), 1f, true);
            double area = 0;
            for (int i = 0; i < mesh.Triangles.Length; i += 12)
            {
                Vector3 a = mesh.Vertices[mesh.Triangles[i]];
                Vector3 b = mesh.Vertices[mesh.Triangles[i + 1]];
                Vector3 c = mesh.Vertices[mesh.Triangles[i + 2]];
                float width = c.x - a.x, height = b.z - a.z;
                if (width <= 0 || height <= 0) throw new InvalidOperationException("Folded water quad");
                area += width * height;
                // Sample off-centre on both triangle windings' shared surface.
                float x = anchor.x + a.x + .25f * width, z = anchor.y + a.z + .5f * height;
                float expected = .25f * a.y + .5f * b.y + .25f * c.y;
                if (MathF.Abs(sea.SampleSurface(x, z, out _, out _) - expected) > 0.0001f)
                    throw new InvalidOperationException("Water sample detached from adjusted mesh");
            }
            if (area != 4 * TideOceanNearMesh.HalfWidth * TideOceanNearMesh.HalfWidth - 4 * rooms.Length)
                throw new InvalidOperationException($"Room cuts remove the wrong area at anchor {anchor}: {area} remaining");

            // Match the window renderer's probe just beyond the glass on each side.
            foreach (var room in rooms)
            foreach (var dir in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            foreach (float distance in new[] { .975f, 1.025f })
            {
                float x = room.x + dir.Item1 * distance, z = room.y + dir.Item2 * distance;
                bool inside = rooms.Any(r => MathF.Abs(x - r.x) < 1f && MathF.Abs(z - r.y) < 1f);
                sea.SampleSurface(x, z, out float depth, out _);
                if (inside != (depth == 0f))
                    throw new InvalidOperationException($"Water mismatch at ({x},{z}) with anchor {anchor}");
            }
        }
        sea.BuildIfNeeded(mesh, null, default, ++revision, [], []);
        sea.Animate(mesh, null, pattern, coast, default, default, 1f, new TideOceanReflection(0), 2f, true);
        sea.SampleSurface(3f, 3f, out float restored, out _);
        if (restored <= 0f) throw new InvalidOperationException("Water did not return after unsealing");
        Console.WriteLine("PASS exact room cut area, 2.5 cm window probes, corners, moving anchors and reopened rooms");
        CheckTroughs(pattern);
    }

    private static void CheckTroughs(TideOceanPattern pattern)
    {
        var cells = new TideOceanRoomCells();
        var rooms = new RoomController();
        var roof = new Grid3(new Vector3(3, 15, 3));
        rooms.RoomLookup[roof] = new Room();
        rooms.RoomLookup[new Grid3(new Vector3(5, 17, 3))] = new Room();
        var sea = new TideOceanNearMesh();
        var mesh = new Mesh();
        var foam = new Mesh();
        var shore = new TideOceanCoast { Beach = true };
        int At(float level, float time) => cells.Refresh(rooms, level, time, TideSurfProfile.MaximumCrest);
        int deep = At(17f, 0f);
        int shallow = At(16.1f, .01f);
        if (shallow == deep || !cells.Cells.SequenceEqual([new Vector2Int(5, 3)]) ||
            !cells.CellsBelow.SequenceEqual([new Vector2Int(3, 3)]) || cells.CellsAbove.Count != 0)
            throw new InvalidOperationException("Trough entering a lower cell did not refresh room geometry");

        void Draw(float time)
        {
            sea.Animate(mesh, foam, pattern, shore, default, default, 1f, new TideOceanReflection(0), time, true);
        }
        void Build(int revision) => sea.BuildIfNeeded(mesh, foam, default, revision, cells.Cells,
            cells.CellsAbove, roomsUnderneath: cells.CellsBelow);
        Build(shallow);
        bool rose = false, dippedOutside = false, foamVisible = false;
        bool OverRoof(Vector3 p) => p.x is >= 2 and <= 4 && p.z is >= 2 and <= 4;
        for (int i = 0; i < 24; ++i)
        {
            Draw(i * TideSurfProfile.Period / 24f);
            if (mesh.Vertices.Any(p => OverRoof(p) && p.y < 0) ||
                foam.Vertices.Any(p => OverRoof(p) && p.y < 0))
                throw new InvalidOperationException("Water or foam crossed the roof");
            foamVisible |= foam.Vertices.Any(OverRoof);
            float height = sea.SampleSurface(3, 3, out float depth, out _);
            rose |= height > .01f;
            dippedOutside |= sea.SampleSurface(7, 3, out _, out _) < -.01f;
            sea.SampleSurface(3.975f, 3, out float exterior, out _);
            sea.SampleSurface(4.025f, 3, out float interior, out _);
            if (depth <= 0 || exterior <= 0 || interior > 0)
                throw new InvalidOperationException("Roof protection displaced water on the wrong side of a window");
        }
        if (!rose || !dippedOutside || !foamVisible)
            throw new InvalidOperationException("Expected crests and foam over the roof, and nearby open troughs");
        int high = At(17f, .02f);
        if (high == shallow || cells.CellsBelow.Count != 0)
            throw new InvalidOperationException("Dry room below trough range left a stale height limit");
        Build(high);
        bool restored = false;
        for (int i = 0; i < 24 && !restored; ++i)
        {
            Draw(i * TideSurfProfile.Period / 24f);
            restored = sea.SampleSurface(3, 3, out _, out _) < -.01f;
        }
        if (!restored) throw new InvalidOperationException("Troughs did not return as the tide rose");
        Console.WriteLine("PASS moving tide, downward swell limit, roof foam, window boundary and restored troughs");
    }
}
