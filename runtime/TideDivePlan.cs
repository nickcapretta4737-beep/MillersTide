using System;
using System.Collections.Generic;
using System.Globalization;

namespace MillersTide;

internal static class TideDivePlan
{
    // Site indices in the generated list are persistent save IDs. Append new sites at the end.
    private const string Marker = "<?MillerTideDives ";
    internal const int FirstFacility = 10;
    internal static readonly int All = (1 << TideDiveSites.Sites.Length) - 1;
    internal const string Locker = "StructureShortLocker";
    internal const string Pane = "StructureReinforcedWallPaddedWindowThin";
    internal const string Frame = "StructureFrame";
    internal static string Stamp(int mask) => $"\n{Marker}{mask:X8}?>\n";

    internal static int ReadStamp(string tail)
    {
        int start = tail.LastIndexOf(Marker, StringComparison.Ordinal);
        if (start < 0) return 0;
        start += Marker.Length;
        return tail.IndexOf("?>", start, StringComparison.Ordinal) == start + 8 &&
            int.TryParse(tail.Substring(start, 8), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int mask)
            ? mask & All : All;
    }

    internal static string LockerName(int index) => TideDiveSites.Sites[index].Name +
        ((index & 1) == 0 ? " • Crew salvage" : " • Research salvage");

    internal enum Bay { Ruin, Samples, Engineering, Archive }

    internal static IEnumerable<Part> Lockers(int index)
    {
        if (index < FirstFacility)
        {
            yield return new Part(Locker, 0, -1, 0, 0, 0, "Orange", LockerName(index));
            yield break;
        }
        string name = TideDiveSites.Sites[index].Name;
        yield return new Part(Locker, -2, -1, -4, 0, 0, "Orange", name + " • Sample lab", Bay.Samples);
        yield return new Part(Locker, 2, -1, -4, 0, 0, "Orange", name + " • Engineering", Bay.Engineering);
        yield return new Part(Locker, 0, -1, -4, 0, 0, "Orange", name + " • Data archive", Bay.Archive);
    }

    internal readonly struct Part
    {
        internal readonly string Id, Color, Label;
        internal readonly int X, Y, Z, Yaw, Pitch;
        internal readonly Bay Compartment;

        internal Part(string id, int x, int y, int z, int yaw, int pitch, string color, string label, Bay compartment = Bay.Ruin)
        {
            Id = id; X = x; Y = y; Z = z; Yaw = yaw; Pitch = pitch; Color = color; Label = label;
            Compartment = compartment;
        }
    }

