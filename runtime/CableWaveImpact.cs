using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Objects.Structures;
using UnityEngine;

namespace MillersTide;

internal sealed partial class WaveImpact
{
    // A single stock straight run can span ten small cells and cross a room boundary.
    private static bool OutsideCableRun(Cable cable, Vector3 center, float front, float start, float end, float crestTop)
    {
        float reach = (cable.StraightUnitLength + 1) * SmallGrid.SmallGridSize;
        return front + reach <= start || front - reach > end || center.y - reach >= crestTop;
    }

    private void CollectCableContacts(Cable cable, Vector3 normal, float previousFront, float currentFront, float crestTop)
    {
        if (!CanRuptureCable(cable))
            return;

        Vector3 center = cable.CenterPosition;
        if (!cable.IsStraight || cable.StraightUnitLength <= 1)
        {
            AddCableContact(cable, center, normal, previousFront, currentFront, crestTop);
            return;
        }

        if (cable.GridBounds is { _gridsSmall: { Length: > 0 } } bounds &&
            bounds.GetLocalSmallGrid(cable.ThingTransformPosition, cable.ThingTransformRotation) is Grid3[] { Length: > 0 } cells)
        {
            foreach (Grid3 cell in cells)
                AddCableContact(cable, cell.ToVector3(), normal, previousFront, currentFront, crestTop);
        }
        else
        {
            AddCableContact(cable, center, normal, previousFront, currentFront, crestTop);
        }
    }

    private void AddCableContact(Cable cable, Vector3 position, Vector3 normal, float previousFront, float currentFront, float crestTop)
    {
        float front = Vector3.Dot(position, normal);
        if (front > previousFront && front <= currentFront && position.y < crestTop)
            _sweepTargets.Add((cable, front, cable.ReferenceId, position));
    }

    private void ApplyCableHit(Cable cable, Vector3 position, Vector3 upstream)
    {
        if (!CanRuptureCable(cable) || InsideEquipmentShelter(position))
            return;

        // SmallGrid.CenterPosition is 0.2 m ahead of the actual mounting plane.
        // Runs use the current cell. A fallback center cannot prove a run is covered.
        bool run = cable.IsStraight && cable.StraightUnitLength > 1;
        if ((!run || cable.GridBounds?._gridsSmall?.Length >= cable.StraightUnitLength) &&
            TideRollCover.ContainsCable(run ? position : cable.ThingTransformPosition))
            return;

        if (TouchesSealedFrame(position) || IsSheltered(cable, position, upstream))
            return;

        // The native rupture swaps in the burnt segment and updates both sides of the cable network.
        cable.Break();
    }

    private static bool TouchesSealedFrame(Vector3 position)
    {
        // A cable can sit on a frame seam with its reported center 0.2 m outside.
        // Check only cells touched by this segment. Nudge exact ties past grid rounding.
        Vector3 extent = Vector3.one * (SmallGrid.SmallGridSize * 0.5f + 0.001f);
        Grid3 min = new WorldGrid(position - extent).Value;
        Grid3 max = new WorldGrid(position + extent).Value;
        for (int x = min.x; x <= max.x; x += Grid3.East.x)
        for (int y = min.y; y <= max.y; y += Grid3.Up.y)
        for (int z = min.z; z <= max.z; z += Grid3.North.z)
        {
            if (IsIntactSeal(GridController.World.Get<Frame>(new WorldGrid(x, y, z))))
                return true;
        }
        return false;
    }

    private static bool CanRuptureCable(Cable cable) => cable && !cable.IsCursor && !cable.IsBeingDestroyed &&
        cable.GridController == GridController.World && !cable.Indestructable &&
        cable.CableType == Cable.Type.normal && cable.CableNetwork != null && cable.RupturedPrefab &&
        cable.DamageState is not ({ Indestructable: true } or { Defend: true });
}
