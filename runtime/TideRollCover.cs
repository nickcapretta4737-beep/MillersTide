using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Structures;
using UnityEngine;

namespace MillersTide;

// The cover is a door with a fixed backing plate. Its devices are independent
// grid objects, so follow the registered face rather than inventory ownership.
internal static class TideRollCover
{
    // RollerCollision in the stock prefab, in metres along its local axes.
    private const float HalfWidth = 0.865f;
    private const float HalfHeight = 0.870f;
    private const float Depth = 0.236f;
    private const float PlaneTolerance = 0.005f;

    // Both APCs block every mask bit, even though SmallCell stores covers
    // separately. Relax only this pair in the mount and construction checks.
    internal static void CheckApcPlacement(SmallGrid __instance, SmallGrid __0, ref bool __result)
    {
        if (!__result) return;
        var apc = __instance as AreaPowerControl ?? __0 as AreaPowerControl;
        if (apc is null) return;
        var cover = __instance as Door ?? __0 as Door;
        if (!cover || !apc || cover.PrefabName != "CompositeRollCover" ||
            cover.SmallCollisionType != SmallGridBlock.Covers ||
            apc.PrefabName is not ("StructureAreaPowerControl" or "StructureAreaPowerControlReversed") ||
            apc.PlacementType != PlacementSnap.FaceMount || WorldManager.CurrentWorldId != TidePlugin.WorldId ||
            GridController.World == null || apc.GridController != GridController.World || cover.GridController != GridController.World)
            return;

        // The placement cursor moves before its cached position updates.
        // An open roller allows construction but still provides no wave shelter.
        Transform pose = apc.ThingTransform;
        Transform panel = cover.ThingTransform;
        if (pose && panel && Fits(panel, panel.position, apc, pose.TransformPoint(apc.Bounds.center), pose.position))
            __result = __instance.IsPipeEndCollision(__0);
    }

    internal static bool IsClosed(Structure part) =>
        part is Door { PrefabName: "CompositeRollCover" } && part && !part.IsCursor &&
        part.GridController == GridController.World && part.CurrentBuildStateIndex >= 0 &&
        !part.IsBroken && WaveImpact.IsIntactSeal(part) && !part.IsOpen;

    internal static bool ProtectsPort(ElectricalInputOutput device)
    {
        if (ThreadedManager.IsThread || WorldManager.CurrentWorldId != TidePlugin.WorldId ||
            !device || device.GridController != GridController.World || GridController.World == null)
            return false;
        Vector3 center = device.CenterPosition;
        return TideRoomWater.IsFlooded(GridController.World, new WorldGrid(center)) && Contains(device, center);
    }

    internal static bool ContainsCable(Vector3 point) => Inside(point, null);

    internal static bool Contains(Thing item, Vector3 center) =>
        item && !item.IsCursor && !item.IsBeingDestroyed && item.GridController == GridController.World &&
        Inside(center, item);

    private static bool Inside(Vector3 point, Thing item)
    {
        if (!float.IsFinite(point.sqrMagnitude)) return false;
        Grid3 cell = new WorldGrid(point).Value;
        Vector3 delta = point - cell.ToVector3();
        // Each candidate is a metre (ten grid units) from the cell center.
        // Even on a cable seam the same face is reachable from either cell.
        const float edge = 1f - Depth - PlaneTolerance;
        return Mathf.Abs(delta.x) >= edge && AtFace(new Grid3(cell.x + (delta.x > 0 ? 10 : -10), cell.y, cell.z), point, item) ||
               Mathf.Abs(delta.y) >= edge && AtFace(new Grid3(cell.x, cell.y + (delta.y > 0 ? 10 : -10), cell.z), point, item) ||
               Mathf.Abs(delta.z) >= edge && AtFace(new Grid3(cell.x, cell.y, cell.z + (delta.z > 0 ? 10 : -10)), point, item);
    }

    private static bool AtFace(Grid3 face, Vector3 point, Thing item)
    {
        foreach (Structure cover in GridController.World.GetFaceStructures(face))
            if (IsClosed(cover) && Fits(cover.ThingTransform, cover.Position, item, point, item == null ? default : item.Position))
                return true;
        return false;
    }

    private static bool Fits(Transform panel, Vector3 origin, Thing item, Vector3 point, Vector3 pivot)
    {
        Vector3 relative = point - origin;
        float z = Vector3.Dot(relative, panel.forward);
        float x = Mathf.Abs(Vector3.Dot(relative, panel.right));
        float y = Mathf.Abs(Vector3.Dot(relative, panel.up));
        // Wiring lies on the backing plane and may run in either direction.
        if (item == null) return Mathf.Abs(z) <= PlaneTolerance && x <= HalfWidth && y <= HalfHeight;
        if (!(z > 0f && z <= Depth && x <= HalfWidth && y <= HalfHeight)) return false;
        Transform pose = item.ThingTransform;
        Vector3 extents = item.Bounds.extents;
        if (x + Radius(extents, pose, panel.right) > HalfWidth ||
            y + Radius(extents, pose, panel.up) > HalfHeight) return false;
        float thickness = Radius(extents, pose, panel.forward);
        if (item is Structure { PlacementType: PlacementSnap.FaceMount })
        {
            // Allow protruding mounting hardware on a flush, front-facing device.
            return Mathf.Abs(Vector3.Dot(pivot - origin, panel.forward)) <= PlaneTolerance &&
                   Vector3.Dot(pose.forward, panel.forward) > 0.999f &&
                   z - thickness >= -0.08f && z + thickness <= Depth + 0.08f;
        }
        return z - thickness >= -PlaneTolerance && z + thickness <= Depth + PlaneTolerance;
    }

    private static float Radius(Vector3 extents, Transform pose, Vector3 axis) =>
        Mathf.Abs(Vector3.Dot(axis, pose.right)) * extents.x +
        Mathf.Abs(Vector3.Dot(axis, pose.up)) * extents.y +
        Mathf.Abs(Vector3.Dot(axis, pose.forward)) * extents.z;
}
