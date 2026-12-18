using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;
using Objects;
using Objects.Electrical;
using UnityEngine;

namespace MillersTide;

internal static class TideWaveDevices
{
    private const float PanelInset = 0.015f;
    private const float StandFraction = 0.30f;
    private const float MountInset = 0.10f;
    private static readonly System.Reflection.FieldInfo PanelArms = AccessTools.DeclaredField(typeof(SolarPanel), "_panelArms");

    // Some shelves use Locker too, while the suit locker is a powered device.
    internal static bool IsLocker(Thing thing) => thing is Structure && thing.PrefabName is
        "StructureStorageLocker" or "StructureLockerSmall" or "StructureCornerLocker" or
        "StructureShortLocker" or "StructureShortCornerLocker" or "StructureOverheadShortCornerLocker" or
        "StructureOverheadShortLocker" or "StructureSuitStorageLocker" or "StructureLocker";

    // The six builds from Kit (Atmospherics) span several class families. The
    // filtration base also has unrelated rocket and liquid filtration subclasses.
    internal static bool IsUtility(Thing thing) => IsLocker(thing) || (thing switch
    {
        AreaPowerControl => true,
        Transformer => thing.PrefabName != "StructureRocketTransformerSmall",
        DeviceInputOutput => thing.PrefabName is "StructureAirConditioner" or "StructureFiltration" or
            "StructureElectrolyzer" or "StructureCombustor" or "StructureNitrolyzer" or "StructureFermenter",
        _ => false
    });

    internal static bool IsFlooded(Structure device, GridController world)
    {
        // The registered bounds center is on the device side of a wall or floor.
        // Cable ports and the mounting pivot can snap into the room behind it.
        if (device is SolarPanel panel) return IsPanelReached(panel, world);
        Vector3 center = device.CenterPosition;
        if (IsWet(world, center)) return true;
        if (device is not WindTurbineGenerator turbine) return false;

        // A tower can span several cells. Sample just inside the stand, never
        // the mounting seam where water below a solid roof could hit it.
        Vector3 stand = Vector3.Lerp(turbine.Position, center, 0.05f);
        if (IsWet(world, stand)) return true;
        Vector3 rotor = TideWind.GetRotorPosition(turbine);
        return !rotor.Equals(center) && IsWet(world, rotor);
    }

    private static bool IsPanelReached(SolarPanel panel, GridController world)
    {
        Vector3 mount = panel.Position;
        bool sampledPanel = false;
        if (PanelArms?.GetValue(panel) is List<SolarPanelArm> arms)
        {
            foreach (SolarPanelArm arm in arms)
            {
                if (!arm || !arm.Cells)
                    continue;

                Transform cells = arm.Cells;
                sampledPanel = true;
                // Use the real moving panel and a point on its stand, away from the mounting seam.
                if (IsWet(world, cells.position + cells.forward * PanelInset) ||
                    IsWet(world, Vector3.Lerp(mount, cells.position, StandFraction)))
                    return true;
            }
        }
        if (sampledPanel)
            return false;

        // Variants without an arm still have a mounting face. Probe into the device's side of it.
        Vector3 normal = panel.Rotation * (panel.PlacementType == PlacementSnap.FaceMount ? Vector3.forward : Vector3.up);
        return IsWet(world, mount + normal * MountInset);
    }

    internal static bool IsWet(GridController world, Vector3 point)
    {
        if (!float.IsFinite(point.sqrMagnitude))
            return false;

        var grid = new WorldGrid(point);
        return TideRoomWater.IsFlooded(world, grid) && !Cell.IsInCrewModule(grid, out _) &&
            point.y < TideWaterMotion.LiquidSurface(AtmosphericsController.World, grid.Value);
    }
}
