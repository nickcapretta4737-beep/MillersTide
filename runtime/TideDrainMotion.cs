using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using UnityEngine;

namespace MillersTide;

// One main-thread field per atmosphere update. Both motors sample the
// occupied grid only. Interpolating across a wall would pull through it.
internal static class TideDrainMotion
{
    private static readonly Dictionary<Grid3, Vector3> field = new(TideDrainCurrent.Capacity);
    private static float expires;
    private static GridController world;

    internal static void Update(TideDrainCurrent[] cells)
    {
        if (cells == null)
        {
            if (field.Count != 0 && (Time.time >= expires || world != GridController.World)) Clear();
            return;
        }
        field.Clear();
        world = GridController.World;
        expires = Time.time + Mathf.Clamp((float)GameManager.GameTickSpeedSeconds * 2.2f, .35f, 2.5f);
        foreach (var cell in cells)
        {
            var v = cell.Velocity;
            if (v.y > 0f || !(v.sqrMagnitude > .0001f && v.sqrMagnitude <= 6.05f * 6.05f)) continue;
            field[cell.Grid] = Vector3.ClampMagnitude(v, 6f);
        }
    }

    internal static void Clear()
    {
        field.Clear();
        world = null;
    }

    internal static Vector3 At(Grid3 grid, Vector3 point)
    {
        if (field.Count == 0 || !field.TryGetValue(grid, out Vector3 current) ||
            world == null || world != GridController.World || Time.time >= expires ||
            !float.IsFinite(point.sqrMagnitude) || WorldManager.CurrentWorldId != TidePlugin.WorldId ||
            WorldManager.IsGamePaused || GameManager.GameState != GameState.Running) return default;
        if (current.y >= 0f) return current;

        // Converge within the final cell of a vertical shaft or grate.
        // The current never points up, including below an open hatch.
        var offset = grid.ToVector3() - point;
        var radial = Vector3.ClampMagnitude(new Vector3(offset.x, 0f, offset.z), 1f);
        return Vector3.ClampMagnitude(current - radial * (.8f * current.y), current.magnitude);
    }

    // The native object motor has already checked immersion and applied
    // buoyancy and drag. Replace only its weak horizontal flow, and only
    // while measured drainage is moving this particular wet cell.
    internal static bool UseNativeFlow(DynamicThing __instance)
    {
        if (field.Count == 0 || __instance is not Item item || !item || !item.HasAuthority ||
            item.GridController != world || item.IsCursor || item.IsBeingDestroyed || item.IsForceKinematic ||
            item.ParentSlot != null || item.Joint || item.IsBeingDragged || item.OnConveyor ||
            item.WorldAtmosphere is not { BeingDestroyed: false, LiquidVolumeRatio: > .001f }) return true;
        var current = At(item.WorldGrid.Value, item.CenterPosition);
        var body = item.ActiveRigidbody;
        if (!(current.sqrMagnitude > 0f) || !body || body.isKinematic || !body.detectCollisions ||
            Cell.IsInCrewModule(item.WorldGrid, out _)) return true;
        float speed = current.magnitude;
        Vector3 direction = current * (1f / speed);
        float gap = speed - Vector3.Dot(body.velocity, direction);
        if (gap > 0f && float.IsFinite(gap))
            body.AddForce(direction * Mathf.Min(14f, gap * 5f), ForceMode.Acceleration);
        return false;
    }
}
