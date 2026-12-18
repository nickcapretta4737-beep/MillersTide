using System;
using UnityEngine;

namespace MillersTide;

internal static class TideSeaweedSites
{
    internal const int IslandCount = 6;
    internal const int PerIsland = 15;

    // Follow the forage island order. Each bed covers a verified 8 x 8 m patch
    // of open water with at least 3.7 m of depth at normal sea level.
    private static readonly (int X, int Z)[] Beds =
    {
        // Landing Shelf
        (188, 19), (145, 83), (72, 113), (-6, 116), (-46, 115),
        (-85, 106), (-122, 89), (-156, 67), (-180, 35), (-184, -6),
        (-141, -72), (-75, -101), (-6, -109), (167, -56), (187, -21),
        // High Bench
        (718, -190), (616, -126), (495, -98), (378, -75), (261, -57),
        (174, -190), (139, -266), (159, -345), (215, -399), (286, -432),
        (361, -451), (441, -458), (553, -449), (662, -408), (745, -312),
        // Outer Ridge
        (-351, 384), (-437, 446), (-537, 471), (-685, 464), (-755, 440),
        (-818, 399), (-857, 320), (-836, 235), (-776, 182), (-711, 131),
        (-630, 138), (-551, 138), (-471, 154), (-399, 186), (-329, 273),
        // Outer Shoal
        (974, 737), (900, 773), (837, 777), (774, 786), (649, 780),
        (537, 767), (432, 745), (458, 526), (517, 518), (577, 506),
        (639, 504), (702, 500), (762, 498), (825, 506), (945, 529),
        // Far Watch
        (-1134, -1278), (-1149, -1224), (-1185, -1183), (-1231, -1156), (-1298, -1145),
        (-1365, -1147), (-1431, -1163), (-1490, -1202), (-1520, -1284), (-1478, -1360),
        (-1409, -1398), (-1327, -1407), (-1228, -1393), (-1183, -1368), (-1146, -1332),
        // Last Light
        (1476, 1363), (1458, 1437), (1395, 1528), (1343, 1554), (1286, 1550),
        (1206, 1480), (1174, 1377), (1173, 1274), (1210, 1180), (1249, 1136),
        (1302, 1113), (1360, 1119), (1410, 1149), (1449, 1213), (1473, 1285),
    };

    internal static Vector3 At(int island, int index, long bloom, int seed)
    {
        if ((uint)island >= IslandCount) throw new ArgumentOutOfRangeException(nameof(island));
        if ((uint)index >= PerIsland) throw new ArgumentOutOfRangeException(nameof(index));
        int slot = island * PerIsland + index;
        var bed = Beds[slot];
        // An odd step visits all 64 locations before repeating. Use only integer
        // arithmetic so a joining client can reconstruct the same spot.
        uint key = unchecked((uint)seed + (uint)slot * 0x9e3779b9u);
        key = unchecked((key ^ (key >> 16)) * 0x7feb352du);
        uint location = unchecked((key ^ (key >> 15)) + (uint)bloom * 29u);
        return new Vector3(bed.X + (int)(location & 7) - 3.5f, TideSchedule.SeaLevel,
            bed.Z + (int)((location >> 3) & 7) - 3.5f);
    }
}