    // Local Y=0 is a clear, flooded cell. The deck below it rests in the seabed.
    // Leave the approach, roof gaps and a side exit open, even after a world reload.
    internal static List<Part> Layout(int index)
    {
        bool lab = (index & 1) != 0;
        string stripe = lab ? "Blue" : "Yellow";
        var parts = new List<Part>(index >= FirstFacility ? 64 : 32);
        void Add(string id, int x, int y, int z, int yaw, string color, string label = null, int pitch = 0)
            => parts.Add(new Part(id, x, y, z, yaw, pitch, color, label));

        if (index >= FirstFacility)
        {
            // The central aisle leads to the archive. Glass partitions divide it
            // from the blue sample lab and yellow workshop. The front gallery
            // crosses all three aisles and opens to the sea on both sides.
            for (int z = -4; z <= 4; z += 2)
            for (int x = -4; x <= 4; x += 2)
            {
                if (z == 4 && Math.Abs(x) == 4) continue;
                Add(Frame, x, -2, z, 0, x == 0 ? "White" : Math.Abs(x) == 4 ? "Grey" : x < 0 ? "Blue" : "Yellow");
            }
            Add(Pane, 0, 0, -5, 0, "White");
            foreach (int side in new[] { -1, 1 })
            {
                bool samples = side < 0;
                string color = samples ? "Blue" : "Yellow";
                int wall = samples ? 90 : 270;
                Add(Frame, 4 * side, 0, -4, 0, color);
                Add(Pane, 2 * side, 0, -5, 0, color);
                for (int z = -4; z <= -2; z += 2)
                {
                    Add(Pane, side, 0, z, wall, "White");
                    Add(Pane, 4 * side, 1, z, 0, color, pitch: 90);
                }
                Add(Pane, 5 * side, 0, -2, wall, color);
                Add(Pane, 5 * side, 0, 0, wall, "White");
                Add(Pane, 2 * side, 1, -4, 0, color, pitch: 90);
                Add("StructureComputerBigScreenWallMounted", 4 * side, 0, -3, 0, "White",
                    samples ? "Vent survey • Core samples" : "Ocean currents • Data archive");
                Add("StructureChairThickSingle", 4 * side, -1, -2, 180, color);
                Add("StructureSmallTableDinnerSingle", 4 * side, -1, 0, 0, "White",
                    samples ? "Plankton cultures" : "Sensor maintenance");
                Add(Pane, 2 * side, 0, 5, 180, color);
            }
            parts.AddRange(Lockers(index));
            return parts;
        }

        for (int z = -2; z <= 2; z += 2)
        for (int x = -2; x <= 2; x += 2)
        {
            if (z == 2 && (x == 2 || (!lab && x == -2))) continue;
            Add(Frame, x, -2, z, 0, x == 0 && z == 2 ? stripe : "Grey");
        }
        // Breached observation bay. A strip of canopy survives above the rear wall.
        Add(Pane, -2, 0, -3, 0, stripe);
        Add(Pane, 2, 0, -3, 0, "White");
        Add(Pane, -3, 0, -2, 90, "White");
        Add(Pane, -2, 1, -2, 0, stripe, pitch: 90);
        Add(Frame, 0, 0, -2, 0, stripe);
        Add("StructureChairThickSingle", -2, -1, 0, 180, stripe, lab ? "Hydrography" : "Night watch");
        Add("StructureSmallTableDinnerSingle", -2, -1, -2, 0, "White", lab ? "Core samples" : "Crew mess");
        if (lab)
        {
            // A second wing with a battery of sample stations and a missing outer wall.
            Add(Frame, 4, -2, -2, 0, "Grey");
            Add(Frame, 4, -2, 0, 0, "White");
            Add(Frame, 4, 0, -2, 0, "Blue");
            Add(Pane, 2, 1, -2, 0, "White", pitch: 90);
            Add(Pane, 4, 1, 0, 0, stripe, pitch: 90);
            Add(Pane, 5, 0, 0, 270, stripe);
            Add("StructureComputerBigScreenWallMounted", 4, 0, -1, 0, "White", "Ocean survey • Signal lost");
            Add("StructureSmallTableDinnerSingle", 2, -1, -2, 0, "White", "Culture bench");
            Add("StructureChairThickSingle", 2, -1, 0, 180, "Blue");
        }
        else
        {
            Add(Pane, 3, 0, -2, 270, stripe);
            Add("StructureStorageLocker", 2, -1, -2, 0, "Grey", "Evacuated • Bunk 02");
        }
        parts.AddRange(Lockers(index));
        return parts;
    }

    internal static (string Id, int Count)[] Cargo(int index, int seed, Bay compartment = Bay.Ruin)
    {
        // Bay.Ruin is zero, preserving the original ten seeded inventories.
        var random = new Random(unchecked(seed ^ (index + 1) * 7919 ^ (int)compartment * 104729));
        string[] alloys = { "ItemStelliteIngot", "ItemAstroloyIngot", "ItemInconelIngot" };
        if (compartment == Bay.Archive)
            return new[] { ("ItemElectronicParts", random.Next(2, 5)), ("ItemGoldIngot", 2) };
        if (compartment == Bay.Samples)
            return new[] { ("ItemElectrumIngot", random.Next(3, 6)),
                (alloys[random.Next(alloys.Length)], random.Next(2, 4)) };
        if (compartment == Bay.Engineering)
            return new[] { ("ItemStelliteGlassSheets", 2), ("ItemSolderIngot", random.Next(3, 5)) };
        if ((index & 1) != 0)
            return new[] { (alloys[random.Next(alloys.Length)], random.Next(3, 7)),
                ("ItemStelliteGlassSheets", 2), ("ItemElectrumIngot", random.Next(4, 9)), ("ItemElectronicParts", 3) };
        return new[] { ("ItemSteelSheets", random.Next(4, 9)), ("ItemCableCoilHeavy", random.Next(3, 6)),
            ("ItemSolderIngot", 4), ("ItemGoldIngot", random.Next(2, 5)) };
    }
}
