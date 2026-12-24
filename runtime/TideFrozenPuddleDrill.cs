using System;
using Assets.Scripts;
using Assets.Scripts.Inventory;
using Assets.Scripts.Objects;
using HarmonyLib;
using UnityEngine;

namespace MillersTide;

internal sealed partial class TideFrozenPuddles
{
    private Harmony drillPatch;

    partial void InstallDrill()
    {
        if (GameManager.IsBatchMode) return;
        var normal = AccessTools.DeclaredMethod(typeof(InventoryManager), "NormalMode", Type.EmptyTypes)
            ?? throw new MissingMethodException(typeof(InventoryManager).FullName, "NormalMode");
        drillPatch = new Harmony(TidePlugin.ModId + ".puddledrill");
        drillPatch.Patch(normal, prefix: new HarmonyMethod(typeof(TideFrozenPuddles), nameof(BeforeNormalMode)));
    }

    partial void UninstallDrill() => drillPatch?.UnpatchSelf();

    partial void CheckObstruction(Vector3 eye, float distance, ref bool blocked)
    {
        // Let the player pick up a drop or interact with a nearer device.
        // A frame forming the bottom of the puddle is also a CursorThing.
        if (!CursorManager.Instance || !CursorManager.CursorThing) return;
        var hit = CursorManager.CursorHit;
        blocked = CursorManager.CursorThing is Item || (hit.collider && distance > .04f &&
            (hit.point - eye).sqrMagnitude < (distance - .04f) * (distance - .04f));
    }

    private static bool BeforeNormalMode(InventoryManager __instance)
    {
        var owner = active;
        if (owner == null || (owner.captured is null && owner.surfaces.Length == 0) ||
            __instance != InventoryManager.Instance) return true;
        try
        {
            // NormalMode can be suspended by a menu during a button release.
            // Only claim a new press, never take over a running terrain action.
            bool down = KeyManager.GetMouseDown("Primary");
            if (down) owner.captured = null;
            if (!down && owner.captured is null) return true;
            if (!owner.TryDrill(CameraController.CurrentCamera, KeyManager.GetMouse("Primary"), out var started))
                return true;
            if (started && InventoryManager.ParentBrain)
                started.OnUsePrimary(owner.drillingAt, Quaternion.identity, InventoryManager.ParentBrain.ClientId, false);
            return false;
        }
        catch (Exception e)
        {
            owner.Warn(e);
            return owner.captured is null;
        }
    }
}
