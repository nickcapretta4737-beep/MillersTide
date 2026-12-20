using System.Reflection;
using System.Runtime.CompilerServices;
using Assets.Scripts;
using Assets.Scripts.Objects;
using UnityEngine;

namespace MillersTide;

// Link the production Aim source to avoid native Transform calls and the inventory's
// animator initialization. Capture both axes supplied to LookRotation directly.
internal readonly record struct Quaternion(Vector3 Forward, Vector3 Up)
{
    public static Quaternion LookRotation(Vector3 forward, Vector3 up) => new(forward, up);
}

internal sealed class Pivot
{
    public Quaternion rotation;
    public Vector3 forward => rotation.Forward;
    public Vector3 up => rotation.Up;
}

internal sealed class FloorDrain : Assets.Scripts.Objects.Pipes.FloorDrain
{
    public new Pivot ThingTransform;
}

internal static class InventoryManager
{
    public static Structure ConstructionCursor;
    public static Quaternion CurrentRotation;
}

internal static class TidePlugin { internal const string WorldId = "MillerTide"; }
internal static class TideOverflowBuildable { internal static Func<Thing, bool> IsEmitter; }

internal static class CursorChecks
{
    public static void Run(Type buildable, GridController world, Vector3 cell, Action<bool, string> check)
    {
        TideOverflowBuildable.IsEmitter = buildable.GetMethod("IsEmitter", BindingFlags.NonPublic | BindingFlags.Static)
            .CreateDelegate<Func<Thing, bool>>();
        GridController.World = world;
        var cursor = (FloorDrain)RuntimeHelpers.GetUninitializedObject(typeof(FloorDrain));
        cursor.ThingTransform = new Pivot();
        cursor.PrefabName = "StructureMillerTidePipeOverflow";
        cursor.IsCursor = true;
        InventoryManager.ConstructionCursor = cursor;

        var manual = new Quaternion(Vector3.forward, Vector3.up);
        var snapped = new Quaternion(Vector3.left, Vector3.up);
        void SetManual() => InventoryManager.CurrentRotation = cursor.ThingTransform.rotation = manual;
        bool Facing(Quaternion expected) => InventoryManager.CurrentRotation == expected &&
            cursor.ThingTransform.rotation == expected;

        SetManual();
        WorldSetting.Current.Id = "Mars";
        TideOverflowPlacement.Aim(cursor, cell);
        check(Facing(manual), "Overflow alignment stays disabled on other worlds");
        WorldSetting.Current.Id = "MillerTide";
        cursor.PrefabName = "StructureFloorDrain";
        TideOverflowPlacement.Aim(cursor, cell);
        check(Facing(manual), "The stock floor drain keeps its rotation");
        cursor.PrefabName = "StructureMillerTidePipeOverflow";
        InventoryManager.ConstructionCursor = null;
        TideOverflowPlacement.Aim(cursor, cell);
        check(Facing(manual), "Inactive previews stay untouched");
        InventoryManager.ConstructionCursor = cursor;
        TideOverflowPlacement.Aim(cursor, cell);
        check(Facing(snapped), "Entering a cell aligns both the preview and the construction rotation");
        SetManual();
        TideOverflowPlacement.Aim(cursor, cell);
        TideOverflowPlacement.Aim(cursor, cell);
        check(Facing(manual), "Manual rotation survives repeated updates in the same cell");
        TideOverflowPlacement.Aim(cursor, cell + Vector3.back * SmallGrid.SmallGridSize);
        check(Facing(manual), "Moving to a cell without a matching pipe preserves the manual rotation");
        TideOverflowPlacement.Aim(cursor, cell);
        check(Facing(snapped), "Returning to the pipe cell enables alignment again");
        SetManual();
        InventoryManager.ConstructionCursor = null;
        TideOverflowPlacement.ClearInactive();
        InventoryManager.ConstructionCursor = cursor;
        TideOverflowPlacement.Aim(cursor, cell);
        check(Facing(snapped), "Re-equipping can realign even in the same cell");
    }
}
