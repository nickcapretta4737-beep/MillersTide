// dotnet run --project verification/SeaweedSitesChecks -c Release
using System.IO.Compression;
using MillersTide;
using static MillersTide.TideSeaweedSites;
using Bloom = MillersTide.TideSeaweedBloom;

CheckBloom();
const float sea = TideSchedule.SeaLevel;
const int side = 1024;
var terrain = Path.Combine(AppContext.BaseDirectory, "../../../../../Mod/GameData/Worlds/MillerTide/Terrain");
var tiles = new Dictionary<int, float[]>();
float Height(int x, int z)
{
    int u = x + 2048, v = z + 2048;
    int tx = u / side, tz = v / side;
    int tile = 8 * ((tx >> 1) | ((tz >> 1) << 2)) + (tx & 1) + 4 * (tz & 1);
    if (!tiles.TryGetValue(tile, out var heights))
        tiles[tile] = heights = Decode(Path.Combine(terrain, $"Terrain{tile}.dat"));
    return heights[(v % side) * side + u % side];
}

static void Check(bool ok, string reason)
{
    if (!ok) throw new InvalidDataException(reason);
}

(int X, int Z)[] centers = [(0, 0), (446, -278), (-588, 305), (670, 633), (-1330, -1280), (1320, 1330)];
Check(IslandCount == centers.Length && PerIsland == 15, "Expected fifteen clumps per landmass.");
var all = new List<(double x, double z)>();
float minDepth = float.PositiveInfinity;
double minSpacing = double.PositiveInfinity;
for (int i = 0; i < IslandCount; i++)
{
    double minShore = double.PositiveInfinity, maxShore = 0;
    for (int j = 0; j < PerIsland; j++)
    {
        var positions = new HashSet<(float x, float z)>();
        for (long bloom = 1; bloom <= 64; bloom++)
        {
            var p = At(i, j, bloom, 0);
            Check(positions.Add((p.x, p.z)), "The site repeated before the end of the cycle.");
            Check(p.y == sea && Math.Abs(p.x) < TideSchedule.HalfReach, "Site outside the surface wave.");
            Check(Math.Abs(p.x - centers[i].X) < 420 && Math.Abs(p.z - centers[i].Z) < 275, "Wrong island group.");
            // Inspect every mesh sample within two meters of the clump, including the next
            // lattice point on the far side. Stationeers offsets the lattice by 0.499 m.
            for (int x = (int)Math.Floor(p.x - 2.499); x <= (int)Math.Ceiling(p.x + 1.501); x++)
            for (int z = (int)Math.Floor(p.z - 2.499); z <= (int)Math.Ceiling(p.z + 1.501); z++)
            {
                float depth = sea - Height(x, z);
                Check(float.IsFinite(depth) && depth >= 3.7f, $"Unsafe water at {x}, {z}.");
                minDepth = Math.Min(minDepth, depth);
            }
        }

        foreach (int seed in new[] { 123, int.MinValue, int.MaxValue })
        for (long bloom = 1; bloom <= 64; bloom++)
        {
            var p = At(i, j, bloom, seed);
            Check(positions.Contains((p.x, p.z)) && p == At(i, j, bloom, seed), "Seed changed the bed or lost determinism.");
        }

        double cx = positions.Average(p => p.x), cz = positions.Average(p => p.z);
        const double radius = 5; // 3.5 m offset on each axis
        foreach (var other in all)
            minSpacing = Math.Min(minSpacing, double.Hypot(cx - other.x, cz - other.z) - 2 * radius);
        all.Add((cx, cz));
        foreach (var dive in TideDiveSites.Sites)
            Check(double.Hypot(cx - dive.X, cz - dive.Z) - radius >= 18, "Overlap with a dive location.");

        double shore = double.PositiveInfinity;
        for (int x = (int)cx - 100; x <= (int)cx + 100; x++)
        for (int z = (int)cz - 100; z <= (int)cz + 100; z++)
            if (Height(x, z) >= sea)
                shore = Math.Min(shore, double.Hypot(cx - x - 0.499, cz - z - 0.499));
        minShore = Math.Min(minShore, shore - radius);
        maxShore = Math.Max(maxShore, shore + radius);
    }
    Check(minShore >= 6 && maxShore <= (i == 3 ? 100 : 45), "Site too far offshore or too close to dry land.");
    Console.WriteLine($"Island {i}: {PerIsland} clumps, {minShore:F1} to {maxShore:F1} m from shore.");
}
Check(minSpacing >= 30, "Overlapping sites.");
Console.WriteLine($"PASS {all.Count * 64} seaweed positions, minimum depth {minDepth:F2} m, minimum spacing {minSpacing:F1} m.");

