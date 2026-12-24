using System;
using Assets.Scripts.Objects;
using Objects.Structures;

namespace MillersTide;

internal sealed partial class WaveImpact
{
    private static bool IsStockSteel(string name) =>
        name is "StructureFrame" or "StructureFrameCorner" or "StructureFrameSide" or "StructureFrameCornerCut";

    // AAF 1.5.5 encodes the same two-digit shape in all material and lighting kits.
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

    // AAF uses Frame for both blocks and thin skins. Classify by the saved
    // geometry, never by repair sheets, current weld stage or pressure rating.
    internal static bool IsSteelFrame(Structure structure) =>
        structure is Frame && (IsStockSteel(structure.PrefabName) || IsSolidOrClosure(SteelShape(structure.PrefabName)));

    private static bool IsSolidOrClosure(int shape) => IsStructuralBody(shape) || shape is
        8 or 15 or 16 or 18 or 19 or 21 or 31 or        // solid roof wedges, hips and corners
        34 or 37 or 38 or 41 or 50 or                   // solid arches, curved fills and tube surround
        39 or 40 or 42 or 43 or 44 or 45 or 48 or 49 or // arch, doorway, tube, gable and ramp end caps
        47 or 56 or 57;                                 // stair filler and both dome closures

    private static bool IsPanelShape(int shape) => shape is
        12 or 13 or 14 or 24 or 27 or 29 or 35 or 36 or 55 or 58 or 61 or
        65 or 66 or 67 or 68 or 71 or 72 or 73 or 74;

    // 54 is the face-mounted wall. Its inherited iron repair entry does
    // not make it an iron panel. The edge-support check still uses Wall.
    private static bool IsThinSteel(Structure structure)
    {
        int shape = SteelShape(structure.PrefabName);
        return shape == 54 || structure is Frame && IsPanelShape(shape);
    }

    internal static bool HasSteelWaveRule(Structure part) => IsSteelFrame(part) || IsThinSteel(part);

    // Keep the original direct-strike list independent of the wave rules.
    internal static bool BlocksSteelIgnition(Structure structure) =>
        structure is Frame && (IsStockSteel(structure.PrefabName) || IsStructuralBody(SteelShape(structure.PrefabName)));

    private static bool IsStructuralBody(int shape) => shape is
        25 or 26 or 62 or 63 or 64 or                         // frames and supports
        23 or 33 or 46 or 51 or 52 or 59 or                   // stairs and landings
        >= 1 and <= 7 or 9 or 10 or 11 or 28 or 30 or 32 or  // straight and curved ramps
        53 or 60 or 69 or 70;                                // lower wedge, junction and corners

    // Damage protection and air sealing are independent. Even a protected frame can admit water.
    private static bool IsSteelFrameCell(Structure structure) =>
        structure is Frame && (IsStockSteel(structure.PrefabName) || SteelShape(structure.PrefabName) != 0);

    // Advanced Airtight Frames also uses this prefix for a separate wall.
    private static bool IsConcreteFrame(Structure structure) =>
        structure is Frame && structure.PrefabName?.StartsWith("StructureAAFConcrete", StringComparison.Ordinal) == true;

    internal static bool CanTakeWaveHit(Structure structure) =>
        CanAffectStructure(structure) && !IsConcreteFrame(structure);
}
