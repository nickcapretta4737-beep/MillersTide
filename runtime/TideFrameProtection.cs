using System;
using Assets.Scripts.Objects;
using Objects.Structures;

namespace MillersTide;

internal sealed partial class WaveImpact
{
    private static bool IsStockSteel(string name) =>
        name is "StructureFrame" or "StructureFrameCorner" or "StructureFrameSide" or "StructureFrameCornerCut";

    // AAF 1.5.4 encodes the same two-digit shape in all material and lighting kits.
    private static int AirtightShape(string name)
    {
        if (name == null || !name.StartsWith("StructureAAF", StringComparison.Ordinal)) return 0;
        int tens = name[name.Length - 2] - '0', units = name[name.Length - 1] - '0';
        return (uint)tens <= 9 && (uint)units <= 9 ? tens * 10 + units : 0;
    }

    private static int SteelShape(string name) =>
        name != null && (name.Length == "StructureAAFSteel00".Length && name.StartsWith("StructureAAFSteel", StringComparison.Ordinal) ||
                         name.Length == "StructureAAFLit00".Length && name.StartsWith("StructureAAFLit", StringComparison.Ordinal) ||
                         name.Length == "StructureAAFUnlit00".Length && name.StartsWith("StructureAAFUnlit", StringComparison.Ordinal))
            ? AirtightShape(name) : 0;

    // AAF also implements panels, roofs and floors as Frame. Grant immunity
    // only to Frames & Supports and the stair/landing bodies (23 and 33 are legacy).
    private static bool IsSteelFrame(Structure structure) =>
        structure is Frame && (IsStockSteel(structure.PrefabName) ||
            SteelShape(structure.PrefabName) is 25 or 26 or 62 or 63 or 64 or 23 or 33 or 46 or 51 or 52 or 59);

    // Keep the real open cells in the flooding search even for vulnerable panels.
    private static bool IsSteelFrameCell(Structure structure) =>
        structure is Frame && (IsStockSteel(structure.PrefabName) || SteelShape(structure.PrefabName) != 0);

    // Advanced Airtight Frames also uses this prefix for a separate wall.
    private static bool IsConcreteFrame(Structure structure) =>
        structure is Frame && structure.PrefabName?.StartsWith("StructureAAFConcrete", StringComparison.Ordinal) == true;

    internal static bool CanTakeWaveHit(Structure structure) =>
        CanAffectStructure(structure) && !IsConcreteFrame(structure);
}