static void CheckBloom()
{
    Check(Bloom.EventAt(-1, 0) == 0 && Bloom.EventAt(0, 1) == 0 &&
          Bloom.EventAt(9, double.NaN) == 0 && Bloom.EventAt(9, double.PositiveInfinity) == 0,
          "Invalid clock or initial night started a bloom.");
    for (int day = 0; day < 1000; day++)
    {
        long expected = (day + 1) % 10 == 0 ? (day + 1) / 10 : 0;
        Check(Bloom.EventAt(day, 0) == expected && Bloom.EventAt(day, -1) == expected &&
              Bloom.EventAt(day + 1, 1) == expected, $"Wrong dawn or night on day {day}.");
    }

    var bloom = Bloom.Start(1, null);
    Check(bloom.Valid && bloom.Number == 1 && Bloom.Yield == 10, "Wrong first bloom or yield.");
    Check(bloom.Remaining(-1) == 0 && bloom.Remaining(IslandCount) == 0, "Invalid island had stock.");
    foreach (int id in new[] { int.MinValue, -1, Bloom.Count, int.MaxValue })
        Check(!bloom.Available(id) && bloom.Cut(id).Equals(bloom), "Invalid clump cut.");

    var remaining = Enumerable.Repeat(150, IslandCount).ToArray();
    for (int n = 0; n < Bloom.Count; n++)
    {
        int id = n * 29 % Bloom.Count; // alternate banks and islands
        Check(bloom.Available(id), $"Clump {id} was already cut.");
        bloom = bloom.Cut(id);
        Check(!bloom.Available(id) && bloom.Cut(id).Equals(bloom), "Duplicate cut.");
        remaining[id / PerIsland] -= Bloom.Yield;
        var loaded = Bloom.Start(1, bloom.Save());
        Check(loaded.Equals(bloom), "Reload lost harvest state.");
        for (int i = 0; i < IslandCount; i++)
            Check(loaded.Remaining(i) == remaining[i], $"Incorrect budget on island {i}.");
        bloom = loaded;
    }
    Check(remaining.All(x => x == 0), "One or more islands yielded a total other than 150.");
    var fresh = Bloom.Start(2, bloom.Save());
    Check(fresh.Number == 2 && Enumerable.Range(0, IslandCount).All(i => fresh.Remaining(i) == 150),
          "New event failed to refresh every island.");
    Check(!Bloom.Start(0, null).Valid, "Inactive event became valid.");
    foreach (var bad in new[] { "truncated", new string('!', 32), new Bloom(1, -1).Save(),
                                 new Bloom(1, 0, 1L << 45).Save(), fresh.Save() })
    {
        var invalid = Bloom.Start(1, bad);
        Check(!invalid.Valid && invalid.Remaining(0) == 0 && invalid.Cut(0).Equals(invalid),
              "Malformed state or clock rewind renewed the harvest.");
    }
    Console.WriteLine($"PASS 1000 days, {Bloom.Count} cuts with reloads, 150 switchgrass per island per bloom.");
}

// Same surface intersection as tools/DiveSites.mjs. Each column visits leaf
// voxels from bottom to top, and solid terrain at sea level counts as land.
static float[] Decode(string path)
{
    using var input = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
    using var buffer = new MemoryStream();
    input.CopyTo(buffer);
    var bytes = buffer.GetBuffer();
    var below = new byte[side * side];
    var elevation = new float[side * side];
    Array.Fill(elevation, float.NaN);
    int cursor = 4;
    void Visit(int x, int y, int z, int size)
    {
        if (bytes[cursor++] == 0)
        {
            int half = size / 2;
            for (int c = 0; c < 8; c++)
                Visit(x + (c & 1) * half, y + ((c >> 1) & 1) * half, z + ((c >> 2) & 1) * half, half);
            return;
        }
        byte density = bytes[cursor];
        cursor += 2;
        if (y > sea || y + size <= 10) return;
        for (int row = z; row < z + size; row++)
        for (int k = row * side + x; k < row * side + x + size; k++)
        {
            if (density >= 127)
                elevation[k] = float.PositiveInfinity;
            else if (below[k] >= 127)
                elevation[k] = y - 1 + 0.499f + (below[k] - 127f) / (below[k] - density);
            below[k] = density;
        }
    }
    Visit(0, 0, 0, side);
    Check(cursor == buffer.Length - 4, "Invalid terrain tile.");
    return elevation;
}
